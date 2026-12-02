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
/// style yet: the world and Brazil charts, which are plain rankings of what is played the most.
/// </summary>
internal static class HomeGenres
{
	/// <param name="Query">what is searched for the style's official playlists</param>
	/// <param name="Chart">a word that finds the style's chart among the US genre charts, when there is one</param>
	internal sealed record Genre(string Id, string Label, string Query, string? Chart);

	internal static readonly Genre[] All =
	{
		new Genre("sertanejo", "Sertanejo", "sertanejo", null),
		new Genre("funk", "Funk", "funk brasileiro", null),
		new Genre("pagode", "Pagode e samba", "pagode", null),
		new Genre("forro", "Forró e piseiro", "forró", null),
		new Genre("mpb", "MPB", "mpb", null),
		new Genre("gospel", "Gospel", "gospel", null),
		new Genre("pop", "Pop", "pop hits", "música pop"),
		new Genre("rock", "Rock", "rock", "de rock"),
		new Genre("metal", "Metal e hard rock", "metal", "hard rock"),
		new Genre("rap", "Rap e hip-hop", "rap", "rap e hip-hop"),
		new Genre("eletronica", "Eletrônica", "música eletrônica", "eletrônica"),
		new Genre("country", "Country", "country", "country"),
		new Genre("latina", "Latina e reggaeton", "reggaeton", "latina"),
		new Genre("kpop", "K-pop", "k-pop", null),
		new Genre("jazz", "Jazz e blues", "jazz", "jazz"),
	};

	private static readonly IReadOnlyList<PlaylistSummary> None = Array.Empty<PlaylistSummary>();

	/// <summary>Charts: the world and Brazil rankings, the same for everyone. Styles: what the picked styles bring.</summary>
	public static async Task<(List<PlaylistSummary> Charts, List<PlaylistSummary> Styles)> TrendingAsync(IReadOnlyCollection<string> picked, CancellationToken ct)
	{
		YouTubeMusicLibraryProvider music = App.GetService<YouTubeMusicLibraryProvider>();
		Genre[] genres = All.Where((Genre g) => picked.Contains(g.Id)).ToArray();
		Task<IReadOnlyList<PlaylistSummary>> world = Quiet(() => music.GetChartsAsync("ZZ", ct));
		Task<IReadOnlyList<PlaylistSummary>> brazil = Quiet(() => music.GetChartsAsync("BR", ct));
		Task<IReadOnlyList<PlaylistSummary>> us = genres.Any((Genre g) => g.Chart != null) ? Quiet(() => music.GetChartsAsync("US", ct)) : Task.FromResult(None);
		Task<IReadOnlyList<PlaylistSummary>>[] styles = genres.Select((Genre g) => Quiet(() => music.SearchFeaturedPlaylistsAsync(g.Query, ct))).ToArray();
		await Task.WhenAll(new[] { world, brazil, us }.Concat(styles));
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
			foreach (PlaylistSummary p in styles[i].Result.Take(4))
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
		return (charts, list.DistinctBy((PlaylistSummary p) => p.Id).Where((PlaylistSummary p) => charts.All((PlaylistSummary c) => c.Id != p.Id)).ToList());
	}

	private static async Task<IReadOnlyList<PlaylistSummary>> Quiet(Func<Task<IReadOnlyList<PlaylistSummary>>> load)
	{
		try
		{
			return await load();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException) && !(ex is OperationCanceledException))
		{
			App.Diagnose("Em alta: a list failed: " + ex.GetType().Name);
			return None;
		}
	}
}
