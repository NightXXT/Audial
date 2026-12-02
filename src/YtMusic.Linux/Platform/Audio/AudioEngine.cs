using System.Runtime.InteropServices;
using NAudio.Wave;
using Silk.NET.SDL;
using YtMusic.App.Platform.Audio.Dsp;

namespace YtMusic.App.Platform.Audio;

/// <summary>
/// O motor de som do Audial no Linux: a mesma mesa do Windows (YtMusic.App\Platform\Audio\AudioEngine.cs) — decks
/// misturados, depois equalizador, som espacial, correção do fone, audição, limitador e volume — só que a placa de
/// som é aberta pelo SDL2 em vez do WASAPI. No Linux o SDL escolhe sozinho PipeWire, PulseAudio ou ALSA; no Windows
/// (só para testar) ele usa o WASAPI dele.
///
/// Mesmo nome e mesmos métodos da versão do Windows, porque o NativeAudioPlayer, o Deck e o DSP entram por link sem
/// mudança nenhuma. A parte do meio (ReadCore) é cópia da do Windows, sem os ganchos dos jogos (Modo Cabine e
/// Rádio Audial do ETS2), que não existem no Linux. Mudou lá, muda aqui.
///
/// Testes: AUDIAL_MUTE_OUTPUT=1 manda silêncio para a placa (a mistura continua sendo feita e medida);
/// AUDIAL_RECORD=&lt;arquivo.wav&gt; grava a mistura antes do volume.
/// </summary>
internal sealed class AudioEngine : IDisposable
{
	public const int SampleRate = 48000;

	/// <summary>Quadros por bloco pedidos ao SDL (1024 a 48 kHz ≈ 21 ms; com o buffer duplo do SDL, ~45 ms).</summary>
	private const int BlockFrames = 1024;

	/// <summary>Atraso aproximado entre misturar e sair na caixa, para o medidor das luzes.</summary>
	private const int LatencyMs = 45;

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

	private readonly SdlOutput _output;

	private DateTime? _idleSince;

	private bool _disposed;

	private int _reopenPending;

