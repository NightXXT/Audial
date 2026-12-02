using System;
using System.Collections.Generic;
using Windows.UI;

namespace YtMusic.App.Platform.Lighting;

/// <summary>
/// One lit thing (a keyboard, a mouse, a LED strip) seen the same way by every vendor: each lamp has a position across
/// the device (0–1, left to right and top to bottom) and a colour. <see cref="LightingService"/> paints the colours and
/// the backend sends them to the device in its own format.
/// </summary>
internal abstract class LightSurface
{
	private long _lastPush;

	protected LightSurface(string name, float[] x, float[] y)
	{
		Name = name;
		X = x;
		Y = y;
		Colors = new Color[x.Length];
	}

	public string Name { get; }

	public float[] X { get; }

	public float[] Y { get; }

	public Color[] Colors { get; }

	/// <summary>How often the device can take a new frame (vendor services choke when flooded).</summary>
	protected virtual TimeSpan Interval => TimeSpan.FromMilliseconds(33);

	/// <summary>Called on the render thread after <see cref="Colors"/> is painted; skips frames faster than the device wants.</summary>
	public void Push()
	{
		long now = Environment.TickCount64;
		if (now - _lastPush < Interval.TotalMilliseconds)
		{
			return;
		}
		_lastPush = now;
		Send();
	}

	protected abstract void Send();

	/// <summary>Lamps on a grid of <paramref name="rows"/> × <paramref name="columns"/>, row by row.</summary>
	public static (float[] X, float[] Y) GridLayout(int rows, int columns)
	{
		float[] x = new float[rows * columns];
		float[] y = new float[rows * columns];
		for (int r = 0; r < rows; r++)
		{
			for (int c = 0; c < columns; c++)
			{
				x[r * columns + c] = columns > 1 ? c / (float)(columns - 1) : 0.5f;
				y[r * columns + c] = rows > 1 ? r / (float)(rows - 1) : 0.5f;
			}
		}
		return (x, y);
	}

	/// <summary>0x00BBGGRR, the COLORREF layout most vendor SDKs use.</summary>
	protected static int ColorRef(Color c)
	{
		return c.R | (c.G << 8) | (c.B << 16);
	}
}

/// <summary>A vendor's way to reach lit devices (Windows Dynamic Lighting, Razer Chroma, OpenRGB…).</summary>
internal interface ILightBackend : IDisposable
{
	/// <summary>Shown in Settings next to the device count ("Razer Chroma").</summary>
	string Name { get; }

	/// <summary>Looks for the vendor's service and devices. Must not throw; a missing service just means no surfaces.</summary>
	void Start();

	/// <summary>The devices found so far. Read on the render thread; backends swap the list instead of changing it.</summary>
	IReadOnlyList<LightSurface> Surfaces { get; }

	/// <summary>Raised (on any thread) when devices appear or go away.</summary>
	event EventHandler? Changed;
}
