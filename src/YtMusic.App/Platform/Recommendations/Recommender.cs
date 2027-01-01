using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.App.Platform.Audio.Analysis;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Services;
using YtMusic.Services.Library;
using YtMusic.Services.Settings;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform.Recommendations;

/// <summary>A generated list saved on this PC: the weekly discoveries or one daily mix.</summary>
internal sealed class GeneratedList
{
	public string Id { get; set; } = "";

	public string Title { get; set; } = "";

	public string Subtitle { get; set; } = "";

	public List<Track> Tracks { get; set; } = new List<Track>();
}

internal sealed class GeneratedSet
{
	/// <summary>The Monday of the week (discoveries) or the day (mixes) it was made for, yyyy-MM-dd.</summary>
	public string Period { get; set; } = "";

	public List<GeneratedList> Lists { get; set; } = new List<GeneratedList>();

	public Dictionary<string, string> Reasons { get; set; } = new Dictionary<string, string>();
}

/// <summary>
/// Recommendations "do jeito do Audial": the candidates are what YouTube Music itself suggests after each song (its
/// radio, built from what millions of people listen to), and the order is the local taste profile's: artists that
/// are played to the end come first, skipped songs and artists sink, what played a moment ago does not come back,
/// at most two in a row by the same artist, a few unknown artists to explore, and a close tempo when the Automix
/// already measured both songs. Everything runs and stays on this PC.
/// </summary>
internal sealed class Recommender
{
	public const string DiscoverId = "audial:discover";

	public const string DailyPrefix = "audial:daily:";

	private readonly YouTubeMusicLibraryProvider? _music;

	private readonly PlaybackCoordinator _playback;

	private readonly ListeningHistory _history;

	private readonly ILocalPlaylists _playlists;

	private readonly AppSettings _settings;

	private readonly TasteProfile _taste;

	private readonly string _discoverPath = Path.Combine(AppPaths.DataDirectory, "discover-weekly.json");

	private readonly string _dailyPath = Path.Combine(AppPaths.DataDirectory, "daily-mixes.json");

	private readonly Dictionary<string, string> _reasons = new Dictionary<string, string>();

	private readonly SemaphoreSlim _building = new SemaphoreSlim(1, 1);

	private GeneratedSet? _discover;

	private GeneratedSet? _daily;

	public static Recommender? Current { get; private set; }

	public TasteProfile Taste => _taste;

	public Recommender(PlaybackCoordinator playback, ListeningHistory history, ILocalPlaylists playlists, AppSettings settings, YouTubeMusicLibraryProvider? music)
	{
		_playback = playback;
		_history = history;
		_playlists = playlists;
		_settings = settings;
		_music = music;
		_taste = new TasteProfile(playback);
		_discover = Load(_discoverPath);
		_daily = Load(_dailyPath);
		foreach (GeneratedSet? s in new[] { _discover, _daily })
		{
			foreach (KeyValuePair<string, string> r in s?.Reasons ?? new Dictionary<string, string>())
			{
				_reasons[r.Key] = r.Value;
			}
		}
		Current = this;
		if (_music != null)
		{
			_playback.ContinueWith = ContinueAsync;
			_playback.SuggestFor = SuggestForListAsync;
			_taste.SkippedTrack += OnSkipped;
		}
	}

	/// <summary>Artists skipped in this listening session, with when: their songs sink for the next two hours.</summary>
	private readonly Dictionary<string, DateTimeOffset> _skippedArtists = new Dictionary<string, DateTimeOffset>();

	private void OnSkipped(object? sender, Track track)
	{
		lock (_skippedArtists)
		{
			_skippedArtists[MainArtist(track.Artist)] = DateTimeOffset.Now;
		}
		if (_playback.IsSuggested(track.Id))
		{
			// a suggestion that missed: the ones queued after it went the same way, so plan again from here
			_playback.ReplanSuggestions();
		}
	}

	private bool RecentlySkipped(string artist)
	{
		lock (_skippedArtists)
		{
			return _skippedArtists.TryGetValue(artist, out DateTimeOffset at) && DateTimeOffset.Now - at < TimeSpan.FromHours(2.0);
		}
	}

	/// <summary>"Porque você ouviu X" for a suggested track, or null.</summary>
	public string? ReasonFor(string trackId)
	{
		lock (_reasons)
		{
			return _reasons.TryGetValue(trackId, out string? r) ? r : null;
		}
	}

	// ---------- Continuar tocando / Aleatório esperto ----------

