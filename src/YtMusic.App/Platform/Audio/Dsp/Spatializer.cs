using System;
using System.Threading;

namespace YtMusic.App.Platform.Audio.Dsp;

internal enum SpatialMode
{
	Off,
	/// <summary>Wider stereo image: the sides open up, the bass stays centred.</summary>
	Wide,
	/// <summary>The music playing in a small room.</summary>
	Room,
	/// <summary>Headphones: each ear also hears the other speaker, a little later and darker, plus early reflections,
	/// which moves the sound from inside the head to in front of it.</summary>
	Headphones,
	/// <summary>The singer glued to the head, in both ears, the band around and behind (see <see cref="VoiceSide"/>), on headphones.</summary>
	VoiceHeadphones,
	/// <summary>The same balance on two speakers.</summary>
	VoiceSpeakers,
}

/// <summary>
/// The "Som espacial" stage. Switching modes crossfades between the old and the new sound for 50 ms, and the
/// intensity glides, so nothing clicks. <see cref="Set"/> may be called from any thread.
/// </summary>
internal sealed class Spatializer
{
	private const double CrossfadeSeconds = 0.05;

	private readonly double _rate;

	private readonly Biquad _sideHighPass;

	private BiquadState _sideHp;

	private readonly Reverb _room;

	private readonly Reverb _ambience;

	private readonly Crossfeed _crossfeed;

	private readonly Reflections _reflections;

	private readonly VoiceSide _voiceHeadphones, _voiceSpeakers;

	private SpatialMode _mode;

	private SpatialMode _next;

	private float _fade = 1; // progress of the crossfade from _mode to _next

	private readonly float _fadeStep;

	private float _intensity;

	private float _intensityTarget;

	private Settings? _pending;

	private float[] _scratch = new float[4096];

	// Palco amplo and Sala add level on top of the music; on a loud master that lands above 0 dBFS and the limiter has
	// to squeeze it (the "8-bit" bass). Each mode has a slow level of its own for that instead (see Headroom).
	private readonly Headroom _wideRoom, _roomRoom;

	private sealed record Settings(SpatialMode Mode, float Intensity);

	public Spatializer(double rate)
	{
		_rate = rate;
		_sideHighPass = Biquad.HighPass(rate, 160);
		_room = new Reverb(rate, 14);
		_ambience = new Reverb(rate, 8);
		_crossfeed = new Crossfeed(rate);
		_reflections = new Reflections(rate);
		_voiceHeadphones = new VoiceSide(rate, speakers: false);
		_voiceSpeakers = new VoiceSide(rate, speakers: true);
		_fadeStep = (float)(1 / (CrossfadeSeconds * rate));
		_wideRoom = new Headroom(rate);
		_roomRoom = new Headroom(rate);
	}

	/// <param name="intensity">0–1</param>
	public void Set(SpatialMode mode, double intensity)
	{
		Volatile.Write(ref _pending, new Settings(mode, (float)Math.Clamp(double.IsFinite(intensity) ? intensity : 0, 0, 1)));
	}

