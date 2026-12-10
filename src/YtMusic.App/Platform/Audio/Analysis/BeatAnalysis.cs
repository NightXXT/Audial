using System;
using System.Collections.Generic;
using System.Linq;
using YtMusic.App.Platform.Audio.Dsp;

namespace YtMusic.App.Platform.Audio.Analysis;

/// <summary>
/// Offline analysis of a whole track (mono, usually 22050 Hz) for the Automix:
/// onset strength from the spectral flux, tempo from its autocorrelation (with a prior around 120 BPM),
/// beats by dynamic programming (Ellis 2007), the bar phase from where the bass hits hardest, the intro and the
/// ending from the energy curve, and the integrated loudness (ITU-R BS.1770 style, approximately).
/// </summary>
internal static class BeatAnalysis
{
	public const int SampleRate = 22050;

	private const int FftSize = 1024;

	private const int Hop = 256;

	public static TrackAnalysis Analyze(float[] mono, int rate)
	{
		var result = new TrackAnalysis { Duration = mono.Length / (double)rate };
		if (mono.Length < rate * 5)
		{
			result.AudibleEnd = result.Duration;
			result.OutroStart = result.Duration;
			return result;
		}
		Spectral(mono, out double[] flux, out double[] lowFlux, out double[] rms);
		return AnalyzeFrames(result, flux, lowFlux, rms, Loudness(mono, rate), rate);
	}

	/// <summary>The same analysis from <see cref="Stream"/>, fed the samples one by one (the whole song is never in memory).</summary>
	public static TrackAnalysis Analyze(Stream features)
	{
		features.Finish();
		var result = new TrackAnalysis { Duration = features.Length / (double)features.Rate };
		if (features.Length < features.Rate * 5)
		{
			result.AudibleEnd = result.Duration;
			result.OutroStart = result.Duration;
			return result;
		}
		return AnalyzeFrames(result, features.FluxFrames, features.LowFluxFrames, features.RmsFrames, features.Loudness(), features.Rate);
	}

	private static TrackAnalysis AnalyzeFrames(TrackAnalysis result, double[] flux, double[] lowFlux, double[] rms, double loudness, int rate)
	{
		double fps = rate / (double)Hop;
		Bounds(rms, fps, result);
		result.Loudness = loudness;

		// the kick region counts as much as the whole spectrum, so the beat locks on the kicks, not on off-beat hi-hats
		double[] all = Normalise(flux, fps), low = Normalise(lowFlux, fps);
		double[] onset = new double[all.Length];
		for (int i = 0; i < onset.Length; i++)
		{
			onset[i] = all[i] + low[i];
		}
		double[] candidates = TempoCandidates(onset, fps, out double peakiness);
		if (candidates.Length == 0)
		{
			return result;
		}
		// the strongest tempo first; when its beats come out irregular (syncopated grooves fool the autocorrelation),
		// the other likely tempos are tracked too and the most regular grid that sits on the hits wins
		int first = (int)(result.IntroStart * fps), last = (int)(result.AudibleEnd * fps);
		int[] beats = TrackBeats(onset, candidates[0]).Where(b => b >= first && b <= last).ToArray();
		var (bestCv, _) = Fit(onset, beats);
		if (bestCv > 0.06)
		{
			foreach (double candidate in candidates.Skip(1))
			{
				int[] tracked = TrackBeats(onset, candidate).Where(b => b >= first && b <= last).ToArray();
				var (cv, contrast) = Fit(onset, tracked);
				if (tracked.Length >= 8 && cv < 0.05 && cv < bestCv && contrast >= 2)
				{
					bestCv = cv;
					beats = tracked;
				}
			}
			// a grid on the eighth notes: keep every other beat, the ones with the kick
			if (beats.Length >= 16 && 60 * fps / (beats[^1] - beats[0]) * (beats.Length - 1) > 160)
			{
				double even = 0, odd = 0;
				for (int i = 0; i < beats.Length; i++)
				{
					double hit = lowFlux[Math.Min(lowFlux.Length - 1, beats[i])];
					if (i % 2 == 0)
					{
						even += hit;
					}
					else
					{
						odd += hit;
					}
				}
				int phase = even >= odd ? 0 : 1;
				beats = beats.Where((b, i) => i % 2 == phase).ToArray();
			}
		}
		if (beats.Length < 8)
		{
			return result;
		}
		result.Beats = beats.Select(b => Math.Round(b / fps, 4)).ToArray();
		double[] intervals = new double[beats.Length - 1];
		for (int i = 1; i < beats.Length; i++)
		{
			intervals[i - 1] = beats[i] - beats[i - 1];
		}
		double meanInterval = intervals.Average();
		result.Bpm = Math.Round(60 * fps / meanInterval, 2);
		result.BeatConfidence = Math.Round(Confidence(onset, beats, intervals, peakiness), 3);
		result.DownbeatPhase = Downbeat(lowFlux, beats);
		return result;
	}

