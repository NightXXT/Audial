using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Playback;
using YtMusic.Presentation.ViewModels;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform.Games;

/// <summary>
/// Wheel/joystick buttons for Modo Cabine, read in the background with Raw Input (HID, RIDEV_INPUTSINK) on a thread of its
/// own. Only game controllers (generic desktop joystick, gamepad, multi-axis); never the keyboard or the mouse.
/// A binding is "VID:PID#button#device name". Active only while Modo Cabine is on (or while learning a button).
/// </summary>
public sealed class GameButtons : IDisposable
{
	public enum Kind
	{
		Next,
		Previous,
		PlayPause,
		Cabin,
	}

	private readonly AppSettings _settings;

	private readonly PlaybackCoordinator _playback;

	private readonly IUiDispatcher _ui;

	private readonly SettingsViewModel _vm;

	private readonly Dictionary<IntPtr, Device> _devices = new Dictionary<IntPtr, Device>();

	private readonly object _gate = new object();

	private Thread? _thread;

	private IntPtr _hwnd;

	private Action<string>? _learn;

	private WndProc? _proc; // kept alive while the window exists

	private static int s_classes;

	private static IntPtr s_owner; // the window Raw Input is registered to (one per process)

	public GameButtons(AppSettings settings, PlaybackCoordinator playback, IUiDispatcher ui, SettingsViewModel vm)
	{
		_settings = settings;
		_playback = playback;
		_ui = ui;
		_vm = vm;
	}

	public static string? Get(AppSettings s, Kind kind) => kind switch
	{
		Kind.Next => s.WheelButtonNext,
		Kind.Previous => s.WheelButtonPrevious,
		Kind.PlayPause => s.WheelButtonPlayPause,
		_ => s.WheelButtonCabin,
	};

	public static void Set(AppSettings s, Kind kind, string? value)
	{
		switch (kind)
		{
			case Kind.Next: s.WheelButtonNext = value; break;
			case Kind.Previous: s.WheelButtonPrevious = value; break;
			case Kind.PlayPause: s.WheelButtonPlayPause = value; break;
			default: s.WheelButtonCabin = value; break;
		}
	}

	/// <summary>"Logitech G27 · botão 5", or "Nenhum".</summary>
	public static string Describe(string? binding)
	{
		if (string.IsNullOrEmpty(binding))
		{
			return L.T("Nenhum");
		}
		string[] p = binding.Split('#', 3);
		return p.Length == 3 ? L.F("{0} · botão {1}", p[2], p[1]) : binding;
	}

	public void ApplySettings()
	{
		bool want;
		lock (_gate)
		{
			want = _settings.CabinModeEnabled || _learn != null;
		}
		if (want)
		{
			Start();
		}
		else
		{
			Stop();
		}
	}

