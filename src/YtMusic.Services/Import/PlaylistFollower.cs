using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Models;
using YtMusic.Core.Localization;

namespace YtMusic.Services.Import;

/// <summary>A playlist link someone pasted: where it is from and its id there.</summary>
public sealed record PlaylistLinkInfo(PlaylistLinkKind Kind, string Id, string Url);

/// <summary>
/// Recognises the playlist links that can be followed: Spotify (open.spotify.com/playlist/…, also with /intl-xx/,
/// and spotify:playlist:…) and YouTube or YouTube Music (any link with list=…, except the "mix" and "liked"
/// lists made for one person, which nobody else can read).
/// </summary>
public static class PlaylistLinks
{
	private static readonly Regex Spotify = new Regex(@"(?:open\.spotify\.com/(?:intl-[a-z]{2}(?:-[a-z]{2})?/)?(?:embed/)?playlist/|spotify:playlist:)([A-Za-z0-9]{22})", RegexOptions.Compiled | RegexOptions.IgnoreCase);

	private static readonly Regex YouTube = new Regex(@"(?:youtube\.com|youtu\.be)/\S*?[?&]list=([A-Za-z0-9_-]{10,64})", RegexOptions.Compiled | RegexOptions.IgnoreCase);

	public static PlaylistLinkInfo? Parse(string? text)
	{
		if (string.IsNullOrWhiteSpace(text) || text.Length > 2048)
		{
			return null;
		}
		Match spotify = Spotify.Match(text);
		if (spotify.Success)
		{
			string id = spotify.Groups[1].Value;
			return new PlaylistLinkInfo(PlaylistLinkKind.Spotify, id, "https://open.spotify.com/playlist/" + id);
		}
		Match youtube = YouTube.Match(text);
		if (youtube.Success)
		{
			string id = youtube.Groups[1].Value;
			// RD… are mixes and LL/LM the person's own likes: made for whoever opens them, so there is nothing to follow
			if (id.StartsWith("RD", StringComparison.Ordinal) || id == "LL" || id == "LM" || id == "WL")
			{
				return null;
			}
			return new PlaylistLinkInfo(PlaylistLinkKind.YouTube, id, "https://music.youtube.com/playlist?list=" + id);
		}
		return null;
	}
}

/// <summary>A public Spotify playlist as its page shows it to anyone, without logging in.</summary>
public sealed record SpotifySnapshot(string Name, string? Cover, IReadOnlyList<(string Key, ImportedTrack Track)> Tracks, int Total);

/// <summary>
/// Reads a public Spotify playlist from the page Spotify makes for embedding it in other sites, which needs no login:
/// its name, cover and songs (title, artists and length). That page lists the first 100 songs; when the playlist has
/// more, <see cref="SpotifySnapshot.Total"/> says how many, from the playlist's own page.
/// </summary>
public static class SpotifyPlaylistPage
{
	public const int PageLimit = 100;

	private static readonly HttpClient Http = MakeClient();

	private static readonly Regex NextData = new Regex("<script id=\"__NEXT_DATA__\" type=\"application/json\">(.*?)</script>", RegexOptions.Compiled | RegexOptions.Singleline);

	private static readonly Regex SongCount = new Regex("music:song_count\" content=\"(\\d+)\"", RegexOptions.Compiled);

	private static HttpClient MakeClient()
	{
		HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
		http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36");
		http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("pt-BR,pt;q=0.9,en;q=0.8");
		return http;
	}

