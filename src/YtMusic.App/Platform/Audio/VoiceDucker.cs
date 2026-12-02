using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using NAudio.CoreAudioApi;

namespace YtMusic.App.Platform.Audio;

/// <summary>
/// "Abaixar a música quando alguém fala": watches the level meters Windows keeps for every app that plays sound
/// (the same ones the volume mixer shows) and, while a voice or call app (Discord, Teams, Zoom, WhatsApp…) is playing
/// sound, asks the engine to bring Audial's own music down (<see cref="AudioEngine.DuckGain"/>). It only reads meters:
/// it never changes another app's volume, records nothing and sends nothing anywhere.
/// Runs on its own background thread, 20 times a second, only while the option is on.
/// </summary>
internal sealed class VoiceDucker
{
	public static VoiceDucker Instance { get; } = new VoiceDucker();

	/// <summary>Process names (lower case, no .exe) of the apps whose sound counts as someone talking.</summary>
	private static readonly HashSet<string> VoiceApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"discord", "discordptb", "discordcanary", "teams", "ms-teams", "zoom", "whatsapp", "slack", "telegram", "skype", "signal",
	};

	private const float Threshold = 0.025f; // peak level (0–1) that counts as voice, above line noise and soft clicks
	private static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(600); // stay down a moment after the last word
	private static readonly TimeSpan Rescan = TimeSpan.FromSeconds(2); // look for new apps / devices this often

	private readonly object _gate = new object();
	private Thread? _thread;
	private volatile bool _enabled;
	private volatile float _depth = 0.6f;
	private readonly Dictionary<int, bool> _isVoice = new Dictionary<int, bool>();

	/// <param name="depth">how much to take off while someone talks, 0–1 (0.6 = the music at 40 %)</param>
	public void Configure(bool enabled, double depth)
	{
		_depth = (float)Math.Clamp(double.IsFinite(depth) ? depth : 0.6, 0, 0.95);
		lock (_gate)
		{
			_enabled = enabled;
			if (enabled && _thread == null)
			{
				_thread = new Thread(Run) { IsBackground = true, Name = "Audial voice ducker", Priority = ThreadPriority.BelowNormal };
				_thread.SetApartmentState(ApartmentState.MTA);
				_thread.Start();
			}
		}
		if (!enabled)
		{
			AudioEngine.DuckGain = 1f;
		}
	}

	private void Run()
	{
		int self = Environment.ProcessId;
		List<AudioMeterInformation> meters = new List<AudioMeterInformation>();
		List<string> names = new List<string>();
		DateTime nextScan = DateTime.MinValue, lastVoice = DateTime.MinValue;
		bool ducking = false;
		using MMDeviceEnumerator enumerator = new MMDeviceEnumerator();
		while (true)
		{
			if (!_enabled)
			{
				lock (_gate)
				{
					if (!_enabled)
					{
						_thread = null;
						AudioEngine.DuckGain = 1f;
						return;
					}
				}
			}
			DateTime now = DateTime.UtcNow;
			try
			{
				if (now >= nextScan)
				{
					nextScan = now + Rescan;
					meters.Clear();
					names.Clear();
					// every active output: a call app often plays on the headset while the music plays elsewhere
					foreach (MMDevice device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
					{
						SessionCollection sessions = device.AudioSessionManager.Sessions;
						for (int i = 0; i < sessions.Count; i++)
						{
							AudioSessionControl s = sessions[i];
							int pid = (int)s.GetProcessID;
							if (pid == 0 || pid == self || !IsVoiceApp(pid, out string name))
							{
								continue;
							}
							meters.Add(s.AudioMeterInformation);
							names.Add(name);
						}
					}
				}
				float peak = 0;
				string who = "";
				for (int i = 0; i < meters.Count; i++)
				{
					float p = meters[i].MasterPeakValue;
					if (p > peak)
					{
						peak = p;
						who = names[i];
					}
				}
				if (peak > Threshold)
				{
					lastVoice = now;
				}
				bool talk = now - lastVoice < Hold;
				AudioEngine.DuckGain = talk ? 1 - _depth : 1f;
				if (talk != ducking)
				{
					ducking = talk;
					App.Diagnose(talk ? $"Voice ducking: down ({who})" : "Voice ducking: back up");
				}
			}
			catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidCastException || ex is ArgumentException)
			{
				// a device or session went away mid-read: look again on the next pass
				nextScan = DateTime.MinValue;
			}
			Thread.Sleep(50);
		}
	}

	/// <summary>Test hook (--duck-scan): logs every app with a sound session on every output, whether it counts as
	/// a voice app and its level, a few times. Reads meters only; plays and changes nothing.</summary>
	public static void Scan()
	{
		VoiceDucker probe = new VoiceDucker();
		using MMDeviceEnumerator enumerator = new MMDeviceEnumerator();
		for (int round = 0; round < 3; round++)
		{
			foreach (MMDevice device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
			{
				SessionCollection sessions = device.AudioSessionManager.Sessions;
				for (int i = 0; i < sessions.Count; i++)
				{
					AudioSessionControl s = sessions[i];
					int pid = (int)s.GetProcessID;
					bool voice = pid != 0 && probe.IsVoiceApp(pid, out _);
					App.Diagnose($"DUCK SCAN {device.FriendlyName} | {Lookup(pid)} ({pid}) voz={voice} nivel={s.AudioMeterInformation.MasterPeakValue:0.000}");
				}
			}
			Thread.Sleep(300);
		}
		App.Diagnose("DUCK SCAN DONE");
	}

	private bool IsVoiceApp(int pid, out string name)
	{
		name = "";
		if (_isVoice.TryGetValue(pid, out bool known))
		{
			if (known)
			{
				name = Lookup(pid);
			}
			return known;
		}
		name = Lookup(pid);
		bool voice = VoiceApps.Contains(name);
		if (_isVoice.Count > 512)
		{
			_isVoice.Clear();
		}
		_isVoice[pid] = voice;
		return voice;
	}

	private static string Lookup(int pid)
	{
		try
		{
			using Process p = Process.GetProcessById(pid);
			return p.ProcessName;
		}
		catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
		{
			return "";
		}
	}
}