	public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);

	public LiveMeter Meter { get; } = new LiveMeter(SampleRate);

	public Equalizer Equalizer => _equalizer;

	public Spatializer Spatializer => _spatializer;

	public HeadphoneCorrection Correction => _correction;

	public HearingFilter Hearing => _hearing;

	public Limiter Limiter => _limiter;

	public long Frame => Interlocked.Read(ref _frame);

	public string? DeviceName => _output.DeviceName;

	/// <summary>Qual sistema de som o SDL está usando ("pipewire", "pulseaudio", "alsa"; no Windows "wasapi").</summary>
	public string? Driver => _output.Driver;

	public AudioEngine()
	{
		_output = new SdlOutput(Feed);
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

	/// <summary>No relógio da tela: tira os decks que terminaram, reabre a saída se ela caiu e solta a placa depois de 15 s quieta.</summary>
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
		if (_output.Lost)
		{
			App.Diagnose("Audio output lost (SDL stopped the device)");
			ScheduleReopen(TimeSpan.FromSeconds(1));
		}
		if (decks.Any(d => d.Active))
		{
			_idleSince = null;
			return;
		}
		_idleSince ??= DateTime.UtcNow;
		if (DateTime.UtcNow - _idleSince > IdleClose && _output.IsOpen)
		{
			App.Diagnose("Audio output closed (idle)");
			Task.Run(_output.Close);
		}
	}

	public void EnsureOutput()
	{
		_idleSince = null;
		if (_disposed || _output.IsOpen)
		{
			return;
		}
		Task.Run(delegate
		{
			if (_disposed)
			{
				return;
			}
			if (!_output.Open(BlockFrames))
			{
				ScheduleReopen(TimeSpan.FromSeconds(2));
			}
			else
			{
				App.Diagnose($"Audio output: {_output.DeviceName ?? "padrão do sistema"} via SDL/{_output.Driver}" + (MuteOutput ? " (muted for tests)" : ""));
			}
		});
	}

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
			_output.Close();
			EnsureOutput();
		});
	}

	// ---------- linha do som (thread do SDL) ----------

	private float[] _mix = new float[BlockFrames * 2];

	/// <summary>O SDL pede <paramref name="samples"/> floats intercalados (L, R) em <paramref name="device"/>.</summary>
	private void Feed(Span<float> device)
	{
		int samples = device.Length;
		if (_mix.Length < samples)
		{
			_mix = new float[samples];
		}
		Read(_mix, 0, samples);
		TestTone.Render(_mix, samples);
		if (MuteOutput)
		{
			device.Clear();
		}
		else
		{
			_mix.AsSpan(0, samples).CopyTo(device);
		}
	}

	private long _lastReadTicks;

	private double _maxGapMs, _maxWorkMs;

	private int _lateReads, _reads;

	private float _minLimiterGain = 1;

	private int _clipped;

	private DateTime _statsSince = DateTime.UtcNow;

	private float _peakOut;

	private int _readErrors;

	/// <summary>Nada pode escapar daqui (é a thread do SDL): num erro o bloco sai mudo.</summary>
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
		int frames = count / 2;
		if (_lastReadTicks != 0)
		{
			double gap = (startTicks - _lastReadTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
			_maxGapMs = Math.Max(_maxGapMs, gap);
			if (gap > frames * 1000.0 / SampleRate * 1.8)
			{
				_lateReads++;
			}
		}
		_lastReadTicks = startTicks;
		_reads++;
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
		_limiter.Process(buffer, offset, frames);
		_minLimiterGain = Math.Min(_minLimiterGain, _limiter.MinGainSinceLastCall());
		_clipped += _limiter.TakeClipped();
		_recorder?.WriteSamples(buffer, offset, frames * 2);
		const float k = 0.0012f; // ~20 ms de deslize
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
			$"peak out {_peakOut:0.000}, errors {_readErrors}, decks {decks.Length} (active {decks.Count(d => d.Active)}), output {(_output.IsOpen ? "open" : "closed")}, SDL/{_output.Driver}");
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
		_output.Close();
		try
		{
			_recorder?.Dispose();
		}
		catch (IOException)
		{
		}
	}

	private static readonly bool MuteOutput = Environment.GetEnvironmentVariable("AUDIAL_MUTE_OUTPUT") == "1";

	/// <summary>
	/// A placa de som pelo SDL2: 48 kHz, estéreo, float. Abre o aparelho padrão do sistema; quando o padrão muda
	/// (fone plugado), o PipeWire/Pulse e o WASAPI do SDL já levam o som para o novo sozinhos.
	/// </summary>
	private sealed unsafe class SdlOutput
	{
		private static Sdl? _sdl;

		private static readonly object InitGate = new object();

		private readonly Action<Span<float>> _feed;

		private readonly PfnAudioCallback _callback;

		private readonly object _gate = new object();

		private uint _device;

		public string? DeviceName { get; private set; }

		public string? Driver { get; private set; }

		public bool IsOpen
		{
			get
			{
				lock (_gate)
				{
					return _device != 0;
				}
			}
		}

		/// <summary>O SDL parou o aparelho sozinho (placa sumiu).</summary>
		public bool Lost
		{
			get
			{
				lock (_gate)
				{
					return _device != 0 && _sdl!.GetAudioDeviceStatus(_device) == AudioStatus.Stopped;
				}
			}
		}

		public SdlOutput(Action<Span<float>> feed)
		{
			_feed = feed;
			// o delegado fica guardado num campo: o SDL chama o ponteiro dele a cada bloco
			_callback = new PfnAudioCallback(OnAudio);
		}

		private static Sdl Api()
		{
			lock (InitGate)
			{
				if (_sdl == null)
				{
					Sdl sdl = Sdl.GetApi();
					// nome que aparece no controle de volume do PipeWire/Pulse
					sdl.SetHint("SDL_AUDIO_DEVICE_APP_NAME", "Audial");
					sdl.SetHint("SDL_AUDIO_DEVICE_STREAM_NAME", "Música");
					sdl.SetHint("SDL_APP_NAME", "Audial");
					if (sdl.InitSubSystem(Sdl.InitAudio) != 0)
					{
						throw new InvalidOperationException("SDL_InitSubSystem(audio): " + sdl.GetErrorS());
					}
					_sdl = sdl;
				}
				return _sdl;
			}
		}

		public bool Open(int blockFrames)
		{
			try
			{
				Sdl sdl = Api();
				lock (_gate)
				{
					if (_device != 0)
					{
						return true;
					}
					var want = new AudioSpec
					{
						Freq = SampleRate,
						Format = Sdl.AudioF32Sys,
						Channels = 2,
						Samples = (ushort)blockFrames,
						Callback = _callback,
					};
					AudioSpec have;
					// nome nulo = aparelho padrão (e segue o padrão quando ele muda); sem conversões: o SDL converte se precisar
					uint device = sdl.OpenAudioDevice((byte*)null, 0, &want, &have, 0);
					if (device == 0)
					{
						App.Diagnose("Audio output failed: SDL_OpenAudioDevice: " + sdl.GetErrorS());
						return false;
					}
					_device = device;
					Driver = sdl.GetCurrentAudioDriverS();
					DeviceName = null;
					sdl.PauseAudioDevice(device, 0);
					return true;
				}
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
				App.Diagnose("Audio output failed: " + ex.GetType().Name + " " + ex.Message);
				return false;
			}
		}

		public void Close()
		{
			uint device;
			lock (_gate)
			{
				device = _device;
				_device = 0;
			}
			if (device != 0)
			{
				try
				{
					// espera o bloco em andamento terminar; depois disso o SDL não chama mais o OnAudio
					_sdl!.CloseAudioDevice(device);
				}
				catch (Exception ex) when (!(ex is OutOfMemoryException))
				{
				}
			}
		}

		private void OnAudio(void* userdata, byte* stream, int len)
		{
			var device = new Span<float>(stream, len / sizeof(float));
			try
			{
				_feed(device);
			}
			catch
			{
				device.Clear();
			}
		}
	}
}
