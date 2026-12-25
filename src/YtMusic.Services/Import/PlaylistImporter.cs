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

namespace YtMusic.Services.Import;

public enum MatchStatus
{
	Found,
	Maybe,
	Missing
}

public sealed record MatchCandidate(Track Track, double Score);

/// <summary>What the catalog search gave for one imported song: the best few candidates and the verdict.</summary>
public sealed record TrackMatch(ImportedTrack Source, MatchStatus Status, IReadOnlyList<MatchCandidate> Candidates)
{
	public Track? Best => Candidates.Count > 0 && Status != MatchStatus.Missing ? Candidates[0].Track : null;
}

public sealed record ImportProgress(int Done, int Total, int Found, int Maybe, int Missing);

/// <summary>
/// Scores catalog results against a song from an exported playlist: title without "feat.", "- Remastered" and
/// version brackets, accents folded; the artists; and the length (within 5 s counts a lot). Album versions
/// (square covers) win over music videos.
/// </summary>
public static class TrackMatcher
{
	public const double High = 0.82;

	public const double Medium = 0.55;

	// Words that make it a different recording (a remaster or radio edit is the same song).
	private static readonly Regex OtherTake = new Regex("\\b(remix|live|ao vivo|en vivo|acoustic|ac[uú]stic[oa]?|instrumental|karaok[eê]|cover|sped up|slowed|reverb|8d|nightcore)\\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	public static string Fold(string s)
	{
		string d = s.Normalize(NormalizationForm.FormD);
		StringBuilder b = new StringBuilder(d.Length);
		foreach (char c in d)
		{
			UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
			if (cat == UnicodeCategory.NonSpacingMark)
			{
				continue;
			}
			b.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
		}
		return Regex.Replace(b.ToString().Replace('$', 's'), "\\s+", " ").Trim();
	}

	/// <summary>The song's name alone: no featurings, no " - Remastered 2011", no "(Ao Vivo)" or "[Radio Edit]".</summary>
	public static string CoreTitle(string title)
	{
		string t = title;
		t = Regex.Replace(t, "\\s[-–—]\\s.*$", "");
		t = Regex.Replace(t, "[\\(\\[][^\\)\\]]*[\\)\\]]", " ");
		t = Regex.Replace(t, "\\s(feat\\.?|ft\\.?|featuring|part\\.?|participação)\\s.*$", "", RegexOptions.IgnoreCase);
		string f = Fold(t);
		return f.Length > 0 ? f : Fold(title);
	}

	private static bool IsOtherTake(string title)
	{
		return OtherTake.IsMatch(title);
	}

	private static double TitleScore(string want, string got)
	{
		if (want == got)
		{
			return 1.0;
		}
		if (want.Length >= 4 && got.Length >= 4 && (got.StartsWith(want + " ") || want.StartsWith(got + " ")))
		{
			return 0.8;
		}
		return Dice(want, got);
	}

	private static double Dice(string a, string b)
	{
		HashSet<string> x = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
		HashSet<string> y = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
		if (x.Count == 0 || y.Count == 0)
		{
			return 0.0;
		}
		return 2.0 * x.Intersect(y).Count() / (x.Count + y.Count);
	}

	private static string[] SplitArtists(string s)
	{
		return Regex.Split(s, "\\s*(?:,|&|\\s(?:e|and|x|feat\\.?|ft\\.?|com|part\\.?)\\s|•)\\s*", RegexOptions.IgnoreCase).Select(Fold).Where((string a) => a.Length > 0).ToArray();
	}

	private static bool SameName(string a, string b)
	{
		if (a == b)
		{
			return true;
		}
		string sa = a.Replace(" ", ""), sb = b.Replace(" ", "");
		return sa == sb || (Math.Min(sa.Length, sb.Length) >= 4 && (sa.Contains(sb) || sb.Contains(sa)));
	}

	private static double ArtistScore(ImportedTrack src, Track got)
	{
		if (src.Artists.Count == 0)
		{
			return 0.5;
		}
		string[] theirs = SplitArtists(got.Artist);
		string[] mine = src.Artists.SelectMany(SplitArtists).ToArray();
		if (mine.Length == 0 || theirs.Length == 0)
		{
			return 0.3;
		}
		if (theirs.Any((string t) => SameName(t, mine[0])))
		{
			return 1.0;
		}
		if (mine.Any((string m) => theirs.Any((string t) => SameName(t, m))))
		{
			return 0.75;
		}
		// The singer may only show up in the catalog's title ("Song (feat. X)").
		string title = Fold(got.Title);
		if (mine.Any((string m) => m.Length >= 3 && (" " + title + " ").Contains(" " + m + " ")))
		{
			return 0.6;
		}
		return Dice(string.Join(' ', mine), string.Join(' ', theirs)) * 0.5;
	}

	private static double DurationScore(TimeSpan? want, TimeSpan? got)
	{
		if (!want.HasValue || !got.HasValue || got.Value <= TimeSpan.Zero)
		{
			return 0.6;
		}
		double diff = Math.Abs((want.Value - got.Value).TotalSeconds);
		if (diff <= 2)
		{
			return 1.0;
		}
		if (diff <= 5)
		{
			return 0.9;
		}
		if (diff <= 10)
		{
			return 0.5;
		}
		if (diff <= 25)
		{
			return 0.2;
		}
		return 0.0;
	}

	public static double Score(ImportedTrack src, Track got)
	{
		double title = TitleScore(CoreTitle(src.Title), CoreTitle(got.Title));
		double artist = ArtistScore(src, got);
		double duration = DurationScore(src.Duration, got.Duration);
		double score = 0.45 * title + 0.30 * artist + 0.25 * duration;
		if (IsOtherTake(src.Title) != IsOtherTake(got.Title))
		{
			score -= 0.25;
		}
		bool album = got.ArtworkUrl != null && got.ArtworkUrl.Contains(".googleusercontent.com/", StringComparison.Ordinal);
		score += album ? 0.04 : -0.04;
		if (title < 0.5 || artist < 0.3)
		{
			score = Math.Min(score, Medium - 0.01);
		}
		// Far off in length with no exact match on both: only a "maybe" at best.
		if (src.Duration.HasValue && got.Duration.HasValue && duration <= 0.2 && score >= High)
		{
			score = High - 0.01;
		}
		return Math.Round(Math.Clamp(score, 0.0, 1.0), 3);
	}

	public static TrackMatch Match(ImportedTrack src, IReadOnlyList<Track> results)
	{
		MatchCandidate[] top = results.Where((Track t) => !t.IsDemo).GroupBy((Track t) => t.Id).Select((IGrouping<string, Track> g) => g.First())
			.Select((Track t) => new MatchCandidate(t, Score(src, t))).OrderByDescending((MatchCandidate c) => c.Score).Take(3).ToArray();
		MatchStatus status = top.Length == 0 || top[0].Score < Medium ? MatchStatus.Missing : top[0].Score >= High ? MatchStatus.Found : MatchStatus.Maybe;
		return new TrackMatch(src, status, top);
	}

	/// <summary>What to type in the catalog search for this song.</summary>
	public static string Query(ImportedTrack src)
	{
		string title = Regex.Replace(src.Title, "\\s[-–—]\\s.*(remaster|version|versão|edit|mono|stereo|mix|deluxe).*$", "", RegexOptions.IgnoreCase);
		title = Regex.Replace(title, "\\s*[\\(\\[](feat|ft|with|com)\\.?\\s[^\\)\\]]*[\\)\\]]", "", RegexOptions.IgnoreCase).Trim();
		string artist = src.Artists.Count > 0 ? src.Artists[0] : "";
		return (title + " " + artist).Trim();
	}
}

/// <summary>
/// Looks every song of an imported playlist up in the catalog, one search at a time with a pause after each: a burst
/// of them makes YouTube refuse every search from this network for hours. Once it refuses, nothing else is asked.
/// The search function is the app's usual catalog search.
/// </summary>
public sealed class PlaylistImporter
{
	private readonly Func<string, CancellationToken, Task<IReadOnlyList<Track>>> _search;

