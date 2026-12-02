using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using YtMusic.App.Platform;
using YtMusic.App.Views;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Presentation.ViewModels;
using YtMusic.Services.Library;
using YtMusic.Services.Settings;

namespace YtMusic.App;

/// <summary>
/// `--playlist-test` (with --music-public and AUDIAL_DIAGNOSTICS): builds, edits and re-reads one of Audial's
/// playlists, fetches a song's lyrics, and opens the pages one by one, logging "SHOT name" when each is on
/// screen so a script can capture the window. Ends with "PLAYLIST TEST PASS" or "PLAYLIST TEST FAIL".
/// </summary>
public sealed partial class MainWindow
{
	/// <summary>`--clip-test`: plays music videos and logs which version actually plays and whether its lyrics are timed.</summary>
	private async Task RunClipTestAsync()
	{
		try
		{
			YouTubeMusicLibraryProvider music = App.GetService<YouTubeMusicLibraryProvider>();
			PlaybackCoordinator playback = App.GetService<PlaybackCoordinator>();
			List<Track> clips = new List<Track>();
			foreach (string id in new string[3] { "VCLxJd1d84s", "PWgvGjAhvIw", "MrTz5xjmso4" })
			{
				Track? t = await music.GetTrackAsync(id, CancellationToken.None);
				if ((object?)t != null)
				{
					clips.Add(t);
				}
			}
			NavigateTo("playing");
			await Task.Delay(1000);
			(ContentFrame.Content as NowPlayingPage)?.ShowTab("lyrics");
			for (int i = 0; i < clips.Count; i++)
			{
				if (i == 0)
				{
					await playback.PlayQueueAsync(clips, 0);
				}
				else
				{
					await playback.NextAsync();
				}
				await Task.Delay(9000);
				Track? now = playback.CurrentTrack;
				Lyrics? timed = (now == null) ? null : await App.GetService<LrcLibClient>().GetLyricsAsync(now, CancellationToken.None);
				App.Diagnose($"CLIP {clips[i].Id} '{clips[i].Title}' ({clips[i].Duration}) -> playing {now?.Id} '{now?.Title}' by {now?.Artist} ({now?.Duration}); lyrics: {(timed == null ? "none" : (timed.IsSynced ? timed.Lines!.Count + " timed lines" : "plain"))}");
				App.Diagnose("SHOT clip" + i);
				await Task.Delay(800);
			}
			App.Diagnose("PLAYLIST TEST PASS");
		}
		catch (Exception ex)
		{
			App.Diagnose("PLAYLIST TEST FAIL " + ex.Message);
		}
	}

	private async Task RunPlaylistTestAsync(string query)
	{
		void Check(bool ok, string what)
		{
			App.Diagnose((ok ? "PLAYLIST CHECK ok " : "PLAYLIST CHECK FAILED ") + what);
			if (!ok)
			{
				throw new InvalidOperationException(what);
			}
		}
		try
		{
			ILocalPlaylists store = App.GetService<ILocalPlaylists>();
			Track[] found = (await App.GetService<ILibraryProvider>().SearchAsync(query, SearchKind.Tracks, CancellationToken.None)).Tracks.Take(6).ToArray();
			Check(found.Length >= 5, $"busca trouxe {found.Length} músicas");
			LocalPlaylist p = store.Create("  Teste   do Audial ", found.Take(3));
			Check(p.Title == "Teste do Audial" && p.Tracks.Count == 3, "criar com 3 músicas e nome limpo");
			int added = store.Add(p.Id, new Track[3] { found[2], found[3], found[4] });
			Check(added == 2 && store.Get(p.Id)!.Tracks.Count == 5, "adicionar ignora repetida (" + added + ")");
			string[] reversed = store.Get(p.Id)!.Tracks.Select((Track t) => t.Id).Reverse().ToArray();
			store.Reorder(p.Id, reversed);
			Check(store.Get(p.Id)!.Tracks.Select((Track t) => t.Id).SequenceEqual(reversed), "reordenar");
			store.Remove(p.Id, found[0].Id);
			Check(store.Get(p.Id)!.Tracks.All((Track t) => t.Id != found[0].Id) && store.Get(p.Id)!.Tracks.Count == 4, "remover");
			store.Rename(p.Id, "Minha playlist de teste");
			LocalPlaylist second = store.Create("Para apagar", new Track[1] { found[5] });
			store.Delete(second.Id);
			Check(store.Get(second.Id) == null, "apagar");
			LocalPlaylist? reread = new LocalPlaylistStore().Get(p.Id);
			Check((object?)reread != null && reread.Title == "Minha playlist de teste" && reread.Tracks.Select((Track t) => t.Id).SequenceEqual(store.Get(p.Id)!.Tracks.Select((Track t) => t.Id)), "salvo no disco e relido igual");
			Lyrics? lyrics = await App.GetService<YouTubeMusicLibraryProvider>().GetLyricsAsync(found[0].Id, CancellationToken.None);
			App.Diagnose($"PLAYLIST lyrics for '{found[0].Title}': {(lyrics == null ? "none" : $"{lyrics.Text.Length} chars, source '{lyrics.Source}', first line '{lyrics.Text.Split('\n')[0]}'")}");
			Check((object?)lyrics != null && lyrics.Text.Length > 100, "letra encontrada");

			NavigateTo("playlists");
			await Task.Delay(3500);
			App.Diagnose("SHOT playlists");
			await Task.Delay(1500);
			ContentFrame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Local, p.Id, p.Title));
			await Task.Delay(3500);
			App.Diagnose("SHOT playlist");
			await Task.Delay(1500);
			if (ContentFrame.Content is FrameworkElement page)
			{
				PlaylistMenu.ShowForTrack(page, store.Get(p.Id)!.Tracks[0], new Windows.Foundation.Point(700, 420));
				await Task.Delay(1200);
				App.Diagnose("SHOT menu");
				await Task.Delay(1500);
			}
			// play the first song LRCLIB has timed lyrics for, so the lit line can be seen moving
			IReadOnlyList<Track> list = store.Get(p.Id)!.Tracks;
			int start = 0;
			for (int i = 0; i < list.Count; i++)
			{
				Lyrics? timed = await App.GetService<LrcLibClient>().GetLyricsAsync(list[i], CancellationToken.None);
				App.Diagnose($"PLAYLIST LRCLIB for '{list[i].Title}' ({list[i].Duration}): {(timed == null ? "none" : $"{(timed.IsSynced ? timed.Lines!.Count + " timed lines" : "plain")}, source '{timed.Source}'")}");
				if (timed?.IsSynced ?? false)
				{
					start = i;
					break;
				}
			}
			await App.GetService<PlaybackCoordinator>().PlayQueueAsync(list, start);
			NavigateTo("playing");
			await Task.Delay(1500);
			(ContentFrame.Content as NowPlayingPage)?.ShowTab("lyrics");
			await Task.Delay(9000);
			App.Diagnose("SHOT lyrics");
			await Task.Delay(500);
			App.Diagnose("SHOT lyrics2");
			await Task.Delay(500);
			App.Diagnose("SHOT lyrics3");
			await Task.Delay(1500);
			App.Diagnose("PLAYLIST TEST PASS");
		}
		catch (Exception ex)
		{
			App.Diagnose("PLAYLIST TEST FAIL " + ex.Message);
		}
	}
}
