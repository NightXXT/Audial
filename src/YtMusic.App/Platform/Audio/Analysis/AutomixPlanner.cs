using System;
using System.Linq;

namespace YtMusic.App.Platform.Audio.Analysis;

/// <summary>How one track hands over to the next.</summary>
/// <param name="MixStartA">Moment of the outgoing track (its own time) when the next one becomes audible.</param>
/// <param name="StartB">Moment of the next track that plays at that instant (after its leading silence, on a downbeat when possible).</param>
/// <param name="Length">Crossfade length in seconds.</param>
/// <param name="SwapAfter">Seconds after the start when the bass changes hands (on a beat when the beat is known).</param>
/// <param name="SwapRamp">How long the bass swap itself takes.</param>
/// <param name="RateB">Playback rate of the next track while it matches the outgoing tempo (1 = untouched).</param>
internal sealed record MixPlan(double MixStartA, double StartB, double Length, double SwapAfter, double SwapRamp, double RateB, bool BeatAligned, string Summary)
{
	/// <summary>Seconds of the outgoing track at which the next one must start decoding so it is ready on time.</summary>
	public double PrerollAt => MixStartA - (PrerollFromStart ? StartB / RateB : 1.5) - 3.5;

	/// <summary>Short intros are decoded from the very start (sample-exact alignment); long ones from a little before StartB.</summary>
	public bool PrerollFromStart => StartB <= 12;
}

internal static class AutomixPlanner
{
	public const string Auto = "auto";

	public const string Short = "short";

	public const string Medium = "medium";

	public const string Long = "long";

	/// <summary>Plans the transition. Either analysis may be missing (not ready, failed): the plan then falls back to a
	/// plain crossfade before the end.</summary>
	public static MixPlan Plan(TrackAnalysis? a, double durationA, TrackAnalysis? b, string? lengthMode)
	{
		double endA = durationA - 0.3;
		if (a != null && a.AudibleEnd > 10)
		{
			endA = Math.Min(endA, a.AudibleEnd);
		}
		double tail = a != null ? endA - a.OutroStart : 0;
		double length = (lengthMode ?? Auto) switch
		{
			Short => 4,
			Medium => 8,
			Long => 12,
			_ => tail >= 4 ? Math.Clamp(tail, 5, 12) : 6,
		};
		// never start the mix in the first 30 seconds of a track
		length = Math.Max(3, Math.Min(length, endA - 30));
		double mixStart = endA - length;
		if (a != null && (lengthMode ?? Auto) == Auto && tail >= 4)
		{
			// a song with a real ending: the next one comes in as that ending starts
			mixStart = Math.Max(a.OutroStart, endA - 12);
			length = endA - mixStart;
		}

		bool beatsA = a?.HasReliableBeat == true, beatsB = b?.HasReliableBeat == true;
		string summary = beatsA ? $"A {a!.Bpm:0.#} BPM" : "A sem batida firme";
		if (beatsA)
		{
			// start on the first beat of a bar of A, near the planned moment, never too close to the end
			double best = mixStart;
			double bestScore = double.MaxValue;
			for (int i = 0; i < a!.Beats.Length; i++)
			{
				double t = a.Beats[i];
				if (t > endA - 2.5 || t < mixStart - 4)
				{
					continue;
				}
				double score = Math.Abs(t - mixStart) + (i % 4 == a.DownbeatPhase ? 0 : 1.5);
				if (score < bestScore)
				{
					bestScore = score;
					best = t;
				}
			}
			length += mixStart - best;
			mixStart = best;
			length = Math.Max(3, Math.Min(length, endA - mixStart + 1));
		}

		double startB = b != null ? Math.Max(0, b.IntroStart - 0.02) : 0;
		double rateB = 1;
		bool aligned = false;
		if (beatsA && beatsB)
		{
			double ratio = a!.Bpm / b!.Bpm;
			if (ratio > 1.5)
			{
				ratio /= 2; // the next track is in half time
			}
			else if (ratio < 0.67)
			{
				ratio *= 2; // or in double time
			}
			if (Math.Abs(ratio - 1) <= 0.08)
			{
				rateB = Math.Abs(ratio - 1) < 0.002 ? 1 : Math.Round(ratio, 4);
				// the next track comes in on its first downbeat
				for (int i = 0; i < b.Beats.Length; i++)
				{
					if (i % 4 == b.DownbeatPhase && b.Beats[i] >= b.IntroStart - 0.05)
					{
						if (b.Beats[i] <= 32)
						{
							startB = b.Beats[i];
							aligned = true;
						}
						break;
					}
				}
			}
			summary += aligned ? $", B {b.Bpm:0.#} BPM alinhada{(rateB != 1 ? $" (ritmo x{rateB:0.000})" : "")}" : $", B {b.Bpm:0.#} BPM sem alinhar";
		}
		else
		{
			summary += beatsB ? $", B {b!.Bpm:0.#} BPM" : (b != null ? ", B sem batida firme" : ", B sem análise");
		}

		// the bass changes hands halfway. With known beats the swap is a quarter-beat ramp that ends exactly on a beat
		// of A, so that kick already comes whole from the next track (centred on the beat, it would be half-cut on both)
		double ramp = 0.15;
		double swap = length / 2 - ramp / 2;
		if (beatsA)
		{
			ramp = Math.Clamp(60 / a!.Bpm / 4, 0.05, 0.2);
			double target = mixStart + length / 2;
			double nearest = a.Beats.OrderBy(t => Math.Abs(t - target)).First();
			if (nearest > mixStart + 0.5 && nearest < mixStart + length - 0.5)
			{
				swap = nearest - mixStart - ramp;
			}
		}
		summary += $"; mixa em {mixStart:0.0}s de A por {length:0.0}s, B a partir de {startB:0.00}s";
		return new MixPlan(mixStart, startB, length, swap, ramp, rateB, aligned, summary);
	}

	/// <summary>"Volume igual" target, in LUFS (the level most streaming services play at).</summary>
	public const double NormalizeTarget = -14;

	/// <summary>
	/// Gain (dB) that brings a track to a common level. With "Volume igual" on, every track goes to -14 LUFS (down as
	/// far as needed, up by at most 6 dB, with the limiter's soft knee catching the peaks); with only the Automix on,
	/// tracks meet at -11 LUFS as before (louder masters come down, quiet ones go up a little). Both use the same
	/// measurement, so a transition between two normalised tracks keeps them at the same level.
	/// </summary>
	public static double LevelGainDb(TrackAnalysis? analysis, bool normalize = false)
	{
		if (analysis == null || analysis.Loudness <= -60)
		{
			return 0;
		}
		return normalize ? Math.Clamp(NormalizeTarget - analysis.IntegratedLoudness, -18, 6) : Math.Clamp(-11 - analysis.Loudness, -9, 3);
	}
}
