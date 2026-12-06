using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Threading;
using YtMusic.App.Platform.Audio;
using YtMusic.App.Platform.Audio.Dsp;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform.Games;

/// <summary>
/// "Modo Cabine": reads what the Audial plugin inside ETS2/ATS publishes (shared memory "Local\AudialTruckTelemetry",
/// layout in tools\truck-plugin\audial_truck.c) ten times a second, and makes the music follow the truck: pauses in the
/// menu/pause and with the ignition off (and resumes only what it paused), raises the volume gently with speed, and
/// turns the plugin's input buttons (next / previous / play-pause) into player commands.
/// </summary>
public sealed class CabinMode : IDisposable
{
	public const string MapName = "Local\\AudialTruckTelemetry";

	private const uint Magic = 0x54445541; // "AUDT"

	private readonly AppSettings _settings;

	private readonly PlaybackCoordinator _playback;

	private readonly IUiDispatcher _ui;

	private readonly GameRadioServer _radio;

	private readonly WheelRumble _rumble;

	private Timer? _timer;

	private MemoryMappedFile? _map;

	private MemoryMappedViewAccessor? _view;

	private uint _next, _prev, _play;

	private bool _buttonsSeen;

	private bool _wePaused;

	private bool _wasQuiet;

	private bool _rumbleOn;

	private float _loggedBoost;

	public CabinMode(AppSettings settings, PlaybackCoordinator playback, IUiDispatcher ui, GameRadioServer radio, WheelRumble rumble)
	{
		_settings = settings;
		_playback = playback;
		_ui = ui;
		_radio = radio;
		_rumble = rumble;
	}

	/// <summary>Plugin seen in the last couple of seconds.</summary>
	public bool Connected { get; private set; }

	public string Status { get; private set; } = "";

	public event EventHandler? StatusChanged;

	public void ApplySettings()
	{
		if (_settings.CabinModeEnabled)
		{
			_timer ??= new Timer(_ => Tick(), null, 0, 100);
		}
		else
		{
			_timer?.Dispose();
			_timer = null;
			Disconnect();
		}
		SetStatus();
	}

	private void Tick()
	{
		try
		{
			TickCore();
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ObjectDisposedException)
		{
			Disconnect();
		}
	}

