using System;
using System.Collections.Generic;
using System.Linq;

namespace YtMusic.Core.Audio;

/// <summary>
/// "Teste de audição": finds, for each ear and each test frequency, the quietest beep the person still hears, the way
/// an audiologist does it (a simplified Hughson-Westlake: 10 dB down after a beep is heard, 5 dB up after one is
/// missed; the threshold is the lowest level heard on two of the way-ups). Pure logic: the beeps themselves are played
/// by the app. Levels are in dBFS of the beep as it leaves Audial, so the result already includes the headphones and the
/// Windows volume of the moment: it is meant to be used with the same headphones, and only the shape matters.
/// </summary>
public sealed class HearingProcedure
{
	/// <summary>The test frequencies, low to high (results are in this order).</summary>
	public static readonly int[] Frequencies = { 250, 500, 1000, 2000, 3000, 4000, 6000, 8000 };

	/// <summary>The order they are tested in, per ear: 1 kHz first (the easiest to hear, it sets the pace), up, then down.</summary>
	private static readonly int[] Order = { 1000, 2000, 3000, 4000, 6000, 8000, 500, 250 };

	public const double StartLevel = -40;

	/// <summary>Never louder than this, whatever the answers: the test must never hurt.</summary>
	public const double MaxLevel = -12;

	public const double MinLevel = -100;

	private const int MaxPresentations = 18;

	private int _step; // index into the ear × frequency sequence
	private double _level;
	private bool _lastHeard = true; // the next presentation is "ascending" when the previous one was missed
	private int _presentations;
	private double _lowestHeard = double.NaN;
	private readonly Dictionary<double, int> _heardAscending = new Dictionary<double, int>();
	private readonly double[] _left = Enumerable.Repeat(double.NaN, Frequencies.Length).ToArray();
	private readonly double[] _right = Enumerable.Repeat(double.NaN, Frequencies.Length).ToArray();

	public HearingProcedure()
	{
		_level = StartLevel;
	}

	public int Steps => Order.Length * 2;

	/// <summary>How far along, 0–1.</summary>
	public double Progress => Math.Min(1, (_step + Math.Min(0.9, _presentations / 8.0)) / Steps);

	public bool Done => _step >= Steps;

	/// <summary>0 = left ear, 1 = right ear.</summary>
	public int Ear => _step < Order.Length ? 0 : 1;

	public int Frequency => Order[_step % Order.Length];

	/// <summary>The level of the next beep, in dBFS.</summary>
	public double Level => _level;

	/// <summary>Thresholds in dBFS per <see cref="Frequencies"/> (NaN where not measured).</summary>
	public double[] Left => (double[])_left.Clone();

	public double[] Right => (double[])_right.Clone();

	/// <summary>The answer to the beep just played: heard or not.</summary>
	public void Respond(bool heard)
	{
		if (Done)
		{
			return;
		}
		_presentations++;
		bool ascending = !_lastHeard;
		if (heard)
		{
			_lowestHeard = double.IsNaN(_lowestHeard) ? _level : Math.Min(_lowestHeard, _level);
			if (ascending)
			{
				_heardAscending.TryGetValue(_level, out int n);
				_heardAscending[_level] = ++n;
				if (n >= 2)
				{
					Finish(_level);
					return;
				}
			}
			if (_level <= MinLevel)
			{
				Finish(MinLevel); // hears everything down to the floor
				return;
			}
			_level = Math.Max(MinLevel, _level - 10);
		}
		else
		{
			if (_level >= MaxLevel)
			{
				// not heard even at the loudest the test allows
				Finish(double.IsNaN(_lowestHeard) ? MaxLevel + 10 : _lowestHeard);
				return;
			}
			_level = Math.Min(MaxLevel, _level + 5);
		}
		_lastHeard = heard;
		if (_presentations >= MaxPresentations)
		{
			// no clear answer: the level heard most often on the way up (a lone press at a very low level, a slip of
			// the finger, doesn't count), else where it stopped
			double best = _heardAscending.Count > 0 ? _heardAscending.OrderByDescending(kv => kv.Value).ThenByDescending(kv => kv.Key).First().Key : _level;
			Finish(best);
		}
	}

	/// <summary>How much less sensitive a typical ear is at this frequency than at 1 kHz (to start each beep close).</summary>
	private static double Typical1k(int frequency) => frequency switch { 250 => 18, 500 => 5, 6000 => 8, 8000 => 6, _ => 2 };

	private void Finish(double threshold)
	{
		int index = Array.IndexOf(Frequencies, Frequency);
		(Ear == 0 ? _left : _right)[index] = threshold;
		_step++;
		_presentations = 0;
		_lowestHeard = double.NaN;
		_heardAscending.Clear();
		_lastHeard = true;
		// the next frequency starts a bit above what this ear heard at 1 kHz, never below the usual start
		double start = StartLevel;
		double ref1k = (Ear == 0 ? _left : _right)[Array.IndexOf(Frequencies, 1000)];
		if (!Done && double.IsFinite(ref1k))
		{
			start = Math.Min(MaxLevel, ref1k + 15 + Typical1k(Frequency));
		}
		_level = start;
	}
}

