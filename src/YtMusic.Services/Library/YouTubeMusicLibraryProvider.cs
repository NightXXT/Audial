using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Localization;

namespace YtMusic.Services.Library;

public sealed class YouTubeMusicLibraryProvider : IMusicLibraryProvider, ILibraryProvider, ISearchSuggestions, ICoverFinder
{
	private static readonly Uri ServiceRoot = new Uri("https://music.youtube.com/youtubei/v1/");

	private readonly HttpClient _http;

	private readonly IAuthProvider _auth;

	private readonly bool _authenticate;

	/// <summary>Per-song caches are capped: a whole day of Automix would otherwise keep every song's lyrics and versions.</summary>
	private static void Remember<T>(ConcurrentDictionary<string, T> cache, string key, T value)
	{
		if (cache.Count >= 300)
		{
			cache.Clear();
		}
		cache[key] = value;
	}

	/// <summary>What the "player" endpoint says of a song: its cover (null for a music video) and its plays. One request
	/// answers both, whoever asks first.</summary>
	private sealed record PlayerFacts(string? Cover, long? Plays);

	private readonly ConcurrentDictionary<string, Task<PlayerFacts?>> _playerFacts = new ConcurrentDictionary<string, Task<PlayerFacts?>>();

	private readonly ConcurrentDictionary<string, Lyrics?> _lyrics = new ConcurrentDictionary<string, Lyrics?>();

	/// <summary>The album cover and the audio version already found for each music video, on disk.</summary>
	private readonly KnownSongs _known;

	/// <summary>The few searches made without the person asking for them.</summary>
	private readonly SearchTurns _turns;

	/// <summary>Searches answered in the last half hour: a filter picked again or a repeated search asks nothing.</summary>
	private readonly ConcurrentDictionary<string, (DateTime At, SearchResults Found)> _searches = new ConcurrentDictionary<string, (DateTime, SearchResults)>();

	private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _suggestions = new ConcurrentDictionary<string, IReadOnlyList<string>>();

	public LibraryCapabilities Capabilities => LibraryCapabilities.Playlists | LibraryCapabilities.LikedTracks | LibraryCapabilities.SearchTracks | LibraryCapabilities.SearchPlaylists | LibraryCapabilities.SearchArtists | LibraryCapabilities.SearchAlbums;

	public YouTubeMusicLibraryProvider(HttpClient http, IAuthProvider auth, bool authenticate = true, TimeProvider? time = null)
	{
		_http = http;
		_auth = auth;
		_authenticate = authenticate;
		_known = new KnownSongs(Path.Combine(AppPaths.DataDirectory, "known-songs.json"));
		_turns = new SearchTurns(Path.Combine(AppPaths.DataDirectory, "search-turns.json"), time);
	}

	public Task<Page<PlaylistSummary>> GetPlaylistsAsync(string? pageToken, CancellationToken ct)
	{
		EnsurePersonalLibraryAvailable();
		return BrowseCollectionsAsync("FEmusic_liked_playlists", pageToken, ct);
	}

	public Task<Page<PlaylistSummary>> GetAlbumsAsync(string? pageToken, CancellationToken ct)
	{
		EnsurePersonalLibraryAvailable();
		return BrowseCollectionsAsync("FEmusic_liked_albums", pageToken, ct);
	}

	public Task<Page<PlaylistSummary>> GetHomeAsync(string? pageToken, CancellationToken ct)
	{
		return BrowseCollectionsAsync("FEmusic_home", pageToken, ct);
	}

	/// <summary>
	/// The charts playlists of a country ("ZZ" is the whole world, "BR" Brazil, "US" also has one per genre): the songs
	/// played the most, ranked by plays, unlike the home's editorial picks that follow the listener's region.
	/// </summary>
	public async Task<IReadOnlyList<PlaylistSummary>> GetChartsAsync(string country, CancellationToken ct)
	{
		if (_charts.TryGetValue(country, out var kept) && DateTime.UtcNow - kept.At < TimeSpan.FromHours(1.0))
		{
			return kept.Charts;
		}
		using JsonDocument jsonDocument = await SendAsync("browse", new Dictionary<string, object>
		{
			["browseId"] = "FEmusic_charts",
			["formData"] = new { selectedValues = new[] { country } }
		}, null, ct, useGoogleAuthorization: false);
		IReadOnlyList<PlaylistSummary> charts = ParseCollections(jsonDocument.RootElement);
		if (charts.Count > 0)
		{
			_charts[country] = (DateTime.UtcNow, charts);
		}
		return charts;
	}

	private readonly ConcurrentDictionary<string, (DateTime At, IReadOnlyList<PlaylistSummary> Charts)> _charts = new ConcurrentDictionary<string, (DateTime, IReadOnlyList<PlaylistSummary>)>();

	private async Task<Page<PlaylistSummary>> BrowseCollectionsAsync(string browseId, string? pageToken, CancellationToken ct)
	{
		using JsonDocument jsonDocument = await SendAsync("browse", new Dictionary<string, object> { ["browseId"] = browseId }, pageToken, ct, useGoogleAuthorization: false);
		return new Page<PlaylistSummary>(ParseCollections(jsonDocument.RootElement), Continuation(jsonDocument.RootElement));
	}

	public Task<Page<Track>> GetLikedTracksAsync(string? pageToken, CancellationToken ct)
	{
		EnsurePersonalLibraryAvailable();
		return GetPlaylistTracksAsync("LM", pageToken, ct);
	}

	public async Task<Page<Track>> GetPlaylistTracksAsync(string playlistId, string? pageToken, CancellationToken ct)
	{
		string value = ((playlistId.StartsWith("MP", StringComparison.Ordinal) || playlistId.StartsWith("VL", StringComparison.Ordinal)) ? playlistId : ("VL" + playlistId));
		using JsonDocument jsonDocument = await SendAsync("browse", new Dictionary<string, object> { ["browseId"] = value }, pageToken, ct, useGoogleAuthorization: false);
		bool album = value.StartsWith("MP", StringComparison.Ordinal);
		IReadOnlyList<Track> tracks = ParseTracks(jsonDocument.RootElement, album);
		// a playlist is mostly videos: their frames give way to the album covers (an album's rows already have its cover)
		if (!album)
		{
			tracks = WithKnownArtwork(tracks);
		}
		return new Page<Track>(tracks, Continuation(jsonDocument.RootElement));
	}

