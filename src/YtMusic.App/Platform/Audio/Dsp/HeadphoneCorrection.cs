using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace YtMusic.App.Platform.Audio.Dsp;

internal enum FilterKind
{
	Peaking,
	LowShelf,
	HighShelf,
}

internal sealed record ParametricFilter(FilterKind Kind, double Freq, double GainDb, double Q);

/// <summary>A headphone correction curve in AutoEQ's "ParametricEQ.txt" format (preamp + up to ~10 filters).</summary>
internal sealed record ParametricProfile(double PreampDb, IReadOnlyList<ParametricFilter> Filters)
{
	/// <summary>Reads "Preamp: -6.1 dB" / "Filter 1: ON PK Fc 105 Hz Gain 6.4 dB Q 0.70" lines (LSC/HSC/LS/HS/PK).</summary>
	public static ParametricProfile? Parse(string text)
	{
		double preamp = 0;
		var filters = new List<ParametricFilter>();
		foreach (string raw in text.Split('\n'))
		{
			string line = raw.Trim();
			if (line.StartsWith("Preamp:", StringComparison.OrdinalIgnoreCase))
			{
				string[] p = line.Substring(7).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
				if (p.Length > 0 && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
				{
					preamp = v;
				}
				continue;
			}
			if (!line.StartsWith("Filter", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			string[] t = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
			int on = Array.FindIndex(t, x => x == "ON");
			if (on < 0 || on + 1 >= t.Length)
			{
				continue;
			}
			FilterKind? kind = t[on + 1] switch
			{
				"PK" or "PEQ" => FilterKind.Peaking,
				"LSC" or "LS" or "LSQ" => FilterKind.LowShelf,
				"HSC" or "HS" or "HSQ" => FilterKind.HighShelf,
				_ => null,
			};
			double fc = Value(t, "Fc"), gain = Value(t, "Gain"), q = Value(t, "Q");
			if (kind == null || !double.IsFinite(fc) || !double.IsFinite(gain) || fc < 10 || fc > 22000)
			{
				continue;
			}
			if (!double.IsFinite(q) || q <= 0)
			{
				q = 0.707;
			}
			filters.Add(new ParametricFilter(kind.Value, fc, Math.Clamp(gain, -20, 20), Math.Clamp(q, 0.1, 10)));
		}
		return filters.Count == 0 ? null : new ParametricProfile(preamp, filters);
	}

	private static double Value(string[] t, string key)
	{
		int i = Array.IndexOf(t, key);
		return i >= 0 && i + 1 < t.Length && double.TryParse(t[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
	}

	public Biquad[] Design(double rate)
	{
		var result = new Biquad[Filters.Count];
		for (int i = 0; i < Filters.Count; i++)
		{
			ParametricFilter f = Filters[i];
			double fc = Math.Min(f.Freq, rate * 0.45);
			result[i] = f.Kind switch
			{
				FilterKind.LowShelf => Biquad.LowShelfQ(rate, fc, f.GainDb, f.Q),
				FilterKind.HighShelf => Biquad.HighShelfQ(rate, fc, f.GainDb, f.Q),
				_ => Biquad.Peaking(rate, fc, f.Q, f.GainDb),
			};
		}
		return result;
	}

	/// <summary>Response of the whole curve in dB (without the preamp).</summary>
	public static double ResponseDb(Biquad[] filters, double rate, double freq)
	{
		double sum = 0;
		foreach (Biquad b in filters)
		{
			sum += b.ResponseDb(rate, freq);
		}
		return sum;
	}

	/// <summary>The preamp that keeps the highest point of the curve at 0 dB (never louder than AutoEQ's own preamp).</summary>
	public static double SafePreampDb(Biquad[] filters, double rate, double profilePreamp)
	{
		double peak = 0;
		for (int k = 0; k <= 240; k++)
		{
			peak = Math.Max(peak, ResponseDb(filters, rate, 20 * Math.Pow(1000, k / 240.0)));
		}
		return Math.Min(-peak, profilePreamp);
	}
}

/// <summary>
/// "Correção do fone": the headphone's own AutoEQ curve, a stage of its own after the spatial sound (it corrects the
/// headphone, so it comes last, just before the limiter) and apart from the user's equaliser. The preamp takes the
/// curve's highest boost back off, so the correction can never clip. Changing headphone fades out for 20 ms, swaps
/// the filters and fades back in. <see cref="Set"/> may be called from any thread.
/// </summary>
internal sealed class HeadphoneCorrection
{
	private readonly double _rate;

	private Biquad[] _filters = Array.Empty<Biquad>();

	private BiquadState[] _left = Array.Empty<BiquadState>();

	private BiquadState[] _right = Array.Empty<BiquadState>();

	private float _preamp = 1;

	private float _fade; // 0 = bypassed, 1 = fully corrected

	private bool _fadingOut;

	private (Biquad[] Filters, float Preamp)? _next;

	private object? _pending; // a (Biquad[], float) tuple boxed, or Off

	private static readonly object Off = new object();

	private readonly float _fadeStep;

	public HeadphoneCorrection(double rate)
	{
		_rate = rate;
		_fadeStep = (float)(1 / (0.02 * rate));
	}

	public double Rate => _rate;

	/// <summary>The curve to apply, or null to switch the correction off.</summary>
	public void Set(ParametricProfile? profile)
	{
		if (profile == null)
		{
			Volatile.Write(ref _pending, Off);
			return;
		}
		Biquad[] filters = profile.Design(_rate);
		double pre = ParametricProfile.SafePreampDb(filters, _rate, profile.PreampDb);
		Volatile.Write(ref _pending, (object)(filters, (float)Math.Pow(10, pre / 20)));
	}

	public void Process(float[] buffer, int offset, int frames)
	{
		object? pending = Interlocked.Exchange(ref _pending, null);
		if (pending != null)
		{
			_next = pending == Off ? (Array.Empty<Biquad>(), 1f) : ((Biquad[], float))pending;
			_fadingOut = _filters.Length > 0 && _fade > 0;
			if (!_fadingOut)
			{
				Swap();
			}
		}
		if (_filters.Length == 0 && _fade <= 0)
		{
			return;
		}
		for (int i = 0; i < frames; i++)
		{
			int j = offset + i * 2;
			float dryL = buffer[j], dryR = buffer[j + 1];
			float l = dryL * _preamp, r = dryR * _preamp;
			for (int b = 0; b < _filters.Length; b++)
			{
				l = _left[b].Process(in _filters[b], l);
				r = _right[b].Process(in _filters[b], r);
			}
			// dry here is the uncorrected sound at the same level as the corrected one would have without boosts
			buffer[j] = dryL + (l - dryL) * _fade;
			buffer[j + 1] = dryR + (r - dryR) * _fade;
			if (_fadingOut)
			{
				_fade -= _fadeStep;
				if (_fade <= 0)
				{
					_fade = 0;
					_fadingOut = false;
					Swap();
				}
			}
			else if (_fade < 1 && _filters.Length > 0)
			{
				_fade = Math.Min(1, _fade + _fadeStep);
			}
		}
		for (int b = 0; b < _filters.Length; b++)
		{
			_left[b].Sanitize();
			_right[b].Sanitize();
		}
	}

	private void Swap()
	{
		if (_next is not { } next)
		{
			return;
		}
		_next = null;
		_filters = next.Filters;
		_preamp = next.Preamp;
		_left = new BiquadState[_filters.Length];
		_right = new BiquadState[_filters.Length];
		_fade = 0;
	}
}
