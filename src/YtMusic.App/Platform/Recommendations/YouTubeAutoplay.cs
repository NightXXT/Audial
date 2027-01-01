using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Services.Library;

namespace YtMusic.App.Platform.Recommendations;

/// <summary>
/// "Pedrada atrás da outra": YouTube's own autoplay (the site), without an account. The same as the Android app.
///
/// The site picks the next video from the suggestions beside the one playing. Without an account's history that
/// repeats and falls into full concerts and compilations, so here: what already played goes, videos outside
/// 1:30–8 min, compilations, covers and the like go; only artists of the same style stay (the style is told by the
/// YouTube Music radio, which gets that right) and, among those, the most viewed one wins. With no good one, the
/// first of YouTube Music's "Em alta" radio.
/// </summary>
internal sealed class YouTubeAutoplay
{
	private readonly YouTubeMusicLibraryProvider _music;

	private readonly HashSet<string> _style;

	private readonly HashSet<string> _playedCores = new HashSet<string>();

	private string? _lastChannel;

	/// <summary>What was left of the last "Em alta": the next times it is needed ask nothing.</summary>
	private IReadOnlyList<Track> _hot = System.Array.Empty<Track>();

	/// <summary>The artists of the last two picks: no artist twice that close (three Tim Maia in a row felt like a playlist of his).</summary>
	private readonly List<string> _recentArtists = new List<string>();

	/// <summary>The song the chain started from (the person's last own pick).</summary>
	public string SeedId { get; }

	private YouTubeAutoplay(YouTubeMusicLibraryProvider music, string seedId, IEnumerable<string> seedArtists)
	{
		_music = music;
		SeedId = seedId;
		_style = seedArtists.SelectMany(Names).ToHashSet();
	}

	/// <summary>The artists of the seed's YouTube Music radio: the "neighbourhood" of its style.</summary>
	public static async Task<YouTubeAutoplay> ForSeedAsync(YouTubeMusicLibraryProvider music, Track seed, CancellationToken ct)
	{
		IReadOnlyList<Track> radio;
		try
		{
			radio = await music.GetRadioAsync(seed.Id, ct);
		}
		catch (Exception ex) when (!(ex is OperationCanceledException or RefusedException))
		{
			radio = System.Array.Empty<Track>();
		}
		return new YouTubeAutoplay(music, seed.Id, radio.Select(t => t.Artist).Append(seed.Artist));
	}

