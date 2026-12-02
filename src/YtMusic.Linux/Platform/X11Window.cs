using System.Runtime.InteropServices;

namespace YtMusic.Linux.Platform;

/// <summary>
/// Esconde e mostra a janela principal pelo X11 (também no Wayland, onde o Uno roda pelo XWayland). O Uno 7 não
/// tira a janela da tela com AppWindow.Hide() nem a traz de volta com Restore() (testado no CachyOS/KDE), então o
/// "fechar vai para a bandeja" faz aqui o que o gerenciador de janelas entende:
///   esconder: XWithdrawWindow (some da tela e da barra de tarefas)
///   mostrar: XMapRaised + pedido _NET_ACTIVE_WINDOW (tira de minimizada e dá o foco, mesmo vindo da bandeja)
/// A janela é achada na lista do gerenciador (_NET_CLIENT_LIST) pela classe (WM_CLASS = ApplicationId) e pelo
/// título; o Uno não põe _NET_WM_PID. Fora do X11 (Windows, framebuffer) os métodos devolvem false.
/// </summary>
internal static class X11Window
{
	private const string Lib = "libX11.so.6";
	private const string WindowClass = "br.com.audial";

	private static IntPtr _display;
	private static readonly List<IntPtr> Hidden = new();

	[StructLayout(LayoutKind.Sequential)]
	private struct XClassHint
	{
		public IntPtr Name;
		public IntPtr Class;
	}

	/// <summary>XClientMessageEvent dentro do XEvent (que tem 24 longs = 192 bytes no 64 bits).</summary>
	[StructLayout(LayoutKind.Explicit, Size = 192)]
	private struct XClientMessageEvent
	{
		[FieldOffset(0)] public int Type;
		[FieldOffset(8)] public IntPtr Serial;
		[FieldOffset(16)] public int SendEvent;
		[FieldOffset(24)] public IntPtr Display;
		[FieldOffset(32)] public IntPtr Window;
		[FieldOffset(40)] public IntPtr MessageType;
		[FieldOffset(48)] public int Format;
		[FieldOffset(56)] public IntPtr Data0;
		[FieldOffset(64)] public IntPtr Data1;
		[FieldOffset(72)] public IntPtr Data2;
		[FieldOffset(80)] public IntPtr Data3;
		[FieldOffset(88)] public IntPtr Data4;
	}

	[DllImport(Lib)] private static extern IntPtr XOpenDisplay(IntPtr name);
	[DllImport(Lib)] private static extern IntPtr XDefaultRootWindow(IntPtr display);
	[DllImport(Lib)] private static extern int XDefaultScreen(IntPtr display);
	[DllImport(Lib)] private static extern IntPtr XInternAtom(IntPtr display, string name, bool onlyIfExists);
	[DllImport(Lib)] private static extern int XQueryTree(IntPtr display, IntPtr window, out IntPtr root, out IntPtr parent, out IntPtr children, out uint count);
	[DllImport(Lib)] private static extern int XGetWindowProperty(IntPtr display, IntPtr window, IntPtr property, long offset, long length, bool delete, IntPtr type,
		out IntPtr actualType, out int actualFormat, out ulong items, out ulong bytesAfter, out IntPtr data);
	[DllImport(Lib)] private static extern int XFetchName(IntPtr display, IntPtr window, out IntPtr name);
	[DllImport(Lib)] private static extern int XGetClassHint(IntPtr display, IntPtr window, out XClassHint hint);
	[DllImport(Lib)] private static extern int XFree(IntPtr data);
	[DllImport(Lib)] private static extern int XWithdrawWindow(IntPtr display, IntPtr window, int screen);
	[DllImport(Lib)] private static extern int XMapRaised(IntPtr display, IntPtr window);
	[DllImport(Lib)] private static extern int XSendEvent(IntPtr display, IntPtr window, bool propagate, IntPtr mask, ref XClientMessageEvent ev);
	[DllImport(Lib)] private static extern int XFlush(IntPtr display);

	private static bool Available => OperatingSystem.IsLinux() && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"));

	private static bool Open()
	{
		if (!Available)
		{
			return false;
		}
		if (_display == IntPtr.Zero)
		{
			_display = XOpenDisplay(IntPtr.Zero);
		}
		return _display != IntPtr.Zero;
	}

	/// <summary>Tira da tela a janela principal (pelo título). False se não deu (aí o chamador minimiza).</summary>
	public static bool Hide(string title)
	{
		try
		{
			if (!Open())
			{
				return false;
			}
			List<IntPtr> windows = Find(title);
			foreach (IntPtr w in windows)
			{
				XWithdrawWindow(_display, w, XDefaultScreen(_display));
			}
			XFlush(_display);
			lock (Hidden)
			{
				Hidden.Clear();
				Hidden.AddRange(windows);
			}
			return windows.Count > 0;
		}
		catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
		{
			return false;
		}
	}

	/// <summary>Traz de volta o que <see cref="Hide"/> escondeu, ou só ativa a janela (tira de minimizada, dá foco).</summary>
	public static bool Show(string title)
	{
		try
		{
			if (!Open())
			{
				return false;
			}
			IntPtr[] windows;
			lock (Hidden)
			{
				windows = Hidden.Count > 0 ? Hidden.ToArray() : Find(title).ToArray();
				Hidden.Clear();
			}
			foreach (IntPtr w in windows)
			{
				XMapRaised(_display, w);
				Activate(w);
			}
			XFlush(_display);
			return windows.Length > 0;
		}
		catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
		{
			return false;
		}
	}

