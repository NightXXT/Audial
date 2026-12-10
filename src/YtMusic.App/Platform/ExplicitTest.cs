using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Services.Library;

namespace YtMusic.App.Platform;

/// <summary>
/// --explicit-test (with AUDIAL_DIAGNOSTICS and --music-public; searches in AUDIAL_EXPLICIT_QUERY split by ';'): the
/// same search answer is read as before (every row, no badge) and as now (the explicit version kept where a song has
/// both). Logs each pair, and passes when a song whose clean version came first now shows the explicit one in its
/// place, the app's own search keeps no clean twin, the setting off keeps the clean one, and the explicit version
/// plays. Ends with "EXPLICIT TEST PASS" or "EXPLICIT TEST FAIL".
/// </summary>
internal static class ExplicitTest
{
	public static async Task RunAsync(string queries)
	{
		PlaybackCoordinator pc = App.GetService<PlaybackCoordinator>();
		ILibraryProvider library = App.GetService<ILibraryProvider>();
		using HttpClient http = new HttpClient();
		try
		{
			Track? example = null;
			Track? exampleClean = null;
			int pairs = 0;
			foreach (string query in queries.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
			{
				// the order of the answer changes from one call to the next: a few tries to catch the clean one first
				for (int attempt = 1; attempt <= 4; attempt++)
				{
					IReadOnlyList<Track> before = await RawSearchAsync(http, query);
					IReadOnlyList<Track> now = ExplicitVersions.Pick(before);
					bool cleanFirst = false;
					foreach (var pair in before.Select((Track t, int i) => (t, i)).GroupBy(x => ExplicitVersions.Key(x.t.Title, x.t.Artist)).Where(g => g.Any(x => x.t.IsExplicit) && g.Any(x => !x.t.IsExplicit)))
					{
						(Track clean, int ci) = pair.First(x => !x.t.IsExplicit);
						(Track expl, int ei) = pair.First(x => x.t.IsExplicit);
						if (clean.Duration.HasValue && expl.Duration.HasValue && Math.Abs((clean.Duration.Value - expl.Duration.Value).TotalSeconds) > 10)
						{
							continue;
						}
						pairs++;
						int shown = now.ToList().FindIndex(t => t.Id == expl.Id);
						bool cleanGone = now.All(t => t.Id != clean.Id);
						App.Diagnose($"EXPLICIT par ({query}, tentativa {attempt}): {clean.Artist} – {clean.Title} | antes: sem censura #{ci + 1} [{clean.Id}], explícita #{ei + 1} [{expl.Id}] | agora: explícita #{shown + 1}, sem censura fora={cleanGone}");
						if (shown != Math.Min(ci, ei) || !cleanGone)
						{
							throw new InvalidOperationException("a explícita não ficou no lugar da primeira: " + clean.Title);
						}
						if (ci < ei && example == null)
						{
							example = expl;
							exampleClean = clean;
							cleanFirst = true;
						}
					}
					SearchResults app = await library.SearchAsync(query, SearchKind.Tracks, CancellationToken.None);
					string[] twins = app.Tracks.Where(t => !t.IsExplicit && app.Tracks.Any(o => o.IsExplicit && ExplicitVersions.Key(o.Title, o.Artist) == ExplicitVersions.Key(t.Title, t.Artist) && (o.Duration == null || t.Duration == null || Math.Abs((o.Duration.Value - t.Duration.Value).TotalSeconds) <= 10))).Select(t => t.Title).ToArray();
					App.Diagnose($"EXPLICIT busca do app ({query}): {app.Tracks.Count} faixas, {app.Tracks.Count(t => t.IsExplicit)} com selo E, sem censura com gêmea explícita: {twins.Length}");
					if (twins.Length > 0)
					{
						throw new InvalidOperationException("a busca do app manteve a versão sem censura: " + string.Join(", ", twins));
					}
					if (cleanFirst)
					{
						break;
					}
				}
			}
			if (example == null || exampleClean == null)
			{
				throw new InvalidOperationException($"nenhuma música com a versão sem censura na frente ({pairs} pares vistos)");
			}
			// the setting off: the clean one stays
			Func<bool> prefer = ExplicitVersions.Prefer;
			ExplicitVersions.Prefer = () => false;
			IReadOnlyList<Track> off = ExplicitVersions.Pick(new[] { example, exampleClean });
			ExplicitVersions.Prefer = prefer;
			App.Diagnose($"EXPLICIT opção desligada: fica [{off[0].Id}] explícita={off[0].IsExplicit}");
			if (off.Count != 1 || off[0].Id != exampleClean.Id)
			{
				throw new InvalidOperationException("com a opção desligada a sem censura não ficou");
			}
			// the explicit version plays (not the clean one, not a video in its place)
			await pc.PlayQueueAsync(new[] { example }, 0);
			await UntilAsync(() => pc.Player.State == PlayerState.Playing && pc.Player.Position.TotalSeconds > 3.0, 60);
			App.Diagnose($"EXPLICIT tocando: {pc.CurrentTrack?.Artist} – {pc.CurrentTrack?.Title} [{pc.CurrentTrack?.Id}] explícita={pc.CurrentTrack?.IsExplicit} em {pc.Player.Position.TotalSeconds:0.0} s");
			if (pc.CurrentTrack?.Id != example.Id)
			{
				throw new InvalidOperationException("tocou outra versão: " + pc.CurrentTrack?.Id);
			}
			await pc.Player.PauseAsync();
			App.Diagnose($"EXPLICIT exemplo: {example.Artist} – {example.Title}: antes a sem censura [{exampleClean.Id}] vinha primeiro, agora aparece e toca a explícita [{example.Id}]");
			App.Diagnose("EXPLICIT TEST PASS");
		}
		catch (Exception ex)
		{
			try
			{
				await pc.Player.PauseAsync();
			}
			catch (Exception)
			{
			}
			App.Diagnose("EXPLICIT TEST FAIL " + ex.GetType().Name + ": " + ex.Message);
		}
	}

	/// <summary>The catalog's answer read as before this change: every row, in its order, nothing merged.</summary>
	private static async Task<IReadOnlyList<Track>> RawSearchAsync(HttpClient http, string query)
	{
		var body = new Dictionary<string, object>
		{
			["query"] = query,
			["params"] = "EgWKAQIIAWoMEA4QChADEAQQCRAF",
			["context"] = new { client = new { clientName = "WEB_REMIX", clientVersion = "1." + DateTime.UtcNow.ToString("yyyyMMdd") + ".01.00", hl = "pt", gl = "BR" }, user = new { } }
		};
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "https://music.youtube.com/youtubei/v1/search?alt=json");
		request.Headers.Referrer = new Uri("https://music.youtube.com/");
		request.Headers.TryAddWithoutValidation("Origin", "https://music.youtube.com");
		request.Headers.UserAgent.ParseAdd("AudialDesktop/0.4");
		request.Content = JsonContent.Create(body);
		using HttpResponseMessage response = await http.SendAsync(request);
		response.EnsureSuccessStatusCode();
		using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
		return YouTubeMusicLibraryProvider.ParseTracks(doc.RootElement);
	}

	private static async Task UntilAsync(Func<bool> condition, double seconds)
	{
		DateTime deadline = DateTime.UtcNow.AddSeconds(seconds);
		while (!condition())
		{
			if (DateTime.UtcNow > deadline)
			{
				throw new TimeoutException();
			}
			await Task.Delay(250);
		}
	}
}
