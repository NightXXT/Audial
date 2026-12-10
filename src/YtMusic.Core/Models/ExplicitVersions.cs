using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace YtMusic.Core.Models;

/// <summary>
/// Many songs come in two uploads: the explicit one (badge "E") and a clean edit with the same title, artist and
/// length. With "Mostrar versões explícitas" on (the default) the explicit one stays where both turn up, in its
/// place in the list; off, the clean one. A song with one version only is always kept.
/// </summary>
public static class ExplicitVersions
{
	/// <summary>True to keep the explicit version (set by the app from the settings).</summary>
	public static Func<bool> Prefer { get; set; } = () => true;

	private static readonly Regex CleanTag = new Regex("\\s*[\\(\\[][^\\)\\]]*\\b(clean|edited|censored|radio edit|sem palavr\\w*|vers[aã]o limpa|light)\\b[^\\)\\]]*[\\)\\]]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	/// <summary>Whether this version is the wanted one of a pair.</summary>
	public static bool IsPreferred(Track track)
	{
		return track.IsExplicit == Prefer();
	}

	/// <summary>The same song in another version: title (without a "(Clean)" tag) and artist.</summary>
	public static string Key(string title, string artist)
	{
		return Fold(CleanTag.Replace(title, "")) + "|" + Fold(artist);
	}

	/// <summary>Where a list has both versions of a song, keeps only the wanted one, in the place of the first.</summary>
	public static IReadOnlyList<Track> Pick(IReadOnlyList<Track> tracks)
	{
		if (!tracks.Any((Track t) => t.IsExplicit))
		{
			return tracks;
		}
		bool wantExplicit = Prefer();
		List<Track?> result = new List<Track?>(tracks.Count);
		Dictionary<string, int> first = new Dictionary<string, int>();
		foreach (Track track in tracks)
		{
			string key = Key(track.Title, track.Artist);
			if (key.Length > 1 && first.TryGetValue(key, out int at) && result[at] is Track other && other.IsExplicit != track.IsExplicit && SameLength(other, track))
			{
				if (track.IsExplicit == wantExplicit)
				{
					result[at] = track;
				}
				continue;
			}
			first.TryAdd(key, result.Count);
			result.Add(track);
		}
		return result.Count == tracks.Count ? tracks : result.Select((Track? t) => t!).ToArray();
	}

	private static bool SameLength(Track a, Track b)
	{
		return a.Duration == null || b.Duration == null || Math.Abs((a.Duration.Value - b.Duration.Value).TotalSeconds) <= 10.0;
	}

	private static string Fold(string text)
	{
		return new string(text.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
	}
}
