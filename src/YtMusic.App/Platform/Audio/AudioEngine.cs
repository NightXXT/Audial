using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using NAudio.Wave.Asio;
using NAudio.Wave.SampleProviders;
using YtMusic.App.Platform.Audio.Dsp;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform.Audio;

/// <summary>
/// Audial's own audio output. The decks (one per playing track, two during an Automix transition) are mixed here,
/// then go through the equaliser, the spatial sound, the headphone correction and the limiter, and out to the default sound device with
/// WASAPI. Following a new default device, recovering a lost one and closing the device after a while of silence
/// (so the PC can sleep) all happen here too.
/// "Mesa de som e DJ": the output can also be a chosen device, WASAPI exclusive (less delay) or an ASIO driver (sound
/// cards and digital mixers, on a chosen pair of outputs), and <see cref="Clean"/> skips every effect so the mixer gets
/// the track as it is. A second engine with <see cref="IsCue"/> plays the Pré-escuta on the DJ's headphones.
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

	private IWavePlayer? _output;

	private readonly DjEq _djEq = new DjEq(SampleRate);

	private float _fade = 1f, _fadeTarget = 1f, _fadeStep;

	private StaThread? _asioThread;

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

	/// <summary>What went wrong the last time the chosen output was opened (shown in Settings), or null.</summary>
	public string? OutputProblem { get; private set; }

	/// <summary>WASAPI endpoint id; null follows the Windows default.</summary>
	public string? DeviceId { get; private set; }

	/// <summary>"shared", "exclusive" or "asio".</summary>
	public string Mode { get; private set; } = "shared";

	public string? AsioDriver { get; private set; }

	public int AsioChannel { get; private set; }

	/// <summary>"Som direto para a mesa": decks and volume only, no effects and no limiter.</summary>
	public bool Clean { get; set; }

	/// <summary>The Pré-escuta engine (headphones): always clean, and never fed to the game radio or the hearing test.</summary>
	public bool IsCue { get; init; }

	/// <summary>The DJ mixer knobs (grave, médio, agudo) of a MIDI controller.</summary>
	public DjEq DjEq => _djEq;

	public event EventHandler? OutputChanged;

	/// <summary>Picks where the sound goes; reopens the output if it is open and something changed.</summary>
	public void Configure(string? deviceId, string? mode, string? asioDriver, int asioChannel)
	{
		mode = mode is "exclusive" or "asio" ? mode : "shared";
		deviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
		asioDriver = string.IsNullOrWhiteSpace(asioDriver) ? null : asioDriver;
		asioChannel = Math.Max(0, asioChannel);
		if (deviceId == DeviceId && mode == Mode && asioDriver == AsioDriver && asioChannel == AsioChannel)
		{
			return;
		}
		DeviceId = deviceId;
		Mode = mode;
		AsioDriver = asioDriver;
		AsioChannel = asioChannel;
		App.Diagnose($"Audio output set to {mode}{(mode == "asio" ? " " + asioDriver + " ch " + (asioChannel + 1) : deviceId != null ? " " + deviceId : " (default)")}{(IsCue ? " [cue]" : "")}");
		bool open;
		lock (_gate)
		{
			open = _output != null || _opening;
		}
		if (open)
		{
			Task.Run(delegate
			{
				CloseOutput();
				EnsureOutput();
			});
		}
	}

	/// <summary>Fades the whole output to <paramref name="target"/> (0–1) in <paramref name="seconds"/> ("Fade e parar").</summary>
	public void FadeTo(float target, double seconds)
	{
		target = Math.Clamp(target, 0f, 1f);
		Volatile.Write(ref _fadeStep, seconds <= 0.001 ? 1f : 1f / (float)(seconds * SampleRate));
		Volatile.Write(ref _fadeTarget, target);
	}

	/// <summary>The sound devices Windows has right now (id, name).</summary>
	public static (string Id, string Name)[] RenderDevices()
	{
		try
		{
			using var e = new MMDeviceEnumerator();
			return e.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).Select(d => (d.ID, d.FriendlyName)).ToArray();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("Could not list the sound devices: " + ex.Message);
			return Array.Empty<(string, string)>();
		}
	}

	/// <summary>ASIO drivers installed (names only: nothing is opened).</summary>
	public static string[] AsioDrivers()
	{
		try
		{
			return AsioOut.GetDriverNames();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			return Array.Empty<string>();
		}
	}

	/// <summary>Opens the ASIO driver's own control panel (buffer size, sample rate, routing).</summary>
	public void ShowAsioPanel()
	{
		if (Mode != "asio" || _output is not AsioOut asio)
		{
			return;
		}
		_asioThread?.Run(() => asio.ShowControlPanel());
	}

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
			if (Mode == "asio")
			{
				if (OpenAsio())
				{
					return;
				}
				// the driver didn't open: play on the Windows device instead of going silent
			}
			MMDevice device = ChosenDevice();
			IWavePlayer output = Mode == "exclusive" ? OpenExclusive(device) ?? OpenShared(device) : OpenShared(device);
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
			if (Mode == "shared")
			{
				OutputProblem = DeviceId != null && device.ID != DeviceId ? L.T("O aparelho escolhido não está ligado agora: tocando no padrão do Windows.") : null;
			}
			App.Diagnose("Audio output: " + device.FriendlyName + (output is WasapiOut w && Mode == "exclusive" && OutputProblem == null ? " (exclusive)" : "") + (IsCue ? " [cue]" : "") + (MuteOutput ? " (muted for tests)" : ""));
			OutputChanged?.Invoke(this, EventArgs.Empty);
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

	/// <summary>The chosen device if it is there and on, else the Windows default.</summary>
	private MMDevice ChosenDevice()
	{
		if (DeviceId != null)
		{
			try
			{
				MMDevice d = _enumerator!.GetDevice(DeviceId);
				if (d.State == DeviceState.Active)
				{
					return d;
				}
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
			}
			App.Diagnose("Chosen audio device not available, using the default");
		}
		return _enumerator!.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
	}

	private IWavePlayer OpenShared(MMDevice device)
	{
		var output = new WasapiOut(device, AudioClientShareMode.Shared, useEventSync: true, LatencyMs);
		output.Init(new DeviceFeed(this, SampleFormat.Float));
		return output;
	}

	/// <summary>
	/// WASAPI exclusive: only Audial on that device, no Windows mixer in between (less delay, the bits go out as they
	/// are). Devices differ in what they take, so 32-bit float, 24-bit and 16-bit are tried at 48 kHz; null if none.
	/// </summary>
	private IWavePlayer? OpenExclusive(MMDevice device)
	{
		foreach (SampleFormat f in new[] { SampleFormat.Float, SampleFormat.Int24, SampleFormat.Int16 })
		{
			WaveFormat format = DeviceFeed.FormatOf(f);
			try
			{
				if (!device.AudioClient.IsFormatSupported(AudioClientShareMode.Exclusive, format))
				{
					continue;
				}
				var output = new WasapiOut(device, AudioClientShareMode.Exclusive, useEventSync: true, 20);
				output.Init(new DeviceFeed(this, f));
				OutputProblem = null;
				App.Diagnose($"Exclusive output as {format}");
				return output;
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
				App.Diagnose($"Exclusive {f} failed: {ex.GetType().Name} {ex.Message}");
			}
		}
		OutputProblem = L.T("Esse aparelho não aceitou o modo exclusivo (talvez outro programa esteja usando ele): tocando no modo normal.");
		return null;
	}

	/// <summary>Opens the ASIO driver on its own STA thread (drivers are COM objects made for one thread).</summary>
	private bool OpenAsio()
	{
		string? driver = AsioDriver;
		if (driver == null)
		{
			OutputProblem = L.T("Escolha o driver ASIO da placa ou da mesa.");
			return false;
		}
		_asioThread ??= new StaThread("Audial ASIO");
		AsioOut? asio = null;
		string? problem = null;
		_asioThread.Run(delegate
		{
			try
			{
				asio = new AsioOut(driver) { ChannelOffset = AsioChannel };
				if (!asio.IsSampleRateSupported(SampleRate))
				{
					problem = L.F("O driver {0} não aceita 48 kHz. Mude a taxa para 48000 Hz no painel do driver ou da mesa.", driver);
					asio.Dispose();
					asio = null;
					return;
				}
				if (AsioChannel + 2 > asio.DriverOutputChannelCount)
				{
					problem = L.F("O driver {0} tem só {1} saídas: escolha um par de canais que exista.", driver, asio.DriverOutputChannelCount);
					asio.Dispose();
					asio = null;
					return;
				}
				asio.Init(new DeviceFeed(this, SampleFormat.Float));
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
				problem = L.F("Não deu para abrir o driver {0} ({1}). Outro programa pode estar usando ele.", driver, ex.Message);
				try
				{
					asio?.Dispose();
				}
				catch (Exception)
				{
				}
				asio = null;
			}
		});
		if (asio == null)
		{
			OutputProblem = problem;
			App.Diagnose("ASIO output failed: " + problem);
			return false;
		}
		asio.PlaybackStopped += OnPlaybackStopped;
		lock (_gate)
		{
			if (_disposed)
			{
				AsioOut a = asio;
				_asioThread.Run(() => a.Dispose());
				return true;
			}
			_output = asio;
		}
		AsioOut started = asio;
		_asioThread.Run(() => started.Play());
		OutputProblem = null;
		DeviceName = $"{driver} · {L.T("saídas")} {AsioChannel + 1}-{AsioChannel + 2}";
		App.Diagnose($"Audio output: ASIO {driver}, outputs {AsioChannel + 1}-{AsioChannel + 2}, {asio.FramesPerBuffer} frames per buffer{(MuteOutput ? " (muted for tests)" : "")}");
		OutputChanged?.Invoke(this, EventArgs.Empty);
		return true;
	}

	private void CloseOutput()
	{
		IWavePlayer? output;
		lock (_gate)
		{
			output = _output;
			_output = null;
			_closingOnPurpose = true;
		}
		try
		{
			if (output is AsioOut asio && _asioThread != null)
			{
				// ASIO is stopped and released on the thread that opened it
				_asioThread.Run(delegate
				{
					asio.Stop();
					asio.Dispose();
				});
			}
			else
			{
				output?.Stop();
				output?.Dispose();
			}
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
					if (sender is AsioOut asio && _asioThread != null)
					{
						_asioThread.Run(() => asio.Dispose());
					}
					else
					{
						(sender as IDisposable)?.Dispose();
					}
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

	/// <summary>The chosen device was plugged back in or unplugged: move to it, or off it.</summary>
	private void OnDeviceStateChanged(string deviceId)
	{
		if (DeviceId != null && Mode != "asio" && string.Equals(deviceId, DeviceId, StringComparison.OrdinalIgnoreCase))
		{
			App.Diagnose("Chosen audio device changed state");
			ScheduleReopen(TimeSpan.FromMilliseconds(500));
		}
	}

	private void OnDefaultDeviceChanged()
	{
		if (DeviceId != null || Mode == "asio")
		{
			return; // a device of its own was chosen: the Windows default doesn't matter
		}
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
		if (!IsCue)
		{
			Meter.Process(buffer, offset, frames, LiveMeter.Now + LatencyMs * 0.75 / 1000);
		}
		_djEq.Process(buffer, offset, frames);
		if (Clean || IsCue)
		{
			// "Som direto para a mesa" (and the Pré-escuta): the mixer gets the track as it is
			FinishBlock(buffer, offset, frames, frame, startTicks);
			return count;
		}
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
		FinishBlock(buffer, offset, frames, frame, startTicks);
		return count;
	}

	/// <summary>Recording, the game radio, the fade and the volume: the end of every block, with or without effects.</summary>
	private void FinishBlock(float[] buffer, int offset, int frames, long frame, long startTicks)
	{
		_recorder?.WriteSamples(buffer, offset, frames * 2);
		if (!IsCue)
		{
			Games.GameRadioTap? tap = Tap;
			tap?.Write(buffer, offset, frames);
		}
		const float k = 0.0012f; // ~20 ms glide
		float fadeTarget = Volatile.Read(ref _fadeTarget);
		float fadeStep = Volatile.Read(ref _fadeStep);
		for (int i = 0; i < frames; i++)
		{
			_volume += (_volumeTarget - _volume) * k;
			if (_fade != fadeTarget)
			{
				_fade = _fade < fadeTarget ? Math.Min(fadeTarget, _fade + fadeStep) : Math.Max(fadeTarget, _fade - fadeStep);
			}
			// the fade follows the ear (squared), so the last second doesn't sound like a cut
			float g = _volume * _fade * _fade;
			int j = offset + i * 2;
			buffer[j] *= g;
			buffer[j + 1] *= g;
			_peakOut = Math.Max(_peakOut, Math.Max(Math.Abs(buffer[j]), Math.Abs(buffer[j + 1])));
		}
		Interlocked.Exchange(ref _frame, frame + frames);
		_maxWorkMs = Math.Max(_maxWorkMs, (System.Diagnostics.Stopwatch.GetTimestamp() - startTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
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
		_asioThread?.Dispose();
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
	private enum SampleFormat
	{
		Float,
		Int24,
		Int16,
	}

	private sealed class DeviceFeed : IWaveProvider
	{
		private readonly AudioEngine _engine;

		private readonly SampleFormat _format;

		private readonly int _bytes;

		private float[] _mix = new float[4096];

		public DeviceFeed(AudioEngine engine, SampleFormat format)
		{
			_engine = engine;
			_format = format;
			_bytes = format switch { SampleFormat.Int24 => 3, SampleFormat.Int16 => 2, _ => 4 };
			WaveFormat = FormatOf(format);
		}

		public static WaveFormat FormatOf(SampleFormat f) => f switch
		{
			SampleFormat.Int24 => new WaveFormat(SampleRate, 24, 2),
			SampleFormat.Int16 => new WaveFormat(SampleRate, 16, 2),
			_ => WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2),
		};

		public WaveFormat WaveFormat { get; }

		public int Read(byte[] buffer, int offset, int count)
		{
			int samples = count / _bytes;
			if (_mix.Length < samples)
			{
				_mix = new float[samples];
			}
			_engine.Read(_mix, 0, samples);
			// the hearing test's beeps replace whatever is playing (the music is paused during the test anyway)
			if (!_engine.IsCue)
			{
				TestTone.Render(_mix, samples);
			}
			if (MuteOutput || (MuteForGameRadio && !_engine.IsCue))
			{
				Array.Clear(buffer, offset, samples * _bytes);
			}
			else if (_format == SampleFormat.Float)
			{
				Buffer.BlockCopy(_mix, 0, buffer, offset, samples * 4);
			}
			else if (_format == SampleFormat.Int24)
			{
				for (int i = 0, o = offset; i < samples; i++, o += 3)
				{
					int v = (int)Math.Round(Math.Clamp(_mix[i], -1f, 1f) * 8388607f);
					buffer[o] = (byte)v;
					buffer[o + 1] = (byte)(v >> 8);
					buffer[o + 2] = (byte)(v >> 16);
				}
			}
			else
			{
				for (int i = 0, o = offset; i < samples; i++, o += 2)
				{
					short v = (short)Math.Round(Math.Clamp(_mix[i], -1f, 1f) * 32767f);
					buffer[o] = (byte)v;
					buffer[o + 1] = (byte)(v >> 8);
				}
			}
			return samples * _bytes;
		}
	}

	/// <summary>One thread with a COM single-threaded apartment, for the ASIO driver: everything on it runs in order.</summary>
	private sealed class StaThread : IDisposable
	{
		private readonly System.Collections.Concurrent.BlockingCollection<Action> _work = new System.Collections.Concurrent.BlockingCollection<Action>();

		public StaThread(string name)
		{
			var t = new Thread(() =>
			{
				foreach (Action a in _work.GetConsumingEnumerable())
				{
					try
					{
						a();
					}
					catch (Exception ex) when (!(ex is OutOfMemoryException))
					{
						App.Diagnose("ASIO thread: " + ex.Message);
					}
				}
			}) { IsBackground = true, Name = name };
			t.SetApartmentState(ApartmentState.STA);
			t.Start();
		}

		/// <summary>Runs on the thread and waits for it (up to 10 s).</summary>
		public void Run(Action action)
		{
			if (_work.IsAddingCompleted)
			{
				return;
			}
			using var done = new ManualResetEventSlim();
			_work.Add(delegate
			{
				try
				{
					action();
				}
				finally
				{
					done.Set();
				}
			});
			done.Wait(TimeSpan.FromSeconds(10));
		}

		public void Dispose() => _work.CompleteAdding();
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
			_engine.OnDeviceStateChanged(deviceId);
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
