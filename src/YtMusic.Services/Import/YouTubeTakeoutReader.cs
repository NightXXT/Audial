using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using YtMusic.Core.Localization;

namespace YtMusic.Services.Import;

/// <summary>
/// Reads the playlists from a Google Takeout of "YouTube e YouTube Music": the .zip, or one of its CSVs. Each
/// playlist is a CSV under a "playlists" folder whose rows carry the video id, so nothing has to be searched; the
/// title and artist are looked up by id afterwards. Two layouts are known:
/// <list type="bullet">
/// <item>since 2023: "Nome da playlist-videos.csv" with "Video ID,Playlist Video Creation Timestamp" (the column names
/// follow the account language), and a playlists.csv that only describes them;</item>
/// <item>before: "Nome da playlist.csv" with a header block (Playlist Id, Title…), a blank line, then "Video Id,Time Added".</item>
/// </list>
/// Like the Spotify reader, everything is read in memory: nothing is extracted, written or sent.
/// </summary>
public static class YouTubeTakeoutReader
{
	private static readonly Regex VideoId = new Regex("^[A-Za-z0-9_-]{11}$", RegexOptions.CultureInvariant);

	private static readonly Regex Suffix = new Regex("[-_ ]?(videos|vídeos|videos de la lista|vidéos)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	/// <summary>True when a zip entry looks like a Takeout playlist (a CSV inside a "playlists" folder).</summary>
	public static bool IsPlaylistEntry(string fullName)
	{
		string[] parts = fullName.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
		return parts.Length >= 2
			&& parts[^1].EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
			&& !parts[^1].Equals("playlists.csv", StringComparison.OrdinalIgnoreCase)
			&& parts[^2].Equals("playlists", StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>True when the CSV text has a video id column (a Takeout playlist rather than an Exportify file).</summary>
	public static bool LooksLikeTakeoutCsv(string text)
	{
		foreach (List<string> row in SpotifyExportReader.CsvRows(text, ',').Take(12))
		{
			if (row.Any(IsVideoIdHeader))
			{
				return true;
			}
		}
		return false;
	}

	private static bool IsVideoIdHeader(string cell)
	{
		string h = TrackMatcher.Fold(cell);
		return h == "video id" || h == "id do video" || h == "id del video" || h == "id de la video" || h == "id de video" || h == "videoid";
	}

	/// <summary>The playlist name from the file name: "Rock pra estrada-videos" becomes "Rock pra estrada".</summary>
	public static string NameFromFile(string fileName)
	{
		string name = Path.GetFileNameWithoutExtension(fileName.Replace('\\', '/').Split('/').Last());
		name = Suffix.Replace(name, "").Replace('_', ' ').Trim();
		if (string.IsNullOrWhiteSpace(name))
		{
			return L.T("Playlist importada");
		}
		if (TrackMatcher.Fold(name) is "liked music" or "liked videos" or "musicas curtidas" or "videos marcados como gostei")
		{
			return L.T("Músicas curtidas");
		}
		return name.Length <= 120 ? name : name.Substring(0, 120);
	}

	/// <summary>Reads one Takeout playlist CSV. The old layout's own "Title" wins over the file name.</summary>
	public static ImportedPlaylist ReadCsv(string text, string fileName, Action take)
	{
		string name = NameFromFile(fileName);
		List<ImportedTrack> tracks = new List<ImportedTrack>();
		HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
		int idColumn = -1, titleColumn = -1, rows = 0;
		bool titleRowNext = false;
		foreach (List<string> row in SpotifyExportReader.CsvRows(text, ','))
		{
			if (++rows > SpotifyExportReader.MaxTracks + 20)
			{
				throw new ImportFileException($"O arquivo tem mais de {SpotifyExportReader.MaxTracks:N0} músicas. Divida em partes menores.");
			}
			if (titleRowNext)
			{
				titleRowNext = false;
				if (titleColumn >= 0 && titleColumn < row.Count && !string.IsNullOrWhiteSpace(row[titleColumn]))
				{
					string t = row[titleColumn].Trim();
					name = t.Length <= 120 ? t : t.Substring(0, 120);
				}
				continue;
			}
			int header = row.FindIndex(IsVideoIdHeader);
			if (header >= 0)
			{
				idColumn = header;
				continue;
			}
			if (idColumn < 0)
			{
				// old layout: "Playlist Id,Channel Id,Time Created,Time Updated,Title,…" then one row of values
				int title = row.FindIndex((string c) => TrackMatcher.Fold(c) is "title" or "titulo" or "titre");
				if (title >= 0 && row.Any((string c) => TrackMatcher.Fold(c).StartsWith("playlist")))
				{
					titleColumn = title;
					titleRowNext = true;
				}
				continue;
			}
			if (idColumn >= row.Count)
			{
				continue;
			}
			string id = row[idColumn].Trim();
			if (!VideoId.IsMatch(id) || !seen.Add(id))
			{
				continue;
			}
			take();
			tracks.Add(new ImportedTrack(id, Array.Empty<string>(), null, null, null) { VideoId = id });
		}
		return new ImportedPlaylist(name, tracks);
	}

	/// <summary>Every playlist CSV inside a Takeout .zip, in name order.</summary>
	internal static List<ImportedPlaylist> ReadZip(ZipArchive zip, Func<ZipArchiveEntry, string> readEntry, Action take)
	{
		List<ImportedPlaylist> all = new List<ImportedPlaylist>();
		foreach (ZipArchiveEntry entry in zip.Entries.Where((ZipArchiveEntry e) => IsPlaylistEntry(e.FullName)).OrderBy((ZipArchiveEntry e) => e.FullName, StringComparer.OrdinalIgnoreCase))
		{
			all.Add(ReadCsv(readEntry(entry), entry.FullName, take));
		}
		return all;
	}
}
