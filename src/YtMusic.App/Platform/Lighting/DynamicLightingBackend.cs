using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Windows.Devices.Enumeration;
using Windows.Devices.Lights;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform.Lighting;

/// <summary>
/// Windows Dynamic Lighting (Settings › Personalization › Dynamic Lighting): newer keyboards, mice and LED strips of
/// many brands. Windows only lets an app drive the lights while it is in the foreground (unless the user picks it as the
/// background controller, which needs a packaged app).
/// </summary>
internal sealed class DynamicLightingBackend : ILightBackend
{
	private sealed class Surface : LightSurface
	{
		private readonly LampArray _lamps;

		private readonly int[] _indices;

		public Surface(string name, LampArray lamps, float[] x, float[] y)
			: base(name, x, y)
		{
			_lamps = lamps;
			_indices = Enumerable.Range(0, x.Length).ToArray();
		}

		public string Id { get; init; } = "";

		protected override void Send()
		{
			_lamps.SetColorsForIndices(Colors, _indices);
		}
	}

	private readonly object _gate = new object();

	private DeviceWatcher? _watcher;

	private IReadOnlyList<LightSurface> _surfaces = Array.Empty<LightSurface>();

	public string Name => L.T("Iluminação dinâmica do Windows");

	public IReadOnlyList<LightSurface> Surfaces => _surfaces;

	public event EventHandler? Changed;

	public void Start()
	{
		if (_watcher != null)
		{
			return;
		}
		try
		{
			_watcher = DeviceInformation.CreateWatcher(LampArray.GetDeviceSelector());
			_watcher.Added += OnAdded;
			_watcher.Removed += OnRemoved;
			_watcher.Start();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("Dynamic Lighting unavailable: " + ex.Message);
			_watcher = null;
		}
	}

	private async void OnAdded(DeviceWatcher sender, DeviceInformation info)
	{
		try
		{
			LampArray lamps = await LampArray.FromIdAsync(info.Id);
			if (lamps == null || lamps.LampCount == 0)
			{
				return;
			}
			Vector3 box = lamps.BoundingBox;
			int count = lamps.LampCount;
			float[] x = new float[count];
			float[] y = new float[count];
			for (int i = 0; i < count; i++)
			{
				Vector3 p = lamps.GetLampInfo(i).Position;
				x[i] = box.X > 0 ? Math.Clamp(p.X / box.X, 0, 1) : (count > 1 ? i / (float)(count - 1) : 0.5f);
				y[i] = box.Y > 0 ? Math.Clamp(p.Y / box.Y, 0, 1) : 0.5f;
			}
			lock (_gate)
			{
				_surfaces = _surfaces.Where((LightSurface s) => ((Surface)s).Id != info.Id).Append(new Surface(info.Name, lamps, x, y) { Id = info.Id }).ToArray();
			}
			App.Diagnose($"Dynamic Lighting device: {info.Name} ({count} lamps, {lamps.LampArrayKind})");
			Changed?.Invoke(this, EventArgs.Empty);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("Dynamic Lighting device failed: " + ex.Message);
		}
	}

	private void OnRemoved(DeviceWatcher sender, DeviceInformationUpdate update)
	{
		bool removed;
		lock (_gate)
		{
			int before = _surfaces.Count;
			_surfaces = _surfaces.Where((LightSurface s) => ((Surface)s).Id != update.Id).ToArray();
			removed = _surfaces.Count != before;
		}
		if (removed)
		{
			Changed?.Invoke(this, EventArgs.Empty);
		}
	}

	public void Dispose()
	{
		DeviceWatcher? watcher = _watcher;
		_watcher = null;
		if (watcher != null)
		{
			watcher.Added -= OnAdded;
			watcher.Removed -= OnRemoved;
			try
			{
				watcher.Stop();
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
			}
		}
		// letting go of the devices hands them back to Windows' own lighting
		_surfaces = Array.Empty<LightSurface>();
	}
}