	public void Process(float[] buffer, int offset, int frames)
	{
		Settings? pending = Interlocked.Exchange(ref _pending, null);
		if (pending != null)
		{
			_intensityTarget = pending.Intensity;
			if (pending.Mode != _next)
			{
				if (_fade < 1 && pending.Mode == _mode)
				{
					// back to the mode that was fading out: the crossfade turns around from where it is. Both modes are
					// still playing, so neither one's memory (reverb tail, filters) may be cleared, or it clicks.
					(_mode, _next) = (_next, _mode);
					_fade = 1 - _fade;
				}
				else
				{
					if (_fade < 1)
					{
						// already crossfading to something else: go on from the mode that is louder now
						SpatialMode dropped = _fade < 0.5f ? _next : _mode;
						_mode = _fade < 0.5f ? _mode : _next;
						if (dropped != pending.Mode)
						{
							Prepare(dropped);
						}
					}
					else
					{
						_mode = _next;
					}
					_next = pending.Mode;
					_fade = _mode == _next ? 1 : 0;
					// only a mode that isn't playing starts from silence
					if (_next != _mode)
					{
						Prepare(_next);
					}
				}
			}
		}
		if (_mode == SpatialMode.Off && _next == SpatialMode.Off)
		{
			_intensity = _intensityTarget;
			return;
		}
		int samples = frames * 2;
		if (_scratch.Length < samples)
		{
			_scratch = new float[samples];
		}
		if (_fade >= 1)
		{
			Configure(_mode);
			Run(_mode, buffer, offset, buffer, offset, frames);
			return;
		}
		// crossfade: current mode into the scratch buffer, next mode in place, then blend
		Array.Copy(buffer, offset, _scratch, 0, samples);
		Configure(_mode);
		Run(_mode, _scratch, 0, _scratch, 0, frames);
		Configure(_next);
		Run(_next, buffer, offset, buffer, offset, frames);
		for (int i = 0; i < frames; i++)
		{
			float x = Math.Min(1, _fade);
			float a = (float)Math.Cos(x * Math.PI / 2), b = (float)Math.Sin(x * Math.PI / 2);
			int j = offset + i * 2;
			buffer[j] = _scratch[i * 2] * a + buffer[j] * b;
			buffer[j + 1] = _scratch[i * 2 + 1] * a + buffer[j + 1] * b;
			_fade += _fadeStep;
		}
		if (_fade >= 1)
		{
			_fade = 1;
			SpatialMode old = _mode;
			_mode = _next;
			Release(old);
		}
	}

	private void Prepare(SpatialMode mode)
	{
		switch (mode)
		{
		case SpatialMode.Room:
			_room.Clear();
			_roomRoom.Clear();
			break;
		case SpatialMode.Headphones:
			_crossfeed.Clear();
			_reflections.Clear();
			_ambience.Clear();
			break;
		case SpatialMode.Wide:
			_sideHp.Reset();
			_wideRoom.Clear();
			break;
		case SpatialMode.VoiceHeadphones:
			_voiceHeadphones.Clear();
			break;
		case SpatialMode.VoiceSpeakers:
			_voiceSpeakers.Clear();
			break;
		}
	}

	private void Release(SpatialMode mode)
	{
		if (mode != _mode)
		{
			Prepare(mode);
		}
	}

	private void Configure(SpatialMode mode)
	{
		// the intensity glides once per block (blocks are 10–40 ms)
		_intensity += (_intensityTarget - _intensity) * 0.35f;
		if (Math.Abs(_intensityTarget - _intensity) < 0.002f)
		{
			_intensity = _intensityTarget;
		}
		switch (mode)
		{
		case SpatialMode.Room:
			_room.Configure(roomSize: 0.42 + 0.18 * _intensity, damp: 0.55, width: 0.9, wet: 0.05 + 0.11 * _intensity);
			break;
		case SpatialMode.Headphones:
			_crossfeed.Configure(feedDb: 9.5 - 6.5 * _intensity);
			_ambience.Configure(roomSize: 0.3, damp: 0.6, width: 1, wet: 0.015 + 0.035 * _intensity);
			break;
		case SpatialMode.VoiceHeadphones:
			_voiceHeadphones.Configure(_intensity);
			break;
		case SpatialMode.VoiceSpeakers:
			_voiceSpeakers.Configure(_intensity);
			break;
		}
	}

