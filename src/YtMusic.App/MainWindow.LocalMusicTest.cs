using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using YtMusic.App.Platform;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Presentation.ViewModels;

namespace YtMusic.App;

/// <summary>
/// `--local-music-test` (with AUDIAL_DIAGNOSTICS and AUDIAL_LOCAL_TEST_DIR, a folder of test files): adds the folder to
/// "Músicas do PC", checks the tags and covers read, searches, plays every file through the audio engine (pause, seek,
/// next, repeat one, shuffle, Automix, EQ and spatial sound on), watches a file appear and go, opens the mini player
/// and saves prints to AUDIAL_SHOTS_DIR when set. Logs "LOCAL TEST PASS" or "LOCAL TEST FAIL".
/// </summary>
public sealed partial class MainWindow
{
	private async Task RunLocalMusicTestAsync(string folder)
	{
		await Started;
		PlaybackCoordinator pc = App.GetService<PlaybackCoordinator>();
		IPlayer player = pc.Player;
		AppSettings settings = App.GetService<AppSettings>();
		ILocalMusicLibrary library = App.GetService<ILocalMusicLibrary>();
		string? shots = Environment.GetEnvironmentVariable("AUDIAL_SHOTS_DIR");
		try
		{
			// 0. with no folder picked (a fresh data folder) the system's Music folder is listed; the test swaps it for its own
			App.Diagnose($"LOCAL TEST default folders: {library.UsesDefaultFolders} [{string.Join(" | ", library.Folders)}]");
			if (library.Folders.Count > 0)
			{
				Check(library.UsesDefaultFolders && library.Folders.SequenceEqual(YtMusic.Services.Library.LocalMusicLibrary.DefaultFolders(), StringComparer.OrdinalIgnoreCase), "a fresh library lists the Music folder");
			}
			foreach (string old in library.Folders.ToArray())
			{
				library.RemoveFolder(old);
			}
			Check(library.Folders.Count == 0, "taking the default folder out leaves no folder (and it stays out)");

			// 1. the folder is read
			library.AddFolder(folder);
			Check(library.Folders.Count == 1 && !library.UsesDefaultFolders, "only the picked folder is listed");
			App.Diagnose("LOCAL TEST picked folder: " + string.Join(" | ", library.Folders));
			NavigateTo("pc");
			await UntilAsync(() => !library.IsScanning && library.Tracks.Count >= 5, 60);
			await Task.Delay(1500);
			Track[] tracks = library.Tracks.ToArray();
			App.Diagnose($"LOCAL TEST library: {tracks.Length} tracks: " + string.Join(" | ", tracks.Select(t => $"{t.Title} / {t.Artist} / {t.Album} / {t.Duration?.TotalSeconds:0} s / cover {(t.ArtworkUrl != null ? "yes" : "no")}")));
			Check(tracks.Length == 5, "expected 5 audio files (the .txt is not one), got " + tracks.Length);
			Check(tracks.All(t => t.IsLocal), "every id is local:");
			Check(tracks[0].Title == "Canção Número Um" && tracks[0].Artist == "Banda Teste" && tracks[0].Album == "Álbum Um", "mp3 tags (and the album order) read");
			Check(tracks[1].Title == "Segunda Canção" && tracks[2].Title == "Terceira Canção", "flac and m4a tags, in track order");
			Check(tracks.Take(3).All(t => t.ArtworkUrl != null && UiHelpers.IsLocalCover(new Uri(t.ArtworkUrl))), "embedded covers saved to local-covers");
			Check(tracks.Take(3).Select(t => t.ArtworkUrl).Distinct().Count() == 1, "one cover file for the album");
			Track? ogg = tracks.FirstOrDefault(t => t.Title == "Ogg do Zé");
			Check(ogg != null && ogg.ArtworkUrl != null, "ogg tags and the folder's cover.jpg");
			Track? wav = tracks.FirstOrDefault(t => t.Title == "wav sem tag");
			Check(wav != null && wav.Artist == "Artista desconhecido", "wav without tags uses the file name");
			Check(tracks.All(t => t.Duration is TimeSpan d && Math.Abs(d.TotalSeconds - 45) < 1.5), "durations from the files");
			Check(tracks.All(t => !t.Id.Contains(folder, StringComparison.OrdinalIgnoreCase) && !(t.ArtworkUrl ?? "").Contains("Músicas", StringComparison.OrdinalIgnoreCase)), "ids and covers carry no path of the music folder");
			App.Diagnose("LOCAL TEST library OK");
			await ShotAsync(shots, "local-biblioteca");

			// 2. search (accents and case ignored)
			Check(library.Search("cancao", 10).Count == 3, "search 'cancao' finds the 3 songs");
			Check(library.Search("ZE ogg", 10).FirstOrDefault()?.Title == "Ogg do Zé", "search 'ZE ogg'");
			Check(library.Search("banda segunda", 10).Count == 1, "search across artist and title");
			SearchViewModel search = App.GetService<SearchViewModel>();
			search.Query = "canção";
			await search.SearchCommand.ExecuteAsync(null);
			Check(search.Tracks.Take(3).All(t => t.IsLocal), "the search page shows the local songs first");
			App.Diagnose($"LOCAL TEST search OK ({search.Tracks.Count} results, {search.Tracks.Count(t => t.IsLocal)} local)");
			OpenSearch("canção");
			await Task.Delay(2500);
			await ShotAsync(shots, "local-busca");
			NavigateTo("pc");

			// 3. every format plays through the engine, with pause, seek and next
			settings.AutomixEnabled = false;
			(player as NativeAudioPlayer)?.ApplySoundSettings();
			pc.Repeat = RepeatMode.Off;
			pc.Shuffle = false;
			await pc.PlayQueueAsync(tracks, 0);
			for (int i = 0; i < tracks.Length; i++)
			{
				await UntilAsync(() => pc.CurrentTrack?.Id == tracks[i].Id && player.State == PlayerState.Playing && player.Position.TotalSeconds > 2.0, 20);
				Check(pc.CurrentTrack!.ArtworkUrl == tracks[i].ArtworkUrl && pc.CurrentTrack.Id == tracks[i].Id, "no catalog lookup replaced the local track");
				App.Diagnose($"LOCAL TEST plays {Path.GetExtension(library.PathOf(tracks[i].Id))} OK ({player.Position.TotalSeconds:0.0} s of {player.Duration.TotalSeconds:0.0} s)");
				if (i == 0)
				{
					await pc.TogglePlayPauseAsync();
					await UntilAsync(() => player.State == PlayerState.Paused, 10);
					TimeSpan paused = player.Position;
					await Task.Delay(1500);
					Check(Math.Abs((player.Position - paused).TotalSeconds) < 0.7, "pause stops");
					await pc.SeekAsync(TimeSpan.FromSeconds(30));
					await pc.TogglePlayPauseAsync();
					await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 31, 10);
					App.Diagnose("LOCAL TEST pause, seek and resume OK");
					await ShotAsync(shots, "local-tocando-lista");
					NavigateTo("playing");
					await Task.Delay(2000);
					await ShotAsync(shots, "local-tocando-agora");
					NavigateTo("pc");
				}
				if (i < tracks.Length - 1)
				{
					await pc.NextAsync();
				}
			}
			// the end of a local-only queue stops (nothing is asked online to continue it)
			await pc.SeekAsync(TimeSpan.FromSeconds(41));
			await UntilAsync(() => player.State != PlayerState.Playing || pc.CurrentTrack?.Id != tracks[^1].Id, 20);
			await Task.Delay(1500);
			Check(pc.Queue.Items.All(t => t.IsLocal), "no suggestion was added after the local queue: " + string.Join(",", pc.Queue.Items.Where(t => !t.IsLocal).Select(t => t.Id)));
			App.Diagnose($"LOCAL TEST end of queue OK (state {player.State}, {pc.Queue.Items.Count} in queue)");

			// 4. repeat one
			await pc.PlayQueueAsync(tracks, 1);
			await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 1.0, 20);
			pc.Repeat = RepeatMode.One;
			await pc.SeekAsync(TimeSpan.FromSeconds(41));
			await UntilAsync(() => player.Position.TotalSeconds > 43, 15);
			await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 0.5 && player.Position.TotalSeconds < 10, 30);
			Check(pc.CurrentTrack?.Id == tracks[1].Id, "repeat one played the same file again");
			pc.Repeat = RepeatMode.Off;
			App.Diagnose("LOCAL TEST repeat one OK");

			// 5. shuffle
			pc.Shuffle = true;
			await Task.Delay(500);
			Check(pc.Queue.Items.Count == tracks.Length && pc.Queue.Items.All(t => t.IsLocal), "shuffle keeps the 5 local files (no suggestions mixed in)");
			string shuffledNext = pc.Queue.Items[pc.Queue.CurrentIndex + 1].Id;
			await pc.NextAsync();
			await UntilAsync(() => pc.CurrentTrack?.Id == shuffledNext && player.State == PlayerState.Playing && player.Position.TotalSeconds > 1.0, 20);
			pc.Shuffle = false;
			App.Diagnose("LOCAL TEST shuffle OK");

			// 6. EQ and spatial sound on a local file
			settings.EqualizerEnabled = true;
			settings.EqualizerPreset = "bass";
			settings.EqualizerBands = new double[10] { 6, 5, 4, 2, 0, 0, 0, 1, 2, 3 };
			settings.SpatialMode = "headphones";
			(player as NativeAudioPlayer)?.ApplySoundSettings();
			await Task.Delay(3000);
			Check(player.State == PlayerState.Playing, "plays with EQ and spatial sound on");
			settings.EqualizerEnabled = false;
			settings.SpatialMode = "off";
			(player as NativeAudioPlayer)?.ApplySoundSettings();
			App.Diagnose("LOCAL TEST EQ and spatial OK");

			// 7. Automix between two local files
			settings.AutomixEnabled = true;
			(player as NativeAudioPlayer)?.ApplySoundSettings();
			await pc.PlayQueueAsync(tracks, 0);
			await UntilAsync(() => pc.CurrentTrack?.Id == tracks[0].Id && player.State == PlayerState.Playing && player.Position.TotalSeconds > 1.0, 20);
			await Task.Delay(6000);
			bool advanced = false;
			if (player is IGaplessPlayer gapless)
			{
				gapless.AdvancedToUpcoming += (_, t) => advanced = advanced || t.Id == tracks[1].Id;
			}
			await pc.SeekAsync(TimeSpan.FromSeconds(28));
			await UntilAsync(() => pc.CurrentTrack?.Id == tracks[1].Id && player.State == PlayerState.Playing, 40);
			Check(advanced, "the Automix mixed into the next file by itself");
			settings.AutomixEnabled = false;
			(player as NativeAudioPlayer)?.ApplySoundSettings();
			App.Diagnose("LOCAL TEST Automix OK");

			// 8. mini player
			ShowMiniPlayer();
			await Task.Delay(2500);
			if (_miniPlayer?.Content is UIElement mini)
			{
				await ShotAsync(shots, "local-mini", mini);
			}
			_miniPlayer?.Close();
			App.Diagnose("LOCAL TEST mini player OK");

			// 9. the folder is watched: a new file appears, then goes
			string copy = Path.Combine(folder, "nova faixa.mp3");
			File.Copy(library.PathOf(tracks[0].Id)!, copy, overwrite: true);
			await UntilAsync(() => !library.IsScanning && library.Tracks.Count == 6, 30);
			App.Diagnose("LOCAL TEST watch: new file listed");
			File.Delete(copy);
			await UntilAsync(() => !library.IsScanning && library.Tracks.Count == 5, 30);
			App.Diagnose("LOCAL TEST watch: removed file gone");

			// 10. the folder can be taken out again
			library.RemoveFolder(library.Folders.First());
			await UntilAsync(() => library.Tracks.Count == 0, 5);
			library.AddFolder(folder);
			await UntilAsync(() => !library.IsScanning && library.Tracks.Count == 5, 30);
			App.Diagnose("LOCAL TEST remove and add folder OK");

			// 11. the folder selector shows one folder at a time: the loose files and the "Ogg" folder inside the picked one
			NavigateTo("pc");
			await UntilAsync(() => ContentFrame.Content is Views.TrackListPage { FolderFilterPlaces: 2 }, 10);
			Check(ContentFrame.Content is Views.TrackListPage { FolderFilterPlaces: 2 }, "the selector offers the loose files and the Ogg folder");
			Views.TrackListPage list = (Views.TrackListPage)ContentFrame.Content;
			list.PickFolderFilter("Ogg");
			await UntilAsync(() => list.ViewModel.Tracks.Count == 1, 5);
			Check(list.ViewModel.Tracks.Count == 1 && list.ViewModel.Tracks[0].Title == "Ogg do Zé", "the Ogg folder shows only its song");
			await Task.Delay(800);
			await ShotAsync(shots, "local-pasta-ogg");
			list.PickFolderFilter(System.IO.Path.GetFileName(folder.TrimEnd('\\')));
			await UntilAsync(() => list.ViewModel.Tracks.Count == 4, 5);
			Check(list.ViewModel.Tracks.Count == 4 && list.ViewModel.Tracks.All(t => t.Title != "Ogg do Zé"), "the loose files show without the Ogg folder");
			list.PickFolderFilter(null);
			await UntilAsync(() => list.ViewModel.Tracks.Count == 5, 5);
			Check(list.ViewModel.Tracks.Count == 5, "all folders show every song again");
			App.Diagnose("LOCAL TEST folder selector OK");

			// 12. the settings list the picked folder too
			NavigateTo("settings");
			await UntilAsync(() => ContentFrame.Content is Views.SettingsPage { ComputerFolderRows: 1 }, 10);
			App.Diagnose("LOCAL TEST settings list the folder OK");
			((Views.SettingsPage)ContentFrame.Content).ShowComputerCard();
			await Task.Delay(1200);
			await ShotAsync(shots, "local-configuracoes");

			await player.PauseAsync();
			App.Diagnose("LOCAL TEST PASS");
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			try
			{
				await player.PauseAsync();
			}
			catch (Exception)
			{
			}
			App.Diagnose("LOCAL TEST FAIL " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace?.Replace(Environment.NewLine, " / "));
		}
	}

	private static void Check(bool ok, string what)
	{
		if (!ok)
		{
			throw new InvalidOperationException(what);
		}
	}

	private async Task ShotAsync(string? folder, string name, UIElement? element = null)
	{
		if (string.IsNullOrWhiteSpace(folder))
		{
			return;
		}
		try
		{
			Directory.CreateDirectory(folder);
			await SaveShotAsync(Path.Combine(folder, name + ".png"), element);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("LOCAL TEST shot failed: " + ex.Message);
		}
	}
}
