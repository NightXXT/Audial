using System;
using System.Globalization;
using System.Text.RegularExpressions;
using YtMusic.Core.Localization;

namespace YtMusic.Core.Models;

/// <summary>Plays and views: read from the catalog's texts ("Tocou 2,5 mi vezes", "178 mi de visualizações") and shown
/// short ("2,5 mi plays") in the lists or in full ("2.283.017 plays") on Tocando agora.</summary>
public static class PlayCount
{
	private static readonly Regex Number = new Regex(@"(\d[\d.,\u00a0 ]*)\s*(mil|mi|bi|K|M|B)?(?![\p{L}])", RegexOptions.CultureInvariant);

	/// <summary>The count in a catalog text (the catalog answers in Portuguese), or null when the text is not one.
	/// <paramref name="views"/> says whether it counts views (videos) or plays (songs).</summary>
	public static long? Parse(string? text, out bool views)
	{
		views = false;
		if (string.IsNullOrWhiteSpace(text))
		{
			return null;
		}
		string lower = text.ToLowerInvariant();
		bool plays = lower.Contains("tocou") || lower.Contains("reprodu") || lower.Contains("plays");
		views = !plays && (lower.Contains("visualiza") || lower.Contains("views"));
		if (!plays && !views)
		{
			return null;
		}
		Match m = Number.Match(text);
		if (!m.Success)
		{
			return null;
		}
		string digits = m.Groups[1].Value.Replace("\u00a0", "").Replace(" ", "").Trim();
		string unit = m.Groups[2].Value;
		double multiplier = unit switch
		{
			"mil" or "K" => 1e3,
			"mi" or "M" => 1e6,
			"bi" or "B" => 1e9,
			_ => 1,
		};
		// Portuguese: "2,5" is a decimal and "1.234" a thousands separator (a whole count has no decimals)
		string normal = multiplier > 1 ? digits.Replace(".", "").Replace(",", ".") : digits.Replace(".", "").Replace(",", "");
		if (!double.TryParse(normal, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
		{
			return null;
		}
		return (long)Math.Round(value * multiplier);
	}

	/// <summary>Short: "2,5 mi plays", "11 mil visualizações", "2.5M plays", "11K views".</summary>
	public static string Format(long count, bool views)
	{
		return L.F(views ? "{0} visualizações" : "{0} plays", Short(count));
	}

	/// <summary>In full: "2.283.017 plays" ("2,283,017 plays").</summary>
	public static string FormatFull(long count, bool views)
	{
		CultureInfo culture = L.English ? CultureInfo.GetCultureInfo("en-US") : CultureInfo.GetCultureInfo("pt-BR");
		return L.F(views ? "{0} visualizações" : "{0} plays", count.ToString("N0", culture));
	}

	public static string Short(long count)
	{
		bool en = L.English;
		CultureInfo culture = en ? CultureInfo.GetCultureInfo("en-US") : CultureInfo.GetCultureInfo("pt-BR");
		(double div, string unit) = count switch
		{
			>= 1_000_000_000 => (1e9, en ? "B" : "\u00a0bi"),
			>= 1_000_000 => (1e6, en ? "M" : "\u00a0mi"),
			>= 1_000 => (1e3, en ? "K" : "\u00a0mil"),
			_ => (1, ""),
		};
		double value = count / div;
		string number = value >= 100 || div == 1 ? Math.Floor(value).ToString("N0", culture) : (Math.Floor(value * 10) / 10).ToString("0.#", culture);
		return number + unit;
	}
}
