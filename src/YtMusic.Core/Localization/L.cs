using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace YtMusic.Core.Localization;

/// <summary>
/// The app's texts. The Portuguese text written in the code is the key; English comes from en.json (embedded).
/// Portuguese until <see cref="Apply"/> is called, so a front end that never calls it stays as it was.
/// </summary>
public static class L
{
	private static Dictionary<string, string>? _en;

	private static HashSet<string>? _missing;

	/// <summary>True when the texts are shown in English.</summary>
	public static bool English { get; private set; }

	/// <summary>"en" or "pt".</summary>
	public static string Code => English ? "en" : "pt";

	/// <summary>
	/// Picks the language: "pt", "en" or "auto" (the Windows display language: Portuguese stays Portuguese, any other is
	/// English). AUDIAL_LANG overrides the choice (test runs).
	/// </summary>
	public static void Apply(string? choice)
	{
		string? forced = Environment.GetEnvironmentVariable("AUDIAL_LANG");
		if (!string.IsNullOrWhiteSpace(forced))
		{
			choice = forced.Trim().ToLowerInvariant();
		}
		English = choice switch
		{
			"en" => true,
			"pt" => false,
			_ => !string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "pt", StringComparison.OrdinalIgnoreCase),
		};
		if (English && _en == null)
		{
			_en = Load();
		}
		if (English && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_LANG_MISSING")))
		{
			_missing = new HashSet<string>();
		}
	}

	private static Dictionary<string, string> Load()
	{
		try
		{
			using Stream? stream = typeof(L).Assembly.GetManifestResourceStream("YtMusic.Core.Localization.en.json");
			if (stream != null)
			{
				return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new Dictionary<string, string>();
			}
		}
		catch (JsonException)
		{
		}
		return new Dictionary<string, string>();
	}

	/// <summary>The text in the current language (<paramref name="pt"/> itself in Portuguese or when there is no translation).</summary>
	public static string T(string pt)
	{
		if (!English || string.IsNullOrEmpty(pt))
		{
			return pt;
		}
		if (_en != null && _en.TryGetValue(pt, out string? en))
		{
			return en;
		}
		if (_missing != null && _missing.Add(pt))
		{
			try
			{
				File.AppendAllText(Environment.GetEnvironmentVariable("AUDIAL_LANG_MISSING")!, pt.Replace("\n", "\n") + Environment.NewLine);
			}
			catch (IOException)
			{
			}
		}
		return pt;
	}

	/// <summary><see cref="T"/> followed by string.Format ("{0} músicas").</summary>
	public static string F(string pt, params object?[] args)
	{
		return string.Format(CultureInfo.CurrentCulture, T(pt), args);
	}
}
