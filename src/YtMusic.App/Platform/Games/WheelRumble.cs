using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Vortice.DirectInput;
using YtMusic.App.Platform.Audio;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;

namespace YtMusic.App.Platform.Games;

/// <summary>
/// "Grave no volante" (Modo Cabine): in a real truck with the music loud, the bass shakes the cab and you feel it in the
/// wheel. This plays a light vibration on a force-feedback wheel (G27 and others) that follows the bass and the beat of
/// what is heard right now (the same live meter the lights use, stamped with the moment the sound leaves the speakers).
/// It runs only while Modo Cabine says the truck is live (game not paused, ignition on) and the music plays; the rest of
/// the time the wheel is let go, so the game's own force feedback is untouched. The game keeps its road feel: Windows
/// mixes both effects on the wheel.
/// </summary>
public sealed class WheelRumble : IDisposable
{
	private const int PeriodUs = 25_000; // a 40 Hz shake: low enough for the wheel's motors, reads as bass

	private const int MaxMagnitude = 6_000; // of 10 000: at 100 % strength still a rumble, never a jolt

	private const double LeadSeconds = 0.035; // the wheel motor reacts about this late

	[DllImport("winmm.dll")]
	private static extern uint timeBeginPeriod(uint ms);

	[DllImport("winmm.dll")]
	private static extern uint timeEndPeriod(uint ms);

	private readonly AppSettings _settings;

	private readonly PlaybackCoordinator _playback;

	private readonly GameRadioServer _radio;

	private readonly object _gate = new object();

	private Thread? _thread;

	private volatile bool _active;

	private volatile bool _disposed;

	public WheelRumble(AppSettings settings, PlaybackCoordinator playback, GameRadioServer radio)
	{
		_settings = settings;
		_playback = playback;
		_radio = radio;
	}

