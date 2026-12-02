using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.App.Platform.Audio.Dsp;
using YtMusic.Services;

namespace YtMusic.App.Platform.Audio;

/// <summary>One headphone in AutoEQ's list: "Sennheiser HD 650", measured by oratory1990 on (rig).</summary>
internal sealed record HeadphoneEntry(string Name, string Path, string Source)
{
	public string Display => Name + " — " + Source;
}

/// <summary>
/// The headphone corrections of the AutoEQ project (github.com/jaakkopasanen/AutoEq). The project's code is MIT, but
/// the measurements behind each curve belong to whoever measured them (oratory1990, crinacle, Rtings, Innerfidelity…)
/// and most of them state no licence that allows redistributing them. So Audial ships none of it: the list and the one
/// curve the user picks are downloaded on demand from the project's repository and kept in the data folder
/// (autoeq\INDEX.md, refreshed every two weeks, and autoeq\&lt;hash&gt;.txt per headphone, kept for good).
/// </summary>
internal static class AutoEqCatalog
{
	private const string Base = "https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/";

	private static readonly TimeSpan RefreshIndex = TimeSpan.FromDays(14);

	private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

	private static readonly Regex Line = new Regex(@"^- \[(?<name>.+?)\]\(\./(?<path>.+)\) by (?<source>.+)$", RegexOptions.Compiled);

	private static Task<IReadOnlyList<HeadphoneEntry>>? _index;

	private static string Folder => System.IO.Path.Combine(AppPaths.DataDirectory, "autoeq");

	public static Task<IReadOnlyList<HeadphoneEntry>> GetIndexAsync()
	{
		Task<IReadOnlyList<HeadphoneEntry>>? task = _index;
		if (task == null || task.IsFaulted || task.IsCanceled)
		{
			_index = task = Task.Run(LoadIndexAsync);
		}
		return task;
	}

	private static async Task<IReadOnlyList<HeadphoneEntry>> LoadIndexAsync()
	{
		string file = System.IO.Path.Combine(Folder, "INDEX.md");
		bool fresh = File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < RefreshIndex;
		if (!fresh)
		{
			try
			{
				string text = await Http.GetStringAsync(Base + "INDEX.md");
				if (text.Contains("](./", StringComparison.Ordinal))
				{
					Directory.CreateDirectory(Folder);
					await File.WriteAllTextAsync(file, text);
				}
			}
			catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is IOException || ex is UnauthorizedAccessException)
			{
				App.Diagnose("AutoEQ index download failed: " + ex.Message);
				if (!File.Exists(file))
				{
					throw;
				}
			}
		}
		return Parse(await File.ReadAllTextAsync(file));
	}

	public static IReadOnlyList<HeadphoneEntry> Parse(string index)
	{
		var list = new List<HeadphoneEntry>();
		foreach (string raw in index.Split('\n'))
		{
			Match m = Line.Match(raw.TrimEnd('\r'));
			if (m.Success)
			{
				list.Add(new HeadphoneEntry(m.Groups["name"].Value, Uri.UnescapeDataString(m.Groups["path"].Value), m.Groups["source"].Value));
			}
		}
		return list;
	}

	/// <summary>Up to <paramref name="max"/> headphones whose name (and source) contain every word typed.</summary>
	public static IReadOnlyList<HeadphoneEntry> Search(IReadOnlyList<HeadphoneEntry> index, string query, int max = 12)
	{
		string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (words.Length == 0)
		{
			return Array.Empty<HeadphoneEntry>();
		}
		return index.Where(e => words.All(w => e.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || e.Source.Contains(w, StringComparison.OrdinalIgnoreCase)))
			.OrderBy(e => e.Name.StartsWith(words[0], StringComparison.OrdinalIgnoreCase) ? 0 : 1)
			.ThenBy(e => e.Name.Length)
			.ThenBy(e => SourceRank(e.Source))
			.Take(max)
			.ToList();
	}

	/// <summary>When one headphone was measured by several people, oratory1990's and crinacle's come first.</summary>
	private static int SourceRank(string source)
	{
		return source.StartsWith("oratory1990", StringComparison.Ordinal) ? 0 : source.StartsWith("crinacle", StringComparison.Ordinal) ? 1 : source.StartsWith("Rtings", StringComparison.Ordinal) ? 2 : 3;
	}

	/// <summary>The cached curve of a headphone, without going online (null when it was never downloaded).</summary>
	public static ParametricProfile? Cached(string path)
	{
		try
		{
			string file = CacheFile(path);
			return File.Exists(file) ? ParametricProfile.Parse(File.ReadAllText(file)) : null;
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>The curve of a headphone: from the cache, or downloaded once (results/&lt;path&gt;/&lt;name&gt; ParametricEQ.txt).</summary>
	public static async Task<ParametricProfile?> GetProfileAsync(string path, CancellationToken ct = default)
	{
		ParametricProfile? cached = Cached(path);
		if (cached != null)
		{
			return cached;
		}
		string name = path.Substring(path.LastIndexOf('/') + 1);
		string url = Base + string.Join("/", path.Split('/').Select(Uri.EscapeDataString)) + "/" + Uri.EscapeDataString(name + " ParametricEQ.txt");
		string text = await Http.GetStringAsync(url, ct);
		ParametricProfile? profile = ParametricProfile.Parse(text);
		if (profile != null)
		{
			try
			{
				Directory.CreateDirectory(Folder);
				await File.WriteAllTextAsync(CacheFile(path), text, ct);
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
			}
		}
		return profile;
	}

	private static string CacheFile(string path)
	{
		byte[] hash = System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(path));
		return System.IO.Path.Combine(Folder, Convert.ToHexString(hash, 0, 8) + ".txt");
	}
}