	private void Run(SpatialMode mode, float[] src, int srcOffset, float[] dst, int dstOffset, int frames)
	{
		float k = _intensity;
		switch (mode)
		{
		case SpatialMode.Wide:
		{
			float width = 1 + 1.1f * k, lowSide = 1 - 0.6f * k, makeup = 1 - 0.12f * k;
			for (int i = 0; i < frames; i++)
			{
				int s = srcOffset + i * 2, d = dstOffset + i * 2;
				float mid = (src[s] + src[s + 1]) * 0.5f, side = (src[s] - src[s + 1]) * 0.5f;
				float high = _sideHp.Process(in _sideHighPass, side);
				float sideOut = (side - high) * lowSide + high * width;
				float outL = (mid + sideOut) * makeup, outR = (mid - sideOut) * makeup;
				float g = _wideRoom.Next(outL, outR);
				dst[d] = outL * g;
				dst[d + 1] = outR * g;
			}
			_sideHp.Sanitize();
			break;
		}
		case SpatialMode.Room:
			for (int i = 0; i < frames; i++)
			{
				int s = srcOffset + i * 2, d = dstOffset + i * 2;
				float l = src[s], r = src[s + 1];
				float outL = l * (1 - 0.15f * k), outR = r * (1 - 0.15f * k);
				_room.Process(l, r, ref outL, ref outR);
				float g = _roomRoom.Next(outL, outR);
				dst[d] = outL * g;
				dst[d + 1] = outR * g;
			}
			break;
		case SpatialMode.Headphones:
		{
			float reflections = 0.25f + 0.45f * k, makeup = 1 / (1 + 0.25f * k);
			for (int i = 0; i < frames; i++)
			{
				int s = srcOffset + i * 2, d = dstOffset + i * 2;
				float l = src[s], r = src[s + 1];
				_crossfeed.Process(ref l, ref r);
				float er = 0, el = 0;
				_reflections.Process(src[s], src[s + 1], ref el, ref er);
				l += el * reflections;
				r += er * reflections;
				_ambience.Process(src[s], src[s + 1], ref l, ref r);
				dst[d] = l * makeup;
				dst[d + 1] = r * makeup;
			}
			break;
		}
		case SpatialMode.VoiceHeadphones:
			_voiceHeadphones.Process(src, srcOffset, dst, dstOffset, frames);
			break;
		case SpatialMode.VoiceSpeakers:
			_voiceSpeakers.Process(src, srcOffset, dst, dstOffset, frames);
			break;
		default:
			if (!ReferenceEquals(src, dst) || srcOffset != dstOffset)
			{
				Array.Copy(src, srcOffset, dst, dstOffset, frames * 2);
			}
			break;
		}
	}

	/// <summary>
	/// A slow level for a mode that adds level. It follows the result's peaks (up at once, down over about 3 s) and
	/// sets the level that keeps them at 0 dBFS, gliding there in 20 ms: through a loud song the peaks keep coming, so
	/// the level stays put a little lower instead of moving with each beat, and the limiter after it only has to touch.
	/// Quiet songs never reach 0 dBFS and keep the whole effect. At most about 4 dB.
	/// </summary>
	private sealed class Headroom
	{
		private const float Ceiling = 1f;

		private const float Floor = 0.63f;

		private readonly float _peakFall, _glide;

		private float _peak, _gain = 1;

		public Headroom(double rate)
		{
			_peakFall = (float)Math.Exp(-1 / (3.0 * rate));
			_glide = (float)Math.Exp(-1 / (0.02 * rate));
		}

		public float Next(float l, float r)
		{
			float a = Math.Max(Math.Abs(l), Math.Abs(r));
			_peak = a > _peak ? a : _peak * _peakFall;
			float target = _peak > Ceiling ? Math.Max(Floor, Ceiling / _peak) : 1f;
			_gain = target + (_gain - target) * _glide;
			if (!float.IsFinite(_gain) || !float.IsFinite(_peak))
			{
				_gain = 1;
				_peak = 0;
			}
			return _gain;
		}

		public void Clear()
		{
			_peak = 0;
			_gain = 1;
		}
	}

	/// <summary>
	/// Bauer stereophonic-to-binaural crossfeed (the bs2b design): each ear gets the other channel low-passed, and the
	/// direct channel gets a matching high boost, so the tonal balance stays flat while the image moves forward.
	/// </summary>
	private sealed class Crossfeed
	{
		private readonly double _rate;

		private double _a0Lo, _b1Lo, _a0Hi, _a1Hi, _b1Hi, _gain;

		private double _loL, _loR, _hiL, _hiR, _asisL, _asisR;

		private double _configured = double.NaN;

		public Crossfeed(double rate)
		{
			_rate = rate;
			Configure(4.5);
		}

		public void Configure(double feedDb)
		{
			if (feedDb == _configured)
			{
				return;
			}
			_configured = feedDb;
			const double cut = 700;
			double gbLo = feedDb * -5 / 6 - 3;
			double gbHi = feedDb / 6 - 3;
			double gLo = Math.Pow(10, gbLo / 20);
			double gHi = 1 - Math.Pow(10, gbHi / 20);
			double cutHi = cut * Math.Pow(2, (gbLo - 20 * Math.Log10(gHi)) / 12);
			double x = Math.Exp(-2 * Math.PI * cut / _rate);
			_b1Lo = x;
			_a0Lo = gLo * (1 - x);
			x = Math.Exp(-2 * Math.PI * cutHi / _rate);
			_b1Hi = x;
			_a0Hi = 1 - gHi * (1 - x);
			_a1Hi = -x;
			_gain = 1 / (1 - gHi + gLo);
		}

