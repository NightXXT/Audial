using System;
using System.Threading;

namespace YtMusic.App.Platform.Audio.Dsp;

/// <summary>
/// Ten-band graphic equaliser, one octave apart (31 Hz – 16 kHz). The gains glide to new values, so moving a slider
/// or switching a preset never clicks; with every band at 0 dB the whole stage is skipped.
/// <see cref="SetGains"/> may be called from any thread; <see cref="Process"/> runs on the audio thread.
/// </summary>
internal sealed class Equalizer
{
	public static readonly double[] Frequencies = { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };

	public const double MaxGainDb = 12;

	private const double Q = 1.41; // one octave per band

	private const int Chunk = 64; // the coefficients are recomputed every 64 frames while a gain is moving

	private const double GlidePerChunk = 0.3; // dB per chunk: the full range takes about 0.1 s

	private readonly double _rate;

	private readonly double[] _target = new double[10];

	private readonly double[] _current = new double[10];

	private readonly Biquad[] _coefficients = new Biquad[10];

	private readonly BiquadState[] _left = new BiquadState[10];

	private readonly BiquadState[] _right = new BiquadState[10];

	private double _headroomTarget;

	private double _headroom;

	private double[]? _pending;

	private bool _active;

	public Equalizer(double rate)
	{
		_rate = rate;
		for (int i = 0; i < 10; i++)
		{
			_coefficients[i] = Biquad.Identity;
		}
	}

	/// <summary>New band gains in dB (null or all zeros switches the equaliser off).</summary>
	public void SetGains(double[]? gainsDb)
	{
		double[] copy = new double[10];
		if (gainsDb != null)
		{
			for (int i = 0; i < Math.Min(10, gainsDb.Length); i++)
			{
				copy[i] = double.IsFinite(gainsDb[i]) ? Math.Clamp(gainsDb[i], -MaxGainDb, MaxGainDb) : 0;
			}
		}
		// Boosted bands would push loud masters into the limiter, which then has to squash every kick (heard as a
		// gritty "8-bit" bass). So the highest point of the whole curve comes back off up front: the music never gets
		// louder than the original, only its balance changes. (Worked out here, off the audio thread.)
		Array.Resize(ref copy, 11);
		// only part of the boost is taken back: the first 3 dB not at all, half of the rest; the limiter after it
		// holds the peaks. (Taking back the whole peak made every boost sound like the music got quieter.)
		copy[10] = -Math.Max(0, PeakResponseDb(copy) - 3) * 0.5;
		Volatile.Write(ref _pending, copy);
	}

	/// <summary>What the ten bands do together at each of <paramref name="frequencies"/>, in dB (for the curve on screen).</summary>
	public static double[] CurveDb(double[] gains, double[] frequencies)
	{
		const double rate = 48000;
		double[] result = new double[frequencies.Length];
		for (int b = 0; b < 10 && b < gains.Length; b++)
		{
			if (gains[b] == 0 || !double.IsFinite(gains[b]))
			{
				continue;
			}
			Biquad peak = Biquad.Peaking(rate, Frequencies[b], Q, Math.Clamp(gains[b], -MaxGainDb, MaxGainDb));
			for (int k = 0; k < frequencies.Length; k++)
			{
				result[k] += peak.ResponseDb(rate, frequencies[k]);
			}
		}
		return result;
	}

	/// <summary>The highest point of the combined curve (neighbouring boosts add up), 0 when nothing is boosted.</summary>
	private double PeakResponseDb(double[] gains)
	{
		double peak = 0;
		for (int k = 0; k <= 120; k++)
		{
			double f = 20 * Math.Pow(1000, k / 120.0); // 20 Hz – 20 kHz
			double sum = 0;
			for (int b = 0; b < 10; b++)
			{
				if (gains[b] != 0)
				{
					sum += Biquad.Peaking(_rate, Frequencies[b], Q, gains[b]).ResponseDb(_rate, f);
				}
			}
			peak = Math.Max(peak, sum);
		}
		return peak;
	}

	public void Process(float[] buffer, int offset, int frames)
	{
		double[]? pending = Interlocked.Exchange(ref _pending, null);
		if (pending != null)
		{
			Array.Copy(pending, _target, 10);
			_headroomTarget = pending[10];
			_active = true;
		}
		if (!_active)
		{
			return;
		}
		int done = 0;
		while (done < frames)
		{
			int n = Math.Min(Chunk, frames - done);
			Glide();
			float pre = (float)Math.Pow(10, _headroom / 20);
			int end = offset + (done + n) * 2;
			for (int i = offset + done * 2; i < end; i += 2)
			{
				float l = buffer[i] * pre, r = buffer[i + 1] * pre;
				for (int b = 0; b < 10; b++)
				{
					if (_current[b] != 0)
					{
						l = _left[b].Process(in _coefficients[b], l);
						r = _right[b].Process(in _coefficients[b], r);
					}
				}
				buffer[i] = l;
				buffer[i + 1] = r;
			}
			done += n;
		}
		if (IsFlat())
		{
			// settled at 0 dB everywhere: stop processing until the next change
			for (int b = 0; b < 10; b++)
			{
				_left[b].Reset();
				_right[b].Reset();
			}
			_active = false;
		}
		else
		{
			for (int b = 0; b < 10; b++)
			{
				_left[b].Sanitize();
				_right[b].Sanitize();
			}
		}
	}

	private void Glide()
	{
		for (int b = 0; b < 10; b++)
		{
			double diff = _target[b] - _current[b];
			if (diff == 0)
			{
				continue;
			}
			bool wasOff = _current[b] == 0;
			_current[b] = Math.Abs(diff) <= GlidePerChunk ? _target[b] : _current[b] + Math.Sign(diff) * GlidePerChunk;
			if (wasOff)
			{
				_left[b].Reset();
				_right[b].Reset();
			}
			_coefficients[b] = _current[b] == 0 ? Biquad.Identity : Biquad.Peaking(_rate, Frequencies[b], Q, _current[b]);
		}
		double h = _headroomTarget - _headroom;
		_headroom = Math.Abs(h) <= GlidePerChunk ? _headroomTarget : _headroom + Math.Sign(h) * GlidePerChunk;
	}

	private bool IsFlat()
	{
		if (_headroom != 0 || _headroomTarget != 0)
		{
			return false;
		}
		for (int b = 0; b < 10; b++)
		{
			if (_current[b] != 0 || _target[b] != 0)
			{
				return false;
			}
		}
		return true;
	}
}
