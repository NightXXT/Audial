using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using YtMusic.Core.Localization;

namespace YtMusic.Services.Import;

/// <summary>One song as the exported file describes it (nothing here has been looked up yet).</summary>
public sealed record ImportedTrack(string Title, IReadOnlyList<string> Artists, string? Album, TimeSpan? Duration, string? Isrc)
{
	/// <summary>Set when the file already names the song on YouTube (a Google Takeout): it is looked up by id, not searched.</summary>
	public string? VideoId { get; init; }

	public string ArtistLine => string.Join(", ", Artists);
}

public sealed record ImportedPlaylist(string Name, IReadOnlyList<ImportedTrack> Tracks);

public sealed class ImportFileException : Exception
{
	public ImportFileException(string message) : base(message)
	{
	}
}

/// <summary>
/// Reads the playlists a person exported from Spotify themself: an Exportify CSV (one playlist per file), the
/// Playlist*.json / YourLibrary.json files from the account's "download your data", or the .zip that holds them.
/// The file is read in memory only: nothing is written to disk or sent anywhere.
/// </summary>
public static class SpotifyExportReader
{
	public const long MaxFileBytes = 50L * 1024 * 1024;

	public const int MaxTracks = 10_000;

	private const int MaxZipEntries = 2_000;

	private static readonly Regex PlaylistJsonName = new Regex("^(playlist|playlists)\\d*\\.json$|^yourlibrary\\.json$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	public static IReadOnlyList<ImportedPlaylist> ReadFile(string path)
	{
		FileInfo info = new FileInfo(path);
		if (!info.Exists)
		{
			throw new ImportFileException("O arquivo não foi encontrado.");
		}
		if (info.Length > MaxFileBytes)
		{
			throw new ImportFileException("O arquivo passa de 50 MB. Exporte só as playlists que quer trazer.");
		}
		byte[] bytes = File.ReadAllBytes(path);
		return Read(bytes, Path.GetFileNameWithoutExtension(path), Path.GetExtension(path));
	}

	public static IReadOnlyList<ImportedPlaylist> Read(byte[] bytes, string fileName, string extension)
	{
		if (bytes.LongLength > MaxFileBytes)
		{
			throw new ImportFileException("O arquivo passa de 50 MB. Exporte só as playlists que quer trazer.");
		}
		Budget budget = new Budget();
		List<ImportedPlaylist> result;
		bool isZip = bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 0x03 && bytes[3] == 0x04;
		if (isZip)
		{
			result = ReadZip(bytes, budget);
		}
		else
		{
			string text = Decode(bytes);
			string trimmed = text.TrimStart();
			if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith('{') || trimmed.StartsWith('['))
			{
				result = ReadJson(text, budget);
			}
			else if (YouTubeTakeoutReader.LooksLikeTakeoutCsv(text))
			{
				result = new List<ImportedPlaylist> { YouTubeTakeoutReader.ReadCsv(text, fileName, budget.Take) };
			}
			else
			{
				result = new List<ImportedPlaylist> { ReadCsv(text, CleanName(fileName), budget) };
			}
		}
		result = result.Where((ImportedPlaylist p) => p.Tracks.Count > 0).ToList();
		if (result.Count == 0)
		{
			throw new ImportFileException("Não achei músicas nesse arquivo. Use o CSV do Exportify, os arquivos Playlist1.json do pedido de dados do Spotify ou o .zip do Google Takeout com as playlists do YouTube.");
		}
		return result;
	}

	private sealed class Budget
	{
		public int Tracks;

		public void Take()
		{
			if (++Tracks > MaxTracks)
			{
				throw new ImportFileException($"O arquivo tem mais de {MaxTracks:N0} músicas. Divida em partes menores.");
			}
		}
	}

