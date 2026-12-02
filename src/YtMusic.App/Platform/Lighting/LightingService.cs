using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI;
using YtMusic.App.Platform.Audio;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;

namespace YtMusic.App.Platform.Lighting;

/// <summary>
/// "Luz que dança" on RGB devices: the cover's colours, a glow that follows the bass and, on every beat, a wave from the
/// centre of the device. Reaches devices through every vendor route it finds on the PC (see <see cref="ILightBackend"/>):
/// Windows Dynamic Lighting (only while Audial is in the foreground), Razer Chroma, SteelSeries GG and OpenRGB (these
/// three also in the background).
/// </summary>
internal sealed class LightingService : IDisposable
{
	private readonly AppSettings _settings;

	private readonly PlaybackCoordinator _playback;

	private readonly LiveMeter? _meter;

	private readonly object _renderGate = new object();

	private ILightBackend[] _backends = Array.Empty<ILightBackend>();

	private Timer? _timer;

	private Palette _palette = Palette.Brand;

	private float _level;

	private bool _disposed;

	public int DeviceCount
	{
		get
		{
			int count = 0;
			foreach (ILightBackend backend in _backends)
			{
				count += backend.Surfaces.Count;
			}
			return count;
		}
	}

	/// <summary>Which routes found devices, e.g. "Razer Chroma (6), OpenRGB (2)".</summary>
	public string Summary
	{
		get
		{
			List<string> parts = new List<string>();
			foreach (ILightBackend backend in _backends)
			{
				if (backend.Surfaces.Count > 0)
				{
					parts.Add(backend.Name);
				}
			}
			return string.Join(", ", parts);
		}
	}

	/// <summary>True when only Windows Dynamic Lighting is driving devices (it stops when Audial is in the background).</summary>
	public bool ForegroundOnly
	{
		get
		{
			bool any = false;
			foreach (ILightBackend backend in _backends)
			{
				if (backend.Surfaces.Count > 0)
				{
					if (!(backend is DynamicLightingBackend))
					{
						return false;
					}
					any = true;
				}
			}
			return any;
		}
	}

	public bool Supported => _meter != null;

	/// <summary>Raised (on any thread) when a device appears or goes away.</summary>
	public event EventHandler? DevicesChanged;

	public LightingService(AppSettings settings, PlaybackCoordinator playback, IPlayer player)
	{
		_settings = settings;
		_playback = playback;
		_meter = (player as NativeAudioPlayer)?.Meter;
		_playback.CurrentTrackChanged += OnTrackChanged;
	}

	public void ApplySettings()
	{
		if (_settings.LightsEnabled && _meter != null && !_disposed)
		{
			Start();
		}
		else
		{
			Stop();
		}
	}

	private void Start()
	{
		if (_backends.Length > 0)
		{
			return;
		}
		ILightBackend[] backends = new ILightBackend[4]
		{
			new DynamicLightingBackend(),
			new RazerChromaBackend(),
			new SteelSeriesBackend(),
			new OpenRgbBackend()
		};
		foreach (ILightBackend backend in backends)
		{
			backend.Changed += OnBackendChanged;
			try
			{
				backend.Start();
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
				App.Diagnose(backend.Name + " failed: " + ex.Message);
			}
		}
		_backends = backends;
		_timer = new Timer(Render, null, 0, 33);
		_ = UpdatePaletteAsync();
		DevicesChanged?.Invoke(this, EventArgs.Empty);
	}

	private void Stop()
	{
		ILightBackend[] backends;
		lock (_renderGate)
		{
			// under the render lock, so no frame is half-way into a vendor SDK while it is being shut down
			_timer?.Dispose();
			_timer = null;
			backends = _backends;
			_backends = Array.Empty<ILightBackend>();
			foreach (ILightBackend backend in backends)
			{
				backend.Changed -= OnBackendChanged;
				try
				{
					backend.Dispose();
				}
				catch (Exception ex) when (!(ex is OutOfMemoryException))
				{
				}
			}
		}
		if (backends.Length > 0)
		{
			DevicesChanged?.Invoke(this, EventArgs.Empty);
		}
	}

	private void OnBackendChanged(object? sender, EventArgs e)
	{
		DevicesChanged?.Invoke(this, EventArgs.Empty);
	}

	private void OnTrackChanged(object? sender, EventArgs e)
	{
		if (_backends.Length > 0)
		{
			_ = UpdatePaletteAsync();
		}
	}

	private async Task UpdatePaletteAsync()
	{
		_palette = await ArtworkPalette.GetAsync(_playback.CurrentTrack?.ArtworkUrl);
	}

	private void Render(object? state)
	{
		if (_meter == null || DeviceCount == 0 || !Monitor.TryEnter(_renderGate))
		{
			return;
		}
		try
		{
			RenderFrame();
		}
		finally
		{
			Monitor.Exit(_renderGate);
		}
	}

	private void RenderFrame()
	{
		if (_meter == null)
		{
			return;
		}
		double now = LiveMeter.Now;
		bool playing = _playback.Player.State == PlayerState.Playing;
		MeterFrame f = playing ? _meter.At(now) : MeterFrame.Silent;
		// at rest (paused, between tracks) the lights glow softly in the cover's colour
		_level += ((playing ? f.Level : 0) - _level) * 0.25f;
		float pulse = f.PulseAt(now);
		double sinceBeat = now - f.LastBeat;
		double front = double.IsFinite(sinceBeat) ? sinceBeat * 2.4 : 99; // the wave crosses half a keyboard in ~0.2 s
		Palette palette = _palette;
		// a device that a vendor service already drives (Razer Synapse, SteelSeries GG) can also show up in Dynamic
		// Lighting; painting it from both sides makes it flicker, so the vendor route wins
		bool razer = false, steelSeries = false;
		foreach (ILightBackend backend in _backends)
		{
			razer |= backend is RazerChromaBackend && backend.Surfaces.Count > 0;
			steelSeries |= backend is SteelSeriesBackend && backend.Surfaces.Count > 0;
		}
		foreach (ILightBackend backend in _backends)
		foreach (LightSurface d in backend.Surfaces)
		{
			if (backend is DynamicLightingBackend && ((razer && d.Name.Contains("Razer", StringComparison.OrdinalIgnoreCase)) || (steelSeries && d.Name.Contains("SteelSeries", StringComparison.OrdinalIgnoreCase))))
			{
				continue;
			}
			for (int i = 0; i < d.Colors.Length; i++)
			{
				float x = d.X[i], y = d.Y[i];
				double fromCentre = Math.Sqrt((x - 0.5) * (x - 0.5) + 0.25 * (y - 0.5) * (y - 0.5));
				double wave = Math.Exp(-Math.Pow(fromCentre - front, 2) / 0.006) * pulse;
				double brightness = 0.12 + 0.3 * _level + 0.45 * f.Bass * (1 - 0.6 * fromCentre) + 0.6 * wave;
				Color c = ArtworkPalette.Mix(palette.Primary, palette.Secondary, x * 0.8 + 0.2 * f.High);
				if (wave > 0.3)
				{
					c = ArtworkPalette.Mix(c, Color.FromArgb(255, 255, 255, 255), (wave - 0.3) * 0.5);
				}
				d.Colors[i] = ArtworkPalette.Scale(c, brightness);
			}
			try
			{
				d.Push();
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
			}
		}
	}

	public void Dispose()
	{
		_disposed = true;
		_playback.CurrentTrackChanged -= OnTrackChanged;
		Stop();
	}
}
