using System;

namespace YtMusic.App.Platform.Audio.Dsp;

/// <summary>
/// Look-ahead peak limiter at full scale (both channels linked). It only acts when the equaliser, the spatial sound,
/// the Automix levelling or two tracks mixed together push a peak over 0 dBFS; a track played as it is never gets
/// there (16-bit audio tops out just below 1.0), so then it is a 5 ms delay and nothing else.
/// How it stays clean on bass: the needed gain is held at its lowest for the whole look-ahead window (and 40 ms more),
/// released slowly, and then smoothed with a moving average as long as the window. The gain therefore glides down
/// before a peak and does not follow the individual waves of a bass note, which is what made the first version crackle.
/// </summary>
internal sealed class Limiter
{
	private const float Threshold = 1f;

	private readonly int _look;

	private readonly float[] _delay; // the audio, delayed by _look - 1 frames

	private int _pos;

	// sliding minimum of the needed gain over the last _look frames (monotonic queue in a ring)
	private readonly float[] _minValue;

	private readonly long[] _minIndex;

	private int _minHead, _minCount;

	private long _n;

	private readonly int _hold;

	private int _holdLeft;

	private double _envelope = 1;

	private readonly double _release;

	// moving average of the envelope over _look frames
	private readonly double[] _box;

	private int _boxPos;

	private double _boxSum;

	private float _gain = 1;

	private float _minGain = 1;

	private int _clipped;

	/// <summary>
	/// Soft knee for "Volume igual": peaks from -1.5 dBFS up are bent gently towards a ceiling of -0.3 dBFS instead of
	/// being held exactly at full scale, so a quiet track brought up to the target loses its peaks smoothly.
	/// </summary>
	public volatile bool SoftKnee;

	private const float KneeStart = 0.841f; // -1.5 dBFS

	private const float Ceiling = 0.966f; // -0.3 dBFS

	public Limiter(double rate)
	{
		_look = Math.Max(16, (int)(rate * 0.005));
		_delay = new float[_look * 2];
		_minValue = new float[_look + 1];
		_minIndex = new long[_look + 1];
		_hold = (int)(rate * 0.04);
		_release = 1 - Math.Exp(-1 / (0.25 * rate));
		_box = new double[_look];
		Array.Fill(_box, 1.0);
		_boxSum = _look;
	}

	/// <summary>How much the limiter is pulling down right now, in dB (0 = not acting).</summary>
	public float ReductionDb => 20 * (float)Math.Log10(Math.Max(_gain, 1e-6f));

	/// <summary>The lowest gain since the previous call (audio thread only).</summary>
	public float MinGainSinceLastCall()
	{
		float g = _minGain;
		_minGain = 1;
		return g;
	}

	/// <summary>Samples that still went over full scale and were clamped since the previous call (audio thread only).</summary>
	public int TakeClipped()
	{
		int c = _clipped;
		_clipped = 0;
		return c;
	}

	public void Process(float[] buffer, int offset, int frames)
	{
		int ring = _minValue.Length;
		for (int i = 0; i < frames; i++)
		{
			int j = offset + i * 2;
			float l = buffer[j], r = buffer[j + 1];
			if (!float.IsFinite(l))
			{
				l = 0;
			}
			if (!float.IsFinite(r))
			{
				r = 0;
			}
			float peak = Math.Max(Math.Abs(l), Math.Abs(r));
			float needed;
			if (SoftKnee)
			{
				// y = start + (ceiling - start) * tanh((p - start) / (ceiling - start)): slope 1 at the knee, never above the ceiling
				const float span = Ceiling - KneeStart;
				needed = peak > KneeStart ? (KneeStart + span * MathF.Tanh((peak - KneeStart) / span)) / peak : 1f;
			}
			else
			{
				needed = peak > Threshold ? Threshold / peak : 1f;
			}

			// sliding minimum over the window [n - look + 1, n]
			while (_minCount > 0 && _minValue[(_minHead + _minCount - 1) % ring] >= needed)
			{
				_minCount--;
			}
			int tail = (_minHead + _minCount) % ring;
			_minValue[tail] = needed;
			_minIndex[tail] = _n;
			_minCount++;
			while (_minIndex[_minHead] <= _n - _look)
			{
				_minHead = (_minHead + 1) % ring;
				_minCount--;
			}
			double held = _minValue[_minHead];

			// down at once (the moving average below makes it a ramp), up slowly after a hold
			if (held < _envelope)
			{
				_envelope = held;
				_holdLeft = _hold;
			}
			else if (_holdLeft > 0)
			{
				_holdLeft--;
			}
			else
			{
				_envelope += (held - _envelope) * _release;
			}

			_boxSum += _envelope - _box[_boxPos];
			_box[_boxPos] = _envelope;
			if (++_boxPos >= _look)
			{
				_boxPos = 0;
				_boxSum = 0;
				for (int k = 0; k < _look; k++)
				{
					_boxSum += _box[k]; // no drift from the running sum
				}
			}
			_gain = (float)Math.Min(1.0, _boxSum / _look);
			_n++;

			// the delay line is _look - 1 frames long, so a peak leaves it exactly when the average has fully come down
			int d = _pos * 2;
			float outL = _delay[d] * _gain, outR = _delay[d + 1] * _gain;
			_delay[d] = l;
			_delay[d + 1] = r;
			if (++_pos >= _look - 1)
			{
				_pos = 0;
			}
			if (_gain < _minGain)
			{
				_minGain = _gain;
			}
			if (Math.Abs(outL) > 1f || Math.Abs(outR) > 1f)
			{
				_clipped++;
				outL = Math.Clamp(outL, -1f, 1f);
				outR = Math.Clamp(outR, -1f, 1f);
			}
			buffer[j] = outL;
			buffer[j + 1] = outR;
		}
	}
}
