using System;
using System.Diagnostics;
using System.Threading;
using YtMusic.App.Platform.Audio.Dsp;

namespace YtMusic.App.Platform.Audio;

/// <summary>What the music is doing at one instant, for the lights: bass, mids and highs (0–1, adapted to the
/// track's own level), the overall level and the last beat. <see cref="Time"/> is when this moment is heard.</summary>
internal sealed record MeterFrame(double Time, float Bass, float Mid, float High, float Level, int Beats, double LastBeat)
{
	public static readonly MeterFrame Silent = new MeterFrame(0, 0, 0, 0, 0, 0, double.NegativeInfinity);

	/// <summary>1 on the beat, fading out over about a fifth of a second.</summary>
	public float PulseAt(double now)
	{
		double since = now - LastBeat;
		return since < 0 || double.IsNaN(since) ? 0 : (float)Math.Exp(-since / 0.18);
	}
}

/// <summary>
/// Listens to the mix as it goes to the speakers (before the volume, so the lights follow the music and not the volume
/// knob) and publishes a <see cref="MeterFrame"/> every 5 ms, stamped with the moment it will actually be heard.
/// </summary>
internal sealed class LiveMeter
{
	private const int Hop = 240; // 5 ms at 48 kHz

	private const int Ring = 512;

	private readonly double _rate;

	private readonly Biquad _low, _mid, _high;

	private BiquadState _lowState, _midState, _highState;

	private double _sumLow, _sumMid, _sumHigh, _sumAll;

	private int _count;

	private readonly Band _bass = new Band(), _mids = new Band(), _highs = new Band(), _level = new Band();

	private double _slowBassDb = -60, _prevBassDb = -60;

	private double _lastBeat = double.NegativeInfinity;

	private int _beats;

	private readonly MeterFrame[] _frames = new MeterFrame[Ring];

	private long _written;

	public LiveMeter(double rate)
	{
		_rate = rate;
		_low = Biquad.LowPass(rate, 150);
		_mid = Biquad.BandPass(rate, 1000, 0.6);
		_high = Biquad.HighPass(rate, 4000);
		for (int i = 0; i < Ring; i++)
		{
			_frames[i] = MeterFrame.Silent;
		}
	}

	public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

	/// <param name="heardAt">when the first frame of this buffer will come out of the speakers (seconds, <see cref="Now"/> clock)</param>
	public void Process(float[] buffer, int offset, int frames, double heardAt)
	{
		for (int i = 0; i < frames; i++)
		{
			int j = offset + i * 2;
			float mono = (buffer[j] + buffer[j + 1]) * 0.5f;
			float lo = _lowState.Process(in _low, mono);
			float mi = _midState.Process(in _mid, mono);
			float hi = _highState.Process(in _high, mono);
			_sumLow += lo * lo;
			_sumMid += mi * mi;
			_sumHigh += hi * hi;
			_sumAll += mono * mono;
			if (++_count >= Hop)
			{
				Publish(heardAt + (i + 1) / _rate);
			}
		}
		_lowState.Sanitize();
		_midState.Sanitize();
		_highState.Sanitize();
	}

	private void Publish(double time)
	{
		double bassDb = Db(_sumLow / _count), midDb = Db(_sumMid / _count), highDb = Db(_sumHigh / _count), allDb = Db(_sumAll / _count);
		_sumLow = _sumMid = _sumHigh = _sumAll = 0;
		_count = 0;
		double hop = Hop / _rate;
		// a beat: the bass jumps well above its recent average, and not too soon after the last one
		_slowBassDb += (bassDb - _slowBassDb) * (hop / 0.8);
		double rise = bassDb - _prevBassDb;
		_prevBassDb = bassDb;
		if (bassDb > _slowBassDb + 3 && rise > 1.2 && bassDb > -50 && time - _lastBeat > 0.27)
		{
			_lastBeat = time;
			_beats++;
		}
		var frame = new MeterFrame(time, _bass.Update(bassDb, hop), _mids.Update(midDb, hop), _highs.Update(highDb, hop), _level.Update(allDb, hop), _beats, _lastBeat);
		long n = _written;
		_frames[n % Ring] = frame;
		Volatile.Write(ref _written, n + 1);
	}

	/// <summary>The newest frame that is already audible at <paramref name="now"/>.</summary>
	public MeterFrame At(double now)
	{
		long written = Volatile.Read(ref _written);
		for (long n = written - 1; n >= 0 && n > written - Ring + 8; n--)
		{
			MeterFrame f = _frames[n % Ring];
			if (f.Time <= now)
			{
				// nothing heard for a while (paused, stopped): let the lights rest
				return now - f.Time > 0.25 ? MeterFrame.Silent : f;
			}
		}
		return MeterFrame.Silent;
	}

	private static double Db(double meanSquare)
	{
		return 10 * Math.Log10(meanSquare + 1e-12);
	}

	/// <summary>One band's level on a 0–1 scale that follows the track: 1 near its recent peaks, 0 about 24 dB below.</summary>
	private sealed class Band
	{
		private double _peakDb = -40;

		private double _value;

		public float Update(double db, double hop)
		{
			_peakDb = Math.Max(db, _peakDb - 4 * hop); // the peak sinks 4 dB per second
			_peakDb = Math.Max(_peakDb, -60);
			double target = Math.Clamp((db - (_peakDb - 24)) / 24, 0, 1);
			// quick rise, slower fall
			double k = target > _value ? Math.Min(1, hop / 0.012) : Math.Min(1, hop / 0.14);
			_value += (target - _value) * k;
			return (float)_value;
		}
	}
}