	private async Task<IReadOnlyList<Track>> ContinueAsync(IReadOnlyList<Track> lastTracks, CancellationToken ct)
	{
		if (!_settings.ContinuePlaying)
		{
			return System.Array.Empty<Track>();
		}
		if (_music?.Refusing == true)
		{
			return FromOwn(lastTracks);
		}
		if (_settings.ContinueWithHits)
		{
			IReadOnlyList<Track> hits = await HitsAsync(lastTracks, 4, ct);
			if (hits.Count >= 2 || (hits.Count > 0 && _music?.Refusing == true))
			{
				App.Diagnose($"Continuar tocando: {hits.Count} pedradas do YouTube depois de {lastTracks.LastOrDefault()?.Id}: " + string.Join(" | ", hits.Select(t => t.Artist + " - " + t.Title)));
				return hits;
			}
		}
		IReadOnlyList<Track> found = _music?.Refusing == true ? System.Array.Empty<Track>() : await RecommendAsync(Anchors(lastTracks), 5, Mode.Continue, lastTracks, ct);
		App.Diagnose($"Continuar tocando: {found.Count} sugestões depois de {lastTracks.LastOrDefault()?.Id}");
		return found.Count == 0 && _music?.Refusing == true ? FromOwn(lastTracks) : found;
	}

	/// <summary>
	/// YouTube is refusing: two songs of the person's own (playlists and what they heard to the end), by the artists of
	/// what was playing when there are some, so the music doesn't stop. Asks nothing; the next time it is YouTube again.
	/// </summary>
	private IReadOnlyList<Track> FromOwn(IReadOnlyList<Track> lastTracks)
	{
		HashSet<string> queued = new HashSet<string>(lastTracks.Concat(_history.Items.Take(15)).Select(t => t.Id));
		HashSet<string> titles = new HashSet<string>(lastTracks.Select(TitleKey));
		HashSet<string> near = new HashSet<string>(lastTracks.TakeLast(4).Select(t => MainArtist(t.Artist)));
		Track[] own = SavedTracks().Concat(_taste.Snapshot().Where(t => t.Completed > t.Skipped).Select(t => t.Track))
			.Where(t => !t.IsLocal && !t.IsDemo && !queued.Contains(t.Id) && !titles.Contains(TitleKey(t)))
			.DistinctBy(t => t.Id)
			.OrderByDescending(t => (near.Contains(MainArtist(t.Artist)) ? 1.0 : 0.0) + Random.Shared.NextDouble() * 0.9)
			.DistinctBy(t => MainArtist(t.Artist)).Take(2).ToArray();
		App.Diagnose($"Continuar tocando: o YouTube está recusando, {own.Length} das músicas da própria pessoa");
		return own;
	}

	private YouTubeAutoplay? _autoplay;

	/// <summary>
	/// "Pedrada atrás da outra": the next songs the way youtube.com would autoplay them (see <see cref="YouTubeAutoplay"/>),
	/// one after the other from the last one. The chain keeps its style while the person's last own pick is the same.
	/// </summary>
	private async Task<IReadOnlyList<Track>> HitsAsync(IReadOnlyList<Track> lastTracks, int count, CancellationToken ct)
	{
		if (_music == null)
		{
			return System.Array.Empty<Track>();
		}
		// files on this PC never go to YouTube: the chain starts from the last song that is not one
		Track[] online = lastTracks.Where(t => !t.IsLocal).ToArray();
		Track? current = online.LastOrDefault();
		if (current == null)
		{
			return System.Array.Empty<Track>();
		}
		// a chain in the middle (only suggestions in reach) goes on with its style and what it already played
		Track? seed = online.LastOrDefault(t => !_playback.IsSuggested(t.Id));
		YouTubeAutoplay autoplay;
		try
		{
			autoplay = _autoplay is { } a && (seed == null || a.SeedId == seed.Id) ? a : await YouTubeAutoplay.ForSeedAsync(_music, seed ?? current, ct);
		}
		catch (RefusedException)
		{
			return System.Array.Empty<Track>();
		}
		_autoplay = autoplay;
		HashSet<string> skip = new HashSet<string>(lastTracks.Select(t => t.Id));
		foreach (Track t in _history.Items.Take(300))
		{
			skip.Add(t.Id);
		}
		// the same song as a video or as audio has two ids: by the name, nothing heard comes back
		foreach (Track t in lastTracks.Concat(_history.Items.Take(100)))
		{
			autoplay.MarkPlayed(t.Title);
		}
		List<Track> found = new List<Track>();
		while (found.Count < count)
		{
			Track? next;
			try
			{
				next = await autoplay.NextAsync(current, skip, ct);
			}
			catch (RefusedException)
			{
				break; // the ones already found still play
			}
			if (next == null)
			{
				break;
			}
			found.Add(next);
			skip.Add(next.Id);
			current = next;
		}
		return found;
	}

