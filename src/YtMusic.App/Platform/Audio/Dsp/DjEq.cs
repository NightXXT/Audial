using System;
using System.Threading;

namespace YtMusic.App.Platform.Audio.Dsp;

/// <summary>
/// The three knobs of a DJ mixer channel (grave, médio, agudo), for a MIDI controller's EQ knobs. Separate from the
/// ten-band equaliser and not saved: like on a real mixer, it is part of the set, and every start is flat. From
/// <see cref="MinDb"/> (practically gone, the "kill") to +6 dB; the gains glide, so turning a knob never clicks.
/// <see cref="Set"/> may be called from any thread; <see cref="Process"/> runs on the audio thread.
/// </summary>
internal sealed class DjEq
{
	public const double MinDb = -26;

	public const double MaxDb = 6;

	private const int Chunk = 64;

	private const double GlidePerChunk = 0.6; // dB per chunk: a full turn takes about 0.1 s

	private readonly double _rate;

	// low, mid, high
	private readonly double[] _target = new double[3];

	private readonly double[] _current = new double[3];

	private readonly Biquad[] _c = { Biquad.Identity, Biquad.Identity, Biquad.Identity };

	private readonly BiquadState[] _l = new BiquadState[3];

	private readonly BiquadState[] _r = new BiquadState[3];

	private double[]? _pending;

	public DjEq(double rate)
	{
		_rate = rate;
	}

	/// <summary>True while any knob is away from 0 dB (or still gliding back).</summary>
	public bool Active { get; private set; }

	/// <summary>Gains in dB for grave, médio and agudo.</summary>
	public void Set(double low, double mid, double high)
	{
		Volatile.Write(ref _pending, new[] { Clamp(low), Clamp(mid), Clamp(high) });
	}

	public double[] Gains
	{
		get
		{
			double[]? p = Volatile.Read(ref _pending);
			return p != null ? (double[])p.Clone() : (double[])_target.Clone();
		}
	}

	private static double Clamp(double db) => double.IsFinite(db) ? Math.Clamp(db, MinDb, MaxDb) : 0;

	public void Process(float[] buffer, int offset, int frames)
	{
		double[]? pending = Interlocked.Exchange(ref _pending, null);
		if (pending != null)
		{
			Array.Copy(pending, _target, 3);
			Active = true;
		}
		if (!Active)
		{
			return;
		}
		for (int start = 0; start < frames; start += Chunk)
		{
			bool moving = false;
			for (int b = 0; b < 3; b++)
			{
				double d = _target[b] - _current[b];
				if (Math.Abs(d) > 1e-6 || pending != null)
				{
					_current[b] += Math.Clamp(d, -GlidePerChunk, GlidePerChunk);
					moving |= Math.Abs(_target[b] - _current[b]) > 1e-6;
					_c[b] = b switch
					{
						0 => Biquad.LowShelf(_rate, 120, _current[b]),
						1 => Biquad.Peaking(_rate, 1000, 0.7, _current[b]),
						_ => Biquad.HighShelf(_rate, 7000, _current[b]),
					};
				}
			}
			pending = null;
			int end = Math.Min(frames, start + Chunk);
			for (int i = start; i < end; i++)
			{
				int j = offset + i * 2;
				float l = buffer[j], r = buffer[j + 1];
				for (int b = 0; b < 3; b++)
				{
					l = _l[b].Process(_c[b], l);
					r = _r[b].Process(_c[b], r);
				}
				buffer[j] = l;
				buffer[j + 1] = r;
			}
			if (!moving && _target[0] == 0 && _target[1] == 0 && _target[2] == 0 && Math.Abs(_current[0]) + Math.Abs(_current[1]) + Math.Abs(_current[2]) < 1e-6)
			{
				// back to flat: stop filtering (and forget the filters' memory, so the next turn starts clean)
				for (int b = 0; b < 3; b++)
				{
					_current[b] = 0;
					_c[b] = Biquad.Identity;
					_l[b].Reset();
					_r[b].Reset();
				}
				Active = false;
				return;
			}
		}
		for (int b = 0; b < 3; b++)
		{
			_l[b].Sanitize();
			_r[b].Sanitize();
		}
	}
}