	private void TickCore()
	{
		if (_view == null)
		{
			try
			{
				_map = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.Read);
				_view = _map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
			}
			catch (FileNotFoundException)
			{
				return;
			}
		}
		if (_view.ReadUInt32(0) != Magic || _view.ReadUInt32(4) != 1)
		{
			return;
		}
		bool paused = _view.ReadInt32(16) != 0;
		bool engine = _view.ReadInt32(20) != 0;
		bool electric = _view.ReadInt32(24) != 0;
		float speed = Math.Abs(_view.ReadSingle(28)); // m/s
		uint next = _view.ReadUInt32(36), prev = _view.ReadUInt32(40), play = _view.ReadUInt32(44);
		bool alive = _view.ReadInt32(48) != 0;
		long heartbeat = _view.ReadInt64(56);
		// The plugin stamps every game frame (also while paused); a game that crashed or froze stops stamping.
		if (!alive || Environment.TickCount64 - heartbeat > 10_000)
		{
			Disconnect();
			return;
		}
		if (!Connected)
		{
			Connected = true;
			_buttonsSeen = false;
			App.Diagnose("Cabin mode: plugin connected");
			SetStatus();
		}
		if (!_buttonsSeen)
		{
			(_next, _prev, _play) = (next, prev, play);
			_buttonsSeen = true;
		}
		if (next != _next)
		{
			_next = next;
			Post(() => _playback.NextAsync());
		}
		if (prev != _prev)
		{
			_prev = prev;
			Post(() => _playback.PreviousAsync());
		}
		if (play != _play)
		{
			_play = play;
			_wePaused = false;
			Post(() => _playback.TogglePlayPauseAsync());
		}
		// Only on the change (entering the menu, turning the key), so pressing play in the menu on purpose still works.
		bool quiet = paused || !electric;
		PlayerState state = _playback.Player.State;
		if (quiet && !_wasQuiet && state == PlayerState.Playing)
		{
			_wePaused = true;
			App.Diagnose("Cabin mode: pause (" + (paused ? "game paused" : "ignition off") + ")");
			Post(() => _playback.Player.PauseAsync());
		}
		else if (!quiet && _wePaused)
		{
			_wePaused = false;
			if (state == PlayerState.Paused)
			{
				App.Diagnose("Cabin mode: resume");
				Post(() => _playback.Player.ResumeAsync());
			}
		}
		_wasQuiet = quiet;
		// the bass in the wheel: only while the truck is live and the music plays (the wheel is let go otherwise)
		bool rumble = _settings.WheelRumble && !quiet && state == PlayerState.Playing;
		if (rumble != _rumbleOn)
		{
			_rumbleOn = rumble;
			App.Diagnose("Cabin mode: wheel bass " + (rumble ? "on" : "off") + $" (option {_settings.WheelRumble}, paused {paused}, ignition {electric}, {state})");
		}
		_rumble.SetActive(rumble);
		bool viaRadio = _radio.Listeners > 0;
		// Road noise: up to +6 dB at 90 km/h and above, only on the Audial output (the game radio has its own volume).
		float kmh = speed * 3.6f;
		bool inside = _settings.CabinInside;
		float boostDb = viaRadio || !engine || !inside ? 0 : 6f * Math.Clamp(kmh / 90f, 0f, 1f);
		if (Math.Abs(boostDb - _loggedBoost) >= 1f)
		{
			_loggedBoost = boostDb;
			App.Diagnose($"Cabin mode: {kmh:0} km/h, road boost +{boostDb:0.0} dB");
		}
		AudioEngine.CabinGain = MathF.Pow(10, boostDb / 20);
		// The tone also goes into the Rádio Audial stream: the game plays its radio clean, this makes it sound in the cab.
		AudioEngine.CabinSpeaker = _settings.CabinSpeakerTone && inside ? CabinSpeakerSim.Shared : null;
		// Head tracking: the plugin publishes truck.head.offset (heading in turns, 0..1, counter-clockwise = left) from
		// offset 64 when the mapping is that big (older plugins: no data). Not through the game radio: its stream lags
		// seconds behind, so the sound would follow the head far too late.
		float yaw = 0;
		if (!viaRadio && _view.Capacity >= 88)
		{
			float heading = _view.ReadSingle(76);
			if (heading > -10 && heading < 10)
			{
				yaw = heading > 0.5f ? heading - 1f : heading; // -0.5..0.5 turns, + = looking left
			}
		}
		CabinSpeakerSim.Shared.HeadYaw = yaw;
	}

	private void Post(Func<System.Threading.Tasks.Task> action)
	{
		_ui.Post(async delegate
		{
			try
			{
				await action();
			}
			catch (Exception ex) when (ex is InvalidOperationException || ex is OperationCanceledException)
			{
			}
		});
	}

	private void Disconnect()
	{
		_view?.Dispose();
		_map?.Dispose();
		_view = null;
		_map = null;
		AudioEngine.CabinGain = 1f;
		AudioEngine.CabinSpeaker = null;
		_rumble.SetActive(false);
		_wePaused = false;
		_wasQuiet = false;
		if (Connected)
		{
			Connected = false;
			App.Diagnose("Cabin mode: plugin gone");
			SetStatus();
		}
	}

	private void SetStatus()
	{
		Status = !_settings.CabinModeEnabled ? L.T("Modo Cabine desligado.")
			: (Connected ? L.T("Conectado ao jogo.") : L.T("Esperando o jogo com o plugin do Audial."))
				+ (_settings.CabinInside ? L.T(" Som de cabine: ligado.") : L.T(" Som de cabine: desligado (som normal)."));
		StatusChanged?.Invoke(this, EventArgs.Empty);
	}

	public void Dispose()
	{
		_timer?.Dispose();
		_timer = null;
		Disconnect();
		_rumble.Dispose();
	}
}

