using System;
using System.Collections.Generic;
using System.Globalization;
using NAudio.Midi;
using YtMusic.App.Platform.Audio.Dsp;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Localization;
using YtMusic.Core.Playback;
using YtMusic.Presentation.ViewModels;

namespace YtMusic.App.Platform.Mixer;

/// <summary>
/// "Controladora de DJ": a MIDI controller (Pioneer, Numark, Denon, Hercules, Behringer, a keyboard with knobs…) drives
/// Audial. Every action is learned in Settings: press "Aprender" and move the button, fader or knob. A binding is
/// "note:canal:número" or "cc:canal:número" (canal 1–16). Buttons react on press; faders and knobs follow the value.
/// Messages arrive on NAudio's MIDI thread and are handed to the UI thread.
/// </summary>
public sealed class DjController : IDisposable
{
	public enum Command
	{
		PlayPause,
		Next,
		Previous,
		FadeStop,
		Cue,
		Volume,
		Low,
		Mid,
		High,
		CueVolume,
	}

	/// <summary>Faders and knobs: they take a range (CC), not a press.</summary>
	public static bool IsContinuous(Command a) => a >= Command.Volume;

	public static string Label(Command a) => a switch
	{
		Command.PlayPause => "Play/pausa",
		Command.Next => L.T("Próxima"),
		Command.Previous => L.T("Anterior"),
		Command.FadeStop => L.T("Fade e parar"),
		Command.Cue => L.T("Pré-escuta da próxima"),
		Command.Volume => L.T("Volume (fader)"),
		Command.Low => L.T("Grave (knob)"),
		Command.Mid => L.T("Médio (knob)"),
		Command.High => L.T("Agudo (knob)"),
		_ => L.T("Volume do fone (knob)"),
	};

	private readonly AppSettings _settings;

	private readonly PlaybackCoordinator _playback;

	private readonly PlayerViewModel _player;

	private readonly IUiDispatcher _ui;

	private readonly object _gate = new object();

	private readonly Dictionary<string, int> _lastCc = new Dictionary<string, int>();

	private MidiIn? _in;

	private string? _openName;

	private Action<string>? _learn;

	private bool _learnContinuous;

	private System.Threading.Timer? _watch;

	private double _low, _mid, _high;

	public DjController(AppSettings settings, PlaybackCoordinator playback, PlayerViewModel player, IUiDispatcher ui)
	{
		_settings = settings;
		_playback = playback;
		_player = player;
		_ui = ui;
	}

	/// <summary>What the controller is doing, for Settings ("Conectada: DDJ-400", "Nenhuma controladora ligada"…).</summary>
	public string Status { get; private set; } = "";

	/// <summary>The last message received, so you can see the controller is talking ("cc 1:7 = 64").</summary>
	public string? LastMessage { get; private set; }

	/// <summary>Raised on the UI thread when <see cref="Status"/>, <see cref="LastMessage"/> or a Pré-escuta message changes.</summary>
	public event EventHandler<string?>? Changed;

	public static string[] Devices()
	{
		var names = new List<string>();
		try
		{
			for (int i = 0; i < MidiIn.NumberOfDevices; i++)
			{
				names.Add(MidiIn.DeviceInfo(i).ProductName);
			}
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("MIDI devices could not be listed: " + ex.Message);
		}
		return names.ToArray();
	}

	public static string? Get(AppSettings s, Command a) => s.MidiMap.TryGetValue(a.ToString(), out string? v) ? v : null;

	public static void Set(AppSettings s, Command a, string? binding)
	{
		if (binding == null)
		{
			s.MidiMap.Remove(a.ToString());
		}
		else
		{
			s.MidiMap[a.ToString()] = binding;
		}
	}

	/// <summary>"Nota 36 · canal 1", "Knob/fader 7 · canal 1" or "—".</summary>
	public static string Describe(string? binding)
	{
		if (binding == null || !TryParse(binding, out bool cc, out int ch, out int n))
		{
			return "—";
		}
		return cc ? L.F("Controle {0} · canal {1}", n, ch) : L.F("Nota {0} · canal {1}", n, ch);
	}