	/// <summary>
	/// What the next songs are chosen from: the songs the person picked (newest first) and the suggestions they heard to
	/// the end. Suggestions only seeding more suggestions drifted away from the genre within a few songs (from the
	/// person's funk to a random flashback); a skipped suggestion never seeds anything.
	/// </summary>
	private Track[] Anchors(IReadOnlyList<Track> lastTracks)
	{
		List<Track> anchors = new List<Track>();
		foreach (Track t in lastTracks.Reverse())
		{
			TrackTaste? taste = _taste.Get(t.Id);
			bool skipped = taste != null && taste.Skipped > taste.Completed;
			bool liked = taste != null && taste.Completed > 0;
			if (skipped)
			{
				continue;
			}
			if (!_playback.IsSuggested(t.Id) || liked)
			{
				anchors.Add(t);
			}
			if (anchors.Count == 4)
			{
				break;
			}
		}
		// nothing the person chose is in reach (a long continuation): the history of what they really listened to
		if (anchors.Count == 0)
		{
			anchors.AddRange(_history.Items.Where(t => !_playback.IsSuggested(t.Id)).Take(4));
		}
		if (anchors.Count == 0)
		{
			anchors.AddRange(lastTracks.Reverse().Take(2));
		}
		return anchors.ToArray();
	}

		private async Task<IReadOnlyList<Track>> SuggestForListAsync(IReadOnlyList<Track> list, CancellationToken ct)
	{
		// "Continuar tocando" off is recommendations off: smart shuffle mixes nothing in either
		if (!_settings.ContinuePlaying)
		{
			return System.Array.Empty<Track>();
		}
		// seeds from across the list, the ones the profile likes most first
		Track[] seeds = list.OrderByDescending(t => TrackScore(t.Id) + Random.Shared.NextDouble()).Take(5).ToArray();
		int wanted = Math.Clamp(list.Count / 4, 1, 15);
		IReadOnlyList<Track> found = await RecommendAsync(seeds, wanted, Mode.Smart, list, ct);
		App.Diagnose($"Aleatório esperto: {found.Count} sugestões para uma lista de {list.Count}");
		return found;
	}

	private enum Mode
	{
		Continue,
		Smart,
		Discover,
		Mix,
		SongMix
	}

	private sealed class Candidate
	{
		public Track Track = null!;

		public double Support;

		public Track Seed = null!;

		public double Score;

		/// <summary>In the radio of the first seed (the song of a "Mix desta música").</summary>
		public bool FromFirst;

		/// <summary>How many seeds' radios brought it.</summary>
		public int Radios;
	}

