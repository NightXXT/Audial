using System;

namespace YtMusic.App.Platform.Audio.Dsp;

/// <summary>Second-order filter coefficients (RBJ "Audio EQ Cookbook"), normalised so a0 = 1.</summary>
internal readonly struct Biquad
{
	public readonly double B0, B1, B2, A1, A2;

	private Biquad(double b0, double b1, double b2, double a0, double a1, double a2)
	{
		B0 = b0 / a0;
		B1 = b1 / a0;
		B2 = b2 / a0;
		A1 = a1 / a0;
		A2 = a2 / a0;
	}

	public static Biquad Identity => new Biquad(1, 0, 0, 1, 0, 0);

	public static Biquad Peaking(double rate, double freq, double q, double gainDb)
	{
		double a = Math.Pow(10, gainDb / 40);
		double w = 2 * Math.PI * freq / rate;
		double alpha = Math.Sin(w) / (2 * q);
		double cos = Math.Cos(w);
		return new Biquad(1 + alpha * a, -2 * cos, 1 - alpha * a, 1 + alpha / a, -2 * cos, 1 - alpha / a);
	}

	public static Biquad LowShelf(double rate, double freq, double gainDb, double slope = 1)
	{
		double a = Math.Pow(10, gainDb / 40);
		double w = 2 * Math.PI * freq / rate;
		double cos = Math.Cos(w);
		double alpha = Math.Sin(w) / 2 * Math.Sqrt((a + 1 / a) * (1 / slope - 1) + 2);
		double s = 2 * Math.Sqrt(a) * alpha;
		return new Biquad(
			a * ((a + 1) - (a - 1) * cos + s),
			2 * a * ((a - 1) - (a + 1) * cos),
			a * ((a + 1) - (a - 1) * cos - s),
			(a + 1) + (a - 1) * cos + s,
			-2 * ((a - 1) + (a + 1) * cos),
			(a + 1) + (a - 1) * cos - s);
	}

	public static Biquad HighShelf(double rate, double freq, double gainDb, double slope = 1)
	{
		double a = Math.Pow(10, gainDb / 40);
		double w = 2 * Math.PI * freq / rate;
		double cos = Math.Cos(w);
		double alpha = Math.Sin(w) / 2 * Math.Sqrt((a + 1 / a) * (1 / slope - 1) + 2);
		double s = 2 * Math.Sqrt(a) * alpha;
		return new Biquad(
			a * ((a + 1) + (a - 1) * cos + s),
			-2 * a * ((a - 1) + (a + 1) * cos),
			a * ((a + 1) + (a - 1) * cos - s),
			(a + 1) - (a - 1) * cos + s,
			2 * ((a - 1) - (a + 1) * cos),
			(a + 1) - (a - 1) * cos - s);
	}

	/// <summary>Low shelf with the slope given as Q (RBJ alpha = sin w / 2Q), as AutoEQ and Equalizer APO define it.</summary>
	public static Biquad LowShelfQ(double rate, double freq, double gainDb, double q)
	{
		return Shelf(rate, freq, gainDb, q, low: true);
	}

	public static Biquad HighShelfQ(double rate, double freq, double gainDb, double q)
	{
		return Shelf(rate, freq, gainDb, q, low: false);
	}

	private static Biquad Shelf(double rate, double freq, double gainDb, double q, bool low)
	{
		double a = Math.Pow(10, gainDb / 40);
		double w = 2 * Math.PI * freq / rate;
		double cos = Math.Cos(w);
		double alpha = Math.Sin(w) / (2 * q);
		double s = 2 * Math.Sqrt(a) * alpha;
		return low
			? new Biquad(a * ((a + 1) - (a - 1) * cos + s), 2 * a * ((a - 1) - (a + 1) * cos), a * ((a + 1) - (a - 1) * cos - s),
				(a + 1) + (a - 1) * cos + s, -2 * ((a - 1) + (a + 1) * cos), (a + 1) + (a - 1) * cos - s)
			: new Biquad(a * ((a + 1) + (a - 1) * cos + s), -2 * a * ((a - 1) + (a + 1) * cos), a * ((a + 1) + (a - 1) * cos - s),
				(a + 1) - (a - 1) * cos + s, 2 * ((a - 1) - (a + 1) * cos), (a + 1) - (a - 1) * cos - s);
	}

	public static Biquad LowPass(double rate, double freq, double q = 0.7071)
	{
		double w = 2 * Math.PI * freq / rate;
		double alpha = Math.Sin(w) / (2 * q);
		double cos = Math.Cos(w);
		return new Biquad((1 - cos) / 2, 1 - cos, (1 - cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
	}

	public static Biquad HighPass(double rate, double freq, double q = 0.7071)
	{
		double w = 2 * Math.PI * freq / rate;
		double alpha = Math.Sin(w) / (2 * q);
		double cos = Math.Cos(w);
		return new Biquad((1 + cos) / 2, -(1 + cos), (1 + cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
	}

	/// <summary>Band-pass with 0 dB at the centre.</summary>
	public static Biquad BandPass(double rate, double freq, double q)
	{
		double w = 2 * Math.PI * freq / rate;
		double alpha = Math.Sin(w) / (2 * q);
		double cos = Math.Cos(w);
		return new Biquad(alpha, 0, -alpha, 1 + alpha, -2 * cos, 1 - alpha);
	}

	/// <summary>Magnitude response in dB at a frequency (used by tests and the equaliser's headroom).</summary>
	public double ResponseDb(double rate, double freq)
	{
		double w = 2 * Math.PI * freq / rate;
		double cos1 = Math.Cos(w), sin1 = Math.Sin(w), cos2 = Math.Cos(2 * w), sin2 = Math.Sin(2 * w);
		double nr = B0 + B1 * cos1 + B2 * cos2, ni = -(B1 * sin1 + B2 * sin2);
		double dr = 1 + A1 * cos1 + A2 * cos2, di = -(A1 * sin1 + A2 * sin2);
		return 10 * Math.Log10((nr * nr + ni * ni) / (dr * dr + di * di));
	}
}

/// <summary>State of one biquad on one channel (transposed direct form II).</summary>
internal struct BiquadState
{
	private double _z1, _z2;

	public float Process(in Biquad c, float input)
	{
		double x = input;
		double y = c.B0 * x + _z1;
		_z1 = c.B1 * x - c.A1 * y + _z2;
		_z2 = c.B2 * x - c.A2 * y;
		return (float)y;
	}

	public void Reset()
	{
		_z1 = 0;
		_z2 = 0;
	}

	/// <summary>Flushes denormals and runaway values (after a NaN, the whole chain would stay silent).</summary>
	public void Sanitize()
	{
		if (!double.IsFinite(_z1) || Math.Abs(_z1) < 1e-20)
		{
			_z1 = 0;
		}
		if (!double.IsFinite(_z2) || Math.Abs(_z2) < 1e-20)
		{
			_z2 = 0;
		}
	}
}