	/// <summary>Set by Modo Cabine ten times a second: true while the truck is live and the option is on.</summary>
	public void SetActive(bool active)
	{
		_active = active && !_disposed;
		if (!_active)
		{
			return;
		}
		lock (_gate)
		{
			if (_thread == null)
			{
				_thread = new Thread(Run) { IsBackground = true, Name = "Audial wheel rumble" };
				_thread.Start();
			}
		}
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern IntPtr CreateWindowExW(int exStyle, string className, string windowName, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool DestroyWindow(IntPtr hwnd);

	private void Run()
	{
		// DirectInput wants a top-level window of this thread; an invisible one is enough (background access)
		IntPtr hwnd = CreateWindowExW(0, "STATIC", "Audial grave no volante", 0, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
		IDirectInput8? input = null;
		try
		{
			input = DInput.DirectInput8Create();
			while (!_disposed)
			{
				if (!_active)
				{
					Thread.Sleep(100);
					continue;
				}
				try
				{
					Drive(input, hwnd);
				}
				catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException || ex is COMException || ex is InvalidOperationException)
				{
					// the game takes the wheel back when its window gets the focus again (alt+tab, another window opening):
					// pick it up again shortly
					App.Diagnose("Wheel rumble: " + ex.Message);
					Thread.Sleep(1000);
				}
			}
		}
		catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException || ex is COMException || ex is DllNotFoundException)
		{
			App.Diagnose("Wheel rumble: DirectInput unavailable (" + ex.Message + ")");
		}
		finally
		{
			input?.Dispose();
			if (hwnd != IntPtr.Zero)
			{
				DestroyWindow(hwnd);
			}
			lock (_gate)
			{
				_thread = null;
			}
		}
	}

	/// <summary>Holds the wheel and shakes it with the bass until the truck stops being live.</summary>
	private void Drive(IDirectInput8 input, IntPtr hwnd)
	{
		DeviceInstance? found = input.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.ForceFeedback | DeviceEnumerationFlags.AttachedOnly).FirstOrDefault();
		if (found == null)
		{
			// no force-feedback wheel plugged in: look again in a while
			Thread.Sleep(5000);
			return;
		}
		using IDirectInputDevice8 wheel = input.CreateDevice(found.InstanceGuid);
		wheel.SetDataFormat<RawJoystickState>();
		wheel.SetCooperativeLevel(hwnd, CooperativeLevel.Background | CooperativeLevel.Exclusive).CheckError();
		wheel.Acquire().CheckError();
		App.Diagnose("Wheel rumble: on " + found.ProductName);
		LiveMeter? meter = (_playback.Player as NativeAudioPlayer)?.Meter;
		PeriodicForce shake = new PeriodicForce { Magnitude = 0, Offset = 0, Phase = 0, Period = PeriodUs };
		EffectParameters parameters = new EffectParameters
		{
			Flags = EffectFlags.Cartesian | EffectFlags.ObjectOffsets,
			Duration = -1, // INFINITE: one effect for the whole drive, only its strength changes
			Gain = 10_000,
			SamplePeriod = 0,
			TriggerButton = -1,
			TriggerRepeatInterval = 0,
			Axes = new[] { 0 },
			Directions = new[] { 0 },
			Parameters = shake,
		};
		using IDirectInputEffect effect = wheel.CreateEffect(EffectGuid.Sine, parameters);
		effect.Start(1, EffectPlayFlags.None);
		float level;
		int sent = 0;
		// a 4 ms loop needs the 1 ms timer while it runs (the default tick is 15.6 ms: thumps would land late and uneven)
		timeBeginPeriod(1);
		int peak = 0, updates = 0;
		long statsAt = Environment.TickCount64;
		bool onRadio = false;
		long radioCheckedAt = 0;
		try
		{
			while (_active && !_disposed)
			{
				level = 0;
				if (Environment.TickCount64 - radioCheckedAt >= 500)
				{
					radioCheckedAt = Environment.TickCount64;
					bool tuned = _radio.Listeners > 0;
					if (tuned != onRadio)
					{
						App.Diagnose("Wheel rumble: " + (tuned ? $"game radio tuned in, waiting {_settings.WheelRumbleRadioDelay:0.0} s" : "game radio off, following Audial's own output"));
					}
					onRadio = tuned;
				}
				if (meter != null && _playback.Player.State == PlayerState.Playing)
				{
					// look a little ahead: the wheel's motor needs a moment to spin up, so the thump lands with the kick
					// heard on the game's radio, the music comes out that much later than from Audial itself
					double at = LiveMeter.Now + LeadSeconds - (onRadio ? Math.Clamp(_settings.WheelRumbleRadioDelay, 0, 8) : 0);
					MeterFrame f = meter.At(at);
					// like a DualSense: the wheel follows the shape of the deep bass itself (its attacks), so each kick is
					// a thump that fades as the drum does, and nothing has to guess where the beat is
					level = f.Haptic;
				}
				float strength = (float)Math.Clamp(_settings.WheelRumbleStrength, 0, 1);
				int magnitude = (int)(level * strength * MaxMagnitude);
				if (magnitude < 120)
				{
					magnitude = 0;
				}
				if (Math.Abs(magnitude - sent) >= 200 || (magnitude == 0 && sent != 0))
				{
					shake.Magnitude = magnitude;
					parameters.Parameters = shake;
					effect.SetParameters(parameters, EffectParameterFlags.TypeSpecificParameters | EffectParameterFlags.NoRestart);
					sent = magnitude;
					updates++;
				}
				peak = Math.Max(peak, magnitude);
				if (Environment.TickCount64 - statsAt >= 2000)
				{
					App.Diagnose($"Wheel rumble: peak {peak * 100 / 10_000}% of the wheel's force, {updates} updates in 2 s");
					peak = 0;
					updates = 0;
					statsAt = Environment.TickCount64;
				}
				Thread.Sleep(4);
			}
		}
		finally
		{
			timeEndPeriod(1);
			try
			{
				effect.Stop();
				wheel.Unacquire();
			}
			catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException || ex is COMException)
			{
			}
			App.Diagnose("Wheel rumble: off");
		}
	}

	public void Dispose()
	{
		_disposed = true;
		_active = false;
	}
}
