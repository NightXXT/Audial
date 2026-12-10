using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.App.Platform;
using YtMusic.App.Views;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Presentation.ViewModels;

namespace YtMusic.App;

/// <summary>
/// `--memory-test` (with --music-public and AUDIAL_DIAGNOSTICS): memory per scenario. Logs "MEM phase ..." (see
/// MemoryProbe) idle, after rounds of navigation (Início, busca, artista, playlist, Playlists, Ajustes, Tocando agora),
/// playing, every minute of AUDIAL_MEMTEST_MINUTES (default 30) of Automix that jumps near the end of each track so a
/// mix happens about once a minute, and navigating again at the end. "-gc" lines come after a full collection and show
/// what is really kept; "pages alive" counts pages left in memory after the frame moved on (a leak if it grows).
/// </summary>
public sealed partial class MainWindow
{
	private readonly List<(string Name, WeakReference Page)> _memoryPages = new List<(string, WeakReference)>();

	private async Task RunMemoryTestAsync()
	{
		PlayerViewModel vm = App.GetService<PlayerViewModel>();
		IPlayer player = vm.Playback.Player;
		AppSettings settings = App.GetService<AppSettings>();
		ILibraryProvider library = App.GetService<ILibraryProvider>();
		ContentFrame.Navigated += (_, e) =>
		{
			if (e.Content != null)
			{
				_memoryPages.Add((e.Content.GetType().Name, new WeakReference(e.Content)));
			}
		};
		int minutes = int.TryParse(Environment.GetEnvironmentVariable("AUDIAL_MEMTEST_MINUTES"), out int m) ? m : 30;
		try
		{
			await Task.Delay(20000);
			Measure("idle", collect: true);
			SearchResults found = await library.SearchAsync("Alok", SearchKind.Tracks, CancellationToken.None);
			SearchResults artists = await library.SearchAsync("Alok", SearchKind.Artists, CancellationToken.None);
			SearchResults lists = await library.SearchAsync("Alok", SearchKind.Playlists, CancellationToken.None);
			for (int round = 1; round <= 3; round++)
			{
				await NavigateRoundAsync(artists.Channels.FirstOrDefault(), lists.Playlists.FirstOrDefault());
				Measure($"nav{round}", collect: true);
			}
			if (base.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
			{
				presenter.Minimize();
				await Task.Delay(8000);
				Measure("minimized", collect: true);
				presenter.Restore();
				await Task.Delay(4000);
				Measure("restored", collect: true);
			}
			settings.AutomixEnabled = true;
			(player as NativeAudioPlayer)?.ApplySoundSettings();
			var queue = new List<Track>();
			foreach (string query in new[] { "Alok", "Vintage Culture", "Anitta", "Coldplay", "Jorge e Mateus", "Imagine Dragons" })
			{
				SearchResults r = await library.SearchAsync(query, SearchKind.Tracks, CancellationToken.None);
				queue.AddRange(r.Tracks.Take(8).Where(t => queue.All(q => q.Id != t.Id)));
			}
			// AUDIAL_MEMTEST_LONG: a long track (a DJ mix) put fourth in the queue, so every run goes through one
			string? longId = Environment.GetEnvironmentVariable("AUDIAL_MEMTEST_LONG");
			if (!string.IsNullOrWhiteSpace(longId))
			{
				queue.RemoveAll(t => t.Id == longId);
				queue.Insert(Math.Min(3, queue.Count), new Track(longId, "Mix longo (teste)", "Teste", null, null, null));
			}
			App.Diagnose($"MEM queue {queue.Count} tracks");
			NavigateTo("home");
			await vm.Playback.PlayQueueAsync(queue, 0);
			await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 3.0, 60);
			await Task.Delay(30000);
			Measure("playing", collect: false);
			Measure("playing", collect: true);
			DateTime end = DateTime.UtcNow.AddMinutes(minutes);
			DateTime nextMeasure = DateTime.UtcNow.AddMinutes(1);
			int minute = 0;
			string? jumped = null;
			while (DateTime.UtcNow < end)
			{
				await Task.Delay(1000);
				Track? current = vm.Playback.CurrentTrack;
				// 20 s into each track, jump to 45 s before its end, so the Automix mixes about once a minute
				if (current != null && current.Id != jumped && player.Position.TotalSeconds > 20 && player.Duration.TotalSeconds > 90)
				{
					jumped = current.Id;
					await vm.Playback.SeekAsync(player.Duration - TimeSpan.FromSeconds(45));
				}
				if (player.State == PlayerState.Paused)
				{
					App.Diagnose($"MEM player state {player.State}; resuming");
					await vm.Playback.TogglePlayPauseAsync();
				}
				if (DateTime.UtcNow >= nextMeasure)
				{
					minute++;
					nextMeasure = nextMeasure.AddMinutes(1);
					Measure($"automix{minute:00}", collect: minute % 10 == 0);
				}
			}
			await NavigateRoundAsync(artists.Channels.FirstOrDefault(), lists.Playlists.FirstOrDefault());
			Measure("nav-playing", collect: true);
			await player.PauseAsync();
			await Task.Delay(5000);
			Measure("paused-end", collect: true);
			App.Diagnose("MEMORY TEST DONE");
		}
		catch (Exception ex)
		{
			App.Diagnose("MEMORY TEST FAIL " + ex.GetType().Name + " " + ex.Message);
		}
	}

	private async Task NavigateRoundAsync(ChannelSummary? artist, PlaylistSummary? playlist)
	{
		NavigateTo("home");
		await Task.Delay(5000);
		OpenSearch("Alok");
		await Task.Delay(5000);
		if (artist != null)
		{
			ContentFrame.Navigate(typeof(ArtistPage), artist);
			await Task.Delay(5000);
		}
		if (playlist != null)
		{
			ContentFrame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Playlist, playlist.Id, playlist.Title));
			await Task.Delay(5000);
		}
		NavigateTo("playlists");
		await Task.Delay(3000);
		NavigateTo("settings");
		await Task.Delay(3000);
		NavigateTo("playing");
		await Task.Delay(3000);
		NavigateTo("home");
		await Task.Delay(4000);
	}

	private void Measure(string phase, bool collect)
	{
		if (collect)
		{
			for (int i = 0; i < 3; i++)
			{
				GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
				GC.WaitForPendingFinalizers();
			}
			object? current = ContentFrame.Content;
			var alive = _memoryPages.Where(p => p.Page.IsAlive && !ReferenceEquals(p.Page.Target, current)).GroupBy(p => p.Name).Select(g => $"{g.Key}x{g.Count()}");
			App.Diagnose($"MEM {phase}-gc {MemoryProbe.Snapshot()} | pages alive: {string.Join(",", alive)}");
		}
		else
		{
			App.Diagnose($"MEM {phase} {MemoryProbe.Snapshot()}");
		}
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