	private static bool TryParse(string binding, out bool cc, out int channel, out int number)
	{
		cc = false;
		channel = number = 0;
		string[] p = binding.Split(':');
		if (p.Length != 3 || !(p[0] is "cc" or "note"))
		{
			return false;
		}
		cc = p[0] == "cc";
		return int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out channel)
			&& int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
	}

	/// <summary>Opens or closes the controller after a settings change (and keeps looking for it while it's unplugged).</summary>
	public void ApplySettings()
	{
		bool want;
		lock (_gate)
		{
			want = _settings.MidiEnabled || _learn != null;
		}
		if (!want)
		{
			Close();
			_watch?.Dispose();
			_watch = null;
			SetStatus(L.T("Controladora desligada."));
			return;
		}
		Open();
		_watch ??= new System.Threading.Timer(_ => _ui.Post(Recheck), null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3));
	}

	/// <summary>The next button, fader or knob moved is handed to <paramref name="done"/> as a binding (UI thread).</summary>
	public void Learn(bool continuous, Action<string> done)
	{
		lock (_gate)
		{
			_learn = done;
			_learnContinuous = continuous;
		}
		ApplySettings();
	}

	public void CancelLearn()
	{
		lock (_gate)
		{
			_learn = null;
		}
		ApplySettings();
	}

	private void Recheck()
	{
		string? wanted = Wanted();
		if (_in == null || wanted != _openName)
		{
			Open();
		}
	}

	/// <summary>The device to open: the chosen one if it is there, else the first one.</summary>
	private string? Wanted()
	{
		string[] devices = Devices();
		if (devices.Length == 0)
		{
			return null;
		}
		string? chosen = _settings.MidiDevice;
		return chosen != null && Array.IndexOf(devices, chosen) >= 0 ? chosen : devices[0];
	}

	private void Open()
	{
		string? name = Wanted();
		if (name == null)
		{
			Close();
			SetStatus(L.T("Nenhuma controladora MIDI ligada no PC. Ligue no USB que o Audial acha sozinho."));
			return;
		}
		if (_in != null && name == _openName)
		{
			return;
		}
		Close();
		int index = Array.IndexOf(Devices(), name);
		try
		{
			var midi = new MidiIn(index);
			midi.MessageReceived += OnMessage;
			midi.ErrorReceived += (_, e) => App.Diagnose($"MIDI error from {name}: {e.RawMessage:X}");
			midi.Start();
			_in = midi;
			_openName = name;
			App.Diagnose("MIDI controller open: " + name);
			SetStatus(L.F("Conectada: {0}", name));
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			_openName = null;
			App.Diagnose($"MIDI controller {name} could not open: {ex.Message}");
			// on Windows, a MIDI input belongs to one program at a time
			SetStatus(L.F("Não deu para abrir {0}: feche outro programa de DJ que esteja usando a controladora.", name));
		}
	}

	private void Close()
	{
		MidiIn? midi = _in;
		_in = null;
		_openName = null;
		if (midi == null)
		{
			return;
		}
		try
		{
			midi.MessageReceived -= OnMessage;
			midi.Stop();
			midi.Dispose();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
		}
	}

	// ---------- MIDI thread ----------

	private void OnMessage(object? sender, MidiInMessageEventArgs e)
	{
		string? binding = null;
		int value = 0;
		bool press = false;
		switch (e.MidiEvent)
		{
		case NoteOnEvent on when on.Velocity > 0:
			binding = $"note:{on.Channel}:{on.NoteNumber}";
			value = on.Velocity;
			press = true;
			break;
		case ControlChangeEvent c:
			binding = $"cc:{c.Channel}:{(int)c.Controller}";
			value = c.ControllerValue;
			break;
		}
		if (binding == null)
		{
			return;
		}
		int v = value;
		bool isPress = press;
		string b = binding;
		_ui.Post(() => Handle(b, v, isPress));
	}

	// ---------- UI thread ----------

	internal void Handle(string binding, int value, bool notePress)
	{
		LastMessage = $"{Describe(binding)} = {value}";
		Action<string>? learn;
		bool continuous;
		lock (_gate)
		{
			learn = _learn;
			continuous = _learnContinuous;
		}
		bool cc = binding.StartsWith("cc:", StringComparison.Ordinal);
		int previous = -1;
		if (cc)
		{
			previous = _lastCc.TryGetValue(binding, out int p) ? p : -1;
			_lastCc[binding] = value;
		}
		if (learn != null)
		{
			// a fader or knob has to be a control (CC); a button can be a note or a control that jumps to "on"
			if (continuous ? cc : (notePress || (cc && value >= 64)))
			{
				lock (_gate)
				{
					_learn = null;
				}
				learn(binding);
				ApplySettings();
			}
			Changed?.Invoke(this, null);
			return;
		}
		Changed?.Invoke(this, null);
		foreach (Command a in Enum.GetValues<Command>())
		{
			if (Get(_settings, a) != binding)
			{
				continue;
			}
			if (IsContinuous(a))
			{
				if (cc)
				{
					Move(a, value);
				}
			}
			else if (notePress || (cc && value >= 64 && previous < 64))
			{
				_ = PressAsync(a);
			}
		}
	}

	private async System.Threading.Tasks.Task PressAsync(Command a)
	{
		try
		{
			NativeAudioPlayer? native = _playback.Player as NativeAudioPlayer;
			switch (a)
			{
			case Command.PlayPause:
				await _playback.TogglePlayPauseAsync();
				break;
			case Command.Next:
				await _playback.NextAsync();
				break;
			case Command.Previous:
				await _playback.PreviousAsync();
				break;
			case Command.FadeStop:
				if (native != null)
				{
					await native.FadeOutAndPauseAsync();
				}
				break;
			case Command.Cue:
				if (native != null)
				{
					string message = await native.ToggleCueAsync();
					Changed?.Invoke(this, message);
				}
				break;
			}
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose($"MIDI action {a} failed: {ex.Message}");
		}
	}

	private void Move(Command a, int value)
	{
		double x = Math.Clamp(value, 0, 127) / 127.0;
		switch (a)
		{
		case Command.Volume:
			_player.Volume = x;
			break;
		case Command.CueVolume:
			_settings.CueVolume = x;
			(_playback.Player as NativeAudioPlayer)?.ApplyOutputSettings();
			break;
		default:
			double db = KnobDb(value);
			if (a == Command.Low)
			{
				_low = db;
			}
			else if (a == Command.Mid)
			{
				_mid = db;
			}
			else
			{
				_high = db;
			}
			(_playback.Player as NativeAudioPlayer)?.SetDjEq(_low, _mid, _high);
			break;
		}
	}

	/// <summary>
	/// A DJ mixer EQ knob: the middle (64) is flat, with a small dead zone so "the middle" is easy to hit; all the way
	/// left cuts the band (the kill), all the way right adds +6 dB.
	/// </summary>
	public static double KnobDb(int value)
	{
		value = Math.Clamp(value, 0, 127);
		if (value >= 62 && value <= 66)
		{
			return 0;
		}
		if (value < 62)
		{
			double t = value / 62.0; // 0 → kill, 1 → flat
			return DjEq.MinDb * (1 - t) * (1 - t);
		}
		return DjEq.MaxDb * (value - 66) / 61.0;
	}

	private void SetStatus(string status)
	{
		if (Status == status)
		{
			return;
		}
		Status = status;
		Changed?.Invoke(this, null);
	}

	public void Dispose()
	{
		_watch?.Dispose();
		_watch = null;
		Close();
	}
}
