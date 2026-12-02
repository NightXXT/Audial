using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace YtMusic.App.Platform.Lighting;

/// <summary>
/// Razer Chroma through the SDK that Razer Synapse installs (RzChromaSDK64.dll in System32): keyboards, mice, mouse
/// pads, headsets, keypads and Chroma Link devices. Unlike Windows Dynamic Lighting, it keeps working with Audial in the
/// background (Synapse gives the lights to the Chroma app that was used last).
/// The SDK does not say which kinds are plugged in, so every kind gets a frame; the ones that are missing just ignore it.
/// </summary>
internal sealed class RazerChromaBackend : ILightBackend
{
	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int InitFn();

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int CreateEffectFn(int effect, int[] param, IntPtr effectId);

	// RzChromaSDKTypes.h: the "custom" effect of each kind and its size
	private const int KeyboardCustom = 2;    // COLORREF[6][22]

	private const int MouseCustom2 = 8;      // COLORREF[9][7]

	private const int MousepadCustom = 2;    // COLORREF[15]

	private const int HeadsetCustom = 3;     // COLORREF[5]

	private const int KeypadCustom = 2;      // COLORREF[4][5]

	private const int ChromaLinkCustom = 1;  // COLORREF[5]

	private sealed class Surface : LightSurface
	{
		private readonly CreateEffectFn _create;

		private readonly int _effect;

		private readonly int[] _buffer;

		public Surface(string name, CreateEffectFn create, int effect, (float[] X, float[] Y) layout)
			: base(name, layout.X, layout.Y)
		{
			_create = create;
			_effect = effect;
			_buffer = new int[layout.X.Length];
		}

		protected override TimeSpan Interval => TimeSpan.FromMilliseconds(50);

		protected override void Send()
		{
			for (int i = 0; i < _buffer.Length; i++)
			{
				_buffer[i] = ColorRef(Colors[i]);
			}
			_create(_effect, _buffer, IntPtr.Zero);
		}
	}

	private IntPtr _library;

	private InitFn? _uninit;

	private IReadOnlyList<LightSurface> _surfaces = Array.Empty<LightSurface>();

	public string Name => "Razer Chroma";

	public IReadOnlyList<LightSurface> Surfaces => _surfaces;

	public event EventHandler? Changed;

	public void Start()
	{
		if (_library != IntPtr.Zero || !NativeLibrary.TryLoad("RzChromaSDK64.dll", typeof(RazerChromaBackend).Assembly, DllImportSearchPath.System32, out IntPtr library))
		{
			return;
		}
		try
		{
			InitFn init = Get<InitFn>(library, "Init");
			int result = init();
			if (result != 0)
			{
				App.Diagnose("Razer Chroma: Init returned " + result);
				NativeLibrary.Free(library);
				return;
			}
			_library = library;
			_uninit = Get<InitFn>(library, "UnInit");
			List<LightSurface> surfaces = new List<LightSurface>();
			Add(surfaces, "Teclado Razer", "CreateKeyboardEffect", KeyboardCustom, LightSurface.GridLayout(6, 22));
			Add(surfaces, "Mouse Razer", "CreateMouseEffect", MouseCustom2, LightSurface.GridLayout(9, 7));
			Add(surfaces, "Mousepad Razer", "CreateMousepadEffect", MousepadCustom, LightSurface.GridLayout(1, 15));
			Add(surfaces, "Headset Razer", "CreateHeadsetEffect", HeadsetCustom, LightSurface.GridLayout(1, 5));
			Add(surfaces, "Keypad Razer", "CreateKeypadEffect", KeypadCustom, LightSurface.GridLayout(4, 5));
			Add(surfaces, "Chroma Link", "CreateChromaLinkEffect", ChromaLinkCustom, LightSurface.GridLayout(1, 5));
			_surfaces = surfaces;
			App.Diagnose("Razer Chroma: connected");
			Changed?.Invoke(this, EventArgs.Empty);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("Razer Chroma unavailable: " + ex.Message);
			Dispose();
		}
	}

	private void Add(List<LightSurface> surfaces, string name, string export, int effect, (float[] X, float[] Y) layout)
	{
		if (NativeLibrary.TryGetExport(_library, export, out IntPtr address))
		{
			surfaces.Add(new Surface(name, Marshal.GetDelegateForFunctionPointer<CreateEffectFn>(address), effect, layout));
		}
	}

	private static T Get<T>(IntPtr library, string export) where T : Delegate
	{
		return Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, export));
	}

	public void Dispose()
	{
		_surfaces = Array.Empty<LightSurface>();
		IntPtr library = _library;
		_library = IntPtr.Zero;
		if (library == IntPtr.Zero)
		{
			return;
		}
		try
		{
			// hands the lights back to Synapse
			_uninit?.Invoke();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
		}
		_uninit = null;
		NativeLibrary.Free(library);
	}
}
