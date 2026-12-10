using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Services.Library;

namespace YtMusic.App.Platform;

/// <summary>
/// --plays-test (with AUDIAL_DIAGNOSTICS and --music-public; searches in AUDIAL_PLAYS_QUERY split by ';'): logs the
/// plays the catalog gives each song found, the short text the lists show and the exact count Tocando agora shows for
/// the first one. Plays nothing. Ends with "PLAYS TEST PASS" or "PLAYS TEST FAIL".
/// </summary>
internal static class PlaysTest
{
	public static async Task RunAsync(string queries)
	{
		try
		{
			ILibraryProvider library = App.GetService<ILibraryProvider>();
			YouTubeMusicLibraryProvider music = App.GetService<YouTubeMusicLibraryProvider>();
			int withPlays = 0;
			int total = 0;
			foreach (string query in queries.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
			{
				Track[] found = (await library.SearchAsync(query, SearchKind.Tracks, CancellationToken.None)).Tracks.Take(6).ToArray();
				foreach (Track t in found)
				{
					total++;
					withPlays += t.HasPlays ? 1 : 0;
					App.Diagnose($"PLAYS {query}: {t.Artist} – {t.Title} | {t.Plays?.ToString() ?? "-"} | {t.PlaysText ?? "(sem número)"}");
				}
				Track? first = found.FirstOrDefault();
				if ((object?)first != null)
				{
					long? exact = await music.GetPlayCountAsync(first.Id, CancellationToken.None);
					App.Diagnose($"PLAYS exato {first.Id}: {(exact is long n ? PlayCount.FormatFull(n, first.PlaysAreViews) : "(sem número)")} (lista: {first.PlaysText})");
				}
			}
			foreach ((string text, long expected) in new[] { ("Tocou 2,5\u00a0mi vezes", 2_500_000L), ("Tocou 924 vezes", 924L), (" 155\u00a0mil visualizações ", 155_000L), ("Tocou 1,2\u00a0bi vezes", 1_200_000_000L), ("Future Nostalgia", -1L), (" 3:29", -1L) })
			{
				long? got = PlayCount.Parse(text, out bool views);
				App.Diagnose($"PLAYS leitura \"{text}\" = {got?.ToString() ?? "null"}{(views ? " (visualizações)" : "")} {PlayCount.Short(got ?? 0)}");
				if ((got ?? -1) != expected)
				{
					throw new InvalidOperationException("leitura errada: " + text);
				}
			}
			App.Diagnose($"PLAYS checagem: {withPlays} de {total} músicas com número");
			if (total == 0 || withPlays * 2 < total)
			{
				throw new InvalidOperationException("poucas músicas com número");
			}
			App.Diagnose("PLAYS TEST PASS");
		}
		catch (Exception ex)
		{
			App.Diagnose("PLAYS TEST FAIL " + ex.GetType().Name + ": " + ex.Message);
		}
	}
}
