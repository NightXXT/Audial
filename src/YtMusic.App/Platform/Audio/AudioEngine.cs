using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using YtMusic.App.Platform.Audio.Dsp;

namespace YtMusic.App.Platform.Audio;

/// <summary>
/// Audial's own audio output. The decks (one per playing track, two during an Automix transition) are mixed here,
/// then go through the equaliser, the spatial sound, the headphone correction and the limiter, and out to the default sound device with
/// WASAPI. Following a new default device, recovering a lost one and closing the device after a while of silence
/// (so the PC can sleep) all happen here too.
/// Debug: AUDIAL_RECORD=&lt;file.wav&gt; writes the mix (before the volume) to a WAV file.
/// </summary>
internal sealed class AudioEngine : ISampleProvider, IDisposable
{
	public const int SampleRate = 48000;

	private const int LatencyMs = 90;

	private static readonly TimeSpan IdleClose = TimeSpan.FromSeconds(15);

	private readonly object _gate = new object();

	private Deck[] _decks = Array.Empty<Deck>();

	private readonly Equalizer _equalizer = new Equalizer(SampleRate);

	private readonly Spatializer _spatializer = new Spatializer(SampleRate);

	private readonly HeadphoneCorrection _correction = new HeadphoneCorrection(SampleRate);

	private readonly HearingFilter _hearing = new HearingFilter(SampleRate);

	private readonly Limiter _limiter = new Limiter(SampleRate);

	private readonly WaveFileWriter? _recorder;

	private float _volume;

	private float _volumeTarget = 0.512f;

	private long _frame;

	private WasapiOut? _output;

	private bool _opening;

	private bool _closingOnPurpose;

	private MMDeviceEnumerator? _enumerator;

	private DeviceWatcher? _watcher;

	private DateTime? _idleSince;

	private bool _disposed;

	private int _reopenPending;