	/// <summary>The next button pressed on any game controller is handed to <paramref name="done"/> (on the UI thread).</summary>
	public void Learn(Action<string> done)
	{
		lock (_gate)
		{
			_learn = done;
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

	private void Start()
	{
		lock (_gate)
		{
			if (_thread != null)
			{
				return;
			}
			_thread = new Thread(Run) { IsBackground = true, Name = "Audial game buttons" };
			_thread.Start();
		}
	}

	private void Stop()
	{
		Thread? t;
		lock (_gate)
		{
			t = _thread;
			_thread = null;
			if (_hwnd != IntPtr.Zero)
			{
				PostMessageW(_hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
			}
		}
		t?.Join(2000);
	}

	private void Run()
	{
		_proc = WindowProc;
		// A class of its own per start: the class holds the window procedure, and a new session builds a new instance.
		string cls = "AudialGameButtons" + Interlocked.Increment(ref s_classes);
		var wc = new WNDCLASSW { lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc), hInstance = GetModuleHandleW(null), lpszClassName = cls };
		RegisterClassW(ref wc);
		IntPtr hwnd = CreateWindowExW(WS_EX_TOOLWINDOW, cls, "", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
		if (hwnd == IntPtr.Zero)
		{
			UnregisterClassW(cls, wc.hInstance);
			App.Diagnose("Game buttons: window failed " + Marshal.GetLastWin32Error());
			return;
		}
		var rid = new RAWINPUTDEVICE[]
		{
			new RAWINPUTDEVICE { usUsagePage = 1, usUsage = 4, dwFlags = RIDEV_INPUTSINK | RIDEV_DEVNOTIFY, hwndTarget = hwnd },
			new RAWINPUTDEVICE { usUsagePage = 1, usUsage = 5, dwFlags = RIDEV_INPUTSINK | RIDEV_DEVNOTIFY, hwndTarget = hwnd },
			new RAWINPUTDEVICE { usUsagePage = 1, usUsage = 8, dwFlags = RIDEV_INPUTSINK | RIDEV_DEVNOTIFY, hwndTarget = hwnd },
		};
		if (!RegisterRawInputDevices(rid, (uint)rid.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
		{
			App.Diagnose("Game buttons: RegisterRawInputDevices failed " + Marshal.GetLastWin32Error());
			DestroyWindow(hwnd);
			UnregisterClassW(cls, wc.hInstance);
			return;
		}
		s_owner = hwnd;
		lock (_gate)
		{
			_hwnd = hwnd;
			if (_thread == null) // stopped while starting
			{
				PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
			}
		}
		App.Diagnose("Game buttons: listening");
		while (GetMessageW(out MSG msg, IntPtr.Zero, 0, 0) > 0)
		{
			DispatchMessageW(ref msg);
		}
		// Registration is per process: leave it alone when a newer instance (new session) already took it over.
		if (Interlocked.CompareExchange(ref s_owner, IntPtr.Zero, hwnd) == hwnd)
		{
			for (int i = 0; i < rid.Length; i++)
			{
				rid[i].dwFlags = RIDEV_REMOVE;
				rid[i].hwndTarget = IntPtr.Zero;
			}
			RegisterRawInputDevices(rid, (uint)rid.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
		}
		UnregisterClassW(cls, wc.hInstance);
		lock (_gate)
		{
			_hwnd = IntPtr.Zero;
		}
		_devices.Clear();
		App.Diagnose("Game buttons: stopped");
	}

	private IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
	{
		try
		{
			switch (msg)
			{
				case WM_INPUT:
					OnInput(lParam);
					break;
				case WM_INPUT_DEVICE_CHANGE:
					_devices.Remove(lParam);
					break;
				case WM_CLOSE:
					DestroyWindow(hwnd);
					return IntPtr.Zero;
				case WM_DESTROY:
					PostQuitMessage(0);
					return IntPtr.Zero;
			}
		}
		catch (Exception ex)
		{
			App.Diagnose("Game buttons: " + ex.Message);
		}
		return DefWindowProcW(hwnd, msg, wParam, lParam);
	}

	private unsafe void OnInput(IntPtr hRaw)
	{
		uint headerSize = (uint)sizeof(RAWINPUTHEADER);
		uint size = 0;
		GetRawInputData(hRaw, RID_INPUT, null, ref size, headerSize);
		if (size < headerSize + 8)
		{
			return;
		}
		byte[] buffer = new byte[size];
		fixed (byte* b = buffer)
		{
			if (GetRawInputData(hRaw, RID_INPUT, b, ref size, headerSize) == uint.MaxValue)
			{
				return;
			}
			var header = (RAWINPUTHEADER*)b;
			if (header->dwType != RIM_TYPEHID)
			{
				return;
			}
			Device? dev = GetDevice(header->hDevice);
			if (dev == null)
			{
				return;
			}
			uint reportSize = *(uint*)(b + headerSize);
			uint count = *(uint*)(b + headerSize + 4);
			byte* report = b + headerSize + 8;
			for (uint r = 0; r < count && headerSize + 8 + (r + 1) * reportSize <= size; r++)
			{
				HandleReport(dev, report + r * reportSize, reportSize);
			}
		}
	}

	private unsafe void HandleReport(Device dev, byte* report, uint length)
	{
		uint n = (uint)dev.Usages.Length;
		fixed (byte* pre = dev.Preparsed)
		fixed (ushort* list = dev.Usages)
		{
			if (HidP_GetUsages(0, 0x09, 0, list, ref n, (IntPtr)pre, report, length) != HIDP_STATUS_SUCCESS)
			{
				return; // e.g. another report ID without the buttons
			}
		}
		var now = new HashSet<int>();
		for (int i = 0; i < n; i++)
		{
			now.Add(dev.Usages[i]);
		}
		long t = Environment.TickCount64;
		foreach (int button in now)
		{
			if (!dev.Down.Contains(button))
			{
				// Worn switches chatter (press-release-press within a few ms): one press per 150 ms.
				if (dev.LastPress.TryGetValue(button, out long last) && t - last < 150)
				{
					continue;
				}
				dev.LastPress[button] = t;
				Pressed(dev, button);
			}
		}
		dev.Down = now;
	}

	private void Pressed(Device dev, int button)
	{
		string binding = dev.Id + "#" + button + "#" + dev.Name;
		Action<string>? learn;
		lock (_gate)
		{
			learn = _learn;
			_learn = null;
		}
		if (learn != null)
		{
			App.Diagnose("Game buttons: learned " + binding);
			_ui.Post(() => learn(binding));
			if (!_settings.CabinModeEnabled)
			{
				ThreadPool.QueueUserWorkItem(_ => ApplySettings());
			}
			return;
		}
		App.Diagnose("Game buttons: press " + binding);
		if (!_settings.CabinModeEnabled)
		{
			return;
		}
		string key = dev.Id + "#" + button + "#";
		foreach (Kind kind in Enum.GetValues<Kind>())
		{
			string? b = Get(_settings, kind);
			if (b == null || !b.StartsWith(key, StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			App.Diagnose("Game buttons: " + kind);
			switch (kind)
			{
				case Kind.Next: Post(() => _playback.NextAsync()); break;
				case Kind.Previous: Post(() => _playback.PreviousAsync()); break;
				case Kind.PlayPause: Post(() => _playback.TogglePlayPauseAsync()); break;
				default: _ui.Post(() => _vm.CabinInside = !_vm.CabinInside); break;
			}
		}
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

	private unsafe Device? GetDevice(IntPtr h)
	{
		if (_devices.TryGetValue(h, out Device? dev))
		{
			return dev.Usages.Length == 0 ? null : dev;
		}
		dev = new Device();
		_devices[h] = dev;
		uint chars = 0;
		GetRawInputDeviceInfoW(h, RIDI_DEVICENAME, null, ref chars);
		char[] name = new char[chars + 1];
		fixed (char* p = name)
		{
			GetRawInputDeviceInfoW(h, RIDI_DEVICENAME, p, ref chars);
		}
		string path = new string(name).TrimEnd('\0');
		Match m = Regex.Match(path, "VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
		dev.Id = m.Success ? (m.Groups[1].Value + ":" + m.Groups[2].Value).ToUpperInvariant() : path;
		dev.Name = ProductName(path) ?? (L.T("Controle ") + dev.Id);
		uint bytes = 0;
		GetRawInputDeviceInfoW(h, RIDI_PREPARSEDDATA, null, ref bytes);
		if (bytes == 0)
		{
			return null;
		}
		dev.Preparsed = new byte[bytes];
		fixed (byte* p = dev.Preparsed)
		{
			if (GetRawInputDeviceInfoW(h, RIDI_PREPARSEDDATA, p, ref bytes) == uint.MaxValue)
			{
				return null;
			}
			uint max = HidP_MaxUsageListLength(0, 0x09, (IntPtr)p);
			dev.Usages = new ushort[max];
		}
		App.Diagnose($"Game buttons: device {dev.Id} \"{dev.Name}\", {dev.Usages.Length} buttons");
		return dev.Usages.Length == 0 ? null : dev;
	}

	private static unsafe string? ProductName(string path)
	{
		using Microsoft.Win32.SafeHandles.SafeFileHandle f = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
		if (f.IsInvalid)
		{
			return null;
		}
		char* buf = stackalloc char[128];
		if (!HidD_GetProductString(f, buf, 254))
		{
			return null;
		}
		string s = new string(buf).Trim();
		return s.Length == 0 ? null : s;
	}

	public void Dispose()
	{
		lock (_gate)
		{
			_learn = null;
		}
		Stop();
	}

	private sealed class Device
	{
		public string Id = "";

		public string Name = "";

		public byte[] Preparsed = Array.Empty<byte>();

		public ushort[] Usages = Array.Empty<ushort>();

		public HashSet<int> Down = new HashSet<int>();

		public Dictionary<int, long> LastPress = new Dictionary<int, long>();
	}

	// --- Win32 ---

	private const uint WM_CLOSE = 0x0010, WM_DESTROY = 0x0002, WM_INPUT = 0x00FF, WM_INPUT_DEVICE_CHANGE = 0x00FE;

	private const uint RIDEV_REMOVE = 0x01, RIDEV_INPUTSINK = 0x100, RIDEV_DEVNOTIFY = 0x2000;

	private const uint RID_INPUT = 0x10000003, RIM_TYPEHID = 2;

	private const uint RIDI_DEVICENAME = 0x20000007, RIDI_PREPARSEDDATA = 0x20000005;

	private const uint WS_EX_TOOLWINDOW = 0x80;

	private const int HIDP_STATUS_SUCCESS = 0x00110000;

	private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

	[StructLayout(LayoutKind.Sequential)]
	private struct RAWINPUTDEVICE
	{
		public ushort usUsagePage;
		public ushort usUsage;
		public uint dwFlags;
		public IntPtr hwndTarget;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct RAWINPUTHEADER
	{
		public uint dwType;
		public uint dwSize;
		public IntPtr hDevice;
		public IntPtr wParam;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct WNDCLASSW
	{
		public uint style;
		public IntPtr lpfnWndProc;
		public int cbClsExtra;
		public int cbWndExtra;
		public IntPtr hInstance;
		public IntPtr hIcon;
		public IntPtr hCursor;
		public IntPtr hbrBackground;
		public string? lpszMenuName;
		public string lpszClassName;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct MSG
	{
		public IntPtr hwnd;
		public uint message;
		public IntPtr wParam;
		public IntPtr lParam;
		public uint time;
		public int x, y;
	}

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);

	[DllImport("user32.dll")]
	private static extern unsafe uint GetRawInputData(IntPtr hRawInput, uint command, byte* data, ref uint size, uint headerSize);

	[DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
	private static extern unsafe uint GetRawInputDeviceInfoW(IntPtr device, uint command, void* data, ref uint size);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern ushort RegisterClassW(ref WNDCLASSW wc);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern IntPtr CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern bool UnregisterClassW(string cls, IntPtr instance);

	[DllImport("user32.dll")]
	private static extern bool DestroyWindow(IntPtr hwnd);

	[DllImport("user32.dll")]
	private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

	[DllImport("user32.dll")]
	private static extern int GetMessageW(out MSG msg, IntPtr hwnd, uint min, uint max);

	[DllImport("user32.dll")]
	private static extern IntPtr DispatchMessageW(ref MSG msg);

	[DllImport("user32.dll")]
	private static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

	[DllImport("user32.dll")]
	private static extern void PostQuitMessage(int code);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern IntPtr GetModuleHandleW(string? name);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

	[DllImport("hid.dll")]
	private static extern unsafe bool HidD_GetProductString(Microsoft.Win32.SafeHandles.SafeFileHandle device, char* buffer, uint bytes);

	[DllImport("hid.dll")]
	private static extern unsafe int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection, ushort* usages, ref uint length, IntPtr preparsed, byte* report, uint reportLength);

	[DllImport("hid.dll")]
	private static extern uint HidP_MaxUsageListLength(int reportType, ushort usagePage, IntPtr preparsed);
}
