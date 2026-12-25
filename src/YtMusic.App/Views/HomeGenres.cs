using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Models;
using YtMusic.Services.Library;

namespace YtMusic.App.Views;

/// <summary>
/// What "Em alta" shows (1.0.4). It used to be the catalog's home page, editorial picks chosen by the listener's region
/// (a "Louvor e Adoração" for everyone in Brazil). Now: the world charts, always, and for each style the person picked in
/// "O que você curte?" the YouTube Music team's playlists of that style plus its chart when there is one. Nobody picked a
/// style yet: the world and Brazil charts, which are plain rankings of what is played the most. Nothing here searches:
/// the home opens many times a day, and too many searches make YouTube refuse the person's own.
/// </summary>
internal static class HomeGenres
{
	/// <param name="Pages">what YouTube Music calls the page of the style, the best one first</param>
	/// <param name="Chart">a word that finds the style's chart among the US genre charts, when there is one</param>
	internal sealed record Genre(string Id, string Label, string[] Pages, string? Chart);

	internal static readonly Genre[] All =
	{
		new Genre("sertanejo", "Sertanejo", new[] { "Sertanejo" }, null),
		new Genre("funk", "Funk", new[] { "Funk" }, null),
		new Genre("pagode", "Pagode e samba", new[] { "Samba e pagode" }, null),
		new Genre("forro", "Forró e piseiro", new[] { "Forró" }, null),
		new Genre("mpb", "MPB", new[] { "MPB" }, null),
		new Genre("gospel", "Gospel", new[] { "Gospel" }, null),
		new Genre("pop", "Pop", new[] { "Pop" }, "música pop"),
		new Genre("rock", "Rock", new[] { "Rock" }, "de rock"),
		new Genre("metal", "Metal e hard rock", new[] { "Metal" }, "hard rock"),
		new Genre("rap", "Rap e hip-hop", new[] { "Rap e trap BR", "Hip-hop" }, "rap e hip-hop"),
		new Genre("eletronica", "Eletrônica", new[] { "Dance e eletrônico" }, "eletrônica"),
		new Genre("country", "Country", new[] { "Country" }, "country"),
		new Genre("latina", "Latina e reggaeton", new[] { "Latina" }, "latina"),
		new Genre("kpop", "K-pop", new[] { "K-Pop" }, null),
		new Genre("jazz", "Jazz e blues", new[] { "Jazz", "Blues" }, "jazz"),
	};

	private static readonly IReadOnlyList<PlaylistSummary> None = Array.Empty<PlaylistSummary>();

	/// <summary>Charts: the world and Brazil rankings, the same for everyone. Styles and albums: what the picked styles
	/// bring; without any, the albums are the ones that came out lately.</summary>
	public static async Task<(List<PlaylistSummary> Charts, List<PlaylistSummary> Styles, List<PlaylistSummary> Albums)> TrendingAsync(IReadOnlyCollection<string> picked, CancellationToken ct)
	{
		YouTubeMusicLibraryProvider music = App.GetService<YouTubeMusicLibraryProvider>();
		StyleShelf shelf = App.GetService<StyleShelf>();
		Genre[] genres = All.Where((Genre g) => picked.Contains(g.Id)).ToArray();
		Task<IReadOnlyList<PlaylistSummary>> world = Quiet(() => music.GetChartsAsync("ZZ", ct), None);
		Task<IReadOnlyList<PlaylistSummary>> brazil = Quiet(() => music.GetChartsAsync("BR", ct), None);
		Task<IReadOnlyList<PlaylistSummary>> us = genres.Any((Genre g) => g.Chart != null) ? Quiet(() => music.GetChartsAsync("US", ct), None) : Task.FromResult(None);
		Task<IReadOnlyList<PlaylistSummary>> latest = genres.Length == 0 ? Quiet(() => shelf.GetNewAlbumsAsync(ct), None) : Task.FromResult(None);
		Task<StylePage>[] styles = genres.Select((Genre g) => Quiet(() => shelf.GetAsync(g.Id, g.Pages, ct), StylePage.None)).ToArray();
		await Task.WhenAll(new Task[] { world, brazil, us, latest }.Concat(styles));
		// the big cards: the world's two charts and Brazil's top 100; the rest of Brazil's charts fill in when no style was picked
		List<PlaylistSummary> charts = world.Result.Concat(brazil.Result.Where((PlaylistSummary p) => p.Title.Contains("Top 100", StringComparison.OrdinalIgnoreCase))).Take(3).ToList();
		List<PlaylistSummary> list = genres.Length == 0 ? brazil.Result.Where((PlaylistSummary p) => charts.All((PlaylistSummary c) => c.Id != p.Id)).ToList() : new List<PlaylistSummary>();
		// one list per style (its chart first, then its official playlists), taken in turns so every style shows up
		List<Queue<PlaylistSummary>> perStyle = genres.Select((Genre g, int i) =>
		{
			Queue<PlaylistSummary> q = new Queue<PlaylistSummary>();
			if (g.Chart != null && us.Result.FirstOrDefault((PlaylistSummary p) => p.Title.Contains(g.Chart, StringComparison.OrdinalIgnoreCase)) is PlaylistSummary chart)
			{
				q.Enqueue(chart);
			}
			foreach (PlaylistSummary p in styles[i].Result.Playlists.Take(4))
			{
				q.Enqueue(p);
			}
			return q;
		}).ToList();
		while (list.Count < 14 && perStyle.Any((Queue<PlaylistSummary> q) => q.Count > 0))
		{
			foreach (Queue<PlaylistSummary> q in perStyle)
			{
				if (q.Count > 0 && list.Count < 14)
				{
					list.Add(q.Dequeue());
				}
			}
		}
		App.Diagnose($"Paradas: {string.Join(" | ", charts.Select((PlaylistSummary p) => p.Title))}");
		App.Diagnose($"Em alta: {list.Count} playlists ({(genres.Length == 0 ? "sem estilos" : string.Join(", ", genres.Select((Genre g) => g.Id)))}): {string.Join(" | ", list.Select((PlaylistSummary p) => p.Title))}");
		List<PlaylistSummary> albums = latest.Result.Concat(styles.SelectMany((Task<StylePage> s) => s.Result.Albums)).DistinctBy((PlaylistSummary p) => p.Id).ToList();
		return (charts, list.DistinctBy((PlaylistSummary p) => p.Id).Where((PlaylistSummary p) => charts.All((PlaylistSummary c) => c.Id != p.Id)).ToList(), albums);
	}

	private static async Task<T> Quiet<T>(Func<Task<T>> load, T none)
	{
		try
		{
			return await load();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException) && !(ex is OperationCanceledException))
		{
			App.Diagnose("Em alta: a list failed: " + ex.GetType().Name);
			return none;
		}
	}
}
