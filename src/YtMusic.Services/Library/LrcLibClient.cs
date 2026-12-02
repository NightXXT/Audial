using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Models;
using YtMusic.Core.Localization;

namespace YtMusic.Services.Library;

/// <summary>
/// Timed lyrics from LRCLIB (lrclib.net), a free, open database of lyrics shared by its users. It is searched by
/// title and artist; a version is used only if its length matches the track's (otherwise the timing would be off).
/// No account and no key; the requests say they come from Audial, as LRCLIB asks.
/// </summary>
public sealed class LrcLibClient
{
	private static readonly Uri Search = new Uri("https://lrclib.net/api/search");

	// the exact lookup: LRCLIB matches the length itself (within about 2 s) and also asks the sources it gathers from,
	// so it finds timed lyrics the search alone misses
	private static readonly Uri Get = new Uri("https://lrclib.net/api/get");

	// a version longer or shorter than this has a different intro or ending, and its lines would come early or late
	private const double MaxLengthGap = 2.5;

	private readonly HttpClient _http;

	private readonly ConcurrentDictionary<string, Lyrics?> _cache = new ConcurrentDictionary<string, Lyrics?>();

	public LrcLibClient(HttpClient http)
	{
		_http = http;
	}

	/// <summary>The best lyrics LRCLIB has for this track: timed when a version matches its length, else plain. Null if none.</summary>
	/// <param name="playerLength">The length the player measured, for tracks that came without one.</param>
	public async Task<Lyrics?> GetLyricsAsync(Track track, CancellationToken ct, double? playerLength = null)
	{
		// the tags of a file on this PC never leave it
		if (track.IsLocal)
		{
			return null;
		}
		if (_cache.TryGetValue(track.Id, out Lyrics? cached))
		{
			return cached;
		}
		(string title, string artist) = Names(track);
		if (title.Length == 0)
		{
			return null;
		}
		double? length = (track.Duration?.TotalSeconds is double d && d > 0) ? d : ((playerLength > 0) ? playerLength : null);
		string names = "?track_name=" + Uri.EscapeDataString(title) + (artist.Length > 0 ? "&artist_name=" + Uri.EscapeDataString(artist) : "");
		// 1. the exact lookup, when the length is known
		if (length.HasValue && artist.Length > 0)
		{
			using JsonDocument? exact = await FetchAsync(new Uri(Get + names + "&duration=" + Math.Round(length.Value).ToString(CultureInfo.InvariantCulture)), ct, bonus: true);
			if (exact != null && exact.RootElement.ValueKind == JsonValueKind.Object)
			{
				Lyrics? found = Timed(Str(exact.RootElement, "syncedLyrics"));
				if (found != null)
				{
					if (_cache.Count >= 300)
					{
						_cache.Clear();
					}
					_cache[track.Id] = found;
					return found;
				}
			}
		}
		// 2. the search by title and artist, then by both as free text (spellings differ: "Beyonce" / "Beyoncé")
		using JsonDocument? doc = await FetchAsync(new Uri(Search + names), ct, bonus: false);
		if (doc == null)
		{
			return null; // not cached: LRCLIB may be down for a moment
		}
		Lyrics? lyrics = Pick(doc.RootElement, title, artist, length);
		if ((lyrics == null || !lyrics.IsSynced) && artist.Length > 0)
		{
			using JsonDocument? loose = await FetchAsync(new Uri(Search + "?q=" + Uri.EscapeDataString(title + " " + artist)), ct, bonus: true);
			Lyrics? more = (loose == null) ? null : Pick(loose.RootElement, title, artist, length);
			if (more != null && (more.IsSynced || lyrics == null))
			{
				lyrics = more;
			}
		}
		if (_cache.Count >= 300)
		{
			_cache.Clear();
		}
		_cache[track.Id] = lyrics;
		return lyrics;
	}