/// <summary>
/// "Inside the truck": door speakers heard in a small closed cab. Muffled top (no air above ~4 kHz), lean deep bass with a
/// cab boom around 140 Hz, boxy low-mids, a narrower stereo image, and short early reflections off the windows and panels
/// (no long reverb tail: a cab is small and padded).
/// </summary>
internal sealed class CabinSpeakerSim
{
	public static readonly CabinSpeakerSim Shared = new CabinSpeakerSim(AudioEngine.SampleRate);

	private readonly Biquad[] _coeffs;

	private readonly BiquadState[] _left;

	private readonly BiquadState[] _right;

	private readonly float[] _delayL;

	private readonly float[] _delayR;

	private int _pos;

	private readonly (int Samples, float Gain, bool Cross)[] _taps;

	private CabinSpeakerSim(int rate)
	{
		_coeffs = new[]
		{
			Biquad.HighPass(rate, 75, 0.7071),
			Biquad.Peaking(rate, 140, 1.2, 3.5),   // cab boom
			Biquad.Peaking(rate, 450, 1.0, 2.5),   // boxy low-mids
			Biquad.Peaking(rate, 2800, 1.2, -3.0), // dull presence
			Biquad.LowPass(rate, 4200, 0.6),
			Biquad.LowPass(rate, 6500, 0.7071),
		};
		_left = new BiquadState[_coeffs.Length];
		_right = new BiquadState[_coeffs.Length];
		// Early reflections, ms: windscreen, side windows, back wall, roof.
		_taps = new[]
		{
			((int)(rate * 0.0031), 0.30f, false),
			((int)(rate * 0.0047), 0.24f, true),
			((int)(rate * 0.0068), 0.18f, false),
			((int)(rate * 0.0093), 0.13f, true),
			((int)(rate * 0.0127), 0.08f, false),
		};
		_delayL = new float[1024];
		_delayR = new float[1024];
	}

	/// <summary>Audio thread only.</summary>
	public void Process(float[] buffer, int offset, int frames)
	{
		int mask = _delayL.Length - 1;
		for (int f = 0; f < frames; f++)
		{
			int j = offset + f * 2;
			float l = buffer[j], r = buffer[j + 1];
			for (int k = 0; k < _coeffs.Length; k++)
			{
				l = _left[k].Process(in _coeffs[k], l);
				r = _right[k].Process(in _coeffs[k], r);
			}
			// Narrower image: two door speakers a metre or so from your head.
			float mid = (l + r) * 0.5f, side = (l - r) * 0.5f * 0.55f;
			l = mid + side;
			r = mid - side;
			_delayL[_pos] = l;
			_delayR[_pos] = r;
			float outL = l, outR = r;
			foreach (var tap in _taps)
			{
				int at = (_pos - tap.Samples) & mask;
				outL += (tap.Cross ? _delayR[at] : _delayL[at]) * tap.Gain;
				outR += (tap.Cross ? _delayL[at] : _delayR[at]) * tap.Gain;
			}
			_pos = (_pos + 1) & mask;
			// Head tracking: the door speaker you turn towards gets louder, the other one quieter (glide ~80 ms).
			_gainL += (_targetL - _gainL) * 0.00026f;
			_gainR += (_targetR - _gainR) * 0.00026f;
			buffer[j] = outL * 0.82f * _gainL; // 0.82: same loudness as without the tone (measured on music)
			buffer[j + 1] = outR * 0.82f * _gainR;
		}
	}

	private float _gainL = 1f, _gainR = 1f, _targetL = 1f, _targetR = 1f;

	/// <summary>
	/// Where the driver looks, in turns (-0.5..0.5, positive = left), from the game's head offset. Looking 90° to a side:
	/// that side about +3 dB, the other about -5 dB, at the same overall loudness.
	/// </summary>
	public float HeadYaw
	{
		set
		{
			float s = Math.Clamp(MathF.Sin(value * 2 * MathF.PI), -1f, 1f) * 0.45f;
			float l = 1f + s, r = 1f - s;
			float norm = MathF.Sqrt((l * l + r * r) / 2f);
			_targetL = l / norm;
			_targetR = r / norm;
		}
	}
}