	/// <summary>The radios of the seeds, merged, ranked by the profile and spread out by artist.</summary>
	private async Task<IReadOnlyList<Track>> RecommendAsync(IReadOnlyList<Track> seeds, int count, Mode mode, IReadOnlyList<Track> context, CancellationToken ct, IReadOnlyList<Track>? firstRadio = null)
	{
		if (_music == null || seeds.Count == 0)
		{
			return System.Array.Empty<Track>();
		}
		Dictionary<string, Candidate> pool = new Dictionary<string, Candidate>();
		IReadOnlyList<Track>[] radios = await Task.WhenAll(seeds.Select(async (seed, index) =>
		{
			if (index == 0 && firstRadio != null)
			{
				return firstRadio;
			}
			try
			{
				return await _music.GetRadioAsync(seed.Id, ct);
			}
			catch (Exception ex) when (!(ex is OperationCanceledException) && !(ex is OutOfMemoryException))
			{
				return (IReadOnlyList<Track>)System.Array.Empty<Track>();
			}
		}));
		ct.ThrowIfCancellationRequested();
		for (int s = 0; s < seeds.Count; s++)
		{
			IReadOnlyList<Track> radio = radios[s];
			for (int rank = 0; rank < radio.Count; rank++)
			{
				// deep in a radio the songs drift to other genres: only the near ones count, and the nearer the more
				if (rank >= (mode == Mode.SongMix && s == 0 ? 45 : 30))
				{
					break;
				}
				Track t = radio[rank];
				// the first seed is the song playing now (or the newest chosen one): its radio weighs most; in a song's mix
				// the other seeds only deepen it
				double weight = (s == 0 ? 1.5 : (mode == Mode.SongMix ? 0.6 : 1.0)) / (1.0 + rank / 4.0);
				if (!pool.TryGetValue(t.Id, out Candidate? c))
				{
					pool[t.Id] = c = new Candidate { Track = t, Seed = seeds[s] };
				}
				else if (weight > c.Support / 2)
				{
					c.Seed = seeds[s];
				}
				c.Support += weight;
				c.Radios++;
				c.FromFirst |= s == 0;
			}
		}
		HashSet<string> exclude = new HashSet<string>(context.Select(t => t.Id));
		foreach (Track seed in seeds)
		{
			exclude.Add(seed.Id);
		}
		HashSet<string> known = KnownIds();
		HashSet<string> knownTitles = mode == Mode.Discover
			? new HashSet<string>(_taste.Snapshot().Select(t => t.Track).Concat(_history.Items).Concat(SavedTracks()).Select(TitleKey))
			: new HashSet<string>();
		HashSet<string> recent = new HashSet<string>(_history.Items.Take(20).Select(t => t.Id));
		HashSet<string> recentTitles = new HashSet<string>(context.Concat(_history.Items.Take(20)).Select(t => TitleKey(t)));
		Dictionary<string, double> artists = ArtistAffinity();
		double? tempo = Tempo(seeds);
		List<Candidate> ranked = new List<Candidate>();
		foreach (Candidate c in pool.Values)
		{
			string id = c.Track.Id;
			if (exclude.Contains(id) || recent.Contains(id) || recentTitles.Contains(TitleKey(c.Track)))
			{
				continue;
			}
			if ((mode == Mode.Discover) && (known.Contains(id) || knownTitles.Contains(TitleKey(c.Track))))
			{
				continue;
			}
			TrackTaste? taste = _taste.Get(id);
			if (taste != null)
			{
				if (taste.Skipped >= 2 && taste.Skipped > taste.Completed)
				{
					continue;
				}
				// a song's mix leaves out any song skipped more than heard to the end
				if (mode == Mode.SongMix && taste.Skipped > 0 && taste.Skipped >= taste.Completed)
				{
					continue;
				}
				// played less than a day ago: not again yet
				if (DateTimeOffset.Now - taste.LastPlayed < TimeSpan.FromHours(mode == Mode.Mix || mode == Mode.SongMix ? 6 : 24))
				{
					continue;
				}
			}
			string mainArtist = MainArtist(c.Track.Artist);
			double artist = artists.TryGetValue(mainArtist, out double a) ? a : 0;
			// what plays now leads (support from the seeds' radios); the long-term taste only breaks ties, so an artist
			// heard a lot months ago does not pull a song from another genre into the middle of this one
			double score = 2.0 * Math.Min(c.Support, 3.0) + 0.6 * Math.Tanh(artist / 3.0);
			if (c.Support < 0.35 && mode != Mode.Discover && mode != Mode.SongMix)
			{
				continue;
			}
			// the style of the song: the near part of its own radio, or what at least two radios agree on (deep in one
			// radio the songs drift to pop; a song two close radios bring is still the same style)
			if (mode == Mode.SongMix && !(c.FromFirst && c.Support >= 0.35) && c.Radios < 2)
			{
				continue;
			}
			if (RecentlySkipped(mainArtist))
			{
				score -= 2.0;
			}
			if (taste != null)
			{
				score += 0.6 * Math.Tanh(taste.Completed / 2.0) - 0.8 * taste.Skipped;
			}
			double? bpm = Bpm(id);
			if (tempo is double target && bpm is double b)
			{
				double diff = Math.Min(Math.Abs(b - target), Math.Abs(b * 2 - target));
				diff = Math.Min(diff, Math.Abs(b - target * 2));
				score += 0.6 * (1.0 - Math.Min(1.0, diff / 20.0));
			}
			// a song's mix: what more of the close radios agree on is the style itself; a pop hit only the song's own
			// radio brings (YouTube mixes the big hits into every radio) sinks to the end or out
			if (mode == Mode.SongMix)
			{
				score += 0.6 * Math.Min(c.Radios - 1, 3);
			}
			// a little randomness so the same pool does not always give the same order
			score += Random.Shared.NextDouble() * 0.3;
			c.Score = score;
			ranked.Add(c);
		}
		if (mode == Mode.SongMix)
		{
			// one upload of each song ("Come As You Are" and its Devonshire Mix are the same song)
			// (an explicit and a clean upload too: the version the settings prefer stays)
			ranked = ranked.GroupBy(c => TitleKey(c.Track)).Select(g => g.OrderByDescending(c => g.Any(o => o.Track.IsExplicit != c.Track.IsExplicit) && ExplicitVersions.IsPreferred(c.Track)).ThenByDescending(c => c.Score).First()).ToList();
		}
		List<Track> picked = Pick(ranked, count, artists, mode == Mode.Discover || mode == Mode.SongMix ? 2 : 3, context, mode == Mode.SongMix ? 1 : 2);
		lock (_reasons)
		{
			foreach (Track t in picked)
			{
				Candidate c = pool[t.Id];
				_reasons[t.Id] = L.T("Porque você ouviu ") + c.Seed.Title;
			}
		}
		return picked;
	}

