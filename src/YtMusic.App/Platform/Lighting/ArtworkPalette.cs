using System;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;
using YtMusic.Core.Models;

namespace YtMusic.App.Platform.Lighting;

/// <summary>Two lively colours taken from a cover (the most present hue and a contrasting one), for the lights and the glow.</summary>
internal readonly record struct Palette(Color Primary, Color Secondary)
{
	public static readonly Palette Brand = new Palette(Color.FromArgb(255, 0xF4, 0x3F, 0x5E), Color.FromArgb(255, 0x8B, 0x5C, 0xF6));
}

internal static class ArtworkPalette
{
	private static readonly HttpClient Http = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(10)
	};

	private static readonly ConcurrentDictionary<string, Task<Palette>> Cache = new ConcurrentDictionary<string, Task<Palette>>();

	public static Task<Palette> GetAsync(string? url)
	{
		// only YouTube's own image servers (the same rule the overlay and Discord follow)
		if (url == null || !ArtworkHosts.IsAllowed(url))
		{
			return Task.FromResult(Palette.Brand);
		}
		if (Cache.Count > 64)
		{
			Cache.Clear();
		}
		return Cache.GetOrAdd(url, LoadAsync);
	}

	private static async Task<Palette> LoadAsync(string url)
	{
		try
		{
			byte[] bytes = await Http.GetByteArrayAsync(url);
			if (bytes.Length > 4 * 1024 * 1024)
			{
				return Palette.Brand;
			}
			using var stream = new InMemoryRandomAccessStream();
			using (var writer = new DataWriter(stream))
			{
				writer.WriteBytes(bytes);
				await writer.StoreAsync();
				writer.DetachStream();
			}
			stream.Seek(0);
			BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);
			var transform = new BitmapTransform
			{
				ScaledWidth = 32,
				ScaledHeight = 32,
				InterpolationMode = BitmapInterpolationMode.Linear
			};
			PixelDataProvider pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
			return Extract(pixels.DetachPixelData());
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			return Palette.Brand;
		}
	}

	/// <summary>Hue histogram weighted by how colourful and bright each pixel is; greys and near-black are ignored.</summary>
	internal static Palette Extract(byte[] bgra)
	{
		const int Buckets = 24;
		double[] weight = new double[Buckets];
		double[] r = new double[Buckets], g = new double[Buckets], b = new double[Buckets];
		for (int i = 0; i + 3 < bgra.Length; i += 4)
		{
			double bb = bgra[i] / 255.0, gg = bgra[i + 1] / 255.0, rr = bgra[i + 2] / 255.0;
			ToHsv(rr, gg, bb, out double h, out double s, out double v);
			if (s < 0.2 || v < 0.15)
			{
				continue;
			}
			int k = (int)(h / 360 * Buckets) % Buckets;
			double w = s * s * v;
			weight[k] += w;
			r[k] += rr * w;
			g[k] += gg * w;
			b[k] += bb * w;
		}
		int first = Array.IndexOf(weight, Max(weight));
		if (weight[first] <= 0)
		{
			return Palette.Brand;
		}
		int second = -1;
		for (int k = 0; k < Buckets; k++)
		{
			int distance = Math.Min(Math.Abs(k - first), Buckets - Math.Abs(k - first));
			if (distance >= 3 && weight[k] > 0 && (second < 0 || weight[k] > weight[second]))
			{
				second = k;
			}
		}
		Color primary = Lively(r[first] / weight[first], g[first] / weight[first], b[first] / weight[first]);
		Color secondary;
		if (second >= 0 && weight[second] > weight[first] * 0.08)
		{
			secondary = Lively(r[second] / weight[second], g[second] / weight[second], b[second] / weight[second]);
		}
		else
		{
			// a single-colour cover: its neighbour on the colour wheel
			ToHsv(primary.R / 255.0, primary.G / 255.0, primary.B / 255.0, out double h, out double s, out double v);
			secondary = FromHsv((h + 40) % 360, s, v);
		}
		return new Palette(primary, secondary);
	}

	private static double Max(double[] values)
	{
		double m = double.MinValue;
		foreach (double v in values)
		{
			m = Math.Max(m, v);
		}
		return m;
	}

	/// <summary>Lights look washed out with muted colours: saturation and brightness are pushed up.</summary>
	private static Color Lively(double r, double g, double b)
	{
		ToHsv(r, g, b, out double h, out double s, out double v);
		return FromHsv(h, Math.Max(s, 0.6), Math.Max(v, 0.9));
	}

	private static void ToHsv(double r, double g, double b, out double h, out double s, out double v)
	{
		double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
		v = max;
		double d = max - min;
		s = max <= 0 ? 0 : d / max;
		if (d <= 0)
		{
			h = 0;
		}
		else if (max == r)
		{
			h = 60 * (((g - b) / d) % 6);
		}
		else if (max == g)
		{
			h = 60 * ((b - r) / d + 2);
		}
		else
		{
			h = 60 * ((r - g) / d + 4);
		}
		if (h < 0)
		{
			h += 360;
		}
	}

	internal static Color FromHsv(double h, double s, double v)
	{
		double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
		(double r, double g, double b) = (h % 360) switch
		{
			< 60 => (c, x, 0.0),
			< 120 => (x, c, 0.0),
			< 180 => (0.0, c, x),
			< 240 => (0.0, x, c),
			< 300 => (x, 0.0, c),
			_ => (c, 0.0, x),
		};
		return Color.FromArgb(255, (byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
	}

	internal static Color Scale(Color color, double k)
	{
		k = Math.Clamp(k, 0, 1);
		return Color.FromArgb(255, (byte)(color.R * k), (byte)(color.G * k), (byte)(color.B * k));
	}

	internal static Color Mix(Color a, Color b, double t)
	{
		t = Math.Clamp(t, 0, 1);
		return Color.FromArgb(255, (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
	}
}