	/// <summary>What YouTube Music suggests while the query is typed (the text completions, at most 8).</summary>
	public async Task<IReadOnlyList<string>> GetSearchSuggestionsAsync(string input, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(input))
		{
			return System.Array.Empty<string>();
		}
		string typed = input.Trim().ToLowerInvariant();
		if (_suggestions.TryGetValue(typed, out IReadOnlyList<string>? known))
		{
			return known;
		}
		if (SearchPause.SecondsLeft > 0)
		{
			return System.Array.Empty<string>();
		}
		using JsonDocument document = await SendAsync("music/get_search_suggestions", new Dictionary<string, object>
		{
			["input"] = input.Trim()
		}, null, ct, useGoogleAuthorization: false);
		List<string> found = new List<string>();
		void Walk(JsonElement element)
		{
			if (found.Count >= 8)
			{
				return;
			}
			if (element.ValueKind == JsonValueKind.Object)
			{
				if (element.TryGetProperty("searchSuggestionRenderer", out JsonElement renderer)
					&& renderer.TryGetProperty("suggestion", out JsonElement suggestion)
					&& suggestion.TryGetProperty("runs", out JsonElement runs) && runs.ValueKind == JsonValueKind.Array)
				{
					string text = string.Concat(runs.EnumerateArray().Select(r => r.TryGetProperty("text", out JsonElement t) ? t.GetString() : ""));
					if (!string.IsNullOrWhiteSpace(text) && !found.Contains(text, StringComparer.OrdinalIgnoreCase))
					{
						found.Add(text);
					}
					return;
				}
				foreach (JsonProperty property in element.EnumerateObject())
				{
					Walk(property.Value);
				}
			}
			else if (element.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement item in element.EnumerateArray())
				{
					Walk(item);
				}
			}
		}
		Walk(document.RootElement);
		Remember(_suggestions, typed, found);
		return found;
	}

	/// <summary>
	/// The page of a style ("Sertanejo", "Rock"): the YouTube Music team's own playlists (ids "RDCLAK…", not ones made by
	/// listeners) and its albums, in one request that is not a search. Null when no style goes by any of the names.
	/// </summary>
	public async Task<StylePage?> GetStyleAsync(IReadOnlyList<string> names, CancellationToken ct)
	{
		if (_styles == null)
		{
			using JsonDocument index = await SendAsync("browse", new Dictionary<string, object> { ["browseId"] = "FEmusic_moods_and_genres" }, null, ct, useGoogleAuthorization: false);
			Dictionary<string, string> styles = new Dictionary<string, string>();
			foreach (JsonElement button in Find(index.RootElement, "musicNavigationButtonRenderer"))
			{
				if (FirstString(At(button, "clickCommand"), "params") is string found)
				{
					styles.TryAdd(Normalize(Text(At(button, "buttonText"))), found);
				}
			}
			if (styles.Count == 0)
			{
				return null;
			}
			_styles = styles;
		}
		string? code = names.Select((string n) => _styles.GetValueOrDefault(Normalize(n))).FirstOrDefault((string? c) => c != null);
		if (code == null)
		{
			return null;
		}
		using JsonDocument page = await SendAsync("browse", new Dictionary<string, object>
		{
			["browseId"] = "FEmusic_moods_and_genres_category",
			["params"] = code
		}, null, ct, useGoogleAuthorization: false);
		IReadOnlyList<PlaylistSummary> all = ParseCollections(page.RootElement);
		return new StylePage(all.Where((PlaylistSummary p) => p.Id.StartsWith("RDCLAK", StringComparison.Ordinal)).Take(12).ToArray(), Albums(all));
	}

	private Dictionary<string, string>? _styles;

	/// <summary>The albums that came out lately, from the catalog's own page for them.</summary>
	public async Task<StylePage?> GetNewAlbumsAsync(CancellationToken ct)
	{
		using JsonDocument page = await SendAsync("browse", new Dictionary<string, object> { ["browseId"] = "FEmusic_new_releases_albums" }, null, ct, useGoogleAuthorization: false);
		IReadOnlyList<PlaylistSummary> albums = Albums(ParseCollections(page.RootElement));
		return albums.Count == 0 ? null : new StylePage(System.Array.Empty<PlaylistSummary>(), albums);
	}

	private static IReadOnlyList<PlaylistSummary> Albums(IReadOnlyList<PlaylistSummary> all)
	{
		return all.Where((PlaylistSummary p) => p.Id.StartsWith("MP", StringComparison.Ordinal)).Take(40).ToArray();
	}

	public async Task<SearchResults> SearchAsync(string query, SearchKind kind, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(query))
		{
			return SearchResults.Empty;
		}
		string key = kind + (ExplicitVersions.Prefer() ? " e " : " l ") + query.Trim().ToLowerInvariant();
		if (_searches.TryGetValue(key, out var kept) && (DateTime.UtcNow - kept.At < TimeSpan.FromMinutes(30) || SearchPause.SecondsLeft > 0))
		{
			return kept.Found;
		}
		string value = kind switch
		{
			SearchKind.Tracks => "EgWKAQIIAWoMEA4QChADEAQQCRAF", 
			SearchKind.Albums => "EgWKAQIYAWoMEA4QChADEAQQCRAF", 
			SearchKind.Artists => "EgWKAQIgAWoMEA4QChADEAQQCRAF", 
			SearchKind.Playlists => "Eg-KAQwIABAAGAAgACgBMABqChAEEAMQCRAFEAo%3D", 
			_ => throw new ArgumentOutOfRangeException("kind"), 
		};
		using JsonDocument jsonDocument = await SendAsync("search", new Dictionary<string, object>
		{
			["query"] = query.Trim(),
			["params"] = value
		}, null, ct, useGoogleAuthorization: false);
		SearchResults results = kind switch
		{
			SearchKind.Tracks => SearchResults.Empty with
			{
				// both versions of a song often come up: the one the settings prefer stays, in the place of the first
				Tracks = ExplicitVersions.Pick(ParseTracks(jsonDocument.RootElement))
			}, 
			SearchKind.Artists => SearchResults.Empty with
			{
				Channels = ParseArtists(jsonDocument.RootElement)
			}, 
			_ => SearchResults.Empty with
			{
				Playlists = ParseCollections(jsonDocument.RootElement)
			}, 
		};
		if (results.Tracks.Count + results.Playlists.Count + results.Channels.Count > 0)
		{
			Remember(_searches, key, (DateTime.UtcNow, results));
		}
		else if (kind is SearchKind.Tracks or SearchKind.Albums && SeenFrom(jsonDocument.RootElement) is string country && country != "BR" // Windows may be set to another region in Brazil
			&& !country.Equals(System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName, StringComparison.OrdinalIgnoreCase))
		{
			// an error, not "nothing found": whoever looks for a song's audio version must not write down that there is none
			throw new ServiceUnavailableException(L.T("O YouTube não mostrou nenhuma música, e está vendo sua internet como sendo de outro país. Isso acontece com VPN: ele esconde o catálogo. Se você usa uma, desligue e busque de novo."));
		}
		return results;
	}

	/// <summary>
	/// The country YouTube takes this network for, written in the identity it answers with. Through a VPN it hides the
	/// official songs and albums: every search for them comes back empty, without an error (seen on 1/1/2027).
	/// </summary>
	internal static string? SeenFrom(JsonElement root)
	{
		string? visitor = StringAt(At(root, "responseContext"), "visitorData");
		if (visitor == null)
		{
			return null;
		}
		byte[] data = new byte[visitor.Length];
		string text = Uri.UnescapeDataString(visitor).Replace('-', '+').Replace('_', '/').TrimEnd('=');
		if (!Convert.TryFromBase64String(text + new string('=', (4 - text.Length % 4) % 4), data, out int length))
		{
			return null;
		}
		for (int i = 0; i + 3 < length; i++)
		{
			if (data[i] == 10 && data[i + 1] == 2 && data[i + 2] is >= 65 and <= 90 && data[i + 3] is >= 65 and <= 90)
			{
				return $"{(char)data[i + 2]}{(char)data[i + 3]}";
			}
		}
		return null;
	}

	/// <summary>
	/// The biography and numbers on the artist's page (same public WEB_REMIX client as the rest of the catalog).
	/// Without a channel id the artist is looked up by name. Null when there is no such page.
	/// </summary>
	public async Task<ArtistInfo?> GetArtistInfoAsync(string? channelId, string name, CancellationToken ct)
	{
		string? id = channelId != null && channelId.StartsWith("UC", StringComparison.Ordinal) ? channelId : null;
		if (id == null)
		{
			if (string.IsNullOrWhiteSpace(name))
			{
				return null;
			}
			IReadOnlyList<ChannelSummary> artists = (await SearchAsync(name, SearchKind.Artists, ct)).Channels;
			id = (artists.FirstOrDefault((ChannelSummary a) => string.Equals(a.Title.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) ?? artists.FirstOrDefault())?.Id;
			if (id == null)
			{
				return null;
			}
		}
		if (_artists.TryGetValue(id, out var kept) && DateTime.UtcNow - kept.At < TimeSpan.FromHours(1.0))
		{
			return kept.Info;
		}
		using JsonDocument page = await SendAsync("browse", new Dictionary<string, object> { ["browseId"] = id }, null, ct, useGoogleAuthorization: false);
		ArtistInfo info = ReadArtist(page.RootElement, id, name);
		Remember(_artists, id, (DateTime.UtcNow, info));
		return info;
	}

	private readonly ConcurrentDictionary<string, (DateTime At, ArtistInfo Info)> _artists = new ConcurrentDictionary<string, (DateTime, ArtistInfo)>();

	internal static ArtistInfo ReadArtist(JsonElement root, string id, string name)
	{
		JsonElement header = At(At(root, "header"), "musicImmersiveHeaderRenderer");
		if (header.ValueKind != JsonValueKind.Object)
		{
			header = At(At(root, "header"), "musicVisualHeaderRenderer");
		}
		string title = Text(At(header, "title"));
		string description = Text(At(header, "description"));
		if (string.IsNullOrWhiteSpace(description))
		{
			description = Find(root, "musicDescriptionShelfRenderer").Select((JsonElement x) => Text(At(x, "description"))).FirstOrDefault((string x) => !string.IsNullOrWhiteSpace(x)) ?? "";
		}
		string? subscribers = Find(header, "subscriberCountText").Select(Text).FirstOrDefault((string x) => !string.IsNullOrWhiteSpace(x));
		string? listeners = Find(root, "monthlyListenerCount").Select(Text).FirstOrDefault((string x) => !string.IsNullOrWhiteSpace(x));
		(string text, string? sourceName, string? sourceUrl, string? license) = SplitAttribution(description);
		// the songs and the albums come on the same page: no search is needed for them
		JsonElement top = Find(root, "musicShelfRenderer").FirstOrDefault();
		string? rest = Find(At(top, "title"), "browseId").Select((JsonElement x) => x.GetString()).FirstOrDefault((string? x) => x != null && x.StartsWith("VL", StringComparison.Ordinal));
		IReadOnlyList<PlaylistSummary> albums = Find(root, "musicCarouselShelfRenderer").Select((JsonElement x) => Albums(ParseCollections(x))).FirstOrDefault((IReadOnlyList<PlaylistSummary> x) => x.Count > 0) ?? System.Array.Empty<PlaylistSummary>();
		return new ArtistInfo(id, string.IsNullOrWhiteSpace(title) ? name : title, string.IsNullOrWhiteSpace(text) ? null : text, subscribers, listeners, sourceName, sourceUrl, license)
		{
			Top = top.ValueKind == JsonValueKind.Object ? ParseTracks(top) : System.Array.Empty<Track>(),
			TopPlaylistId = rest?.Substring(2),
			Albums = albums
		};
	}

	/// <summary>
	/// Biographies taken from Wikipedia end with "De Wikipedia (https://pt.wikipedia.org/wiki/...) de acordo com:
	/// Creative Commons Attribution CC-BY-SA 3.0 (...)": keep the text and show the credit apart.
	/// </summary>
	private static (string Text, string? SourceName, string? SourceUrl, string? License) SplitAttribution(string description)
	{
		Match match = Regex.Match(description, @"\s*(?:De|From)\s+Wikip[eé]dia\s*\((https?://[^\s)]+)\)[^\n]*?(CC[- ]BY[- ]SA[- ]?[\d.]*)?[^\n]*$", RegexOptions.IgnoreCase);
		if (!match.Success)
		{
			return (description.Trim(), null, null, null);
		}
		string license = match.Groups[2].Success ? "CC BY-SA " + Regex.Match(match.Groups[2].Value, @"[\d.]+").Value : "CC BY-SA";
		return (description.Substring(0, match.Index).Trim(), L.T("Wikipédia"), match.Groups[1].Value, license.Trim());
	}

	/// <summary>
	/// Finds the square album cover YouTube Music shows for a track. Uses the public catalog, so it
	/// costs no Data API quota. Returns null when there is nothing better than the current artwork.
	/// </summary>
	public async Task<string?> GetSongArtworkAsync(Track track, CancellationToken ct)
	{
		// a file on this PC never goes to the catalog
		if (track.IsLocal)
		{
			return null;
		}
		if (IsSquareArtwork(track.ArtworkUrl))
		{
			string large = LargeArtwork(track.ArtworkUrl!);
			return (large == track.ArtworkUrl) ? null : large;
		}
		return (await LookUpAsync(track, ct))?.Cover;
	}

	/// <summary>
	/// What there is to know about the song about to play: its own album cover, or the song it is the music video of. Found
	/// once and kept. Null when it can't be asked for now (see <see cref="SearchTurns"/>).
	/// </summary>
	private async Task<KnownSongs.Entry?> LookUpAsync(Track track, CancellationToken ct)
	{
		if (_known.TryGet(track.Id, out KnownSongs.Entry known))
		{
			return known;
		}
		// Songs carry the album cover in the player's thumbnails; music videos only have frames.
		PlayerFacts? facts = await GetPlayerFactsAsync(track.Id, ct);
		if (facts == null)
		{
			return null; // YouTube said nothing about it: no reason to spend a search
		}
		if (facts.Cover != null)
		{
			return _known.Keep(track.Id, facts.Cover, null);
		}
		(bool asked, Track? song) = await FindOnArtistPageAsync(track, ct);
		if (song != null)
		{
			return Keep(track, song);
		}
		return await _turns.TakeAsync(playing: true, ct) ? Keep(track, await FindSongAsync(track, ct)) : null;
	}

	private KnownSongs.Entry Keep(Track video, Track? song)
	{
		return _known.Keep(video.Id, song == null ? null : LargeArtwork(song.ArtworkUrl!), song?.Id == video.Id ? null : song);
	}

	/// <summary>
	/// For a music video, the official audio version of the same song (null for a song, or when none matches).
	/// The audio version has the album's length, so timed lyrics line up with it, and no intro or skit.
	/// </summary>
	public async Task<Track?> GetSongVersionAsync(Track track, CancellationToken ct)
	{
		if (track.IsDemo || track.IsLocal)
		{
			return null;
		}
		return (await LookUpAsync(track, ct))?.Song;
	}

	/// <summary>
	/// Other uploads of the same song: same title, same artist, about the same length. The search answers with the ones
	/// for this country, so the first usually plays where the given one doesn't. At most two are worth trying.
	/// </summary>
	public async Task<IReadOnlyList<Track>> GetOtherUploadsAsync(Track track, CancellationToken ct)
	{
		if (SearchPause.SecondsLeft > 0)
		{
			return System.Array.Empty<Track>();
		}
		string title = SameTitle(track.Title);
		string[] artists = ArtistNames(track.Artist);
		SearchResults results = await SearchAsync(track.Artist + " " + CleanTitle(track.Title), SearchKind.Tracks, ct);
		return results.Tracks.Where((Track x) => x.Id != track.Id && title.Length > 0 && SameTitle(x.Title) == title
			&& ArtistNames(x.Artist).Intersect(artists).Any()
			&& (track.Duration == null || x.Duration == null || Math.Abs((track.Duration.Value - x.Duration.Value).TotalSeconds) <= 8)).Take(2).ToArray();
	}

	/// <summary>The title without who takes part in it ("(feat. X)", "(part. X)"), to compare two uploads of a song.
	/// "(Ao Vivo)" or "(Remix)" stays: that is another recording.</summary>
	private static string SameTitle(string title)
	{
		return Normalize(Regex.Replace(title, "[\\(\\[]\\s*(feat|ft|part|with|com)\\b[^\\)\\]]*[\\)\\]]", "", RegexOptions.IgnoreCase));
	}

	private static string[] ArtistNames(string artist)
	{
		return Regex.Split(artist, ",| & | e | x | feat\\.? | ft\\.? ", RegexOptions.IgnoreCase).Append(artist).Select(Normalize).Where((string n) => n.Length > 0).Distinct().ToArray();
	}

	/// <summary>The channels credited on each row the catalog showed, so a music video leads to its artist's page.</summary>
	private static readonly ConcurrentDictionary<string, string[]> ArtistIds = new ConcurrentDictionary<string, string[]>();

	private static void RememberArtists(string videoId, IEnumerable<JsonElement> runs)
	{
		string[] ids = runs.Select((JsonElement x) => FirstString(At(x, "navigationEndpoint"), "browseId")).OfType<string>()
			.Where((string x) => x.StartsWith("UC", StringComparison.Ordinal)).Distinct().Take(2).ToArray();
		if (ids.Length > 0)
		{
			if (ArtistIds.Count >= 3000)
			{
				ArtistIds.Clear();
			}
			ArtistIds[videoId] = ids;
		}
	}

	/// <summary>
	/// The song a music video is of, among the top songs on its artist's page. Not a search: those are what YouTube
	/// refuses a network for. It found 15 of 16 songs of two charts (1/1/2027). Asked is false when there is no artist to open.
	/// </summary>
	private async Task<(bool Asked, Track? Song)> FindOnArtistPageAsync(Track track, CancellationToken ct)
	{
		if (!ArtistIds.TryGetValue(track.Id, out string[]? ids))
		{
			return (false, null);
		}
		foreach (string id in ids)
		{
			ArtistInfo? artist = await GetArtistInfoAsync(id, track.Artist, ct);
			if (artist != null && OnPage(track, artist.Top) is Track song)
			{
				return (true, song);
			}
		}
		return (true, null);
	}

	private static readonly Regex OtherTake = new Regex("remix|live|ao vivo|acoustic|ac[uú]stic|cover|karaok|instrumental|sped|slowed|reverb|8d", RegexOptions.IgnoreCase);

	/// <summary>Same title; the artist is the page's, so only the title counts. A live or remixed take never stands in for the original.</summary>
	internal static Track? OnPage(Track video, IReadOnlyList<Track> songs)
	{
		string[] names = new[] { video.Title }.Concat(video.Title.Contains(" - ", StringComparison.Ordinal) ? new[] { video.Title.Substring(video.Title.IndexOf(" - ", StringComparison.Ordinal) + 3) } : System.Array.Empty<string>())
			.Select(Bare).Where((string x) => x.Length > 0).ToArray();
		bool other = OtherTake.IsMatch(video.Title);
		Track[] fit = songs.Where((Track x) => IsSquareArtwork(x.ArtworkUrl) && (other || !OtherTake.IsMatch(x.Title))).ToArray();
		return fit.FirstOrDefault((Track x) => names.Contains(Bare(x.Title)))
			?? fit.FirstOrDefault((Track x) => Bare(x.Title).Length >= 5 && names.Any((string n) => n.StartsWith(Bare(x.Title), StringComparison.Ordinal)));

		static string Bare(string title)
		{
			string bare = Normalize(Regex.Replace(CleanTitle(title).Split(" | ")[0], "\\s*[\\(\\[][^\\)\\]]*[\\)\\]]|\\s(feat|ft|part)\\.?\\s.*$", "", RegexOptions.IgnoreCase));
			return bare.Length > 0 ? bare : Normalize(title);
		}
	}

	private async Task<Track?> FindSongAsync(Track track, CancellationToken ct)
	{
		string title = CleanTitle(track.Title);
		string channel = Regex.Replace(track.Artist, "(VEVO|Official)$", "", RegexOptions.IgnoreCase).Trim();
		string artist = channel;
		// Video titles usually read "Artist - Song".
		int dash = title.IndexOf(" - ", StringComparison.Ordinal);
		if (dash > 0)
		{
			artist = title.Substring(0, dash).Trim();
			title = title.Substring(dash + 3).Trim();
		}
		title = Regex.Replace(title, "\\s+(feat\\.?|ft\\.?)\\s.*$", "", RegexOptions.IgnoreCase).Trim();
		SearchResults results = await SearchAsync(artist + " " + title, SearchKind.Tracks, ct);
		// Both the title and the artist must match, so an ordinary video never borrows a stranger's song, and a
		// remix, live or sped-up take never stands in for the original.
		string credits = Normalize(channel + " " + artist);
		string want = Normalize(title);
		Regex other = new Regex("remix|live|ao vivo|acoustic|ac[uú]stic|cover|karaok|instrumental|sped|slowed|reverb|8d", RegexOptions.IgnoreCase);
		bool videoIsOther = other.IsMatch(track.Title);
		Track[] matches = results.Tracks.Take(5).Where((Track x) => IsSquareArtwork(x.ArtworkUrl) && Overlaps(Normalize(x.Title), want) && (videoIsOther || !other.IsMatch(x.Title)) && (Overlaps(Normalize(x.Artist), Normalize(artist)) || x.Artist.Split(',').Any((string name) => Normalize(name).Length >= 3 && credits.Contains(Normalize(name), StringComparison.Ordinal)))).ToArray();
		return matches.FirstOrDefault((Track x) => Normalize(Regex.Replace(x.Title, "\\s*[\\(\\[].*$", "")) == want) ?? matches.FirstOrDefault();
	}

	/// <summary>Video frames give way to the album covers already known. Asks nothing: a cover not known yet costs a search,
	/// and a chart has a hundred music videos (see <see cref="FindCoversAsync"/>).</summary>
	private IReadOnlyList<Track> WithKnownArtwork(IReadOnlyList<Track> tracks)
	{
		return tracks.Select((Track t) => !t.IsLocal && !IsSquareArtwork(t.ArtworkUrl) && _known.TryGet(t.Id, out KnownSongs.Entry known) && known.Cover != null ? t with { ArtworkUrl = known.Cover } : t).ToArray();
	}

	/// <summary>
	/// The album covers missing in a list of music videos, from its first songs, one by one as they are found on the
	/// artists' pages, and kept. No search is ever made for a cover.
	/// </summary>
	public async IAsyncEnumerable<(string Id, string Cover)> FindCoversAsync(IReadOnlyList<Track> tracks, int want, [EnumeratorCancellation] CancellationToken ct)
	{
		int pages = 0;
		foreach (Track track in tracks)
		{
			if (want <= 0)
			{
				yield break;
			}
			if (track.IsDemo || track.IsLocal || IsSquareArtwork(track.ArtworkUrl))
			{
				continue;
			}
			if (!_known.TryGet(track.Id, out KnownSongs.Entry known))
			{
				if (Refusing || pages >= 12)
				{
					yield break;
				}
				try
				{
					(bool asked, Track? song) = await FindOnArtistPageAsync(track, ct);
					if (!asked)
					{
						continue;
					}
					pages++;
					known = Keep(track, song);
				}
				catch (ProviderException)
				{
					yield break;
				}
			}
			if (known.Cover != null)
			{
				want--;
				yield return (track.Id, known.Cover);
			}
		}
	}

	/// <summary>
	/// Album covers for rows of the YouTube Data API, which has video thumbnails even for songs: the player has the cover
	/// of a song. Music videos and tracks that fail keep their artwork.
	/// </summary>
	public async Task<IReadOnlyList<Track>> WithSongArtworkAsync(IReadOnlyList<Track> tracks, CancellationToken ct)
	{
		using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
		budget.CancelAfter(TimeSpan.FromSeconds(8.0));
		using SemaphoreSlim gate = new SemaphoreSlim(8);
		Task<Track>[] work = WithKnownArtwork(tracks).Select(async delegate(Track track)
		{
			// a file on this PC never goes to the catalog
			if (track.IsLocal || IsSquareArtwork(track.ArtworkUrl))
			{
				return track;
			}
			try
			{
				await gate.WaitAsync(budget.Token);
				try
				{
					string? artwork = (await GetPlayerFactsAsync(track.Id, budget.Token))?.Cover;
					if (artwork == null)
					{
						return track;
					}
					_known.Keep(track.Id, artwork, null);
					return track with { ArtworkUrl = artwork };
				}
				finally
				{
					gate.Release();
				}
			}
			catch (Exception ex) when (!ct.IsCancellationRequested && !(ex is OutOfMemoryException))
			{
				return track;
			}
		}).ToArray();
		return await Task.WhenAll(work);
	}

	/// <summary>Title, artist, length and cover of one track, straight from YouTube Music (used by a guest in a listening room).</summary>
	public async Task<Track?> GetTrackAsync(string videoId, CancellationToken ct)
	{
		// a file on this PC never goes to the catalog
		if (LocalTrackId.IsLocal(videoId))
		{
			return null;
		}
		using JsonDocument jsonDocument = await SendAsync("player", new Dictionary<string, object> { ["videoId"] = videoId }, null, ct, useGoogleAuthorization: false);
		JsonElement details = At(jsonDocument.RootElement, "videoDetails");
		string? title = StringAt(details, "title");
		if (StringAt(details, "videoId") != videoId || string.IsNullOrWhiteSpace(title))
		{
			// "player" sometimes answers only "confirm you're not a bot" (LOGIN_REQUIRED) with no details; the "next"
			// endpoint of the same public client still describes the song in its first queue row
			return await GetTrackFromNextAsync(videoId, ct);
		}
		string artist = Regex.Replace(StringAt(details, "author") ?? "", " - Topic$", "");
		TimeSpan? duration = int.TryParse(StringAt(details, "lengthSeconds"), out int seconds) && seconds > 0 && seconds < 86400 ? TimeSpan.FromSeconds(seconds) : null;
		string? artwork = (from x in Find(details, "thumbnails").SelectMany(Array)
			select StringAt(x, "url")).LastOrDefault(IsSquareArtwork);
		artwork = (artwork == null) ? null : LargeArtwork(artwork);
		Remember(_playerFacts, videoId, Task.FromResult<PlayerFacts?>(Facts(details)));
		return new Track(videoId, title, artist, null, duration, artwork ?? ("https://i.ytimg.com/vi/" + videoId + "/hqdefault.jpg"));
	}

	private async Task<Track?> GetTrackFromNextAsync(string videoId, CancellationToken ct)
	{
		using JsonDocument doc = await SendAsync("next", new Dictionary<string, object>
		{
			["videoId"] = videoId,
			["isAudioOnly"] = true
		}, null, ct, useGoogleAuthorization: false);
		foreach (JsonElement row in Find(doc.RootElement, "playlistPanelVideoRenderer"))
		{
			Track? track = ParsePanelRow(row);
			if ((object?)track != null && track.Id == videoId)
			{
				return track with { ArtworkUrl = track.ArtworkUrl ?? ("https://i.ytimg.com/vi/" + videoId + "/hqdefault.jpg") };
			}
		}
		return null;
	}

	/// <summary>
	/// A playlist or album opened from a link: its name and cover from the page header, and the first tracks.
	/// Null when YouTube Music has nothing under that id.
	/// </summary>
	public async Task<(PlaylistSummary Summary, IReadOnlyList<Track> Tracks)?> GetPlaylistAsync(string playlistId, CancellationToken ct)
	{
		string browseId = (playlistId.StartsWith("MP", StringComparison.Ordinal) || playlistId.StartsWith("VL", StringComparison.Ordinal)) ? playlistId : ("VL" + playlistId);
		using JsonDocument jsonDocument = await SendAsync("browse", new Dictionary<string, object> { ["browseId"] = browseId }, null, ct, useGoogleAuthorization: false);
		JsonElement header = Find(jsonDocument.RootElement, "musicResponsiveHeaderRenderer").Concat(Find(jsonDocument.RootElement, "musicDetailHeaderRenderer")).FirstOrDefault();
		string title = Text(At(header, "title"));
		bool isAlbum = browseId.StartsWith("MP", StringComparison.Ordinal);
		IReadOnlyList<Track> tracks = ParseTracks(jsonDocument.RootElement, isAlbum);
		if (!isAlbum)
		{
			tracks = WithKnownArtwork(tracks);
		}
		if (string.IsNullOrWhiteSpace(title) && tracks.Count == 0)
		{
			return null;
		}
		string id = browseId.StartsWith("VL", StringComparison.Ordinal) ? browseId.Substring(2) : browseId;
		string? artwork = Artwork(header) ?? tracks.FirstOrDefault()?.ArtworkUrl;
		return (new PlaylistSummary(id, string.IsNullOrWhiteSpace(title) ? L.T("Playlist do link") : title, null, artwork), tracks);
	}

	/// <summary>
	/// The lyrics YouTube Music shows on its "Letra" tab, with its credit line (e.g. "Fonte: Musixmatch").
	/// Same public WEB_REMIX client as the rest of the catalog. Null when the song has no lyrics there.
	/// These lyrics are not timed: this client only gets the plain text.
	/// </summary>
	public async Task<Lyrics?> GetLyricsAsync(string videoId, CancellationToken ct)
	{
		// a file on this PC never goes to the catalog
		if (LocalTrackId.IsLocal(videoId))
		{
			return null;
		}
		if (_lyrics.TryGetValue(videoId, out Lyrics? cached))
		{
			return cached;
		}
		string? browseId;
		using (JsonDocument next = await SendAsync("next", new Dictionary<string, object> { ["videoId"] = videoId }, null, ct, useGoogleAuthorization: false))
		{
			browseId = (from x in Find(next.RootElement, "browseId")
				where x.ValueKind == JsonValueKind.String
				select x.GetString()).FirstOrDefault((string? x) => x != null && x.StartsWith("MPLY", StringComparison.Ordinal));
		}
		Lyrics? lyrics = null;
		if (browseId != null)
		{
			using JsonDocument page = await SendAsync("browse", new Dictionary<string, object> { ["browseId"] = browseId }, null, ct, useGoogleAuthorization: false);
			JsonElement shelf = Find(page.RootElement, "musicDescriptionShelfRenderer").FirstOrDefault();
			string text = Text(At(shelf, "description")).Replace("\r\n", "\n").Trim();
			if (text.Length > 0)
			{
				string source = Text(At(shelf, "footer")).Trim();
				lyrics = new Lyrics(text, (source.Length == 0) ? null : source);
			}
		}
		Remember(_lyrics, videoId, lyrics);
		return lyrics;
	}

	private readonly ConcurrentDictionary<string, (DateTime At, IReadOnlyList<Track> Tracks)> _radio = new ConcurrentDictionary<string, (DateTime, IReadOnlyList<Track>)>();

	/// <summary>
	/// The song's radio, what YouTube Music plays "a seguir" after it (same public WEB_REMIX client and "next"
	/// endpoint as the lyrics). These are the candidates the recommendations rank. Cached for an hour.
	/// </summary>
	public async Task<IReadOnlyList<Track>> GetRadioAsync(string videoId, CancellationToken ct)
	{
		// a file on this PC never goes to the catalog
		if (LocalTrackId.IsLocal(videoId))
		{
			return System.Array.Empty<Track>();
		}
		if (_radio.TryGetValue(videoId, out var cached) && DateTime.UtcNow - cached.At < TimeSpan.FromHours(1.0))
		{
			return cached.Tracks;
		}
		using JsonDocument doc = await SendAsync("next", new Dictionary<string, object>
		{
			["videoId"] = videoId,
			["playlistId"] = "RDAMVM" + videoId,
			["isAudioOnly"] = true
		}, null, ct, useGoogleAuthorization: false);
		List<Track> list = new List<Track>();
		foreach (JsonElement panel in Find(doc.RootElement, "playlistPanelRenderer"))
		{
			foreach (JsonElement item in Array(At(panel, "contents")))
			{
				JsonElement row = At(item, "playlistPanelVideoRenderer");
				if (row.ValueKind != JsonValueKind.Object)
				{
					row = At(At(At(item, "playlistPanelVideoWrapperRenderer"), "primaryRenderer"), "playlistPanelVideoRenderer");
				}
				Track? track = ParsePanelRow(row);
				if ((object?)track != null && track.Id != videoId)
				{
					list.Add(track);
				}
			}
			break;
		}
		IReadOnlyList<Track> result = ExplicitVersions.Pick(list.DistinctBy((Track x) => x.Id).ToArray());
		Remember(_radio, videoId, (DateTime.UtcNow, result));
		return result;
	}

	private readonly ConcurrentDictionary<string, (DateTime At, IReadOnlyList<WatchSuggestion> Found)> _watch = new ConcurrentDictionary<string, (DateTime, IReadOnlyList<WatchSuggestion>)>();

	private DateTime _refusedAt;

	/// <summary>YouTube refused something other than a search (those rest on their own) a moment ago: what the app asks by itself (what to play next) waits a minute.</summary>
	public bool Refusing => DateTime.UtcNow - _refusedAt < TimeSpan.FromMinutes(1.0);

	/// <summary>One suggestion beside a video on youtube.com: the site's "a seguir" list.</summary>
	public sealed record WatchSuggestion(string Id, string Title, string Channel, int? Seconds, double Views);

	/// <summary>
	/// The suggestions youtube.com shows beside the video, in its order, the one it would autoplay first (public WEB
	/// client, no account). The "pedrada atrás da outra" mode picks the next song from these.
	/// </summary>
	public async Task<IReadOnlyList<WatchSuggestion>> GetWatchSuggestionsAsync(string videoId, CancellationToken ct)
	{
		if (LocalTrackId.IsLocal(videoId))
		{
			return System.Array.Empty<WatchSuggestion>();
		}
		if (_watch.TryGetValue(videoId, out var kept) && DateTime.UtcNow - kept.At < TimeSpan.FromHours(1.0))
		{
			return kept.Found;
		}
		Dictionary<string, object> body = new Dictionary<string, object>
		{
			["videoId"] = videoId,
			["context"] = new
			{
				client = new
				{
					clientName = "WEB",
					clientVersion = "2." + DateTime.UtcNow.ToString("yyyyMMdd") + ".01.00",
					hl = "pt",
					gl = "BR"
				}
			}
		};
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "https://www.youtube.com/youtubei/v1/next?prettyPrint=false");
		request.Headers.Referrer = new Uri("https://www.youtube.com/");
		request.Headers.TryAddWithoutValidation("Origin", "https://www.youtube.com");
		request.Content = JsonContent.Create(body);
		using HttpResponseMessage response = await _http.SendAsync(request, ct);
		if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
		{
			_refusedAt = DateTime.UtcNow;
			throw Refused();
		}
		if (!response.IsSuccessStatusCode)
		{
			throw new ServiceUnavailableException($"O YouTube não respondeu (HTTP {response.StatusCode}).");
		}
		using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
		JsonElement root = doc.RootElement;
		string? autoplay = Find(root, "autoplayVideo").Select(x => StringAt(At(x, "watchEndpoint"), "videoId")).FirstOrDefault(x => x != null);
		List<WatchSuggestion> list = new List<WatchSuggestion>();
		// the current format of the suggestions
		foreach (JsonElement lockup in Find(root, "lockupViewModel"))
		{
			if (StringAt(lockup, "contentType") != "LOCKUP_CONTENT_TYPE_VIDEO" || StringAt(lockup, "contentId") is not string id)
			{
				continue;
			}
			JsonElement meta = At(At(lockup, "metadata"), "lockupMetadataViewModel");
			string? title = StringAt(At(meta, "title"), "content");
			if (string.IsNullOrWhiteSpace(title))
			{
				continue;
			}
			string[] parts = (from row in Array(At(At(At(meta, "metadata"), "contentMetadataViewModel"), "metadataRows"))
				from part in Array(At(row, "metadataParts"))
				select StringAt(At(part, "text"), "content") into x
				where x != null
				select x).ToArray();
			string? badge = Find(lockup, "thumbnailBadgeViewModel").Select(x => StringAt(x, "text")).FirstOrDefault(x => x != null && x.Contains(':'));
			list.Add(new WatchSuggestion(id, title, parts.Length > 0 ? parts[0] : "", ClockSeconds(badge), ViewsIn(parts.Length > 1 ? parts[1] : null)));
		}
		// the older format, if it still comes
		foreach (JsonElement row in Find(root, "compactVideoRenderer"))
		{
			if (StringAt(row, "videoId") is string id)
			{
				list.Add(new WatchSuggestion(id, Text(At(row, "title")), Text(At(row, "longBylineText")), ClockSeconds(Text(At(row, "lengthText"))), ViewsIn(Text(At(row, "viewCountText")))));
			}
		}
		IReadOnlyList<WatchSuggestion> found = list.DistinctBy(x => x.Id).OrderBy(x => x.Id == autoplay ? 0 : 1).ToArray();
		if (found.Count > 0)
		{
			Remember(_watch, videoId, (DateTime.UtcNow, found));
		}
		return found;
	}

	/// <summary>"3:45" or "1:02:03" in seconds; null when it is not a clock.</summary>
	private static int? ClockSeconds(string? text)
	{
		if (string.IsNullOrWhiteSpace(text) || !text.Contains(':'))
		{
			return null;
		}
		int total = 0;
		foreach (string part in text.Trim().Split(':'))
		{
			if (!int.TryParse(part.Trim(), out int n))
			{
				return null;
			}
			total = total * 60 + n;
		}
		return total;
	}

	/// <summary>"1,4 bi", "271 mi", "31 mil", "1.234 visualizações" as a number.</summary>
	private static double ViewsIn(string? text)
	{
		if (text == null)
		{
			return 0.0;
		}
		Match m = Regex.Match(text.ToLowerInvariant(), "(\\d[\\d.,]*)\\s*(mil|mi|bi)?");
		if (!m.Success)
		{
			return 0.0;
		}
		double unit = m.Groups[2].Value switch { "mil" => 1e3, "mi" => 1e6, "bi" => 1e9, _ => 1.0 };
		string number = unit == 1.0 ? m.Groups[1].Value.Replace(".", "").Replace(",", "") : m.Groups[1].Value.Replace(".", "").Replace(',', '.');
		return double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v * unit : 0.0;
	}

	/// <summary>
	/// The "Em alta" radio YouTube Music offers above a song's queue: what is hot now. The reserve when no suggestion
	/// beside the video fits.
	/// </summary>
	public async Task<IReadOnlyList<Track>> GetHotRadioAsync(string videoId, CancellationToken ct)
	{
		if (LocalTrackId.IsLocal(videoId))
		{
			return System.Array.Empty<Track>();
		}
		using JsonDocument first = await SendAsync("next", new Dictionary<string, object>
		{
			["videoId"] = videoId,
			["playlistId"] = "RDAMVM" + videoId,
			["isAudioOnly"] = true
		}, null, ct, useGoogleAuthorization: false);
		JsonElement chip = Find(first.RootElement, "chipCloudChipRenderer").FirstOrDefault(x => string.Equals(Text(At(x, "text")), "Em alta", StringComparison.OrdinalIgnoreCase));
		JsonElement endpoint = Find(chip, "watchEndpoint").FirstOrDefault();
		if (StringAt(endpoint, "playlistId") is not string playlist)
		{
			return System.Array.Empty<Track>();
		}
		Dictionary<string, object> body = new Dictionary<string, object> { ["playlistId"] = playlist, ["isAudioOnly"] = true };
		if (StringAt(endpoint, "params") is string p)
		{
			body["params"] = p;
		}
		using JsonDocument doc = await SendAsync("next", body, null, ct, useGoogleAuthorization: false);
		return Find(doc.RootElement, "playlistPanelVideoRenderer").Select(ParsePanelRow).OfType<Track>()
			.Where(x => x.Id != videoId).DistinctBy(x => x.Id).ToArray();
	}

	private static Track? ParsePanelRow(JsonElement row)
	{
		if (row.ValueKind != JsonValueKind.Object || At(row, "unplayableText").ValueKind == JsonValueKind.Object)
		{
			return null;
		}
		string? id = StringAt(row, "videoId");
		string title = Text(At(row, "title"));
		if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title))
		{
			return null;
		}
		JsonElement[] runs = Array(At(At(row, "longBylineText"), "runs")).ToArray();
		RememberArtists(id, runs);
		string[] artists = (from x in runs
			where (FirstString(At(x, "navigationEndpoint"), "browseId") ?? "").StartsWith("UC", StringComparison.Ordinal)
			select StringAt(x, "text") into x
			where !string.IsNullOrWhiteSpace(x)
			select x!).ToArray();
		string artist = artists.Length != 0 ? string.Join(", ", artists) : Text(At(row, "shortBylineText")).Split('•')[0].Trim();
		if (string.IsNullOrWhiteSpace(artist))
		{
			artist = L.T("Artista");
		}
		string? album = (from x in runs
			where (FirstString(At(x, "navigationEndpoint"), "browseId") ?? "").StartsWith("MP", StringComparison.Ordinal)
			select StringAt(x, "text")).FirstOrDefault();
		TimeSpan? duration = null;
		string length = Text(At(row, "lengthText"));
		if (length.Length > 0)
		{
			try
			{
				int[] parts = length.Split(':').Select(int.Parse).ToArray();
				duration = parts.Length == 3 ? new TimeSpan(parts[0], parts[1], parts[2]) : new TimeSpan(0, parts[0], parts[1]);
			}
			catch (FormatException)
			{
			}
		}
		return new Track(id, title, artist, album, duration, Artwork(row), IsExplicit: IsExplicit(row));
	}

	/// <summary>"Tocou 2,5 mi vezes" (songs: its own column) or "178 mi de visualizações" (videos: a part of the byline).</summary>
	private static long? PlaysIn(IEnumerable<JsonElement> columns, out bool views)
	{
		foreach (JsonElement column in columns)
		{
			foreach (string part in Text(column).Split('•'))
			{
				long? n = PlayCount.Parse(part, out views);
				if (n.HasValue)
				{
					return n;
				}
			}
		}
		views = false;
		return null;
	}

	/// <summary>The exact count of plays (songs) or views (videos) of one video, from the player data. Null when the
	/// catalog does not say.</summary>
	public async Task<long?> GetPlayCountAsync(string videoId, CancellationToken ct)
	{
		return (await GetPlayerFactsAsync(videoId, ct))?.Plays;
	}

	/// <summary>The row carries the "E" badge (explicit lyrics) YouTube Music shows next to the song or album.</summary>
	private static bool IsExplicit(JsonElement row)
	{
		return Find(row, "musicInlineBadgeRenderer").Any((JsonElement badge) => FirstString(At(badge, "icon"), "iconType") == "MUSIC_EXPLICIT_BADGE");
	}

	/// <summary>Null when YouTube answers without the song ("confirm you're not a bot"): asked again another time.</summary>
	private async Task<PlayerFacts?> GetPlayerFactsAsync(string videoId, CancellationToken ct)
	{
		Task<PlayerFacts?>? asked;
		lock (_playerFacts)
		{
			if (!_playerFacts.TryGetValue(videoId, out asked) || asked.IsFaulted || asked.IsCanceled)
			{
				// not tied to who asks: the cover and the plays are asked for together, and a song skipped may come back
				asked = AskAsync();
				// it may fail after everyone stopped waiting: read here, so it isn't reported as an unobserved error
				_ = asked.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
				Remember(_playerFacts, videoId, asked);
			}
		}
		PlayerFacts? facts = await asked.WaitAsync(ct);
		if (facts == null)
		{
			_playerFacts.TryRemove(new KeyValuePair<string, Task<PlayerFacts?>>(videoId, asked));
		}
		return facts;

		async Task<PlayerFacts?> AskAsync()
		{
			using JsonDocument answer = await SendAsync("player", new Dictionary<string, object> { ["videoId"] = videoId }, null, CancellationToken.None, useGoogleAuthorization: false);
			JsonElement details = At(answer.RootElement, "videoDetails");
			return StringAt(details, "videoId") == videoId ? Facts(details) : null;
		}
	}

	private static PlayerFacts Facts(JsonElement details)
	{
		// Songs (ATV) carry the album cover here; music videos only have frames from i.ytimg.com.
		string? artwork = (from x in Find(details, "thumbnails").SelectMany(Array)
			select StringAt(x, "url")).LastOrDefault(IsSquareArtwork);
		long? plays = long.TryParse(StringAt(details, "viewCount"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long n) ? n : null;
		return new PlayerFacts(artwork == null ? null : LargeArtwork(artwork), plays);
	}

	private static bool IsSquareArtwork(string? url)
	{
		if (url != null && url.StartsWith("https://", StringComparison.Ordinal))
		{
			return url.Contains(".googleusercontent.com/", StringComparison.Ordinal);
		}
		return false;
	}

	private static string LargeArtwork(string url)
	{
		return Regex.Replace(url, "=w\\d+-h\\d+", "=w544-h544");
	}

	private static string CleanTitle(string title)
	{
		string text = Regex.Replace(title, "[\\(\\[][^\\)\\]]*(official|oficial|video|vídeo|clipe|clip|lyric|letra|audio|áudio|visualizer|4k|hd|remaster)[^\\)\\]]*[\\)\\]]", "", RegexOptions.IgnoreCase);
		return Regex.Replace(text, "\\s+", " ").Trim();
	}

	private static string Normalize(string text)
	{
		return new string(text.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
	}

	private static bool Overlaps(string a, string b)
	{
		if (a.Length >= 3 && b.Length >= 3)
		{
			return a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal);
		}
		return false;
	}

	private void EnsurePersonalLibraryAvailable()
	{
		if (!_authenticate)
		{
			throw new ProviderConfigurationException("A sua biblioteca do YouTube Music ainda não abre no Audial. Use a Busca para achar qualquer música, álbum ou artista.");
		}
		throw new ProviderConfigurationException("A busca pública funciona, mas o YouTube Music rejeita OAuth de aplicativo desktop para acessar a biblioteca pessoal. Abra suas coleções no YouTube Music oficial.");
	}

	private static RefusedException Refused()
	{
		return new RefusedException(L.T("O YouTube está recusando pedidos da sua internet por enquanto. Tente mais tarde."));
	}

	private async Task<JsonDocument> SendAsync(string endpoint, Dictionary<string, object> body, string? continuation, CancellationToken ct, bool useGoogleAuthorization = true)
	{
		bool searching = endpoint == "search" || endpoint == "music/get_search_suggestions";
		if (searching && SearchPause.SecondsLeft > 0)
		{
			throw Refused(); // the search rests: asking now only makes the refusal last
		}
		body["context"] = new
		{
			client = new
			{
				clientName = "WEB_REMIX",
				clientVersion = "1." + DateTime.UtcNow.ToString("yyyyMMdd") + ".01.00",
				hl = "pt",
				gl = "BR"
			},
			user = new { }
		};
		string text = endpoint + "?alt=json";
		if (continuation != null)
		{
			text = text + "&ctoken=" + Uri.EscapeDataString(continuation) + "&continuation=" + Uri.EscapeDataString(continuation);
		}
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, new Uri(ServiceRoot, text));
		request.Headers.Referrer = new Uri("https://music.youtube.com/");
		request.Headers.TryAddWithoutValidation("Origin", "https://music.youtube.com");
		request.Headers.TryAddWithoutValidation("X-Goog-Request-Time", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
		request.Headers.UserAgent.ParseAdd("AudialDesktop/0.4");
		// the page of a style is 7 MB of text, 280 KB compressed
		request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
		if (useGoogleAuthorization && _authenticate)
		{
			HttpRequestHeaders headers = request.Headers;
			headers.Authorization = new AuthenticationHeaderValue("Bearer", await _auth.GetAccessTokenAsync(ct));
		}
		request.Content = JsonContent.Create(body);
		try
		{
			using HttpResponseMessage response = await _http.SendAsync(request, ct);
			if (response.StatusCode == HttpStatusCode.Unauthorized)
			{
				throw new SessionExpiredException("A sessão do YouTube Music expirou. Conecte novamente sua conta.");
			}
			if (response.StatusCode == HttpStatusCode.TooManyRequests || (response.StatusCode == HttpStatusCode.Forbidden && request.Headers.Authorization == null))
			{
				if (searching)
				{
					SearchPause.Refused();
					_turns.Refused();
				}
				else
				{
					_refusedAt = DateTime.UtcNow;
				}
				throw Refused();
			}
			if (response.StatusCode == HttpStatusCode.Forbidden)
			{
				throw new ProviderException("O YouTube Music recusou esta autorização. Use a nova conexão do Music; a sessão antiga do YouTube comum não tem a permissão necessária.");
			}
			if (!response.IsSuccessStatusCode)
			{
				throw new ServiceUnavailableException($"O YouTube Music não respondeu à solicitação (HTTP {response.StatusCode}). Tente novamente.");
			}
			JsonDocument answer = await ReadAsync(response.Content, ct);
			if (searching)
			{
				SearchPause.Answered();
			}
			return answer;
		}
		catch (HttpRequestException)
		{
			throw new ServiceUnavailableException("Não foi possível conectar ao YouTube Music. Confira sua conexão.");
		}
		catch (TaskCanceledException) when (!ct.IsCancellationRequested)
		{
			throw new ServiceUnavailableException("O YouTube Music demorou para responder. Tente novamente.");
		}
		catch (Exception ex) when (ex is JsonException || ex is InvalidDataException)
		{
			throw new ServiceUnavailableException("O formato da resposta do YouTube Music mudou. Esta integração experimental precisa ser atualizada.");
		}
	}

	private static async Task<JsonDocument> ReadAsync(HttpContent content, CancellationToken ct)
	{
		await using Stream body = await content.ReadAsStreamAsync(ct);
		if (!content.Headers.ContentEncoding.Contains("gzip"))
		{
			return await JsonDocument.ParseAsync(body, default, ct);
		}
		await using GZipStream text = new GZipStream(body, CompressionMode.Decompress);
		return await JsonDocument.ParseAsync(text, default, ct);
	}

	/// <param name="isAlbum">The page is an album: rows that don't name their album belong to it. On a playlist the
	/// header is the playlist's name, never an album.</param>
	public static IReadOnlyList<Track> ParseTracks(JsonElement root, bool isAlbum = false)
	{
		List<Track> list = new List<Track>();
		JsonElement jsonElement = Find(root, "musicResponsiveHeaderRenderer").Concat(Find(root, "musicDetailHeaderRenderer")).FirstOrDefault();
		string text = Text(At(jsonElement, "title"));
		string text2 = Artwork(jsonElement);
		foreach (JsonElement item in Renderers(root))
		{
			JsonElement[] source = Flex(item);
			JsonElement node = source.FirstOrDefault();
			string text3 = Text(At(item, "title"));
			if (string.IsNullOrWhiteSpace(text3))
			{
				text3 = Text(node);
			}
			string text4 = StringAt(At(item, "playlistItemData"), "videoId") ?? FirstString(At(node, "runs"), "videoId") ?? FirstString(At(item, "overlay"), "videoId") ?? FirstString(At(item, "navigationEndpoint"), "videoId");
			if (!string.IsNullOrWhiteSpace(text3) && !string.IsNullOrWhiteSpace(text4) && At(item, "isUnavailable").ValueKind != JsonValueKind.True)
			{
				JsonElement[] array = source.Skip(1).ToArray();
				JsonElement[] source2 = array.SelectMany((JsonElement x) => Array(At(x, "runs"))).ToArray();
				string[] array2 = (from x in source2
					where (FirstString(At(x, "navigationEndpoint"), "browseId") ?? "").StartsWith("UC", StringComparison.Ordinal)
					select StringAt(x, "text") into x
					where !string.IsNullOrWhiteSpace(x)
					select x).ToArray();
				JsonElement node2 = source2.FirstOrDefault((JsonElement x) => (FirstString(At(x, "navigationEndpoint"), "browseId") ?? "").StartsWith("MP", StringComparison.Ordinal));
				string text5 = ((array2.Length != 0) ? string.Join(", ", array2) : ((array.Length != 0) ? Text(array[0]).Split('•')[0].Trim() : ""));
				if (string.IsNullOrWhiteSpace(text5))
				{
					text5 = L.T("Artista");
				}
				string text6 = FirstDuration(At(item, "fixedColumns")) ?? array.Select(FirstDuration).FirstOrDefault((string x) => x != null);
				TimeSpan? duration = null;
				if (text6 != null)
				{
					int[] array3 = text6.Split(':').Select(int.Parse).ToArray();
					duration = ((array3.Length == 3) ? new TimeSpan(array3[0], array3[1], array3[2]) : new TimeSpan(0, array3[0], array3[1]));
				}
				RememberArtists(text4, source2);
				long? plays = PlaysIn(array, out bool views);
				list.Add(new Track(text4, text3, text5, StringAt(node2, "text") ?? ((!isAlbum || string.IsNullOrWhiteSpace(text)) ? null : text), duration, Artwork(item) ?? text2, IsExplicit: IsExplicit(item), Plays: plays, PlaysAreViews: views));
			}
		}
		return list.DistinctBy((Track x) => x.Id).ToArray();
	}

	public static IReadOnlyList<PlaylistSummary> ParseCollections(JsonElement root)
	{
		List<PlaylistSummary> list = new List<PlaylistSummary>();
		// an album often comes twice, explicit and clean, same title and same "Álbum • artist • year" line
		Dictionary<string, int> twins = new Dictionary<string, int>();
		foreach (JsonElement item in Renderers(root))
		{
			JsonElement node = At(item, "title");
			string text = Text(node);
			if (string.IsNullOrWhiteSpace(text))
			{
				node = Flex(item).FirstOrDefault();
				text = Text(node);
			}
			string text2 = FirstString(At(item, "navigationEndpoint"), "browseId") ?? FirstString(node, "browseId");
			if (!string.IsNullOrWhiteSpace(text) && text2 != null && (text2.StartsWith("VL", StringComparison.Ordinal) || text2.StartsWith("MP", StringComparison.Ordinal)))
			{
				if (text2.StartsWith("VL", StringComparison.Ordinal))
				{
					string text3 = text2;
					text2 = text3.Substring(2, text3.Length - 2);
				}
				if ((!(text2 == "LM") && !(text2 == "SE")) || 1 == 0)
				{
					PlaylistSummary summary = new PlaylistSummary(text2, text, null, Artwork(item), IsExplicit: IsExplicit(item));
					bool album = text2.StartsWith("MP", StringComparison.Ordinal);
					string subtitle = Text(At(item, "subtitle"));
					if (string.IsNullOrWhiteSpace(subtitle))
					{
						subtitle = string.Join("|", Flex(item).Skip(1).Select(Text));
					}
					string key = ExplicitVersions.Key(text, subtitle);
					if (album && twins.TryGetValue(key, out int at) && list[at].IsExplicit != summary.IsExplicit)
					{
						if (summary.IsExplicit == ExplicitVersions.Prefer())
						{
							list[at] = summary;
						}
						continue;
					}
					if (album)
					{
						twins.TryAdd(key, list.Count);
					}
					list.Add(summary);
				}
			}
		}
		return list.DistinctBy((PlaylistSummary x) => x.Id).ToArray();
	}

	private static IReadOnlyList<ChannelSummary> ParseArtists(JsonElement root)
	{
		List<ChannelSummary> list = new List<ChannelSummary>();
		foreach (JsonElement item in Renderers(root))
		{
			JsonElement node = At(item, "title");
			string text = Text(node);
			if (string.IsNullOrWhiteSpace(text))
			{
				node = Flex(item).FirstOrDefault();
				text = Text(node);
			}
			string text2 = FirstString(At(item, "navigationEndpoint"), "browseId") ?? FirstString(node, "browseId");
			if (!string.IsNullOrWhiteSpace(text) && text2 != null && text2.StartsWith("UC", StringComparison.Ordinal))
			{
				list.Add(new ChannelSummary(text2, text, Artwork(item)));
			}
		}
		return list.DistinctBy((ChannelSummary x) => x.Id).ToArray();
	}

	private static IEnumerable<JsonElement> Renderers(JsonElement node)
	{
		if (node.ValueKind == JsonValueKind.Object)
		{
			foreach (JsonProperty item in node.EnumerateObject())
			{
				bool flag;
				switch (item.Name)
				{
				case "musicResponsiveListItemRenderer":
				case "musicTwoRowItemRenderer":
				case "musicMultiRowListItemRenderer":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				if (flag)
				{
					yield return item.Value;
					continue;
				}
				foreach (JsonElement item2 in Renderers(item.Value))
				{
					yield return item2;
				}
			}
		}
		else
		{
			if (node.ValueKind != JsonValueKind.Array)
			{
				yield break;
			}
			foreach (JsonElement item3 in node.EnumerateArray())
			{
				foreach (JsonElement item4 in Renderers(item3))
				{
					yield return item4;
				}
			}
		}
	}

	private static JsonElement[] Flex(JsonElement row)
	{
		return (from x in Array(At(row, "flexColumns"))
			select At(At(x, "musicResponsiveListItemFlexColumnRenderer"), "text")).ToArray();
	}

	private static string? Artwork(JsonElement row)
	{
		return (from x in Find(At(row, "thumbnail"), "thumbnails").Concat(Find(At(row, "thumbnailRenderer"), "thumbnails")).SelectMany(Array)
			select StringAt(x, "url")).LastOrDefault((string x) => x?.StartsWith("https://", StringComparison.Ordinal) ?? false);
	}

	private static string? FirstDuration(JsonElement node)
	{
		return (from x in Find(node, "text")
			select (x.ValueKind != JsonValueKind.String) ? Text(x) : x.GetString()).FirstOrDefault((string x) => x != null && Regex.IsMatch(x, "^\\d{1,3}:\\d{2}(?::\\d{2})?$"));
	}

	private static string? Continuation(JsonElement root)
	{
		foreach (JsonElement item in Find(root, "nextContinuationData"))
		{
			string text = StringAt(item, "continuation");
			if (text != null)
			{
				return text;
			}
		}
		foreach (JsonElement item2 in Find(root, "continuationCommand"))
		{
			string text2 = StringAt(item2, "token");
			if (text2 != null)
			{
				return text2;
			}
		}
		return null;
	}

	private static JsonElement At(JsonElement node, string name)
	{
		if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(name, out var value))
		{
			return default(JsonElement);
		}
		return value;
	}

	private static string? StringAt(JsonElement node, string name)
	{
		JsonElement jsonElement = At(node, name);
		if (jsonElement.ValueKind != JsonValueKind.String)
		{
			return null;
		}
		return jsonElement.GetString();
	}

	private static IEnumerable<JsonElement> Array(JsonElement node)
	{
		if (node.ValueKind != JsonValueKind.Array)
		{
			return System.Array.Empty<JsonElement>();
		}
		return node.EnumerateArray().ToArray();
	}

	private static string Text(JsonElement node)
	{
		return StringAt(node, "simpleText") ?? string.Concat(from x in Array(At(node, "runs"))
			select StringAt(x, "text"));
	}

	private static string? FirstString(JsonElement node, string name)
	{
		return (from x in Find(node, name)
			where x.ValueKind == JsonValueKind.String
			select x.GetString()).FirstOrDefault();
	}

	private static IEnumerable<JsonElement> Find(JsonElement node, string name)
	{
		if (node.ValueKind == JsonValueKind.Object)
		{
			foreach (JsonProperty item in node.EnumerateObject())
			{
				if (item.Name == name)
				{
					yield return item.Value;
					continue;
				}
				foreach (JsonElement item2 in Find(item.Value, name))
				{
					yield return item2;
				}
			}
		}
		else
		{
			if (node.ValueKind != JsonValueKind.Array)
			{
				yield break;
			}
			foreach (JsonElement item3 in node.EnumerateArray())
			{
				foreach (JsonElement item4 in Find(item3, name))
				{
					yield return item4;
				}
			}
		}
	}
}