	/// <summary>Between two searches.</summary>
	public TimeSpan SearchGap { get; init; } = TimeSpan.FromSeconds(2.5);

	/// <summary>Songs looked up by their id (not a search) at a time, and the pause after each.</summary>
	public int Parallel { get; init; } = 4;

	public TimeSpan Pause { get; init; } = TimeSpan.FromMilliseconds(250);

	/// <summary>YouTube stopped answering: the songs after that came back empty without being looked for.</summary>
	public bool Refused { get; private set; }

	private readonly Func<string, CancellationToken, Task<Track?>>? _lookup;

	/// <param name="search">The catalog search, for songs known only by title and artist.</param>
	/// <param name="lookup">Title, artist and cover of one video id, for songs the file already names (Google Takeout).</param>
	public PlaylistImporter(Func<string, CancellationToken, Task<IReadOnlyList<Track>>> search, Func<string, CancellationToken, Task<Track?>>? lookup = null)
	{
		_search = search;
		_lookup = lookup;
	}

	public async Task<IReadOnlyList<TrackMatch>> MatchAsync(IReadOnlyList<ImportedTrack> tracks, IProgress<ImportProgress>? progress, CancellationToken ct)
	{
		TrackMatch[] results = new TrackMatch[tracks.Count];
		int done = 0, found = 0, maybe = 0, missing = 0;
		Dictionary<string, Task<IReadOnlyList<Track>>> cache = new Dictionary<string, Task<IReadOnlyList<Track>>>(StringComparer.OrdinalIgnoreCase);
		using SemaphoreSlim lookups = new SemaphoreSlim(Math.Max(1, Parallel));
		using SemaphoreSlim searches = new SemaphoreSlim(1);
		Task<IReadOnlyList<Track>> Search(string query)
		{
			return Gated(searches, SearchGap, () => _search(query, ct));
		}
		async Task<IReadOnlyList<Track>> Lookup(string videoId)
		{
			Track? track = await _lookup!(videoId, ct).ConfigureAwait(false);
			return track == null ? Array.Empty<Track>() : new[] { track };
		}
		async Task<IReadOnlyList<Track>> Gated(SemaphoreSlim gate, TimeSpan pause, Func<Task<IReadOnlyList<Track>>> call)
		{
			await gate.WaitAsync(ct).ConfigureAwait(false);
			try
			{
				for (int attempt = 0; ; attempt++)
				{
					if (Refused)
					{
						pause = TimeSpan.Zero;
						return Array.Empty<Track>();
					}
					try
					{
						return await call().ConfigureAwait(false);
					}
					catch (RefusedException)
					{
						Refused = true;
					}
					catch (Exception) when (!ct.IsCancellationRequested && attempt < 2)
					{
						await Task.Delay(TimeSpan.FromSeconds(2 << attempt), ct).ConfigureAwait(false);
					}
					catch (Exception) when (!ct.IsCancellationRequested)
					{
						return Array.Empty<Track>();
					}
				}
			}
			finally
			{
				try
				{
					await Task.Delay(pause, ct).ConfigureAwait(false);
				}
				catch (OperationCanceledException)
				{
				}
				gate.Release();
			}
		}
		Task[] work = tracks.Select(async (ImportedTrack track, int i) =>
		{
			bool byId = track.VideoId != null && _lookup != null;
			string query = byId ? "id:" + track.VideoId : TrackMatcher.Query(track);
			Task<IReadOnlyList<Track>> search;
			lock (cache)
			{
				if (!cache.TryGetValue(query, out search!))
				{
					search = byId ? Gated(lookups, Pause, () => Lookup(track.VideoId!)) : Search(query);
					cache[query] = search;
				}
			}
			IReadOnlyList<Track> results_ = await search.ConfigureAwait(false);
			// a song named by its id is that song: found when YouTube still has it, missing when it was taken down
			TrackMatch match = byId
				? new TrackMatch(track, results_.Count > 0 ? MatchStatus.Found : MatchStatus.Missing, results_.Select((Track t) => new MatchCandidate(t, 1.0)).ToArray())
				: TrackMatcher.Match(track, results_);
			results[i] = match;
			switch (match.Status)
			{
			case MatchStatus.Found:
				Interlocked.Increment(ref found);
				break;
			case MatchStatus.Maybe:
				Interlocked.Increment(ref maybe);
				break;
			default:
				Interlocked.Increment(ref missing);
				break;
			}
			int d = Interlocked.Increment(ref done);
			progress?.Report(new ImportProgress(d, tracks.Count, Volatile.Read(ref found), Volatile.Read(ref maybe), Volatile.Read(ref missing)));
		}).ToArray();
		await Task.WhenAll(work).ConfigureAwait(false);
		ct.ThrowIfCancellationRequested();
		return results;
	}
}