	/// <summary>
	/// Best first, with at most two in a row by the same artist (counting the end of what plays now), a cap per
	/// artist, and about one in five picks kept for an artist the profile does not know yet (exploration).
	/// </summary>
	private static List<Track> Pick(List<Candidate> ranked, int count, Dictionary<string, double> artists, int perArtist, IReadOnlyList<Track> context, int maxRun = 2)
	{
		List<Candidate> best = ranked.OrderByDescending(c => c.Score).ToList();
		// exploring means a new artist close to what plays, not a far corner of a radio
		List<Candidate> explore = best.Where(c => !artists.ContainsKey(MainArtist(c.Track.Artist)) && c.Support >= 0.6).ToList();
		List<Track> result = new List<Track>();
		List<string> tail = context.Skip(Math.Max(0, context.Count - 2)).Select(t => MainArtist(t.Artist)).ToList();
		Dictionary<string, int> perCount = new Dictionary<string, int>();
		HashSet<string> used = new HashSet<string>();
		while (result.Count < count)
		{
			bool wantExplore = explore.Count > 0 && result.Count % 5 == 4;
			Candidate? next = Next(wantExplore ? explore : best) ?? Next(best);
			if (next == null)
			{
				break;
			}
			used.Add(next.Track.Id);
			string artist = MainArtist(next.Track.Artist);
			perCount[artist] = perCount.GetValueOrDefault(artist) + 1;
			tail.Add(artist);
			result.Add(next.Track);
		}
		return result;

		Candidate? Next(List<Candidate> from)
		{
			foreach (Candidate c in from)
			{
				if (used.Contains(c.Track.Id))
				{
					continue;
				}
				string artist = MainArtist(c.Track.Artist);
				if (perCount.GetValueOrDefault(artist) >= perArtist)
				{
					continue;
				}
				if (tail.Count >= maxRun && tail.Skip(tail.Count - maxRun).All(a => a == artist))
				{
					continue;
				}
				return c;
			}
			return null;
		}
	}

	// ---------- Mix desta música ----------

	/// <summary>
	/// "Mix desta música": about <paramref name="count"/> songs of the same style and mood as this one, to play after
	/// it. Its radio leads; the radios of four close songs by other artists only add what they agree on, so the mix does
	/// not drift to another genre. Never the same artist twice in a row, no song skipped more than heard, ranked by the
	/// profile like everything else. Empty for a file on this PC (never sent to the catalog) or without the catalog.
	/// </summary>
	/// <summary>Whether "Mix desta música" can be made from this song (a catalog song, with the catalog on).</summary>
	public bool CanMix(Track? track)
	{
		return _music != null && (object?)track != null && !track.IsLocal && !track.IsDemo;
	}

	public async Task<IReadOnlyList<Track>> SongMixAsync(Track seed, int count, CancellationToken ct)
	{
		if (_music == null || seed.IsLocal || seed.IsDemo)
		{
			return System.Array.Empty<Track>();
		}
		IReadOnlyList<Track> radio;
		try
		{
			radio = await _music.GetRadioAsync(seed.Id, ct);
		}
		catch (Exception ex) when (!(ex is OperationCanceledException) && !(ex is OutOfMemoryException))
		{
			App.Diagnose($"Mix desta música: rádio de {seed.Id} falhou ({ex.GetType().Name})");
			return System.Array.Empty<Track>();
		}
		List<Track> seeds = new List<Track> { seed };
		HashSet<string> seedArtists = new HashSet<string> { MainArtist(seed.Artist) };
		foreach (Track t in radio.Take(10))
		{
			if (seeds.Count == 5)
			{
				break;
			}
			if (t.Id != seed.Id && seedArtists.Add(MainArtist(t.Artist)))
			{
				seeds.Add(t);
			}
		}
		IReadOnlyList<Track> mix = await RecommendAsync(seeds, count, Mode.SongMix, new[] { seed }, ct, radio);
		lock (_reasons)
		{
			foreach (Track t in mix)
			{
				_reasons[t.Id] = L.T("Mix de ") + seed.Title;
			}
		}
		App.Diagnose($"Mix desta música: {mix.Count} músicas a partir de {seed.Id} ({seed.Artist} - {seed.Title}), rádio com {radio.Count}");
		return mix;
	}

	// ---------- the profile ----------

	/// <summary>How much each artist is liked: songs heard to the end count, half-heard ones a little, skips take away,
	/// Audial playlists add; older listening fades (half every 60 days).</summary>
	private Dictionary<string, double> ArtistAffinity()
	{
		Dictionary<string, double> result = new Dictionary<string, double>();
		foreach (TrackTaste t in _taste.Snapshot())
		{
			string artist = MainArtist(t.Track.Artist);
			double age = (DateTimeOffset.Now - t.LastPlayed).TotalDays;
			double fade = Math.Pow(0.5, Math.Max(0, age) / 60.0);
			result[artist] = result.GetValueOrDefault(artist) + fade * (1.0 * t.Completed + 0.4 * t.Partial - 0.7 * t.Skipped);
		}
		foreach (Track t in SavedTracks())
		{
			string artist = MainArtist(t.Artist);
			result[artist] = result.GetValueOrDefault(artist) + 1.0;
		}
		foreach (Track t in _history.Items)
		{
			string artist = MainArtist(t.Artist);
			result[artist] = result.GetValueOrDefault(artist) + 0.3;
		}
		return result;
	}