	[DllImport(Lib)] private static extern int XChangeProperty(IntPtr display, IntPtr window, IntPtr property, IntPtr type, int format, int mode, IntPtr[] data, int count);

	/// <summary>
	/// Põe o logo na janela (_NET_WM_ICON: largura, altura e os pixels ARGB, cada um num "long"), em 32, 64 e 128 px.
	/// É o que a barra de tarefas e a barra de título usam para janelas do X11/XWayland. False se a janela ainda não existe.
	/// </summary>
	public static bool SetIcon(string title, string pngPath)
	{
		try
		{
			if (!Open() || !File.Exists(pngPath))
			{
				return false;
			}
			List<IntPtr> windows = Find(title);
			if (windows.Count == 0)
			{
				return false;
			}
			using SkiaSharp.SKBitmap? source = SkiaSharp.SKBitmap.Decode(pngPath);
			if (source == null)
			{
				return false;
			}
			var data = new List<IntPtr>();
			foreach (int size in new[] { 32, 64, 128 })
			{
				using SkiaSharp.SKBitmap icon = source.Resize(new SkiaSharp.SKImageInfo(size, size, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Unpremul),
					new SkiaSharp.SKSamplingOptions(SkiaSharp.SKCubicResampler.Mitchell));
				data.Add((IntPtr)size);
				data.Add((IntPtr)size);
				for (int y = 0; y < size; y++)
				{
					for (int x = 0; x < size; x++)
					{
						SkiaSharp.SKColor c = icon.GetPixel(x, y);
						data.Add((IntPtr)(long)((uint)c.Alpha << 24 | (uint)c.Red << 16 | (uint)c.Green << 8 | c.Blue));
					}
				}
			}
			IntPtr atom = XInternAtom(_display, "_NET_WM_ICON", false);
			const long XA_CARDINAL = 6;
			const int PropModeReplace = 0;
			IntPtr[] array = data.ToArray();
			foreach (IntPtr w in windows)
			{
				XChangeProperty(_display, w, atom, (IntPtr)XA_CARDINAL, 32, PropModeReplace, array, array.Length);
			}
			XFlush(_display);
			return true;
		}
		catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
		{
			return false;
		}
	}

	/// <summary>Pedido EWMH _NET_ACTIVE_WINDOW ao gerenciador; fonte 2 ("pager") para a bandeja poder dar o foco.</summary>
	private static void Activate(IntPtr window)
	{
		const int ClientMessage = 33;
		const long SubstructureRedirectMask = 1L << 20, SubstructureNotifyMask = 1L << 19;
		var ev = new XClientMessageEvent
		{
			Type = ClientMessage,
			SendEvent = 1,
			Display = _display,
			Window = window,
			MessageType = XInternAtom(_display, "_NET_ACTIVE_WINDOW", false),
			Format = 32,
			Data0 = (IntPtr)2,
			Data1 = IntPtr.Zero, // CurrentTime
			Data2 = IntPtr.Zero,
		};
		XSendEvent(_display, XDefaultRootWindow(_display), false, (IntPtr)(SubstructureRedirectMask | SubstructureNotifyMask), ref ev);
	}

	/// <summary>Janelas do Audial com esse título: primeiro na lista do gerenciador; sem ela, varrendo a árvore.</summary>
	private static List<IntPtr> Find(string title)
	{
		IEnumerable<IntPtr> candidates = ClientList();
		if (!candidates.Any())
		{
			var tree = new List<IntPtr>(Children(XDefaultRootWindow(_display)));
			foreach (IntPtr top in tree.ToArray())
			{
				tree.AddRange(Children(top));
			}
			candidates = tree;
		}
		return candidates.Where(w => Class(w) == WindowClass && Name(w) == title).ToList();
	}

	private static List<IntPtr> ClientList()
	{
		const long XA_WINDOW = 33;
		var list = new List<IntPtr>();
		IntPtr atom = XInternAtom(_display, "_NET_CLIENT_LIST", false);
		if (XGetWindowProperty(_display, XDefaultRootWindow(_display), atom, 0, 4096, false, (IntPtr)XA_WINDOW,
			out _, out int format, out ulong items, out _, out IntPtr data) != 0 || data == IntPtr.Zero)
		{
			return list;
		}
		// formato 32 do Xlib = um "long" do C por item (8 bytes no Linux 64 bits)
		if (format == 32)
		{
			for (ulong i = 0; i < items; i++)
			{
				list.Add(Marshal.ReadIntPtr(data, (int)i * IntPtr.Size));
			}
		}
		XFree(data);
		return list;
	}

	private static IntPtr[] Children(IntPtr window)
	{
		if (XQueryTree(_display, window, out _, out _, out IntPtr children, out uint count) == 0 || children == IntPtr.Zero)
		{
			return Array.Empty<IntPtr>();
		}
		var result = new IntPtr[count];
		for (int i = 0; i < count; i++)
		{
			result[i] = Marshal.ReadIntPtr(children, i * IntPtr.Size);
		}
		XFree(children);
		return result;
	}

	private static string? Class(IntPtr window)
	{
		if (XGetClassHint(_display, window, out XClassHint hint) == 0)
		{
			return null;
		}
		string? value = hint.Class == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(hint.Class);
		if (hint.Name != IntPtr.Zero)
		{
			XFree(hint.Name);
		}
		if (hint.Class != IntPtr.Zero)
		{
			XFree(hint.Class);
		}
		return value;
	}

	private static string? Name(IntPtr window)
	{
		if (XFetchName(_display, window, out IntPtr name) == 0 || name == IntPtr.Zero)
		{
			return null;
		}
		string? text = Marshal.PtrToStringUTF8(name);
		XFree(name);
		return text;
	}
}