	public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);

	public LiveMeter Meter { get; } = new LiveMeter(SampleRate);

	public Equalizer Equalizer => _equalizer;

	public Spatializer Spatializer => _spatializer;

	/// <summary>"Correção do fone" (AutoEQ curve), after the spatial sound.</summary>
	public HeadphoneCorrection Correction => _correction;

	/// <summary>"Som ajustado pra você": the hearing test's boosts, per ear.</summary>
	public HearingFilter Hearing => _hearing;

	public Limiter Limiter => _limiter;

	/// <summary>Current engine time in frames (advanced by the audio thread).</summary>
	public long Frame => Interlocked.Read(ref _frame);

	public string? DeviceName { get; private set; }

	public AudioEngine()
	{
		string? record = Environment.GetEnvironmentVariable("AUDIAL_RECORD");
		if (!string.IsNullOrWhiteSpace(record))
		{
			try
			{
				_recorder = new WaveFileWriter(record, WaveFormat);
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				App.Diagnose("AUDIAL_RECORD could not be opened: " + ex.Message);
			}
		}
	}

	/// <summary>0–1 volume with the same cubic taper LibVLC used before, so the slider feels the same.</summary>
	public void SetVolume(double volume)
	{
		double v = Math.Clamp(double.IsFinite(volume) ? volume : 0, 0, 1);
		_volumeTarget = (float)(v * v * v);
	}

	public void Add(Deck deck)
	{
		lock (_gate)
		{
			_decks = _decks.Append(deck).ToArray();
		}
		EnsureOutput();
	}

	/// <summary>Called on the UI timer: drops decks that finished fading, and releases the sound card after a while of silence.</summary>
	public void Maintain()
	{
		Deck[] decks = Volatile.Read(ref _decks);
		Deck[] finished = decks.Where(d => d.Finished).ToArray();
		if (finished.Length > 0)
		{
			lock (_gate)
			{
				_decks = _decks.Except(finished).ToArray();
			}
			foreach (Deck d in finished)
			{
				d.Dispose();
			}
		}
		LogStats(decks);
		if (decks.Any(d => d.Active))
		{
			_idleSince = null;
			return;
		}
		_idleSince ??= DateTime.UtcNow;
		if (DateTime.UtcNow - _idleSince > IdleClose)
		{
			bool open;
			lock (_gate)
			{
				open = _output != null;
			}
			if (open)
			{
				App.Diagnose("Audio output closed (idle)");
				Task.Run(CloseOutput);
			}
		}
	}

	public void EnsureOutput()
	{
		_idleSince = null;
		lock (_gate)
		{
			if (_disposed || _output != null || _opening)
			{
				return;
			}
			_opening = true;
		}
		// WASAPI objects live on thread-pool (MTA) threads, never on the UI thread
		Task.Run(OpenOutput);
	}

	private void OpenOutput()
	{
		try
		{
			_enumerator ??= new MMDeviceEnumerator();
			if (_watcher == null)
			{
				_watcher = new DeviceWatcher(this);
				_enumerator.RegisterEndpointNotificationCallback(_watcher);
			}
			MMDevice device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
			var output = new WasapiOut(device, AudioClientShareMode.Shared, useEventSync: true, LatencyMs);
			output.Init(new DeviceFeed(this));
			// (test copies are kept silent by MuteOutput in the feed alone: NAudio's WasapiOut.Volume is the device's master
			// volume, the whole PC's, and setting it to 0 here muted the person's own sound during every test run)
			output.PlaybackStopped += OnPlaybackStopped;
			lock (_gate)
			{
				if (_disposed)
				{
					output.Dispose();
					return;
				}
				_output = output;
			}
			output.Play();
			DeviceName = device.FriendlyName;
			App.Diagnose("Audio output: " + device.FriendlyName + (MuteOutput ? " (muted for tests)" : ""));
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("Audio output failed: " + ex.GetType().Name + " " + ex.Message);
			ScheduleReopen(TimeSpan.FromSeconds(2));
		}
		finally
		{
			lock (_gate)
			{
				_opening = false;
			}
		}
	}

	private void CloseOutput()
	{
		WasapiOut? output;
		lock (_gate)
		{
			output = _output;
			_output = null;
			_closingOnPurpose = true;
		}
		try
		{
			output?.Stop();
			output?.Dispose();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
		}
		finally
		{
			lock (_gate)
			{
				_closingOnPurpose = false;
			}
		}
	}

	private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
	{
		bool lost;
		lock (_gate)
		{
			lost = !_closingOnPurpose && ReferenceEquals(sender, _output);
			if (lost)
			{
				_output = null;
			}
		}
		if (lost)
		{
			App.Diagnose("Audio output lost: " + (e.Exception?.ToString() ?? "stopped"));
			// this event runs on NAudio's own playback thread: disposing here would make that thread wait for itself
			Task.Run(delegate
			{
				try
				{
					(sender as IDisposable)?.Dispose();
				}
				catch (Exception ex) when (!(ex is OutOfMemoryException))
				{
				}
			});
			ScheduleReopen(TimeSpan.FromSeconds(1));
		}
	}

	/// <summary>Reopens on the (new) default device, if something still wants to play.</summary>
	private void ScheduleReopen(TimeSpan delay)
	{
		if (Interlocked.Exchange(ref _reopenPending, 1) == 1)
		{
			return;
		}
		Task.Run(async delegate
		{
			await Task.Delay(delay);
			Interlocked.Exchange(ref _reopenPending, 0);
			if (_disposed || !Volatile.Read(ref _decks).Any(d => d.Active))
			{
				return;
			}
			CloseOutput();
			EnsureOutput();
		});
	}

	private void OnDefaultDeviceChanged()
	{
		bool open;
		lock (_gate)
		{
			open = _output != null;
		}
		if (open)
		{
			App.Diagnose("Default audio device changed");
			ScheduleReopen(TimeSpan.FromMilliseconds(300));
		}
	}

	// ---------- audio thread ----------

	// ---------- glitch statistics (the audio thread writes, Maintain reads and logs) ----------

	private long _lastReadTicks;

	private double _maxGapMs, _maxWorkMs;

	private int _lateReads, _reads;

	private float _minLimiterGain = 1;

	private int _clipped;

	private DateTime _statsSince = DateTime.UtcNow;

	private float _peakOut;

	private int _readErrors;

	/// <summary>
	/// Called by NAudio's playback thread for every block the sound card wants. Nothing may escape from here: an
	/// exception would end NAudio's thread while the WASAPI stream keeps running, and the sound card would be left
	/// replaying its last 10 ms (a loud 100 Hz buzz) until the stream is closed. On an error the block is silence.
	/// </summary>
	public int Read(float[] buffer, int offset, int count)
	{
		try
		{
			return ReadCore(buffer, offset, count);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			if (Interlocked.Increment(ref _readErrors) <= 3)
			{
				App.Diagnose("Audio render error: " + ex);
			}
			Array.Clear(buffer, offset, count);
			return count;
		}
	}

	private int ReadCore(float[] buffer, int offset, int count)
	{
		long startTicks = System.Diagnostics.Stopwatch.GetTimestamp();
		if (_lastReadTicks != 0)
		{
			double gap = (startTicks - _lastReadTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
			_maxGapMs = Math.Max(_maxGapMs, gap);
			if (gap > LatencyMs * 0.8)
			{
				_lateReads++;
			}
		}
		_lastReadTicks = startTicks;
		_reads++;
		int frames = count / 2;
		Array.Clear(buffer, offset, count);
		Deck[] decks = Volatile.Read(ref _decks);
		long frame = _frame;
		foreach (Deck d in decks)
		{
			d.BeginBlock();
		}
		foreach (Deck d in decks)
		{
			d.Render(buffer, offset, frames, frame);
		}
		Meter.Process(buffer, offset, frames, LiveMeter.Now + LatencyMs * 0.75 / 1000);
		_equalizer.Process(buffer, offset, frames);
		_spatializer.Process(buffer, offset, frames);
		_correction.Process(buffer, offset, frames);
		_hearing.Process(buffer, offset, frames);
		Games.CabinSpeakerSim? cabin = CabinSpeaker;
		cabin?.Process(buffer, offset, frames);
		float cabinGain = CabinGain;
		if (cabinGain != 1f || _cabinGain != 1f)
		{
			for (int i = 0; i < frames; i++)
			{
				_cabinGain += (cabinGain - _cabinGain) * 0.00005f; // ~0.4 s glide
				buffer[offset + i * 2] *= _cabinGain;
				buffer[offset + i * 2 + 1] *= _cabinGain;
			}
			if (Math.Abs(_cabinGain - cabinGain) < 1e-4f)
			{
				_cabinGain = cabinGain;
			}
		}
		float duck = DuckGain;
		if (duck != 1f || _duck != 1f)
		{
			// down fast (~70 ms) when someone starts talking, back up slowly (~0.5 s) so it never pumps
			float coef = duck < _duck ? 0.0003f : 0.00004f;
			for (int i = 0; i < frames; i++)
			{
				_duck += (duck - _duck) * coef;
				buffer[offset + i * 2] *= _duck;
				buffer[offset + i * 2 + 1] *= _duck;
			}
			if (Math.Abs(_duck - duck) < 1e-4f)
			{
				_duck = duck;
			}
		}
		_limiter.Process(buffer, offset, frames);
		_minLimiterGain = Math.Min(_minLimiterGain, _limiter.MinGainSinceLastCall());
		_clipped += _limiter.TakeClipped();
		_recorder?.WriteSamples(buffer, offset, frames * 2);
		Games.GameRadioTap? tap = Tap;
		tap?.Write(buffer, offset, frames);
		const float k = 0.0012f; // ~20 ms glide
		for (int i = 0; i < frames; i++)
		{
			_volume += (_volumeTarget - _volume) * k;
			int j = offset + i * 2;
			buffer[j] *= _volume;
			buffer[j + 1] *= _volume;
			_peakOut = Math.Max(_peakOut, Math.Max(Math.Abs(buffer[j]), Math.Abs(buffer[j + 1])));
		}
		Interlocked.Exchange(ref _frame, frame + frames);
		_maxWorkMs = Math.Max(_maxWorkMs, (System.Diagnostics.Stopwatch.GetTimestamp() - startTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
		return count;
	}

	/// <summary>Every 10 s while playing, one diagnostics line on how healthy the output is.</summary>
	private static readonly TimeSpan StatsEvery = TimeSpan.FromSeconds(
		double.TryParse(Environment.GetEnvironmentVariable("AUDIAL_STATS_SECONDS"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s) && s > 0 ? s : 10);

	private void LogStats(Deck[] decks)
	{
		if (DateTime.UtcNow - _statsSince < StatsEvery)
		{
			return;
		}
		_statsSince = DateTime.UtcNow;
		int underruns = decks.Sum(d => Interlocked.Exchange(ref d.Underruns, 0));
		App.Diagnose($"Audio stats: {_reads} reads, {_lateReads} late, max gap {_maxGapMs:0} ms, max work {_maxWorkMs:0.0} ms, " +
			$"underruns {underruns}, limiter {20 * Math.Log10(Math.Max(_minLimiterGain, 1e-6)):0.0} dB, clipped {_clipped}, " +
			$"peak out {_peakOut:0.000}, errors {_readErrors}, decks {decks.Length} (active {decks.Count(d => d.Active)}), output {(_output != null ? "open" : "closed")}, device {DeviceName}");
		_peakOut = 0;
		_reads = _lateReads = _clipped = 0;
		_maxGapMs = _maxWorkMs = 0;
		_minLimiterGain = 1;
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (_disposed)
			{
				return;
			}
			_disposed = true;
		}
		foreach (Deck d in Volatile.Read(ref _decks))
		{
			d.Dispose();
		}
		CloseOutput();
		try
		{
			if (_watcher != null)
			{
				_enumerator?.UnregisterEndpointNotificationCallback(_watcher);
			}
			_enumerator?.Dispose();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
		}
		try
		{
			_recorder?.Dispose();
		}
		catch (IOException)
		{
		}
	}

	/// <summary>Tests only (AUDIAL_MUTE_OUTPUT=1): the sound card gets silence whatever the volume says, so a test copy
	/// can never be heard, even if someone scrolls its volume up. Recording and statistics are unaffected.</summary>
	private static readonly bool MuteOutput = Environment.GetEnvironmentVariable("AUDIAL_MUTE_OUTPUT") == "1";

	/// <summary>"Rádio Audial" (Games): gets every finished block (after EQ and headphone correction, before the volume).</summary>
	internal static volatile Games.GameRadioTap? Tap;

	/// <summary>While the game is tuned in to the Audial radio, the PC output can go quiet so the song is not heard twice.</summary>
	internal static volatile bool MuteForGameRadio;

	/// <summary>Modo Cabine: extra gain with the truck's speed (road noise) and the cabin speaker tone; before the limiter.</summary>
	internal static volatile float CabinGain = 1f;

	internal static volatile Games.CabinSpeakerSim? CabinSpeaker;

	private float _cabinGain = 1f;

	/// <summary>"Abaixar a música quando alguém fala" (<see cref="VoiceDucker"/>): the music's level while a voice app plays.</summary>
	internal static volatile float DuckGain = 1f;

	private float _duck = 1f;

	/// <summary>
	/// What NAudio's WasapiOut reads. NAudio's own SampleToWaveProvider hands the sample provider a byte[] disguised as a
	/// float[] (WaveBuffer); Array.Clear and Array.Copy on that array work in bytes, so clearing a block only cleared a
	/// quarter of it: the rest kept the previous block, already at full volume, and the new block was added on top. That
	/// fed every 10 ms back into the mix: a metallic 100 Hz echo while playing ("talking inside a lightsaber"), which ran
	/// away into a loud buzz when paused with the equaliser off. The engine now always works on a real float[] and
	/// only this copy touches the device's bytes.
	/// </summary>
	private sealed class DeviceFeed : IWaveProvider
	{
		private readonly AudioEngine _engine;

		private float[] _mix = new float[4096];

		public DeviceFeed(AudioEngine engine)
		{
			_engine = engine;
		}

		public WaveFormat WaveFormat => _engine.WaveFormat;

		public int Read(byte[] buffer, int offset, int count)
		{
			int samples = count / 4;
			if (_mix.Length < samples)
			{
				_mix = new float[samples];
			}
			_engine.Read(_mix, 0, samples);
			// the hearing test's beeps replace whatever is playing (the music is paused during the test anyway)
			TestTone.Render(_mix, samples);
			if (MuteOutput || MuteForGameRadio)
			{
				Array.Clear(buffer, offset, samples * 4);
			}
			else
			{
				Buffer.BlockCopy(_mix, 0, buffer, offset, samples * 4);
			}
			return samples * 4;
		}
	}

	/// <summary>Windows tells us here when the default output changes (headphones plugged in, another device chosen).</summary>
	private sealed class DeviceWatcher : IMMNotificationClient
	{
		private readonly AudioEngine _engine;

		public DeviceWatcher(AudioEngine engine)
		{
			_engine = engine;
		}

		public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
		{
			if (flow == DataFlow.Render && role == Role.Multimedia)
			{
				_engine.OnDefaultDeviceChanged();
			}
		}

		public void OnDeviceStateChanged(string deviceId, DeviceState newState)
		{
		}

		public void OnDeviceAdded(string pwstrDeviceId)
		{
		}

		public void OnDeviceRemoved(string deviceId)
		{
		}

		public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
		{
		}
	}
}