		public void Process(ref float left, ref float right)
		{
			double l = left, r = right;
			_loL = _a0Lo * l + _b1Lo * _loL;
			_loR = _a0Lo * r + _b1Lo * _loR;
			_hiL = _a0Hi * l + _a1Hi * _asisL + _b1Hi * _hiL;
			_hiR = _a0Hi * r + _a1Hi * _asisR + _b1Hi * _hiR;
			_asisL = l;
			_asisR = r;
			left = (float)((_hiL + _loR) * _gain);
			right = (float)((_hiR + _loL) * _gain);
		}

		public void Clear()
		{
			_loL = _loR = _hiL = _hiR = _asisL = _asisR = 0;
		}
	}

	/// <summary>A handful of early reflections per ear (walls close to a listener), darker than the direct sound.</summary>
	private sealed class Reflections
	{
		// (delay ms, source: 0 = left, 1 = right, gain) for the left ear; the right ear mirrors it with other delays
		private static readonly (double Ms, int Source, float Gain)[] LeftEar = { (6.1, 0, 0.30f), (9.7, 1, 0.24f), (14.3, 0, 0.17f), (21.9, 1, 0.12f), (29.5, 0, 0.08f) };

		private static readonly (double Ms, int Source, float Gain)[] RightEar = { (6.8, 1, 0.30f), (10.9, 0, 0.24f), (15.8, 1, 0.17f), (23.6, 0, 0.12f), (31.2, 1, 0.08f) };

		private readonly float[] _history;

		private int _pos;

		private readonly int[] _leftTaps, _rightTaps;

		private float _lpL, _lpR;

		private readonly float _lpCoef;

		public Reflections(double rate)
		{
			int max = (int)(0.035 * rate) + 2;
			_history = new float[max * 2];
			_leftTaps = new int[LeftEar.Length];
			_rightTaps = new int[RightEar.Length];
			for (int i = 0; i < LeftEar.Length; i++)
			{
				_leftTaps[i] = (int)(LeftEar[i].Ms / 1000 * rate);
				_rightTaps[i] = (int)(RightEar[i].Ms / 1000 * rate);
			}
			_lpCoef = (float)Math.Exp(-2 * Math.PI * 5000 / rate);
			_hpCoef = (float)Math.Exp(-2 * Math.PI * 220 / rate);
		}

		public void Process(float inL, float inR, ref float outL, ref float outR)
		{
			int frames = _history.Length / 2;
			_history[_pos * 2] = inL;
			_history[_pos * 2 + 1] = inR;
			float l = 0, r = 0;
			for (int i = 0; i < _leftTaps.Length; i++)
			{
				int p = _pos - _leftTaps[i];
				if (p < 0)
				{
					p += frames;
				}
				l += _history[p * 2 + LeftEar[i].Source] * LeftEar[i].Gain;
				p = _pos - _rightTaps[i];
				if (p < 0)
				{
					p += frames;
				}
				r += _history[p * 2 + RightEar[i].Source] * RightEar[i].Gain;
			}
			if (++_pos >= frames)
			{
				_pos = 0;
			}
			_lpL = l + (_lpL - l) * _lpCoef;
			_lpR = r + (_lpR - r) * _lpCoef;
			// no bass in the reflections: at these delays a bass wave comes back almost in phase and would pile up
			// (a few dB more bass for the limiter to squash) or comb against the direct sound
			_lowL = _lpL + (_lowL - _lpL) * _hpCoef;
			_lowR = _lpR + (_lowR - _lpR) * _hpCoef;
			outL += _lpL - _lowL;
			outR += _lpR - _lowR;
		}

		private float _lowL, _lowR;

		private readonly float _hpCoef;

		public void Clear()
		{
			Array.Clear(_history);
			_lpL = _lpR = 0;
			_lowL = _lowR = 0;
		}
	}
}
