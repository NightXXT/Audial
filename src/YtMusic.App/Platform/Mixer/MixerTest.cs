using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using YtMusic.App.Platform.Audio.Dsp;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Presentation.ViewModels;

namespace YtMusic.App.Platform.Mixer;

/// <summary>
/// --mixer-test (with AUDIAL_DIAGNOSTICS, --music-public, and for safety AUDIAL_MUTE_OUTPUT=1): "Mesa de som e DJ".
/// The DJ knobs cut and boost the right bands; Modo show leaves the next track loaded and still until Play (and ignores
/// the Automix); Fade e parar pauses; the Pré-escuta opens a second engine; simulated MIDI messages learn and drive
/// Play/Próxima, the volume fader and an EQ knob. Never exclusive mode or ASIO: those would take the person's device.
/// Logs "MIXER TEST PASS" or "MIXER TEST FAIL step: why".
/// </summary>
internal static class MixerTest
{
	public static async Task RunAsync(string query)
	{
		PlayerViewModel vm = App.GetService<PlayerViewModel>();
		var pc = vm.Playback;
		IPlayer player = pc.Player;
		var native = player as NativeAudioPlayer;
		AppSettings settings = App.GetService<AppSettings>();
		DjController dj = App.GetService<DjController>();
		string step = "start";
		try
		{
			if (native == null)
			{
				throw new InvalidOperationException("not the native player");
			}

			step = "dj eq";
			Knobs();

			step = "search";
			Track[] tracks = (await App.GetService<ILibraryProvider>().SearchAsync(query, SearchKind.Tracks, CancellationToken.None)).Tracks
				.Where(t => t.Duration is { TotalSeconds: > 60 }).Take(3).ToArray();
			if (tracks.Length < 3)
			{
				throw new InvalidOperationException("fewer than three tracks");
			}

			step = "modo show";
			settings.ShowMode = true;
			settings.AutomixEnabled = true; // must be ignored in Modo show
			native.ApplySoundSettings();
			await pc.PlayQueueAsync(tracks, 0);
			await Until(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 1);
			double length = player.Duration.TotalSeconds;
			await pc.SeekAsync(TimeSpan.FromSeconds(length - 6));
			await Until(() => pc.CurrentTrack?.Id == tracks[1].Id, 30);
			await Until(() => player.State == PlayerState.Paused, 15);
			await Task.Delay(3000);
			if (player.State != PlayerState.Paused || player.Position.TotalSeconds > 0.5)
			{
				throw new InvalidOperationException($"next track not waiting: {player.State} at {player.Position.TotalSeconds:0.0}s");
			}
			DateTime go = DateTime.UtcNow;
			await pc.TogglePlayPauseAsync();
			await Until(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 0.3, 10);
			App.Diagnose($"MIXER TEST modo show OK (waited paused at 0, Play started in {(DateTime.UtcNow - go).TotalMilliseconds:0} ms)");

			step = "fade";
			settings.ShowFadeSeconds = 1;
			await Until(() => player.Position.TotalSeconds > 2, 15);
			DateTime f = DateTime.UtcNow;
			await native.FadeOutAndPauseAsync();
			double took = (DateTime.UtcNow - f).TotalSeconds;
			if (player.State != PlayerState.Paused || took < 0.9 || took > 2)
			{
				throw new InvalidOperationException($"fade: {player.State} after {took:0.00}s");
			}
			await pc.TogglePlayPauseAsync();
			await Until(() => player.State == PlayerState.Playing, 10);
			App.Diagnose($"MIXER TEST fade OK ({took:0.00}s, Play resumes)");

			step = "pré-escuta";
			using (var e = new MMDeviceEnumerator())
			{
				settings.CueDeviceId = e.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID;
			}
			settings.OutputDeviceId = null;
			string message = await native.ToggleCueAsync();
			if (!message.StartsWith("Pré-escuta:", StringComparison.Ordinal) && !message.StartsWith("Pre-listen:", StringComparison.Ordinal))
			{
				throw new InvalidOperationException("cue: " + message);
			}
			await Until(() => native.CueStatus.Track != null && native.CueStatus.Device != null, 20);
			App.Diagnose($"MIXER TEST pré-escuta OK ({native.CueStatus.Track!.Title} on {native.CueStatus.Device})");
			await native.ToggleCueAsync();

			step = "midi";
			settings.MidiMap.Clear();
			string? learned = null;
			dj.Learn(false, b => learned = b);
			dj.Handle("cc:1:50", 0, false); // a button's release: not learned
			dj.Handle("note:1:36", 127, true);
			if (learned != "note:1:36")
			{
				throw new InvalidOperationException("learn button: " + learned);
			}
			DjController.Set(settings, DjController.Command.Next, learned);
			learned = null;
			dj.Learn(true, b => learned = b);
			dj.Handle("note:1:40", 127, true); // a note can't be a fader
			dj.Handle("cc:1:7", 90, false);
			if (learned != "cc:1:7")
			{
				throw new InvalidOperationException("learn fader: " + learned);
			}
			DjController.Set(settings, DjController.Command.Volume, learned);
			DjController.Set(settings, DjController.Command.Low, "cc:1:20");
			dj.Handle("cc:1:7", 64, false);
			if (Math.Abs(vm.Volume - 64 / 127.0) > 0.01)
			{
				throw new InvalidOperationException($"volume fader: {vm.Volume:0.000}");
			}
			dj.Handle("cc:1:20", 0, false);
			if (Math.Abs(native.DjEqGains[0] - DjEq.MinDb) > 0.01)
			{
				throw new InvalidOperationException($"low knob: {native.DjEqGains[0]:0.0}");
			}
			dj.Handle("cc:1:20", 64, false);
			string before = pc.CurrentTrack!.Id;
			dj.Handle("note:1:36", 127, true);
			await Until(() => pc.CurrentTrack?.Id != before, 10);
			App.Diagnose("MIXER TEST midi OK (learn, Próxima, volume fader, grave knob)");

			await player.PauseAsync();
			App.Diagnose("MIXER TEST PASS");
		}
		catch (Exception ex)
		{
			await player.PauseAsync();
			App.Diagnose($"MIXER TEST FAIL {step}: {ex.GetType().Name} {ex.Message}");
		}
	}