	/// <summary>
	/// The JSON at this address, or null when LRCLIB fails. A "bonus" request (the exact lookup, the free-text search)
	/// never throws: the other requests still decide. The exact lookup answers 404 when it has nothing.
	/// </summary>
	private async Task<JsonDocument?> FetchAsync(Uri uri, CancellationToken ct, bool bonus)
	{
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, uri);
		request.Headers.UserAgent.ParseAdd("Audial/1.0 (+https://audial.com.br)");
		using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
		timeout.CancelAfter(TimeSpan.FromSeconds(8.0));
		try
		{
			using HttpResponseMessage response = await _http.SendAsync(request, timeout.Token);
			if (!response.IsSuccessStatusCode)
			{
				return null;
			}
			return JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
		}
		catch (Exception ex) when (bonus && !ct.IsCancellationRequested && (ex is HttpRequestException || ex is TaskCanceledException || ex is JsonException))
		{
			return null;
		}
	}

	private static Lyrics? Timed(string synced)
	{
		IReadOnlyList<LyricLine> lines = (synced.Length > 0) ? ParseLrc(synced) : Array.Empty<LyricLine>();
		return (lines.Count == 0) ? null : new Lyrics(string.Join("\n", lines.Select((LyricLine l) => l.Text)), L.T("Letra sincronizada: LRCLIB"), lines);
	}

	private static Lyrics? Pick(JsonElement results, string title, string artist, double? length)
	{
		if (results.ValueKind != JsonValueKind.Array)
		{
			return null;
		}
		string wantTitle = Normalize(title), wantArtist = Normalize(artist);
		var candidates = (from x in results.EnumerateArray()
			let t = Normalize(Str(x, "trackName"))
			let a = Normalize(Str(x, "artistName"))
			where t.Length > 0 && (t == wantTitle || t.Contains(wantTitle) || wantTitle.Contains(t))
			where wantArtist.Length == 0 || a.Contains(wantArtist) || wantArtist.Contains(a)
			where !(x.TryGetProperty("instrumental", out JsonElement i) && i.ValueKind == JsonValueKind.True)
			let d = x.TryGetProperty("duration", out JsonElement dd) && dd.ValueKind == JsonValueKind.Number ? dd.GetDouble() : 0.0
			select new { Synced = Str(x, "syncedLyrics"), Plain = Str(x, "plainLyrics"), Gap = length.HasValue && d > 0 ? Math.Abs(d - length.Value) : 999.0 }).ToArray();
		foreach (var timed in candidates.Where(c => c.Synced.Length > 0 && c.Gap <= MaxLengthGap).OrderBy(c => c.Gap))
		{
			Lyrics? found = Timed(timed.Synced);
			if (found != null)
			{
				return found;
			}
		}
		var plain = candidates.Where(c => c.Plain.Length > 0).OrderBy(c => c.Gap).FirstOrDefault();
		return (plain == null) ? null : new Lyrics(plain.Plain.Replace("\r\n", "\n").Trim(), L.T("Fonte: LRCLIB"));
	}

	/// <summary>"[01:02.34] words" lines (a line may carry several stamps); metadata tags such as [ar:] are skipped,
	/// except [offset:±ms], which shifts every line (positive: the lines come earlier).</summary>
	public static IReadOnlyList<LyricLine> ParseLrc(string lrc)
	{
		List<LyricLine> lines = new List<LyricLine>();
		Match offsetTag = Regex.Match(lrc, "\\[offset:\\s*([+-]?\\d+)\\s*\\]", RegexOptions.IgnoreCase);
		double shift = offsetTag.Success ? int.Parse(offsetTag.Groups[1].Value, CultureInfo.InvariantCulture) / 1000.0 : 0.0;
		foreach (string raw in lrc.Replace("\r\n", "\n").Split('\n'))
		{
			MatchCollection stamps = Regex.Matches(raw, "\\[(\\d{1,3}):(\\d{1,2}(?:[.:]\\d{1,3})?)\\]");
			if (stamps.Count == 0)
			{
				continue;
			}
			string text = raw.Substring(stamps[stamps.Count - 1].Index + stamps[stamps.Count - 1].Length).Trim();
			foreach (Match m in stamps)
			{
				double seconds = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 60 + double.Parse(m.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture);
				lines.Add(new LyricLine(Math.Max(0.0, seconds - shift), text));
			}
		}
		return lines.OrderBy((LyricLine l) => l.Seconds).ToArray();
	}

	/// <summary>The song's title without "(feat. …)", "(Official Video)" and the like, and its first artist.</summary>
	private static (string Title, string Artist) Names(Track track)
	{
		string title = track.Title;
		string artist = track.Artist.Split(new string[3] { ",", " & ", " e " }, StringSplitOptions.None)[0];
		artist = Regex.Replace(artist, "(VEVO| - Topic)$", "", RegexOptions.IgnoreCase).Trim();
		// Music videos are titled "Artist - Song" on a channel like "ThePussycatDollsVEVO": the artist's real name
		// (with its spaces) is the part before the dash.
		int dash = title.IndexOf(" - ", StringComparison.Ordinal);
		if (dash > 0 && artist.Length > 0)
		{
			string left = title.Substring(0, dash);
			string l = Normalize(left), a = Normalize(artist);
			if (l.Contains(a) || a.Contains(l) || track.Artist.EndsWith("VEVO", StringComparison.OrdinalIgnoreCase))
			{
				artist = Regex.Split(left, "\\s*(,|&| x | feat\\.?| ft\\.?)\\s*", RegexOptions.IgnoreCase)[0].Trim();
				title = title.Substring(dash + 3);
			}
		}
		title = Regex.Replace(title, "\\s*[\\(\\[][^\\)\\]]*[\\)\\]]", "");
		title = Regex.Replace(title, "\\s+(feat\\.?|ft\\.?|part\\.?)\\s.*$", "", RegexOptions.IgnoreCase);
		return (Regex.Replace(title, "\\s+", " ").Trim(), artist);
	}

	private static string Str(JsonElement x, string name)
	{
		return (x.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String) ? (v.GetString() ?? "") : "";
	}

	private static string Normalize(string text)
	{
		string d = text.Normalize(System.Text.NormalizationForm.FormD);
		return new string(d.Where((char c) => char.IsLetterOrDigit(c)).Select(char.ToLowerInvariant).ToArray());
	}
}