	private double TrackScore(string id)
	{
		TrackTaste? t = _taste.Get(id);
		return t == null ? 0 : t.Completed * 1.0 + t.Partial * 0.4 - t.Skipped;
	}

	private IEnumerable<Track> SavedTracks()
	{
		return _playlists.All.SelectMany(p => p.Tracks).Where(t => !t.IsDemo);
	}

	private HashSet<string> KnownIds()
	{
		HashSet<string> known = new HashSet<string>(_taste.Snapshot().Select(t => t.Track.Id));
		known.UnionWith(_history.Items.Select(t => t.Id));
		known.UnionWith(SavedTracks().Select(t => t.Id));
		return known;
	}

	/// <summary>The songs the profile likes most: the seeds of the discoveries and the mixes.</summary>
	private List<Track> FavoriteTracks(int count)
	{
		Dictionary<string, (Track Track, double Score)> all = new Dictionary<string, (Track, double)>();
		foreach (TrackTaste t in _taste.Snapshot())
		{
			double fade = Math.Pow(0.5, Math.Max(0, (DateTimeOffset.Now - t.LastPlayed).TotalDays) / 30.0);
			double score = fade * (t.Completed * 1.0 + t.Partial * 0.4 - t.Skipped * 1.2);
			if (score > 0)
			{
				all[t.Track.Id] = (t.Track, score);
			}
		}
		foreach (Track t in SavedTracks())
		{
			all[t.Id] = (t, all.TryGetValue(t.Id, out var x) ? x.Score + 1.0 : 1.0);
		}
		int i = 0;
		foreach (Track t in _history.Items)
		{
			double bonus = 0.8 - i++ * 0.02;
			all[t.Id] = (all.TryGetValue(t.Id, out var x) ? x.Track : t, (all.TryGetValue(t.Id, out var y) ? y.Score : 0) + bonus);
		}
		return all.Values.OrderByDescending(v => v.Score).Select(v => v.Track).Take(count).ToList();
	}

	// ---------- measures from the Automix ----------

	private static readonly string AnalysisFolder = Path.Combine(AppPaths.DataDirectory, "analysis");