	/// <summary>Null when the playlist is private, was deleted or the page changed in a way this can't read.</summary>
	public static async Task<SpotifySnapshot?> ReadAsync(string id, CancellationToken ct)
	{
		string html;
		using (HttpResponseMessage response = await Http.GetAsync("https://open.spotify.com/embed/playlist/" + id, ct).ConfigureAwait(false))
		{
			if (!response.IsSuccessStatusCode)
			{
				return null;
			}
			html = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
		}
		Match data = NextData.Match(html);
		if (!data.Success)
		{
			return null;
		}
		try
		{
			using JsonDocument document = JsonDocument.Parse(data.Groups[1].Value);
			if (!document.RootElement.TryGetProperty("props", out JsonElement props) || !props.TryGetProperty("pageProps", out JsonElement page)
				|| !page.TryGetProperty("state", out JsonElement state) || !state.TryGetProperty("data", out JsonElement d) || !d.TryGetProperty("entity", out JsonElement entity))
			{
				return null;
			}
			string name = Str(entity, "name") ?? Str(entity, "title") ?? L.T("Playlist do Spotify");
			string? cover = null;
			if (entity.TryGetProperty("coverArt", out JsonElement art) && art.TryGetProperty("sources", out JsonElement sources) && sources.ValueKind == JsonValueKind.Array)
			{
				cover = sources.EnumerateArray().Select((JsonElement s) => Str(s, "url")).FirstOrDefault((string? u) => u != null && u.StartsWith("https://", StringComparison.Ordinal));
			}
			List<(string, ImportedTrack)> tracks = new List<(string, ImportedTrack)>();
			if (entity.TryGetProperty("trackList", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement item in list.EnumerateArray())
				{
					string? uri = Str(item, "uri");
					string? title = Str(item, "title");
					if (uri == null || string.IsNullOrWhiteSpace(title) || !uri.StartsWith("spotify:track:", StringComparison.Ordinal))
					{
						continue; // podcasts and local files of the owner can't be found in the catalog
					}
					string[] artists = (Str(item, "subtitle") ?? "").Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
					TimeSpan? length = item.TryGetProperty("duration", out JsonElement ms) && ms.ValueKind == JsonValueKind.Number ? TimeSpan.FromMilliseconds(ms.GetDouble()) : null;
					tracks.Add((uri, new ImportedTrack(Limit(title), artists.Select(Limit).ToArray(), null, length, null)));
				}
			}
			int total = tracks.Count;
			if (tracks.Count >= PageLimit)
			{
				total = Math.Max(total, await CountAsync(id, ct).ConfigureAwait(false));
			}
			return new SpotifySnapshot(Limit(name), cover, tracks, total);
		}
		catch (JsonException)
		{
			return null;
		}
	}

	/// <summary>How many songs the playlist's own page says it has (0 when it doesn't say).</summary>
	private static async Task<int> CountAsync(string id, CancellationToken ct)
	{
		try
		{
			string html = await Http.GetStringAsync("https://open.spotify.com/playlist/" + id, ct).ConfigureAwait(false);
			Match m = SongCount.Match(html);
			return m.Success && int.TryParse(m.Groups[1].Value, out int n) ? n : 0;
		}
		catch (HttpRequestException)
		{
			return 0;
		}
	}

	private static string? Str(JsonElement e, string name)
	{
		return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
	}

	private static string Limit(string s)
	{
		s = s.Trim();
		return s.Length > 200 ? s.Substring(0, 200) : s;
	}
}

/// <summary>What reading a followed playlist gave: its name, its songs in its order, and the link to keep.</summary>
public sealed record FollowResult(string Title, IReadOnlyList<Track> Tracks, PlaylistLink Link);

/// <summary>
/// Reads a playlist on Spotify or YouTube and turns it into catalog songs, for a local playlist that follows it.
/// Spotify songs are searched in the catalog like an imported file; the ones found before are remembered in the
/// link, so a sync only searches what is new. YouTube playlists are already catalog songs.
/// </summary>
public sealed class PlaylistFollower
{
	/// <summary>The most songs a followed playlist keeps; past this it is not a playlist anyone follows by ear.</summary>
	public const int MaxTracks = 1000;

	private readonly PlaylistImporter _importer;

	private readonly Func<string, string?, CancellationToken, Task<Page<Track>>> _youtubePage;

	private readonly Func<string, CancellationToken, Task<(PlaylistSummary Summary, IReadOnlyList<Track> Tracks)?>> _youtubePlaylist;

	public PlaylistFollower(PlaylistImporter importer, Func<string, CancellationToken, Task<(PlaylistSummary Summary, IReadOnlyList<Track> Tracks)?>> youtubePlaylist, Func<string, string?, CancellationToken, Task<Page<Track>>> youtubePage)
	{
		_importer = importer;
		_youtubePlaylist = youtubePlaylist;
		_youtubePage = youtubePage;
	}

	/// <summary>
	/// Reads the source. <paramref name="known"/> are the songs the local playlist has now (to reuse Spotify matches);
	/// <paramref name="retryMissing"/> searches again the songs that were not found last time. Null when the source
	/// can't be read (private, deleted, offline).
	/// </summary>
	public async Task<FollowResult?> ReadAsync(PlaylistLinkInfo source, PlaylistLink? previous, IReadOnlyList<Track> known, bool retryMissing, IProgress<ImportProgress>? progress, CancellationToken ct)
	{
		return source.Kind == PlaylistLinkKind.Spotify
			? await ReadSpotifyAsync(source, previous, known, retryMissing, progress, ct).ConfigureAwait(false)
			: await ReadYouTubeAsync(source, progress, ct).ConfigureAwait(false);
	}

