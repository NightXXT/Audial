using System;
using System.Threading;

namespace YtMusic.App.Platform.Audio;

/// <summary>
/// The hearing test's beeps: a few short pulses of a pure tone in one ear, at an exact level (dBFS), with soft edges
/// (no click, which the ear would hear before the tone itself). Mixed in by the engine's output after everything else,
/// so the equaliser, the corrections and Audial's own volume slider never change them: only Windows' volume does,
/// and the test asks to leave it alone while it runs. Never louder than <see cref="MaxLevel"/>.
/// </summary>
internal static class TestTone
{
	private sealed class Beep
	{
		public double Freq;
		public float Amp;
		public int Ear; // 0 left, 1 right
		public int Pulses;
		public int PulseFrames;
		public int GapFrames;
		public int RampFrames;
		public long Frame;
		public double Phase;
	}

	public const double MaxLevel = -12;

	private static Beep? _beep;

	/// <summary>True while a beep is sounding.</summary>
	public static bool Playing => Volatile.Read(ref _beep) != null;

	/// <summary>Starts a beep; returns how long it lasts.</summary>
	public static TimeSpan Play(double freq, double levelDb, int ear, int pulses = 3, int pulseMs = 240, int gapMs = 180)
	{
		int rate = AudioEngine.SampleRate;
		double level = Math.Min(MaxLevel, levelDb);
		Beep b = new Beep
		{
			Freq = freq,
			Amp = (float)Math.Pow(10, level / 20),
			Ear = ear,
			Pulses = Math.Max(1, pulses),
			PulseFrames = rate * pulseMs / 1000,
			GapFrames = rate * gapMs / 1000,
			RampFrames = rate * 20 / 1000,
		};
		Volatile.Write(ref _beep, b);
		return TimeSpan.FromMilliseconds(pulses * pulseMs + (pulses - 1) * gapMs);
	}

	public static void Stop() => Volatile.Write(ref _beep, null);

	/// <summary>Audio thread: writes the beep over the block (interleaved stereo), silence in the other ear.</summary>
	public static void Render(float[] buffer, int samples)
	{
		Beep? b = Volatile.Read(ref _beep);
		if (b == null)
		{
			return;
		}
		int frames = samples / 2;
		long period = b.PulseFrames + b.GapFrames;
		long total = b.Pulses * period - b.GapFrames;
		double step = 2 * Math.PI * b.Freq / AudioEngine.SampleRate;
		for (int i = 0; i < frames; i++)
		{
			long f = b.Frame++;
			float v = 0;
			if (f < total)
			{
				long inPulse = f % period;
				if (inPulse < b.PulseFrames)
				{
					double env = 1;
					if (inPulse < b.RampFrames)
					{
						env = 0.5 - 0.5 * Math.Cos(Math.PI * inPulse / b.RampFrames);
					}
					else if (inPulse > b.PulseFrames - b.RampFrames)
					{
						env = 0.5 - 0.5 * Math.Cos(Math.PI * (b.PulseFrames - inPulse) / b.RampFrames);
					}
					v = (float)(Math.Sin(b.Phase) * env) * b.Amp;
				}
			}
			b.Phase += step;
			if (b.Phase > 2 * Math.PI)
			{
				b.Phase -= 2 * Math.PI;
			}
			buffer[i * 2] = b.Ear == 0 ? v : 0;
			buffer[i * 2 + 1] = b.Ear == 1 ? v : 0;
		}
		if (b.Frame >= total)
		{
			Interlocked.CompareExchange(ref _beep, null, b);
		}
	}
}