	private static double? Bpm(string id)
	{
		string safe = new string(id.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray());
		string path = Path.Combine(AnalysisFolder, safe + ".json");
		try
		{
			if (!File.Exists(path))
			{
				return null;
			}
			TrackAnalysis? a = JsonSerializer.Deserialize<TrackAnalysis>(File.ReadAllText(path));
			return a != null && a.HasReliableBeat ? a.Bpm : null;
		}
		catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>The tempo of the moment: the measured BPM of the seeds, when the Automix analysed them.</summary>
	private static double? Tempo(IReadOnlyList<Track> seeds)
	{
		double[] bpms = seeds.Select(s => Bpm(s.Id)).Where(b => b.HasValue).Select(b => b!.Value).ToArray();
		return bpms.Length == 0 ? null : bpms.Average();
	}

	// ---------- Descobertas da semana / Mixes do dia ----------

	public GeneratedList? Discoveries => _discover?.Period == ThisMonday() ? _discover.Lists.FirstOrDefault() : null;

	public IReadOnlyList<GeneratedList> DailyMixes => _daily?.Period == Today() ? _daily.Lists : (IReadOnlyList<GeneratedList>)System.Array.Empty<GeneratedList>();

	/// <summary>A generated list by id (for the track list page), even one from an older period.</summary>
	public IReadOnlyList<Track>? Get(string id)
	{
		if (id == DiscoverId)
		{
			return _discover?.Lists.FirstOrDefault()?.Tracks;
		}
		return _daily?.Lists.FirstOrDefault(l => l.Id == id)?.Tracks;
	}

	/// <summary>Makes the weekly discoveries (every Monday) and the daily mixes (every day) when they are missing.</summary>
	public async Task<bool> RefreshAsync(CancellationToken ct)
	{
		if (_music == null)
		{
			return false;
		}
		await _building.WaitAsync(ct);
		try
		{
			bool changed = false;
			if (_discover?.Period != ThisMonday())
			{
				GeneratedSet? set = await BuildDiscoveriesAsync(ct);
				if (set != null)
				{
					_discover = set;
					Save(_discoverPath, set);
					changed = true;
				}
			}
			if (_daily?.Period != Today())
			{
				GeneratedSet? set = await BuildMixesAsync(ct);
				if (set != null)
				{
					_daily = set;
					Save(_dailyPath, set);
					changed = true;
				}
			}
			return changed;
		}
		finally
		{
			_building.Release();
		}
	}

	private async Task<GeneratedSet?> BuildDiscoveriesAsync(CancellationToken ct)
	{
		List<Track> favorites = FavoriteTracks(40);
		if (favorites.Count == 0)
		{
			return null;
		}
		// ten seeds, no more than two by one artist, so the week is not about one artist only
		List<Track> seeds = favorites.GroupBy(t => MainArtist(t.Artist)).SelectMany(g => g.Take(2)).Take(10).ToList();
		IReadOnlyList<Track> tracks = await RecommendAsync(seeds, 30, Mode.Discover, System.Array.Empty<Track>(), ct);
		if (tracks.Count == 0)
		{
			return null;
		}
		GeneratedSet set = new GeneratedSet { Period = ThisMonday() };
		set.Lists.Add(new GeneratedList
		{
			Id = DiscoverId,
			Title = L.T("Descobertas da semana"),
			Subtitle = L.T("Porque você ouviu ") + string.Join(", ", seeds.Select(s => NiceName(s.Artist)).Distinct().Take(3)),
			Tracks = tracks.ToList()
		});
		CopyReasons(set, tracks);
		App.Diagnose($"Descobertas da semana: {tracks.Count} músicas a partir de {seeds.Count} sementes");
		return set;
	}

	private async Task<GeneratedSet?> BuildMixesAsync(CancellationToken ct)
	{
		List<Track> favorites = FavoriteTracks(80);
		if (favorites.Count == 0)
		{
			return null;
		}
		Dictionary<string, double> affinity = ArtistAffinity();
		// the top artists, each with their best songs
		List<IGrouping<string, Track>> byArtist = favorites.GroupBy(t => MainArtist(t.Artist))
			.OrderByDescending(g => affinity.GetValueOrDefault(g.Key)).Take(14).ToList();
		Dictionary<string, string> names = byArtist.ToDictionary(g => g.Key, g => NiceName(g.First().Artist));
		HashSet<string> taken = new HashSet<string>();
		GeneratedSet set = new GeneratedSet { Period = Today() };
		foreach (IGrouping<string, Track> group in byArtist)
		{
			if (set.Lists.Count >= 6 || taken.Contains(group.Key))
			{
				continue;
			}
			Track seed = group.First();
			IReadOnlyList<Track> radio;
			try
			{
				radio = await _music!.GetRadioAsync(seed.Id, ct);
			}
			catch (Exception ex) when (!(ex is OperationCanceledException) && !(ex is OutOfMemoryException))
			{
				continue;
			}
			// the style: other favorite artists that come up in this artist's radio join the same mix
			HashSet<string> radioArtists = new HashSet<string>(radio.Select(t => MainArtist(t.Artist)));
			List<string> members = new List<string> { group.Key };
			foreach (IGrouping<string, Track> other in byArtist)
			{
				if (other.Key != group.Key && !taken.Contains(other.Key) && radioArtists.Contains(other.Key) && members.Count < 4)
				{
					members.Add(other.Key);
				}
			}
			taken.UnionWith(members);
			List<Track> seeds = favorites.Where(t => members.Contains(MainArtist(t.Artist))).Take(4).ToList();
			IReadOnlyList<Track> fresh = await RecommendAsync(seeds, 16, Mode.Mix, System.Array.Empty<Track>(), ct);
			List<Track> familiar = favorites.Where(t => members.Contains(MainArtist(t.Artist))).Take(10).ToList();
			List<Track> mix = Interleave(familiar, fresh.Where(t => familiar.All(f => f.Id != t.Id)).ToList());
			if (mix.Count < 6)
			{
				continue;
			}
			int n = set.Lists.Count + 1;
			set.Lists.Add(new GeneratedList
			{
				Id = DailyPrefix + n.ToString(CultureInfo.InvariantCulture) + ":" + Today(),
				Title = L.T("Mix do dia ") + n.ToString(CultureInfo.InvariantCulture),
				Subtitle = string.Join(", ", members.Take(3).Select(m => names.GetValueOrDefault(m, m))) + L.T(" e mais"),
				Tracks = mix
			});
			CopyReasons(set, fresh);
		}
		App.Diagnose($"Mixes do dia: {set.Lists.Count}");
		return set.Lists.Count == 0 ? null : set;
	}

	/// <summary>Two known songs, then one or two new, keeping at most two in a row by the same artist.</summary>
	private static List<Track> Interleave(List<Track> familiar, List<Track> fresh)
	{
		List<Track> pool = new List<Track>();
		int f = 0;
		int n = 0;
		while (f < familiar.Count || n < fresh.Count)
		{
			for (int k = 0; k < 2 && f < familiar.Count; k++)
			{
				pool.Add(familiar[f++]);
			}
			for (int k = 0; k < 2 && n < fresh.Count; k++)
			{
				pool.Add(fresh[n++]);
			}
		}
		List<Track> result = new List<Track>();
		while (pool.Count > 0)
		{
			int index = pool.FindIndex(t => !(result.Count >= 2 && MainArtist(result[^1].Artist) == MainArtist(t.Artist) && MainArtist(result[^2].Artist) == MainArtist(t.Artist)));
			if (index < 0)
			{
				index = 0;
			}
			result.Add(pool[index]);
			pool.RemoveAt(index);
		}
		return result;
	}

	private void CopyReasons(GeneratedSet set, IEnumerable<Track> tracks)
	{
		foreach (Track t in tracks)
		{
			string? reason = ReasonFor(t.Id);
			if (reason != null)
			{
				set.Reasons[t.Id] = reason;
			}
		}
	}

	/// <summary>Forgets the profile, the discoveries and the mixes (the "Tocadas recentemente" list stays).</summary>
	public void Forget()
	{
		_taste.Clear();
		_discover = null;
		_daily = null;
		lock (_reasons)
		{
			_reasons.Clear();
		}
		foreach (string path in new[] { _discoverPath, _dailyPath })
		{
			try
			{
				File.Delete(path);
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
			}
		}
	}

	// ---------- helpers ----------

	internal static string MainArtist(string artist)
	{
		// "MichaelJacksonVEVO" and "Michael Jackson" are the same artist: letters and digits only, no VEVO or Topic
		string key = new string(DisplayArtist(artist).ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
		return key.Length == 0 ? artist.Trim().ToLowerInvariant() : key;
	}

	/// <summary>The best-written name of the artist among every song known on this PC (a channel called
	/// "michaeljackson" shows as "Michael Jackson" when another song spells it so).</summary>
	private string NiceName(string artist)
	{
		string key = MainArtist(artist);
		string best = DisplayArtist(artist);
		foreach (Track t in _taste.Snapshot().Select(x => x.Track).Concat(_history.Items).Concat(SavedTracks()))
		{
			if (best.Contains(' ') && best.Any(char.IsUpper))
			{
				break;
			}
			string name = DisplayArtist(t.Artist);
			if (MainArtist(t.Artist) == key && name.Contains(' ') && name.Any(char.IsUpper))
			{
				best = name;
			}
		}
		return best;
	}

	/// <summary>The first artist as people write it: "MichaelJacksonVEVO" becomes "Michael Jackson".</summary>
	internal static string DisplayArtist(string artist)
	{
		string first = artist.Split(new[] { ", ", " & ", " feat", " ft.", " x " }, StringSplitOptions.None)[0].Trim();
		first = System.Text.RegularExpressions.Regex.Replace(first, "(VEVO|Vevo|vevo)$|\\s*-\\s*Topic$|\\s+Official$", "").Trim();
		if (!first.Contains(' '))
		{
			// a channel name in CamelCase
			first = System.Text.RegularExpressions.Regex.Replace(first, "(?<=[a-z])(?=[A-Z])", " ");
		}
		return first.Length == 0 ? artist.Trim() : first;
	}

	private static string TitleKey(Track t)
	{
		// the same song in another upload: "Michael Jackson - Beat It (Official Video)" and "Beat It"
		string artist = MainArtist(t.Artist);
		string title = t.Title.ToLowerInvariant();
		int paren = title.IndexOfAny(new[] { '(', '[' });
		if (paren > 2)
		{
			title = title.Substring(0, paren);
		}
		string[] parts = title.Split(" - ");
		if (parts.Length > 1)
		{
			string left = new string(parts[0].Where(char.IsLetterOrDigit).ToArray());
			title = left == artist || artist.Contains(left) || left.Contains(artist) ? parts[1] : parts[0];
		}
		return artist + "|" + new string(title.Where(char.IsLetterOrDigit).ToArray());
	}

	private static string Today()
	{
		return DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
	}

	private static string ThisMonday()
	{
		DateTime today = DateTime.Now.Date;
		int back = ((int)today.DayOfWeek + 6) % 7;
		return today.AddDays(-back).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
	}

	private static GeneratedSet? Load(string path)
	{
		try
		{
			return File.Exists(path) ? JsonSerializer.Deserialize<GeneratedSet>(File.ReadAllText(path)) : null;
		}
		catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
		{
			return null;
		}
	}

	private void Save(string path, GeneratedSet set)
	{
		lock (_reasons)
		{
			foreach (KeyValuePair<string, string> r in set.Reasons)
			{
				_reasons[r.Key] = r.Value;
			}
		}
		try
		{
			Directory.CreateDirectory(AppPaths.DataDirectory);
			File.WriteAllText(path, JsonSerializer.Serialize(set));
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
	}
}