	/// <summary>The DJ knobs on test tones: the kill takes the band away, flat leaves it, +6 boosts it.</summary>
	private static void Knobs()
	{
		if (Math.Abs(DjController.KnobDb(0) - DjEq.MinDb) > 0.01 || DjController.KnobDb(64) != 0 || Math.Abs(DjController.KnobDb(127) - DjEq.MaxDb) > 0.01)
		{
			throw new InvalidOperationException("knob curve");
		}
		(double low, double mid, double high, double freq, double min, double max)[] cases =
		{
			(DjEq.MinDb, 0, 0, 50, -40, -18),
			(0, 0, 0, 50, -0.3, 0.3),
			(0, DjEq.MinDb, 0, 1000, -40, -15),
			(0, 0, DjEq.MinDb, 14000, -40, -18),
			(DjEq.MaxDb, 0, 0, 50, 4.5, 6.5),
			(DjEq.MinDb, 0, 0, 5000, -1.5, 1.5), // killing the bass leaves the highs
		};
		foreach (var c in cases)
		{
			var eq = new DjEq(48000);
			eq.Set(c.low, c.mid, c.high);
			const int n = 48000;
			float[] buf = new float[n * 2];
			for (int i = 0; i < n; i++)
			{
				buf[i * 2] = buf[i * 2 + 1] = (float)(0.5 * Math.Sin(2 * Math.PI * c.freq * i / 48000));
			}
			eq.Process(buf, 0, n);
			double sum = 0;
			for (int i = n / 2; i < n; i++)
			{
				sum += buf[i * 2] * buf[i * 2];
			}
			double db = 20 * Math.Log10(Math.Sqrt(sum / (n / 2)) / (0.5 / Math.Sqrt(2)));
			if (db < c.min || db > c.max)
			{
				throw new InvalidOperationException($"{c.freq} Hz with {c.low}/{c.mid}/{c.high} dB gave {db:0.0} dB");
			}
			App.Diagnose($"MIXER TEST knob {c.low}/{c.mid}/{c.high} at {c.freq} Hz: {db:0.0} dB");
		}
	}

	private static async Task Until(Func<bool> condition, double seconds = 40)
	{
		DateTime deadline = DateTime.UtcNow.AddSeconds(seconds);
		while (!condition())
		{
			if (DateTime.UtcNow > deadline)
			{
				throw new TimeoutException();
			}
			await Task.Delay(200);
		}
	}
}
