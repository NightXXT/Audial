using System;

namespace YtMusic.App.Platform.Audio.Dsp;

/// <summary>
/// A small stereo room in the Freeverb style (Schroeder/Moorer: eight damped combs and four all-passes per side),
/// with a short pre-delay so the voice stays in front of the room.
/// </summary>
internal sealed class Reverb
{
	private static readonly int[] CombTuning = { 1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617 };

	private static readonly int[] AllpassTuning = { 556, 441, 341, 225 };

	private const int StereoSpread = 23;

	private const float FixedGain = 0.015f;

	private readonly Comb[] _combL, _combR;

	private readonly Allpass[] _allL, _allR;

	private readonly float[] _preDelay;

	private int _prePos;

	private float _wet1, _wet2;

	public Reverb(double rate, double preDelayMs = 12)
	{
		double scale = rate / 44100.0;
		_combL = new Comb[CombTuning.Length];
		_combR = new Comb[CombTuning.Length];
		for (int i = 0; i < CombTuning.Length; i++)
		{
			_combL[i] = new Comb((int)(CombTuning[i] * scale));
			_combR[i] = new Comb((int)((CombTuning[i] + StereoSpread) * scale));
		}
		_allL = new Allpass[AllpassTuning.Length];
		_allR = new Allpass[AllpassTuning.Length];
		for (int i = 0; i < AllpassTuning.Length; i++)
		{
			_allL[i] = new Allpass((int)(AllpassTuning[i] * scale));
			_allR[i] = new Allpass((int)((AllpassTuning[i] + StereoSpread) * scale));
		}
		_preDelay = new float[Math.Max(1, (int)(rate * preDelayMs / 1000)) * 2];
		Configure(0.5, 0.5, 1, 0.3);
	}

	/// <param name="roomSize">0–1: how long the room rings</param>
	/// <param name="damp">0–1: how fast the highs die out</param>
	/// <param name="width">0–1: stereo width of the reflections</param>
	/// <param name="wet">0–1: how much room is mixed in (Freeverb's scale: 1 is very wet)</param>
	public void Configure(double roomSize, double damp, double width, double wet)
	{
		float feedback = (float)(roomSize * 0.28 + 0.7);
		float damp1 = (float)(damp * 0.4);
		foreach (Comb c in _combL)
		{
			c.Set(feedback, damp1);
		}
		foreach (Comb c in _combR)
		{
			c.Set(feedback, damp1);
		}
		float w = (float)(wet * 3);
		_wet1 = (float)(w * (width / 2 + 0.5));
		_wet2 = (float)(w * ((1 - width) / 2));
	}

	/// <summary>Adds the room's reflections of the input to <paramref name="outL"/>/<paramref name="outR"/>.</summary>
	public void Process(float inL, float inR, ref float outL, ref float outR)
	{
		float delayedL = _preDelay[_prePos], delayedR = _preDelay[_prePos + 1];
		_preDelay[_prePos] = inL;
		_preDelay[_prePos + 1] = inR;
		_prePos += 2;
		if (_prePos >= _preDelay.Length)
		{
			_prePos = 0;
		}
		float input = (delayedL + delayedR) * FixedGain;
		float l = 0, r = 0;
		for (int i = 0; i < _combL.Length; i++)
		{
			l += _combL[i].Process(input);
			r += _combR[i].Process(input);
		}
		for (int i = 0; i < _allL.Length; i++)
		{
			l = _allL[i].Process(l);
			r = _allR[i].Process(r);
		}
		outL += l * _wet1 + r * _wet2;
		outR += r * _wet1 + l * _wet2;
	}

	public void Clear()
	{
		foreach (Comb c in _combL)
		{
			c.Clear();
		}
		foreach (Comb c in _combR)
		{
			c.Clear();
		}
		foreach (Allpass a in _allL)
		{
			a.Clear();
		}
		foreach (Allpass a in _allR)
		{
			a.Clear();
		}
		Array.Clear(_preDelay);
	}

	private sealed class Comb
	{
		private readonly float[] _buffer;

		private int _pos;

		private float _store, _feedback, _damp1, _damp2;

		public Comb(int size)
		{
			_buffer = new float[Math.Max(1, size)];
		}

		public void Set(float feedback, float damp1)
		{
			_feedback = feedback;
			_damp1 = damp1;
			_damp2 = 1 - damp1;
		}

		public float Process(float input)
		{
			float output = _buffer[_pos];
			_store = output * _damp2 + _store * _damp1;
			if (Math.Abs(_store) < 1e-15f)
			{
				_store = 0;
			}
			_buffer[_pos] = input + _store * _feedback;
			if (++_pos >= _buffer.Length)
			{
				_pos = 0;
			}
			return output;
		}

		public void Clear()
		{
			Array.Clear(_buffer);
			_store = 0;
		}
	}

	private sealed class Allpass
	{
		private readonly float[] _buffer;

		private int _pos;

		public Allpass(int size)
		{
			_buffer = new float[Math.Max(1, size)];
		}

		public float Process(float input)
		{
			float buffered = _buffer[_pos];
			_buffer[_pos] = input + buffered * 0.5f;
			if (++_pos >= _buffer.Length)
			{
				_pos = 0;
			}
			return buffered - input;
		}

		public void Clear()
		{
			Array.Clear(_buffer);
		}
	}
}
