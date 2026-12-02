using System;
using System.Threading;
using YtMusic.Core.Audio;

namespace YtMusic.App.Platform.Audio.Dsp;

/// <summary>
/// "Som ajustado pra você": the boosts from the hearing test (<see cref="HearingCompensation"/>), a different curve for
/// each ear. One peaking filter per test frequency and per ear; their gains are refined a few times so the combined
/// curve lands on the asked boost at each test frequency (neighbouring filters overlap). Part of the boost is taken back
/// up front, like the equaliser does, so the music doesn't get louder, only clearer where the ear needs it.
/// <see cref="Set"/> may be called from any thread; <see cref="Process"/> runs on the audio thread.
/// </summary>
internal sealed class HearingFilter
{
	private sealed class Design
	{
		public Biquad[] Left = Array.Empty<Biquad>();
		public Biquad[] Right = Array.Empty<Biquad>();
		public float Pre = 1f;
	}

	private readonly double _rate;
	private Design? _pending;
	private Design? _current;
	private bool _clearPending;
	private BiquadState[] _l = Array.Empty<BiquadState>();
	private BiquadState[] _r = Array.Empty<BiquadState>();

	public HearingFilter(double rate)
	{
		_rate = rate;
	}

	/// <summary>Boosts in dB per <see cref="HearingProcedure.Frequencies"/>, or null to switch it off.</summary>
	public void Set(double[]? left, double[]? right)
	{
		if (left == null || right == null || (Array.TrueForAll(left, g => g == 0) && Array.TrueForAll(right, g => g == 0)))
		{
			Volatile.Write(ref _clearPending, true);
			return;
		}
		Biquad[] l = Fit(left), r = Fit(right);
		double peak = Math.Max(Peak(l), Peak(r));
		Volatile.Write(ref _pending, new Design { Left = l, Right = r, Pre = (float)Math.Pow(10, -Math.Max(0, peak - 3) * 0.5 / 20) });
	}

	private static double Q(int i)
	{
		int[] f = HearingProcedure.Frequencies;
		// as wide as the gap to the neighbours: an octave apart → Q 1.41, half an octave (3 k, 6 k) → narrower
		double below = i > 0 ? Math.Log2((double)f[i] / f[i - 1]) : 1;
		double above = i < f.Length - 1 ? Math.Log2((double)f[i + 1] / f[i]) : 1;
		double octaves = Math.Clamp((below + above) / 2 * 1.2, 0.5, 1.5);
		double k = Math.Pow(2, octaves);
		return Math.Sqrt(k) / (k - 1);
	}

	/// <summary>Filter gains that, summed, hit the asked boost at each test frequency.</summary>
	private Biquad[] Fit(double[] target)
	{
		int n = HearingProcedure.Frequencies.Length;
		double[] g = (double[])target.Clone();
		Biquad[] filters = Make(g);
		for (int round = 0; round < 6; round++)
		{
			for (int i = 0; i < n; i++)
			{
				double got = Response(filters, HearingProcedure.Frequencies[i]);
				g[i] = Math.Clamp(g[i] + (target[i] - got) * 0.7, -6, 14);
			}
			filters = Make(g);
		}
		return filters;
	}

	private Biquad[] Make(double[] g)
	{
		Biquad[] f = new Biquad[g.Length];
		for (int i = 0; i < g.Length; i++)
		{
			f[i] = Math.Abs(g[i]) < 0.05 ? Biquad.Identity : Biquad.Peaking(_rate, HearingProcedure.Frequencies[i], Q(i), g[i]);
		}
		return f;
	}

	private double Response(Biquad[] filters, double freq)
	{
		double sum = 0;
		foreach (Biquad b in filters)
		{
			sum += b.ResponseDb(_rate, freq);
		}
		return sum;
	}

	private double Peak(Biquad[] filters)
	{
		double peak = 0;
		for (int k = 0; k <= 100; k++)
		{
			peak = Math.Max(peak, Response(filters, 100 * Math.Pow(160, k / 100.0))); // 100 Hz – 16 kHz
		}
		return peak;
	}

	/// <summary>The combined curve of one ear at a frequency (tests and the chart).</summary>
	public static double CurveDb(double rate, double[] boosts, double freq)
	{
		HearingFilter h = new HearingFilter(rate);
		return h.Response(h.Fit(boosts), freq);
	}

	public void Process(float[] buffer, int offset, int frames)
	{
		if (Volatile.Read(ref _clearPending))
		{
			Volatile.Write(ref _clearPending, false);
			Interlocked.Exchange(ref _pending, null);
			_current = null;
		}
		Design? next = Interlocked.Exchange(ref _pending, null);
		if (next != null)
		{
			_current = next;
			if (_l.Length != next.Left.Length)
			{
				_l = new BiquadState[next.Left.Length];
				_r = new BiquadState[next.Right.Length];
			}
		}
		Design? d = _current;
		if (d == null)
		{
			return;
		}
		int end = offset + frames * 2;
		for (int i = offset; i < end; i += 2)
		{
			float l = buffer[i] * d.Pre, r = buffer[i + 1] * d.Pre;
			for (int b = 0; b < d.Left.Length; b++)
			{
				l = _l[b].Process(in d.Left[b], l);
			}
			for (int b = 0; b < d.Right.Length; b++)
			{
				r = _r[b].Process(in d.Right[b], r);
			}
			buffer[i] = l;
			buffer[i + 1] = r;
		}
		for (int b = 0; b < _l.Length; b++)
		{
			_l[b].Sanitize();
			_r[b].Sanitize();
		}
	}
}