	// ---------- spectrum ----------

	private static void Spectral(float[] x, out double[] flux, out double[] lowFlux, out double[] rms)
	{
		int frames = x.Length / Hop + 1;
		flux = new double[frames];
		lowFlux = new double[frames];
		rms = new double[frames];
		int bins = FftSize / 2;
		int maxBin = Math.Min(bins, (int)(8000.0 * FftSize / SampleRate)); // flux up to 8 kHz
		int lowBin = Math.Max(2, (int)(200.0 * FftSize / SampleRate)); // the kick drum region
		double[] window = new double[FftSize];
		for (int i = 0; i < FftSize; i++)
		{
			window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / FftSize);
		}
		var fft = new Fft(FftSize);
		double[] re = new double[FftSize], im = new double[FftSize];
		double[] prev = new double[bins + 1], cur = new double[bins + 1], next = new double[bins + 1];
		double scale = 4.0 / FftSize; // a full-scale sine reads about 1
		bool havePrev = false;
		// two real frames per complex FFT: frame t in the real part, frame t+1 in the imaginary part
		for (int t = 0; t < frames; t += 2)
		{
			for (int i = 0; i < FftSize; i++)
			{
				int s0 = t * Hop - FftSize / 2 + i, s1 = s0 + Hop;
				re[i] = (s0 >= 0 && s0 < x.Length ? x[s0] : 0) * window[i];
				im[i] = (t + 1 < frames && s1 >= 0 && s1 < x.Length ? x[s1] : 0) * window[i];
			}
			fft.Transform(re, im);
			for (int k = 0; k <= bins; k++)
			{
				int nk = (FftSize - k) % FftSize;
				double ar = (re[k] + re[nk]) / 2, ai = (im[k] - im[nk]) / 2; // frame t
				double br = (im[k] + im[nk]) / 2, bi = -(re[k] - re[nk]) / 2; // frame t+1
				cur[k] = Math.Log(1 + 100 * Math.Sqrt(ar * ar + ai * ai) * scale);
				next[k] = Math.Log(1 + 100 * Math.Sqrt(br * br + bi * bi) * scale);
			}
			Flux(havePrev ? prev : cur, cur, maxBin, lowBin, out flux[t], out lowFlux[t]);
			if (t + 1 < frames)
			{
				Flux(cur, next, maxBin, lowBin, out flux[t + 1], out lowFlux[t + 1]);
				Array.Copy(next, prev, bins + 1);
			}
			else
			{
				Array.Copy(cur, prev, bins + 1);
			}
			havePrev = true;
		}
		for (int t = 0; t < frames; t++)
		{
			double sum = 0;
			int start = t * Hop, end = Math.Min(x.Length, start + Hop);
			for (int i = start; i < end; i++)
			{
				sum += x[i] * (double)x[i];
			}
			rms[t] = end > start ? Math.Sqrt(sum / (end - start)) : 0;
		}
	}

	private static void Flux(double[] before, double[] after, int maxBin, int lowBin, out double all, out double low)
	{
		all = 0;
		low = 0;
		for (int k = 1; k <= maxBin; k++)
		{
			double d = after[k] - before[k];
			if (d > 0)
			{
				all += d;
				if (k <= lowBin)
				{
					low += d;
				}
			}
		}
	}

	/// <summary>Removes the slow trend (a quarter second either side) and scales to unit deviation.</summary>
	private static double[] Normalise(double[] flux, double fps)
	{
		int w = Math.Max(1, (int)(0.25 * fps));
		double[] prefix = new double[flux.Length + 1];
		for (int i = 0; i < flux.Length; i++)
		{
			prefix[i + 1] = prefix[i] + flux[i];
		}
		double[] o = new double[flux.Length];
		for (int i = 0; i < flux.Length; i++)
		{
			int a = Math.Max(0, i - w), b = Math.Min(flux.Length, i + w + 1);
			double mean = (prefix[b] - prefix[a]) / (b - a);
			o[i] = Math.Max(0, flux[i] - mean);
		}
		double sd = Math.Sqrt(o.Select(v => v * v).Average());
		if (sd > 0)
		{
			for (int i = 0; i < o.Length; i++)
			{
				o[i] /= sd;
			}
		}
		return o;
	}

	// ---------- tempo and beats ----------

	/// <summary>Up to five likely beat periods (in frames), the strongest first.</summary>
	private static double[] TempoCandidates(double[] onset, double fps, out double peakiness)
	{
		peakiness = 0;
		int minLag = (int)Math.Floor(60 * fps / 200), maxLag = (int)Math.Ceiling(60 * fps / 55);
		if (onset.Length < maxLag * 4)
		{
			return Array.Empty<double>();
		}
		double[] acf = new double[maxLag + 2];
		for (int lag = minLag - 1; lag <= maxLag + 1; lag++)
		{
			double s = 0;
			for (int t = 0; t + lag < onset.Length; t++)
			{
				s += onset[t] * onset[t + lag];
			}
			acf[lag] = s / (onset.Length - lag);
		}
		double[] score = new double[maxLag + 2];
		for (int lag = minLag; lag <= maxLag; lag++)
		{
			double bpm = 60 * fps / lag;
			double prior = Math.Exp(-0.5 * Math.Pow(Math.Log2(bpm / 120), 2)); // one octave either side of 120
			// a real beat period also repeats at twice the lag
			score[lag] = (acf[lag] + 0.5 * Harmonic(acf, onset, 2 * lag)) * prior;
		}
		var peaks = Enumerable.Range(minLag, maxLag - minLag + 1)
			.Where(lag => score[lag] >= score[lag - 1] && score[lag] >= score[lag + 1] && score[lag] > 0)
			.OrderByDescending(lag => score[lag])
			.Take(5)
			.ToList();
		if (peaks.Count == 0)
		{
			return Array.Empty<double>();
		}
		double[] range = acf.Skip(minLag).Take(maxLag - minLag + 1).ToArray();
		double mean = range.Average(), sd = Math.Sqrt(range.Select(v => (v - mean) * (v - mean)).Average());
		peakiness = sd > 0 ? (acf[peaks[0]] - mean) / sd : 0;
		return peaks.Select(lag =>
		{
			// parabolic refinement of each peak
			double y0 = acf[lag - 1], y1 = acf[lag], y2 = acf[lag + 1];
			double denom = y0 - 2 * y1 + y2;
			return lag + (Math.Abs(denom) > 1e-12 ? Math.Clamp(0.5 * (y0 - y2) / denom, -0.5, 0.5) : 0);
		}).ToArray();
	}

	/// <summary>How a beat grid fits: the spread of its intervals (coefficient of variation) and how much stronger the
	/// onsets are on the beats than between them.</summary>
	private static (double Cv, double Contrast) Fit(double[] onset, int[] beats)
	{
		if (beats.Length < 3)
		{
			return (double.MaxValue, 0);
		}
		double[] intervals = new double[beats.Length - 1];
		for (int i = 1; i < beats.Length; i++)
		{
			intervals[i - 1] = beats[i] - beats[i - 1];
		}
		double mean = intervals.Average();
		double cv = Math.Sqrt(intervals.Select(v => (v - mean) * (v - mean)).Average()) / mean;
		double on = GridStrength(onset, beats, 0);
		double off = (GridStrength(onset, beats, mean / 4) + GridStrength(onset, beats, mean / 2) + GridStrength(onset, beats, 3 * mean / 4)) / 3;
		return (cv, off > 0 ? on / off : 0);
	}

	private static double Harmonic(double[] acf, double[] onset, int lag)
	{
		if (lag < acf.Length)
		{
			return acf[lag];
		}
		if (lag >= onset.Length)
		{
			return 0;
		}
		double s = 0;
		for (int t = 0; t + lag < onset.Length; t++)
		{
			s += onset[t] * onset[t + lag];
		}
		return s / (onset.Length - lag);
	}

	private static int[] TrackBeats(double[] onset, double period)
	{
		int n = onset.Length;
		// light smoothing of the onset curve (a Gaussian of period/32)
		double sigma = Math.Max(0.5, period / 32);
		int half = (int)Math.Ceiling(3 * sigma);
		double[] kernel = new double[2 * half + 1];
		for (int i = -half; i <= half; i++)
		{
			kernel[i + half] = Math.Exp(-0.5 * (i / sigma) * (i / sigma));
		}
		double[] local = new double[n];
		for (int t = 0; t < n; t++)
		{
			double s = 0;
			for (int i = -half; i <= half; i++)
			{
				int k = t + i;
				if (k >= 0 && k < n)
				{
					s += onset[k] * kernel[i + half];
				}
			}
			local[t] = s;
		}
		const double tightness = 100;
		double[] score = new double[n];
		int[] back = new int[n];
		int far = (int)Math.Round(2 * period), near = Math.Max(1, (int)Math.Round(period / 2));
		for (int t = 0; t < n; t++)
		{
			double best = double.NegativeInfinity;
			int bestIndex = -1;
			for (int tau = Math.Max(0, t - far); tau <= t - near; tau++)
			{
				double gap = Math.Log((t - tau) / period);
				double s = score[tau] - tightness * gap * gap;
				if (s > best)
				{
					best = s;
					bestIndex = tau;
				}
			}
			score[t] = local[t] + (bestIndex >= 0 ? Math.Max(best, 0) : 0);
			back[t] = bestIndex >= 0 && best > 0 ? bestIndex : -1;
		}
		// the last beat: the latest strong local maximum of the cumulative score
		var maxima = new List<int>();
		for (int t = 1; t < n - 1; t++)
		{
			if (score[t] > score[t - 1] && score[t] >= score[t + 1])
			{
				maxima.Add(t);
			}
		}
		if (maxima.Count == 0)
		{
			return Array.Empty<int>();
		}
		double median = maxima.Select(t => score[t]).OrderBy(v => v).ElementAt(maxima.Count / 2);
		int tail = maxima.Last(t => score[t] >= 0.5 * median);
		var beats = new List<int>();
		for (int t = tail; t >= 0; t = back[t])
		{
			beats.Add(t);
			if (back[t] >= t)
			{
				break;
			}
		}
		beats.Reverse();
		// drop weak beats at both ends (before the music really starts, after it stops)
		double meanLocal = beats.Average(b => local[b]);
		int startIndex = 0, endIndex = beats.Count - 1;
		while (startIndex < endIndex && local[beats[startIndex]] < 0.3 * meanLocal)
		{
			startIndex++;
		}
		while (endIndex > startIndex && local[beats[endIndex]] < 0.3 * meanLocal)
		{
			endIndex--;
		}
		return beats.Skip(startIndex).Take(endIndex - startIndex + 1).ToArray();
	}

	/// <summary>For tests: the numbers behind the last confidence.</summary>
	internal static string LastDetails = "";

	private static double Confidence(double[] onset, int[] beats, double[] intervals, double peakiness)
	{
		// a real beat grid sits on the hits: the same grid shifted by a quarter, half or three quarters of a beat
		// finds much less (random onsets give about the same everywhere)
		double mean = intervals.Average();
		double on = GridStrength(onset, beats, 0);
		double off = (GridStrength(onset, beats, mean / 4) + GridStrength(onset, beats, mean / 2) + GridStrength(onset, beats, 3 * mean / 4)) / 3;
		double contrast = off > 0 ? on / off : 0;
		double cv = Math.Sqrt(intervals.Select(v => (v - mean) * (v - mean)).Average()) / mean;
		double grid = Math.Clamp((contrast - 1.8) / 1.0, 0, 1);
		double regular = Math.Clamp(1 - (cv - 0.05) / 0.05, 0, 1);
		LastDetails = $"contraste {contrast:0.00}, cv {cv:0.000}, pico {peakiness:0.0}";
		return grid * (0.25 + 0.75 * regular);
	}

	private static double GridStrength(double[] onset, int[] beats, double shift)
	{
		double sum = 0;
		int count = 0;
		foreach (int b in beats)
		{
			int c = (int)Math.Round(b + shift);
			if (c < 2 || c >= onset.Length - 2)
			{
				continue;
			}
			double m = 0;
			for (int k = c - 2; k <= c + 2; k++)
			{
				m = Math.Max(m, onset[k]);
			}
			sum += m;
			count++;
		}
		return count > 0 ? sum / count : 0;
	}

	private static int Downbeat(double[] lowFlux, int[] beats)
	{
		double[] sums = new double[4];
		for (int i = 0; i < beats.Length; i++)
		{
			double m = 0;
			for (int k = Math.Max(0, beats[i] - 2); k <= Math.Min(lowFlux.Length - 1, beats[i] + 2); k++)
			{
				m = Math.Max(m, lowFlux[k]);
			}
			sums[i % 4] += m;
		}
		int best = 0;
		for (int p = 1; p < 4; p++)
		{
			if (sums[p] > sums[best])
			{
				best = p;
			}
		}
		return best;
	}

	// ---------- structure and loudness ----------

	private static void Bounds(double[] rms, double fps, TrackAnalysis result)
	{
		int n = rms.Length;
		// 100 ms smoothing of the power, in dB
		int w = Math.Max(1, (int)(0.05 * fps));
		double[] db = new double[n];
		double[] power = rms.Select(v => v * v).ToArray();
		double[] prefix = new double[n + 1];
		for (int i = 0; i < n; i++)
		{
			prefix[i + 1] = prefix[i] + power[i];
		}
		for (int i = 0; i < n; i++)
		{
			int a = Math.Max(0, i - w), b = Math.Min(n, i + w + 1);
			db[i] = 10 * Math.Log10((prefix[b] - prefix[a]) / (b - a) + 1e-12);
		}
		double[] sorted = db.Where(v => v > -100).OrderBy(v => v).ToArray();
		if (sorted.Length == 0)
		{
			result.AudibleEnd = result.OutroStart = result.Duration;
			return;
		}
		double loud = sorted[(int)(sorted.Length * 0.95)];
		double threshold = loud - 38;
		int first = Array.FindIndex(db, v => v >= threshold);
		int last = Array.FindLastIndex(db, v => v >= threshold);
		if (first < 0)
		{
			first = 0;
			last = n - 1;
		}
		result.IntroStart = Math.Max(0, (first - 2) / fps);
		result.AudibleEnd = Math.Min(result.Duration, (last + 1) / fps);
		// the "body": 2-second energy against the track's typical level
		int body = Math.Max(1, (int)(1.0 * fps));
		double[] slow = new double[n];
		for (int i = 0; i < n; i++)
		{
			int a = Math.Max(0, i - body), b = Math.Min(n, i + body + 1);
			slow[i] = (prefix[b] - prefix[a]) / (b - a);
		}
		int span = last - first;
		var middle = slow.Skip(first + span / 10).Take(Math.Max(1, span * 8 / 10)).OrderBy(v => v).ToArray();
		double typical = middle[middle.Length / 2];
		int bodyStart = first, outroStart = last;
		for (int i = first; i <= last; i++)
		{
			if (slow[i] >= 0.5 * typical)
			{
				bodyStart = i;
				break;
			}
		}
		for (int i = last; i >= first; i--)
		{
			if (slow[i] >= 0.5 * typical)
			{
				outroStart = i;
				break;
			}
		}
		result.BodyStart = bodyStart / fps;
		result.OutroStart = Math.Max(result.BodyStart, outroStart / fps);
	}

	/// <summary>Integrated loudness with K-weighting and the two gates of BS.1770 (on the mono mix, +3 dB for stereo).</summary>
	private static double Loudness(float[] x, int rate)
	{
		return Math.Round(LoudnessCore(new[] { x }, rate) + 3.0, 2);
	}

	/// <summary>
	/// BS.1770 integrated loudness of a stereo track (both channels weighted 1, as the standard says). The mono
	/// estimate above misses by 1–2 dB on real music (it assumes both channels are identical); "Volume igual" uses this.
	/// </summary>
	public static double StereoLoudness(float[] left, float[] right, int rate)
	{
		var meter = new StereoLoudnessMeter(rate);
		for (int i = 0; i < left.Length; i++)
		{
			meter.Add(left[i], right[i]);
		}
		return meter.Result();
	}

	private static double LoudnessCore(float[][] channels, int rate)
	{
		int block = (int)(0.4 * rate), step = (int)(0.1 * rate);
		int steps = channels[0].Length / step;
		double[] stepPower = new double[steps];
		foreach (float[] x in channels)
		{
			Biquad shelf = Biquad.HighShelf(rate, 1681.97, 3.99984);
			Biquad highPass = Biquad.HighPass(rate, 38.135, 0.5003);
			BiquadState s1 = default, s2 = default;
			for (int i = 0; i < steps * step; i++)
			{
				float k = s2.Process(in highPass, s1.Process(in shelf, x[i]));
				stepPower[i / step] += k * (double)k;
			}
		}
		return GatedLoudness(stepPower, block);
	}

	private static double GatedLoudness(IReadOnlyList<double> stepPower, int block)
	{
		int steps = stepPower.Count;
		var blocks = new List<double>();
		for (int i = 0; i + 4 <= steps; i++)
		{
			blocks.Add((stepPower[i] + stepPower[i + 1] + stepPower[i + 2] + stepPower[i + 3]) / block);
		}
		static double Lufs(double meanSquare) => -0.691 + 10 * Math.Log10(meanSquare + 1e-15);
		var gated = blocks.Where(z => Lufs(z) > -70).ToList();
		if (gated.Count == 0)
		{
			return -70;
		}
		double relative = Lufs(gated.Average()) - 10;
		var final = gated.Where(z => Lufs(z) > relative).ToList();
		return Lufs((final.Count > 0 ? final : gated).Average());
	}

	/// <summary>
	/// <see cref="StereoLoudness"/> fed one frame at a time while the WAV is read, so the analysis never holds the two
	/// channels in memory (2 × 22 MB for a four-minute song) next to the mono samples.
	/// </summary>
	public sealed class StereoLoudnessMeter
	{
		private readonly Biquad _shelf, _highPass;

		private BiquadState _l1, _l2, _r1, _r2;

		private readonly int _step, _block;

		private readonly List<double> _steps = new List<double>();

		private double _power;

		private int _inStep;

		public StereoLoudnessMeter(int rate)
		{
			_shelf = Biquad.HighShelf(rate, 1681.97, 3.99984);
			_highPass = Biquad.HighPass(rate, 38.135, 0.5003);
			_step = (int)(0.1 * rate);
			_block = (int)(0.4 * rate);
		}

		public void Add(float left, float right)
		{
			float l = _l2.Process(in _highPass, _l1.Process(in _shelf, left));
			float r = _r2.Process(in _highPass, _r1.Process(in _shelf, right));
			_power += l * (double)l + r * (double)r;
			if (++_inStep == _step)
			{
				_steps.Add(_power);
				_power = 0;
				_inStep = 0;
			}
		}

		public double Result()
		{
			return Math.Round(GatedLoudness(_steps, _block), 2);
		}
	}

	/// <summary>
	/// Everything the analysis takes from the samples (spectral flux, kick flux, energy per frame and the loudness steps),
	/// computed as the samples arrive, in the same order and with the same arithmetic as <see cref="Spectral"/> and
	/// <see cref="Loudness"/>: the results match bit for bit, and a one-hour mix needs a few MB instead of 300+
	/// (measured 9/12/2026). <paramref name="length"/> is the number of samples that will be added.
	/// </summary>
	public sealed class Stream
	{
		public readonly int Length, Rate;

		public readonly double[] FluxFrames, LowFluxFrames, RmsFrames;

		private readonly int _frames, _bins, _maxBin, _lowBin;

		private readonly double[] _window, _re, _im, _prev, _cur, _next;

		private readonly Fft _fft;

		private bool _havePrev, _finished;

		private int _t; // next pair of frames to transform

		// recent samples: _buf[i] is sample _bufStart + i
		private float[] _buf = new float[16384];

		private long _bufStart;

		private int _bufCount;

		private long _count;

		private readonly int _step, _block, _steps;

		private readonly double[] _stepPower;

		private readonly Biquad _shelf, _highPass;

		private BiquadState _s1, _s2;

		public Stream(int length, int rate)
		{
			Length = length;
			Rate = rate;
			_frames = length / Hop + 1;
			FluxFrames = new double[_frames];
			LowFluxFrames = new double[_frames];
			RmsFrames = new double[_frames];
			_bins = FftSize / 2;
			_maxBin = Math.Min(_bins, (int)(8000.0 * FftSize / SampleRate));
			_lowBin = Math.Max(2, (int)(200.0 * FftSize / SampleRate));
			_window = new double[FftSize];
			for (int i = 0; i < FftSize; i++)
			{
				_window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / FftSize);
			}
			_fft = new Fft(FftSize);
			_re = new double[FftSize];
			_im = new double[FftSize];
			_prev = new double[_bins + 1];
			_cur = new double[_bins + 1];
			_next = new double[_bins + 1];
			_step = (int)(0.1 * rate);
			_block = (int)(0.4 * rate);
			_steps = length / _step;
			_stepPower = new double[_steps];
			_shelf = Biquad.HighShelf(rate, 1681.97, 3.99984);
			_highPass = Biquad.HighPass(rate, 38.135, 0.5003);
		}

		public void Add(float v)
		{
			if (_count >= Length)
			{
				return;
			}
			long i = _count++;
			RmsFrames[i / Hop] += v * (double)v;
			if (i < (long)_steps * _step)
			{
				float k = _s2.Process(in _highPass, _s1.Process(in _shelf, v));
				_stepPower[i / _step] += k * (double)k;
			}
			if (_bufCount == _buf.Length)
			{
				// keep only what the next transforms still read
				long keepFrom = Math.Max(_bufStart, (long)_t * Hop - FftSize / 2);
				int drop = (int)Math.Min(_bufCount, keepFrom - _bufStart);
				if (drop > 0)
				{
					Array.Copy(_buf, drop, _buf, 0, _bufCount - drop);
					_bufStart += drop;
					_bufCount -= drop;
				}
				if (_bufCount == _buf.Length)
				{
					Array.Resize(ref _buf, _buf.Length * 2);
				}
			}
			_buf[_bufCount++] = v;
			// a pair of frames reads up to sample t * Hop - FftSize / 2 + FftSize - 1 + Hop
			while (_t < _frames && (long)_t * Hop + FftSize / 2 + Hop <= _count)
			{
				TransformPair();
			}
		}

		public void Finish()
		{
			if (_finished)
			{
				return;
			}
			_finished = true;
			while (_t < _frames)
			{
				TransformPair();
			}
			for (int t = 0; t < _frames; t++)
			{
				int start = t * Hop, end = Math.Min(Length, start + Hop);
				RmsFrames[t] = end > start ? Math.Sqrt(RmsFrames[t] / (end - start)) : 0;
			}
		}

		public double Loudness()
		{
			return Math.Round(GatedLoudness(_stepPower, _block) + 3.0, 2);
		}

		private float At(long s)
		{
			// past what was added (a short file): silence, like the zeros of the whole-song array
			return s < 0 || s >= Length || s >= _bufStart + _bufCount || s < _bufStart ? 0 : _buf[s - _bufStart];
		}

		private void TransformPair()
		{
			int t = _t;
			for (int i = 0; i < FftSize; i++)
			{
				long s0 = (long)t * Hop - FftSize / 2 + i, s1 = s0 + Hop;
				_re[i] = At(s0) * _window[i];
				_im[i] = (t + 1 < _frames ? At(s1) : 0) * _window[i];
			}
			_fft.Transform(_re, _im);
			double scale = 4.0 / FftSize;
			for (int k = 0; k <= _bins; k++)
			{
				int nk = (FftSize - k) % FftSize;
				double ar = (_re[k] + _re[nk]) / 2, ai = (_im[k] - _im[nk]) / 2;
				double br = (_im[k] + _im[nk]) / 2, bi = -(_re[k] - _re[nk]) / 2;
				_cur[k] = Math.Log(1 + 100 * Math.Sqrt(ar * ar + ai * ai) * scale);
				_next[k] = Math.Log(1 + 100 * Math.Sqrt(br * br + bi * bi) * scale);
			}
			Flux(_havePrev ? _prev : _cur, _cur, _maxBin, _lowBin, out FluxFrames[t], out LowFluxFrames[t]);
			if (t + 1 < _frames)
			{
				Flux(_cur, _next, _maxBin, _lowBin, out FluxFrames[t + 1], out LowFluxFrames[t + 1]);
				Array.Copy(_next, _prev, _bins + 1);
			}
			else
			{
				Array.Copy(_cur, _prev, _bins + 1);
			}
			_havePrev = true;
			_t += 2;
		}
	}

	/// <summary>In-place radix-2 complex FFT.</summary>
	private sealed class Fft
	{
		private readonly int _n;

		private readonly int[] _reverse;

		private readonly double[] _cos, _sin;

		public Fft(int n)
		{
			_n = n;
			int bits = (int)Math.Log2(n);
			_reverse = new int[n];
			for (int i = 0; i < n; i++)
			{
				int r = 0;
				for (int b = 0; b < bits; b++)
				{
					r |= ((i >> b) & 1) << (bits - 1 - b);
				}
				_reverse[i] = r;
			}
			_cos = new double[n / 2];
			_sin = new double[n / 2];
			for (int i = 0; i < n / 2; i++)
			{
				_cos[i] = Math.Cos(2 * Math.PI * i / n);
				_sin[i] = -Math.Sin(2 * Math.PI * i / n);
			}
		}

		public void Transform(double[] re, double[] im)
		{
			for (int i = 0; i < _n; i++)
			{
				int j = _reverse[i];
				if (j > i)
				{
					(re[i], re[j]) = (re[j], re[i]);
					(im[i], im[j]) = (im[j], im[i]);
				}
			}
			for (int size = 2; size <= _n; size <<= 1)
			{
				int half = size / 2, step = _n / size;
				for (int start = 0; start < _n; start += size)
				{
					for (int k = 0; k < half; k++)
					{
						double wr = _cos[k * step], wi = _sin[k * step];
						int a = start + k, b = a + half;
						double tr = re[b] * wr - im[b] * wi, ti = re[b] * wi + im[b] * wr;
						re[b] = re[a] - tr;
						im[b] = im[a] - ti;
						re[a] += tr;
						im[a] += ti;
					}
				}
			}
		}
	}
}