/// <summary>
/// From the thresholds to the boosts. A normal ear is less sensitive at the ends of the range (and every headphone
/// colours this too), so each threshold is compared with a typical threshold curve and with the person's own best
/// frequencies: only what hears worse than that gets help, at half the difference (the "half-gain rule" hearing aids
/// start from), at most +10 dB (+6 dB at 250 Hz), and nothing under 1 dB. The worse ear gets more than the better one.
/// </summary>
public static class HearingCompensation
{
	/// <summary>Typical threshold, relative to 1 kHz, per <see cref="HearingProcedure.Frequencies"/> (from the
	/// reference thresholds used for audiometry headphones).</summary>
	private static readonly double[] Typical = { 18.5, 4.5, 0, 2, 2.5, 2.5, 8.5, 6 };

	private const double Tolerance = 6; // differences this small are normal variation (and test noise), not a loss

	/// <summary>One sentence about the boosts: "Reforço nos agudos do ouvido direito." / "Sua audição está equilibrada…".</summary>
	public static string Describe(double[] left, double[] right)
	{
		bool en = YtMusic.Core.Localization.L.English;
		string and = en ? " and " : " e ";
		string Where(double[] g)
		{
			double low = Math.Max(g[0], g[1]), mid = Math.Max(Math.Max(g[2], g[3]), g[4]), high = Math.Max(Math.Max(g[5], g[6]), g[7]);
			List<string> parts = new List<string>();
			if (low >= 1) parts.Add(en ? "bass" : "graves");
			if (mid >= 1) parts.Add(en ? "mids" : "médios");
			if (high >= 1) parts.Add(en ? "treble" : "agudos");
			return parts.Count switch { 0 => "", 1 => parts[0], 2 => parts[0] + and + parts[1], _ => en ? "bass, mids and treble" : "graves, médios e agudos" };
		}
		string l = Where(left), r = Where(right);
		if (l.Length == 0 && r.Length == 0)
		{
			return en ? "Your hearing is balanced: no boost was needed." : "Sua audição está equilibrada: nenhum reforço foi preciso.";
		}
		if (l == r)
		{
			return en ? "Boost in the " + l + " of both ears." : "Reforço nos " + l + " dos dois ouvidos.";
		}
		List<string> s = new List<string>();
		if (l.Length > 0) s.Add(en ? "the " + l + " of the left ear" : "nos " + l + " do ouvido esquerdo");
		if (r.Length > 0) s.Add(en ? "the " + r + " of the right ear" : "nos " + r + " do ouvido direito");
		return (en ? "Boost in " : "Reforço ") + string.Join(and, s) + ".";
	}

	/// <summary>A boost that stands alone (its neighbours get nothing) is most likely a missed beep, not a loss: halved.
	/// Real losses spread over neighbouring frequencies.</summary>
	private static double[] Smooth(double[] g)
	{
		double[] r = (double[])g.Clone();
		for (int i = 0; i < g.Length; i++)
		{
			double before = i > 0 ? g[i - 1] : 0, after = i < g.Length - 1 ? g[i + 1] : 0;
			if (g[i] > 0 && before == 0 && after == 0)
			{
				r[i] = g[i] * 0.5 < 1 ? 0 : Math.Round(g[i] * 0.5, 1);
			}
		}
		return r;
	}

	public static (double[] Left, double[] Right) Gains(double[]? left, double[]? right)
	{
		int n = HearingProcedure.Frequencies.Length;
		double[] gl = new double[n], gr = new double[n];
		if (left == null || right == null || left.Length != n || right.Length != n)
		{
			return (gl, gr);
		}
		List<double> deviations = new List<double>();
		for (int i = 0; i < n; i++)
		{
			if (double.IsFinite(left[i]))
			{
				deviations.Add(left[i] - Typical[i]);
			}
			if (double.IsFinite(right[i]))
			{
				deviations.Add(right[i] - Typical[i]);
			}
		}
		if (deviations.Count < 4)
		{
			return (gl, gr);
		}
		deviations.Sort();
		double baseline = deviations[1]; // the second best: one lucky answer doesn't set the bar
		double Gain(double threshold, int i)
		{
			if (!double.IsFinite(threshold))
			{
				return 0;
			}
			double loss = threshold - Typical[i] - baseline - Tolerance;
			double g = Math.Clamp(loss * 0.5, 0, HearingProcedure.Frequencies[i] <= 250 ? 6 : 10);
			return g < 1 ? 0 : Math.Round(g, 1);
		}
		for (int i = 0; i < n; i++)
		{
			gl[i] = Gain(left[i], i);
			gr[i] = Gain(right[i], i);
		}
		return (Smooth(gl), Smooth(gr));
	}
}