	private static readonly Regex NotASong = new Regex(
		"(show completo|dvd completo|ao vivo completo|full album|[áa]lbum completo|\\bmix\\b|medley|pout ?pourri|playlist|colet[âa]nea|" +
		"greatest hits|best of|grandes sucessos|\\bminutos\\b|\\bhours?\\b|\\bhoras\\b|\\bloop\\b|extended|estendid|live stream|transmiss|" +
		"\\bcover\\b|drum|guitar|piano|tradu[çc][ãa]o|legendad|karaok|instrumental|rea[çc][ãa]o|react|tutorial|#shorts|slowed|sped up|\\b8d\\b|" +
		"nightcore|remix by|vlog|making of|bastidores|entrevista| / .+ / )",
		RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	/// <summary>Music made by AI (YouTube is full of it): by the title or the channel, never by "Ai Se Eu Te Pego" or "Eu Ia".</summary>
	private static readonly Regex MadeByAi = new Regex(
		"(\\bsuno\\b|\\budio\\b|intelig[êe]ncia artificial|artificial intelligence|\\bai[- ]?(generated|cover|version|song|music|vocals?)\\b|\\b(ia|ai) (cover|vers[ãa]o|music|m[úu]sica|song)\\b|(gerad[ao]|feit[ao]|criad[ao]|cantad[ao]|vers[ãa]o|voz|vocal) (com|por|de|em|na|pela) (ia|ai)\\b|vers[ãa]o (ia|ai)\\b|[(\\[](ia|ai|a\\.i\\.)[)\\]]|#(ia|ai)\\b|\\bai music\\b|\\baimusic\\b|\\bmade with ai\\b)",
		RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	private static bool IsAi(string title, string channel) => MadeByAi.IsMatch(title) || MadeByAi.IsMatch(channel);

	private static string Norm(string s)
	{
		string d = s.ToLowerInvariant().Normalize(NormalizationForm.FormD);
		StringBuilder b = new StringBuilder(d.Length);
		foreach (char c in d)
		{
			if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
			{
				b.Append(c);
			}
		}
		string t = Regex.Replace(b.ToString(), "oficial|official|vevo|topic|music|records", "");
		return Regex.Replace(t, "[^a-z0-9]", "");
	}

	/// <summary>"Hugo e Guilherme, Zé Vaqueiro" → {"hugoeguilherme", "zevaqueiro"…}: every name worth comparing.</summary>
	private static IEnumerable<string> Names(string by) =>
		new[] { by }.Concat(Regex.Split(by, ",| e | & | ft\\.? | feat\\.? | part\\.? | x ", RegexOptions.IgnoreCase))
			.Select(Norm).Where(x => x.Length >= 4);

	/// <summary>The song's name without artist or "(Ao Vivo)": the same song in another version does not play again.</summary>
	private static string Core(string title)
	{
		// "(Ao Vivo)", "[Clipe]" and "#NoSentimento" are not part of the name
		string t = Regex.Replace(Regex.Replace(title, "#\\S+", ""), "[(\\[].*?[)\\]]", "");
		int dash = t.LastIndexOf(" - ", StringComparison.Ordinal);
		if (dash >= 0)
		{
			t = t.Substring(dash + 3);
		}
		string n = Norm(t);
		return n.Length > 20 ? n.Substring(0, 20) : n;
	}

	private static string CleanChannel(string channel)
	{
		string c = Regex.Replace(channel, "\\s*(- topic|vevo|oficial|official|channel|tv)$", "", RegexOptions.IgnoreCase).Trim();
		return c.Length > 0 ? c : channel;
	}

	/// <summary>The next one after <paramref name="current"/>; <paramref name="skip"/> are the ids queued or played. Null when neither YouTube nor the reserve has one that fits. A refusal goes up: asking for something else right after only makes it last.</summary>
	public async Task<Track?> NextAsync(Track current, ISet<string> skip, CancellationToken ct)
	{
		_playedCores.Add(Core(current.Title));
		IReadOnlyList<YouTubeMusicLibraryProvider.WatchSuggestion> related;
		try
		{
			related = await _music.GetWatchSuggestionsAsync(current.Id, ct);
		}
		catch (Exception ex) when (!(ex is OperationCanceledException or RefusedException))
		{
			App.Diagnose("Pedradas: sem sugestões do YouTube (" + ex.GetType().Name + ")");
			related = System.Array.Empty<YouTubeMusicLibraryProvider.WatchSuggestion>();
		}
		YouTubeMusicLibraryProvider.WatchSuggestion? pick = related.Take(15)
			.Where(c => !skip.Contains(c.Id) && !_playedCores.Contains(Core(c.Title)) && c.Seconds is >= 90 and <= 480 &&
				!NotASong.IsMatch(c.Title) && !IsAi(c.Title, c.Channel) && c.Channel != _lastChannel && c.Views >= 1e6 && InStyle(c) && !Recent(c.Channel + " " + c.Title))
			.OrderByDescending(c => c.Views)
			.FirstOrDefault();
		if (pick != null)
		{
			Accept(pick.Channel, pick.Title);
			return new Track(pick.Id, pick.Title, CleanChannel(pick.Channel), null, TimeSpan.FromSeconds(pick.Seconds ?? 0), "https://i.ytimg.com/vi/" + pick.Id + "/hqdefault.jpg");
		}
		bool Fits(Track t) => !skip.Contains(t.Id) && !_playedCores.Contains(Core(t.Title)) && !NotASong.IsMatch(t.Title) && !IsAi(t.Title, t.Artist) && !Recent(t.Artist + " " + t.Title);
		Track? fallback = _hot.FirstOrDefault(Fits);
		if (fallback == null)
		{
			try
			{
				_hot = await _music.GetHotRadioAsync(current.Id, ct);
			}
			catch (Exception ex) when (!(ex is OperationCanceledException or RefusedException))
			{
				_hot = System.Array.Empty<Track>();
			}
			fallback = _hot.FirstOrDefault(Fits);
		}
		if (fallback != null)
		{
			Accept(fallback.Artist, fallback.Title);
		}
		return fallback;
	}

	/// <summary>A song that already played (in the queue or the history): another version of it does not come.</summary>
	public void MarkPlayed(string title) => _playedCores.Add(Core(title));

	private bool Recent(string text)
	{
		string hay = Norm(text);
		return _recentArtists.Any(hay.Contains);
	}

	private bool InStyle(YouTubeMusicLibraryProvider.WatchSuggestion c)
	{
		string hay = Norm(c.Channel + " " + c.Title);
		return _style.Any(hay.Contains);
	}

	/// <summary>What played joins the style: it moves slowly, without jumping genre.</summary>
	private void Accept(string channel, string title)
	{
		foreach (string n in Names(CleanChannel(channel)))
		{
			_style.Add(n);
		}
		_playedCores.Add(Core(title));
		_lastChannel = channel;
		// the main name only ("Tim Maia", not every "e"/"feat." part): a duet with a new partner still counts
		string main = Norm(Regex.Split(CleanChannel(channel), ",| & | e | feat\\.? | ft\\.? ", RegexOptions.IgnoreCase)[0]);
		if (main.Length >= 4)
		{
			_recentArtists.Add(main);
			if (_recentArtists.Count > 2)
			{
				_recentArtists.RemoveAt(0);
			}
		}
	}
}