	private static string Decode(byte[] bytes)
	{
		return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false).GetString(bytes).TrimStart('﻿');
	}

	/// <summary>Turns "minha_playlist" / "Minha Playlist (1)" into a readable playlist name.</summary>
	private static string CleanName(string fileName)
	{
		string name = Regex.Replace(fileName ?? "", "\\s*\\(\\d+\\)$", "").Replace('_', ' ').Trim();
		return string.IsNullOrWhiteSpace(name) ? L.T("Playlist importada") : Limit(name, 120);
	}

	private static string Limit(string s, int max)
	{
		s = s.Trim();
		return s.Length <= max ? s : s.Substring(0, max);
	}

	// ---------- zip ----------

	private static List<ImportedPlaylist> ReadZip(byte[] bytes, Budget budget)
	{
		List<ImportedPlaylist> all = new List<ImportedPlaylist>();
		try
		{
			using MemoryStream stream = new MemoryStream(bytes, writable: false);
			using ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Read);
			if (zip.Entries.Count > MaxZipEntries)
			{
				throw new ImportFileException("O .zip tem arquivos demais.");
			}
			long left = MaxFileBytes * 2;
			// Only the expected names are opened, by their path; entries are never extracted, so a name like
			// "../../x.json" cannot point anywhere on disk.
			string ReadEntry(ZipArchiveEntry entry)
			{
				if (entry.Length > MaxFileBytes || entry.Length > left)
				{
					throw new ImportFileException("Um arquivo dentro do .zip passa do limite de tamanho.");
				}
				left -= entry.Length;
				using Stream s = entry.Open();
				using MemoryStream copy = new MemoryStream();
				CopyLimited(s, copy, MaxFileBytes);
				return Decode(copy.ToArray());
			}
			// Google Takeout (YouTube e YouTube Music): one CSV per playlist under a "playlists" folder
			all.AddRange(YouTubeTakeoutReader.ReadZip(zip, ReadEntry, budget.Take));
			foreach (ZipArchiveEntry entry in zip.Entries.OrderBy((ZipArchiveEntry e) => e.FullName, StringComparer.OrdinalIgnoreCase))
			{
				string leaf = entry.FullName.Replace('\\', '/').Split('/').Last();
				if (!PlaylistJsonName.IsMatch(leaf))
				{
					continue;
				}
				all.AddRange(ReadJson(ReadEntry(entry), budget));
			}
		}
		catch (InvalidDataException)
		{
			throw new ImportFileException("O .zip está corrompido.");
		}
		return all;
	}

	private static void CopyLimited(Stream from, Stream to, long max)
	{
		byte[] buffer = new byte[81920];
		long total = 0;
		int n;
		while ((n = from.Read(buffer, 0, buffer.Length)) > 0)
		{
			total += n;
			if (total > max)
			{
				throw new ImportFileException("Um arquivo dentro do .zip passa do limite de tamanho.");
			}
			to.Write(buffer, 0, n);
		}
	}

	// ---------- JSON (Spotify "download your data") ----------

	private static List<ImportedPlaylist> ReadJson(string text, Budget budget)
	{
		List<ImportedPlaylist> list = new List<ImportedPlaylist>();
		JsonDocument doc;
		try
		{
			doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 32, AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
		}
		catch (JsonException)
		{
			throw new ImportFileException("O JSON está mal formado.");
		}
		using (doc)
		{
			JsonElement root = doc.RootElement;
			if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("playlists", out JsonElement playlists) && playlists.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement p in playlists.EnumerateArray())
				{
					if (p.ValueKind != JsonValueKind.Object)
					{
						continue;
					}
					string name = Str(p, "name") ?? L.T("Playlist importada");
					List<ImportedTrack> tracks = new List<ImportedTrack>();
					if (p.TryGetProperty("items", out JsonElement items) && items.ValueKind == JsonValueKind.Array)
					{
						foreach (JsonElement item in items.EnumerateArray())
						{
							if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("track", out JsonElement t) && t.ValueKind == JsonValueKind.Object)
							{
								ImportedTrack? track = Make(Str(t, "trackName"), Str(t, "artistName"), Str(t, "albumName"), null, null, splitArtists: false);
								if (track != null)
								{
									budget.Take();
									tracks.Add(track);
								}
							}
						}
					}
					list.Add(new ImportedPlaylist(Limit(name, 120), tracks));
				}
			}
			// YourLibrary.json: the liked songs.
			if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("tracks", out JsonElement liked) && liked.ValueKind == JsonValueKind.Array)
			{
				List<ImportedTrack> tracks = new List<ImportedTrack>();
				foreach (JsonElement t in liked.EnumerateArray())
				{
					if (t.ValueKind == JsonValueKind.Object)
					{
						ImportedTrack? track = Make(Str(t, "track"), Str(t, "artist"), Str(t, "album"), null, null, splitArtists: false);
						if (track != null)
						{
							budget.Take();
							tracks.Add(track);
						}
					}
				}
				list.Add(new ImportedPlaylist(L.T("Músicas curtidas"), tracks));
			}
		}
		return list;
	}

	private static string? Str(JsonElement e, string name)
	{
		return e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
	}

	// ---------- CSV (Exportify) ----------

	private static ImportedPlaylist ReadCsv(string text, string name, Budget budget)
	{
		char delimiter = GuessDelimiter(text);
		List<ImportedTrack> tracks = new List<ImportedTrack>();
		int title = -1, artists = -1, album = -1, ms = -1, isrc = -1, rows = 0;
		foreach (List<string> row in CsvRows(text, delimiter))
		{
			if (++rows > MaxTracks + 2)
			{
				throw new ImportFileException($"O arquivo tem mais de {MaxTracks:N0} músicas. Divida em partes menores.");
			}
			if (title < 0)
			{
				// Header row: Exportify's columns changed names over the years ("Track Name", "Artist Name(s)",
				// "Duration (ms)", "ISRC"...), so they are found by what they say.
				for (int i = 0; i < row.Count; i++)
				{
					string h = row[i].Trim().ToLowerInvariant();
					if (title < 0 && (h == "track name" || h == "name" || h == "title" || h == "song" || h == "track" || h.StartsWith("track name")))
					{
						title = i;
					}
					else if (artists < 0 && h.StartsWith("artist") && !h.Contains("id") && !h.Contains("uri"))
					{
						artists = i;
					}
					else if (album < 0 && h.StartsWith("album") && h.Contains("name") && !h.Contains("artist"))
					{
						album = i;
					}
					else if (album < 0 && h == "album")
					{
						album = i;
					}
					else if (ms < 0 && h.StartsWith("duration"))
					{
						ms = i;
					}
					else if (isrc < 0 && h == "isrc")
					{
						isrc = i;
					}
				}
				if (title < 0 || artists < 0)
				{
					throw new ImportFileException("Esse CSV não parece ser do Exportify: faltam as colunas de música e artista.");
				}
				continue;
			}
			string? Cell(int i) => i >= 0 && i < row.Count ? row[i] : null;
			TimeSpan? duration = null;
			string? d = Cell(ms);
			if (d != null && double.TryParse(d.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double millis) && millis > 0 && millis < 6 * 3600_000)
			{
				duration = TimeSpan.FromMilliseconds(millis);
			}
			ImportedTrack? track = Make(Cell(title), Cell(artists), Cell(album), duration, Cell(isrc), splitArtists: true);
			if (track != null)
			{
				budget.Take();
				tracks.Add(track);
			}
		}
		return new ImportedPlaylist(name, tracks);
	}

	private static char GuessDelimiter(string text)
	{
		int end = text.IndexOf('\n');
		string first = end < 0 ? text : text.Substring(0, end);
		return first.Count((char c) => c == ';') > first.Count((char c) => c == ',') ? ';' : ',';
	}

	/// <summary>RFC 4180 rows (quoted fields, doubled quotes, line breaks inside quotes). Never throws: a broken quote just runs to the end.</summary>
	internal static IEnumerable<List<string>> CsvRows(string text, char delimiter)
	{
		List<string> row = new List<string>();
		StringBuilder cell = new StringBuilder();
		bool quoted = false;
		for (int i = 0; i < text.Length; i++)
		{
			char c = text[i];
			if (quoted)
			{
				if (c == '"')
				{
					if (i + 1 < text.Length && text[i + 1] == '"')
					{
						cell.Append('"');
						i++;
					}
					else
					{
						quoted = false;
					}
				}
				else if (cell.Length < 2000)
				{
					cell.Append(c);
				}
				continue;
			}
			if (c == '"')
			{
				quoted = true;
			}
			else if (c == delimiter)
			{
				row.Add(cell.ToString());
				cell.Clear();
			}
			else if (c == '\n' || c == '\r')
			{
				if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
				{
					i++;
				}
				row.Add(cell.ToString());
				cell.Clear();
				if (row.Count > 1 || row[0].Length > 0)
				{
					yield return row;
				}
				row = new List<string>();
			}
			else if (cell.Length < 2000 && row.Count < 200)
			{
				cell.Append(c);
			}
		}
		if (cell.Length > 0 || row.Count > 0)
		{
			row.Add(cell.ToString());
			yield return row;
		}
	}

	private static ImportedTrack? Make(string? title, string? artists, string? album, TimeSpan? duration, string? isrc, bool splitArtists)
	{
		title = title?.Trim();
		if (string.IsNullOrWhiteSpace(title))
		{
			return null;
		}
		// Exportify joins several artists with "," (names that hold a comma themselves are rare); the data JSON has one.
		string[] names = (artists ?? "").Split(splitArtists ? new[] { ',', ';' } : new[] { ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select((string a) => Limit(a, 120)).Take(10).ToArray();
		string? cleanIsrc = isrc != null && Regex.IsMatch(isrc.Trim(), "^[A-Za-z0-9]{12}$") ? isrc.Trim().ToUpperInvariant() : null;
		return new ImportedTrack(Limit(title, 200), names, string.IsNullOrWhiteSpace(album) ? null : Limit(album, 200), duration, cleanIsrc);
	}
}