	private async Task<FollowResult?> ReadSpotifyAsync(PlaylistLinkInfo source, PlaylistLink? previous, IReadOnlyList<Track> known, bool retryMissing, IProgress<ImportProgress>? progress, CancellationToken ct)
	{
		SpotifySnapshot? snapshot = await SpotifyPlaylistPage.ReadAsync(source.Id, ct).ConfigureAwait(false);
		if (snapshot == null)
		{
			return null;
		}
		Dictionary<string, Track> byId = known.GroupBy((Track t) => t.Id).ToDictionary((IGrouping<string, Track> g) => g.Key, (IGrouping<string, Track> g) => g.First());
		IReadOnlyDictionary<string, string> before = previous?.Matches ?? new Dictionary<string, string>();
		Dictionary<string, Track?> resolved = new Dictionary<string, Track?>();
		List<(string Key, ImportedTrack Track)> search = new List<(string, ImportedTrack)>();
		foreach ((string key, ImportedTrack track) in snapshot.Tracks.DistinctBy(((string Key, ImportedTrack Track) x) => x.Key))
		{
			if (before.TryGetValue(key, out string? id) && (id.Length > 0 ? byId.ContainsKey(id) : !retryMissing))
			{
				resolved[key] = id.Length > 0 ? byId[id] : null;
			}
			else
			{
				search.Add((key, track));
			}
		}
		if (search.Count > 0)
		{
			IReadOnlyList<TrackMatch> matches = await _importer.MatchAsync(search.Select(((string Key, ImportedTrack Track) x) => x.Track).ToArray(), progress, ct).ConfigureAwait(false);
			for (int i = 0; i < search.Count; i++)
			{
				if (_importer.Refused && matches[i].Candidates.Count == 0)
				{
					continue; // YouTube stopped answering: the next sync looks for it, it isn't missing
				}
				// a likely match is taken too: following a playlist can't stop to ask about every song
				resolved[search[i].Key] = matches[i].Best;
			}
		}
		else
		{
			progress?.Report(new ImportProgress(snapshot.Tracks.Count, snapshot.Tracks.Count, snapshot.Tracks.Count, 0, 0));
		}
		List<Track> tracks = new List<Track>();
		Dictionary<string, string> keep = new Dictionary<string, string>();
		foreach ((string key, ImportedTrack _) in snapshot.Tracks)
		{
			if (!resolved.TryGetValue(key, out Track? track) || keep.ContainsKey(key))
			{
				continue;
			}
			keep[key] = track?.Id ?? "";
			if (track != null)
			{
				tracks.Add(track);
			}
		}
		int missing = keep.Values.Count((string v) => v.Length == 0);
		PlaylistLink link = new PlaylistLink(PlaylistLinkKind.Spotify, source.Id, source.Url, DateTimeOffset.Now, missing, snapshot.Total, keep);
		return new FollowResult(snapshot.Name, tracks.Take(MaxTracks).ToArray(), link);
	}

	private async Task<FollowResult?> ReadYouTubeAsync(PlaylistLinkInfo source, IProgress<ImportProgress>? progress, CancellationToken ct)
	{
		(PlaylistSummary Summary, IReadOnlyList<Track> Tracks)? head = await _youtubePlaylist(source.Id, ct).ConfigureAwait(false);
		if (head == null)
		{
			return null;
		}
		List<Track> tracks = new List<Track>();
		string? token = null;
		for (int page = 0; page < 40 && tracks.Count < MaxTracks; page++)
		{
			Page<Track> got = await _youtubePage(source.Id, token, ct).ConfigureAwait(false);
			tracks.AddRange(got.Items);
			progress?.Report(new ImportProgress(tracks.Count, tracks.Count, tracks.Count, 0, 0));
			token = got.NextPageToken;
			if (token == null)
			{
				break;
			}
		}
		if (tracks.Count == 0)
		{
			tracks.AddRange(head.Value.Tracks);
		}
		Track[] list = tracks.Where((Track t) => !string.IsNullOrWhiteSpace(t.Id)).DistinctBy((Track t) => t.Id).Take(MaxTracks).ToArray();
		PlaylistLink link = new PlaylistLink(PlaylistLinkKind.YouTube, source.Id, source.Url, DateTimeOffset.Now, 0, list.Length, null);
		return new FollowResult(head.Value.Summary.Title, list, link);
	}
}
