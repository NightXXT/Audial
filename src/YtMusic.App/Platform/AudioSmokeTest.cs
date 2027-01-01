using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Presentation.ViewModels;

namespace YtMusic.App.Platform;

internal static class AudioSmokeTest
{
	public static async Task RunAsync()
	{
		PlayerViewModel vm = App.GetService<PlayerViewModel>();
		IPlayer player = vm.Playback.Player;
		try
		{
			Track[] tracks = (await App.GetService<ILibraryProvider>().SearchAsync("Alok", SearchKind.Tracks, CancellationToken.None)).Tracks.Take(2).ToArray();
			if (tracks.Length != 2)
			{
				throw new InvalidOperationException("Catalog returned fewer than two tracks");
			}
			App.Diagnose($"AUDIO TEST tracks: {tracks[0].Id} -> {tracks[1].Id}");
			await vm.Playback.PlayQueueAsync(tracks, 0);
			await UntilAsync(() => player.Position.TotalSeconds > 4.0 && player.State == PlayerState.Playing);
			App.Diagnose($"AUDIO TEST initial play OK position={player.Position.TotalSeconds:F1}");
			await vm.PlayPauseCommand.ExecuteAsync(null);
			await UntilAsync(() => player.State == PlayerState.Paused);
			await Task.Delay(800);
			TimeSpan paused = player.Position;
			await Task.Delay(1500);
			if (Math.Abs((player.Position - paused).TotalSeconds) > 0.7)
			{
				throw new InvalidOperationException("Pause did not stop progress");
			}
			App.Diagnose("AUDIO TEST pause command OK");
			await vm.Playback.SeekAsync(TimeSpan.FromSeconds(30.0));
			await vm.PlayPauseCommand.ExecuteAsync(null);
			await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 32.0);
			App.Diagnose($"AUDIO TEST resume and seek OK position={player.Position.TotalSeconds:F1}");
			await vm.NextCommand.ExecuteAsync(null);
			await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 3.0);
			if (vm.Playback.CurrentTrack?.Id != tracks[1].Id)
			{
				throw new InvalidOperationException("Next did not change track");
			}
			App.Diagnose($"AUDIO TEST next command OK position={player.Position.TotalSeconds:F1}");
			await vm.PlayPauseCommand.ExecuteAsync(null);
			App.Diagnose("AUDIO TEST PASS");
		}
		catch (Exception ex)
		{
			await player.PauseAsync();
			App.Diagnose("AUDIO TEST FAIL " + ex.GetType().Name);
		}
	}

	/// <summary>
	/// --net-test (with AUDIAL_DIAGNOSTICS and --music-public; the bad network is a proxy in HTTPS_PROXY): plays one
	/// track for 70 s and logs, each second, where the music is. "NET TEST PASS first=… silent=…" at the end.
	/// </summary>
	public static async Task RunNetAsync(string query)
	{
		PlayerViewModel vm = App.GetService<PlayerViewModel>();
		IPlayer player = vm.Playback.Player;
		try
		{
			var clock = System.Diagnostics.Stopwatch.StartNew();
			Track[] tracks = (await App.GetService<ILibraryProvider>().SearchAsync(query, SearchKind.Tracks, CancellationToken.None)).Tracks.Take(3).ToArray();
			App.Diagnose($"NET TEST search took {clock.Elapsed.TotalSeconds:0.0} s, {tracks.Length} songs");
			clock.Restart();
			_ = vm.Playback.PlayQueueAsync(tracks, 0);
			double first = -1, silent = 0, last = 0;
			for (int i = 0; i < 700; i++)
			{
				await Task.Delay(100);
				double now = player.Position.TotalSeconds;
				if (first < 0 && now > 0.05 && player.State == PlayerState.Playing)
				{
					first = clock.Elapsed.TotalSeconds;
				}
				else if (first >= 0 && Math.Abs(now - last) < 0.01)
				{
					silent += 0.1;
				}
				last = now;
				if (i % 50 == 0)
				{
					App.Diagnose($"NET TEST {clock.Elapsed.TotalSeconds:0} s: {vm.Playback.CurrentTrack?.Id} {player.State} at {now:0.0} s, silent {silent:0.0} s");
				}
			}
			App.Diagnose($"NET TEST PASS first={first:0.0} s silent={silent:0.0} s of {clock.Elapsed.TotalSeconds - first:0} s");
		}
		catch (Exception ex)
		{
			App.Diagnose("NET TEST FAIL " + ex.GetType().Name + ": " + ex.Message);
		}
	}

	/// <summary>
	/// --perf-test (with AUDIAL_DIAGNOSTICS and --music-public): plays one track and measures the app's own CPU and
	/// memory over 30 s in each phase: playing on the home page, playing on Tocando agora, paused, and playing while
	/// minimized. Logs "PERF phase cpu=X% (of all cores) core=Y% private=Z MB".
	/// </summary>
	public static async Task RunPerfAsync(string query, Action<string> navigate, Action<bool> minimize)
	{
		PlayerViewModel vm = App.GetService<PlayerViewModel>();
		IPlayer player = vm.Playback.Player;
		try
		{
			Track[] tracks = (await App.GetService<ILibraryProvider>().SearchAsync(query, SearchKind.Tracks, CancellationToken.None)).Tracks.Take(3).ToArray();
			await vm.Playback.PlayQueueAsync(tracks, 0);
			await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 3.0);
			await Task.Delay(10000);
			await MeasureAsync("playing-home");
			navigate("playing");
			await Task.Delay(3000);
			await MeasureAsync("playing-nowplaying");
			navigate("home");
			await vm.Playback.TogglePlayPauseAsync();
			await Task.Delay(3000);
			await MeasureAsync("paused");
			await vm.Playback.TogglePlayPauseAsync();
			minimize(true);
			await Task.Delay(3000);
			await MeasureAsync("playing-minimized");
			minimize(false);
			await player.PauseAsync();
			App.Diagnose("PERF TEST PASS");
		}
		catch (Exception ex)
		{
			await player.PauseAsync();
			App.Diagnose("PERF TEST FAIL " + ex.GetType().Name + " " + ex.Message);
		}
	}

	/// <summary>
	/// --shuffle-repeat-test (with AUDIAL_DIAGNOSTICS and --music-public): shuffle keeps the current track and restores
	/// the order; repeat one replays the track with and without the Automix (never mixing into another); repeat queue
	/// goes from the last track back to the first; with shuffle and Automix the mix goes into the shuffled next track.
	/// </summary>
	public static async Task RunShuffleRepeatAsync(string query)
	{
		PlayerViewModel vm = App.GetService<PlayerViewModel>();
		YtMusic.Core.Playback.PlaybackCoordinator pc = vm.Playback;
		IPlayer player = pc.Player;
		AppSettings settings = App.GetService<AppSettings>();
		try
		{
			Track[] tracks = (await App.GetService<ILibraryProvider>().SearchAsync(query, SearchKind.Tracks, CancellationToken.None)).Tracks.Take(6).ToArray();
			if (tracks.Length < 4)
			{
				throw new InvalidOperationException("Catalog returned fewer than four tracks");
			}
			// 1. shuffle on/off without playing to the end
			settings.AutomixEnabled = false;
			(player as NativeAudioPlayer)?.ApplySoundSettings();
			pc.Repeat = YtMusic.Core.Playback.RepeatMode.Off;
			pc.Shuffle = false;
			await pc.PlayQueueAsync(tracks, 2);
			await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 1.0);
			string current = pc.CurrentTrack!.Id;
			vm.ShuffleCommand.Execute(null);
			string shuffled = string.Join(",", pc.Queue.Items.Select(t => t.Id));
			if (pc.CurrentTrack?.Id != current || pc.Queue.CurrentIndex != 0 || pc.Queue.Items.Count != tracks.Length || player.State != PlayerState.Playing || !settings.ShuffleEnabled)
			{
				throw new InvalidOperationException("shuffle on: " + shuffled);
			}
			// the button goes off -> shuffle -> smart shuffle -> off
			vm.ShuffleCommand.Execute(null);
			vm.ShuffleCommand.Execute(null);
			if (pc.CurrentTrack?.Id != current || pc.Queue.CurrentIndex != 2 || string.Join(",", pc.Queue.Items.Select(t => t.Id)) != string.Join(",", tracks.Select(t => t.Id)))
			{
				throw new InvalidOperationException($"shuffle off did not restore the order: index {pc.Queue.CurrentIndex}, {pc.Queue.Items.Count} items, got {string.Join(",", pc.Queue.Items.Select(t => t.Id))} expected {string.Join(",", tracks.Select(t => t.Id))} current {current}");
			}
			App.Diagnose($"SHUFFLE TEST on/off OK (shuffled {shuffled})");
			// 2. repeat cycles off -> all -> one -> off and is saved
			vm.RepeatCommand.Execute(null);
			string a = settings.RepeatMode;
			vm.RepeatCommand.Execute(null);
			string b = settings.RepeatMode;
			vm.RepeatCommand.Execute(null);
			string c = settings.RepeatMode;
			if (a != "all" || b != "one" || c != "off")
			{
				throw new InvalidOperationException($"repeat cycle {a},{b},{c}");
			}
			App.Diagnose("REPEAT TEST cycle OK");
			// 3. repeat one without Automix: the end of the track plays it again
			pc.Repeat = YtMusic.Core.Playback.RepeatMode.One;
			await EndOfTrackAsync(pc, 4);
			await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds < 10 && player.Position.TotalSeconds > 0.5, 30);
			if (pc.CurrentTrack?.Id != current)
			{
				throw new InvalidOperationException("repeat one moved to " + pc.CurrentTrack?.Id);
			}
			App.Diagnose("REPEAT TEST one without Automix OK");
			// 4. repeat one with Automix: no mix into another track, the same one again
			settings.AutomixEnabled = true;
			(player as NativeAudioPlayer)?.ApplySoundSettings();
			await EndOfTrackAsync(pc, 40);
			await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds < 10 && player.Position.TotalSeconds > 0.5, 70);
			if (pc.CurrentTrack?.Id != current)
			{
				throw new InvalidOperationException("repeat one with Automix moved to " + pc.CurrentTrack?.Id);
			}
			App.Diagnose("REPEAT TEST one with Automix OK");
			// 5. repeat queue with Automix: from the last track the mix goes into the first
			pc.Repeat = YtMusic.Core.Playback.RepeatMode.All;
			await pc.PlayIndexAsync(pc.Queue.Items.Count - 1);
			await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 3.0 && player.Duration.TotalSeconds > 60);
			await Task.Delay(5000);
			string first = pc.Queue.Items[0].Id;
			await EndOfTrackAsync(pc, 40);
			await UntilAsync(() => pc.Queue.CurrentIndex == 0 && pc.CurrentTrack?.Id == first && player.State == PlayerState.Playing, 70);
			App.Diagnose("REPEAT TEST all with Automix OK (last -> first)");
			// 6. repeat queue without Automix: last track ends, the first loads
			settings.AutomixEnabled = false;
			(player as NativeAudioPlayer)?.ApplySoundSettings();
			await pc.PlayIndexAsync(pc.Queue.Items.Count - 1);
			await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 1.0);
			await EndOfTrackAsync(pc, 4);
			await UntilAsync(() => pc.Queue.CurrentIndex == 0 && player.State == PlayerState.Playing, 40);
			App.Diagnose("REPEAT TEST all without Automix OK (last -> first)");
			// 7. shuffle with Automix: the mix goes into the shuffled next track
			pc.Repeat = YtMusic.Core.Playback.RepeatMode.Off;
			settings.AutomixEnabled = true;
			(player as NativeAudioPlayer)?.ApplySoundSettings();
			pc.Shuffle = true;
			await UntilAsync(() => player.State == PlayerState.Playing && player.Duration.TotalSeconds > 60);
			await Task.Delay(5000);
			string next = pc.Queue.Items[1].Id;
			await EndOfTrackAsync(pc, 40);
			await UntilAsync(() => pc.Queue.CurrentIndex == 1 && pc.CurrentTrack?.Id == next && player.State == PlayerState.Playing, 70);
			App.Diagnose($"SHUFFLE TEST Automix into the shuffled next OK ({next})");
			pc.Shuffle = false;
			App.Diagnose("SHUFFLE REPEAT TEST PASS");
			await player.PauseAsync();
		}
		catch (Exception ex)
		{
			await player.PauseAsync();
			App.Diagnose("SHUFFLE REPEAT TEST FAIL " + ex.GetType().Name + " " + ex.Message);
		}
	}

	private static async Task EndOfTrackAsync(YtMusic.Core.Playback.PlaybackCoordinator pc, double secondsBeforeEnd)
	{
		IPlayer player = pc.Player;
		await UntilAsync(() => player.Duration.TotalSeconds > 30);
		double jump = player.Duration.TotalSeconds - secondsBeforeEnd;
		await pc.SeekAsync(TimeSpan.FromSeconds(jump));
		App.Diagnose($"SHUFFLE REPEAT TEST jumped to {jump:0.0}s of {player.Duration.TotalSeconds:0.0}s ({pc.CurrentTrack?.Id})");
		await UntilAsync(() => player.Position.TotalSeconds > jump + 2, 20);
	}

	private static async Task MeasureAsync(string phase)
	{
		using System.Diagnostics.Process self = System.Diagnostics.Process.GetCurrentProcess();
		TimeSpan cpu0 = self.TotalProcessorTime;
		var wall = System.Diagnostics.Stopwatch.StartNew();
		await Task.Delay(30000);
		self.Refresh();
		double core = (self.TotalProcessorTime - cpu0).TotalMilliseconds / wall.Elapsed.TotalMilliseconds * 100.0;
		App.Diagnose($"PERF {phase} cpu={core / Environment.ProcessorCount:0.00}% core={core:0.0}% private={self.PrivateMemorySize64 / 1048576.0:0} MB workingset={self.WorkingSet64 / 1048576.0:0} MB gcheap={GC.GetTotalMemory(false) / 1048576.0:0} MB");
	}

	private static async Task UntilAsync(Func<bool> condition, double seconds = 40.0)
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

	/// <summary>
	/// --automix-test (with AUDIAL_DIAGNOSTICS and --music-public): two tracks with Automix on; jumps to 45 s before
	/// the end of the first and checks that the player mixes into the second by itself, without ever loading,
	/// stopping or raising "track ended". Pair it with AUDIAL_RECORD to listen to (or measure) the transition.
	/// </summary>
	/// <summary>
	/// The user's report: pause, then switch the equalizer on and off, and a loud buzz starts. Does exactly that through
	/// the same view models the player bar uses, while the engine logs what it sends to the sound card.
	/// </summary>
	public static async Task RunPauseEqualizerAsync(string query)
	{
		PlayerViewModel vm = App.GetService<PlayerViewModel>();
		IPlayer player = vm.Playback.Player;
		SettingsViewModel sound = App.GetService<SettingsViewModel>();
		try
		{
			Track[] tracks = (await App.GetService<ILibraryProvider>().SearchAsync(query, SearchKind.Tracks, CancellationToken.None)).Tracks.Take(1).ToArray();
			App.Diagnose($"PAUSE EQ TEST track: {tracks[0].Id} \"{tracks[0].Title}\"");
			await vm.Playback.PlayQueueAsync(tracks, 0);
			await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 8.0);
			App.Diagnose("PAUSE EQ TEST pause");
			await vm.Playback.TogglePlayPauseAsync();
			await Task.Delay(1500);
			for (int k = 0; k < 4; k++)
			{
				sound.EqualizerEnabled = !sound.EqualizerEnabled;
				App.Diagnose($"PAUSE EQ TEST equalizer {(sound.EqualizerEnabled ? "on" : "off")} (paused)");
				await Task.Delay(2500);
			}
			App.Diagnose("PAUSE EQ TEST resume");
			await vm.Playback.TogglePlayPauseAsync();
			await Task.Delay(4000);
			for (int k = 0; k < 2; k++)
			{
				sound.EqualizerEnabled = !sound.EqualizerEnabled;
				App.Diagnose($"PAUSE EQ TEST equalizer {(sound.EqualizerEnabled ? "on" : "off")} (playing)");
				await Task.Delay(2500);
			}
			App.Diagnose("PAUSE EQ TEST PASS");
			await vm.Playback.TogglePlayPauseAsync();
		}
		catch (Exception ex)
		{
			App.Diagnose("PAUSE EQ TEST FAIL " + ex.GetType().Name + " " + ex.Message);
		}
	}

	public static async Task RunAutomixAsync(string query)
	{
		PlayerViewModel vm = App.GetService<PlayerViewModel>();
		IPlayer player = vm.Playback.Player;
		AppSettings settings = App.GetService<AppSettings>();
		var states = new System.Collections.Generic.List<string>();
		bool ended = false;
		EventHandler<PlayerState> onState = (_, s) => states.Add(s.ToString());
		EventHandler onEnded = (_, _) => ended = true;
		try
		{
			settings.AutomixEnabled = true;
			(player as NativeAudioPlayer)?.ApplySoundSettings();
			Track[] tracks = (await App.GetService<ILibraryProvider>().SearchAsync(query, SearchKind.Tracks, CancellationToken.None)).Tracks.Take(2).ToArray();
			if (tracks.Length != 2)
			{
				throw new InvalidOperationException("Catalog returned fewer than two tracks");
			}
			App.Diagnose($"AUTOMIX TEST tracks: {tracks[0].Id} \"{tracks[0].Title}\" -> {tracks[1].Id} \"{tracks[1].Title}\"");
			await vm.Playback.PlayQueueAsync(tracks, 0);
			await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 3.0 && player.Duration.TotalSeconds > 60);
			// give the analysis of both tracks a moment, then jump close to the end
			await Task.Delay(6000);
			double jump = player.Duration.TotalSeconds - 45;
			await vm.Playback.SeekAsync(TimeSpan.FromSeconds(jump));
			App.Diagnose($"AUTOMIX TEST jumped to {jump:0.0}s of {player.Duration.TotalSeconds:0.0}s");
			player.StateChanged += onState;
			player.TrackEnded += onEnded;
			await UntilAsync(() => vm.Playback.CurrentTrack?.Id == tracks[1].Id, 60);
			App.Diagnose($"AUTOMIX TEST switched at position {player.Position.TotalSeconds:0.0}s of the new track");
			await Task.Delay(20000);
			bool playing = player.State == PlayerState.Playing && player.Position.TotalSeconds > 15;
			if (!playing || ended || states.Count > 0)
			{
				throw new InvalidOperationException($"playing={playing} ended={ended} states=[{string.Join(",", states)}]");
			}
			App.Diagnose($"AUTOMIX TEST PASS position={player.Position.TotalSeconds:0.0}");
			await player.PauseAsync();
		}
		catch (Exception ex)
		{
			await player.PauseAsync();
			App.Diagnose("AUTOMIX TEST FAIL " + ex.GetType().Name + " " + ex.Message);
		}
		finally
		{
			player.StateChanged -= onState;
			player.TrackEnded -= onEnded;
		}
	}
}
