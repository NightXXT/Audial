using System;

namespace YtMusic.App.Platform.Audio;

/// <summary>
/// Couples the outgoing and the incoming deck of an Automix transition. The incoming deck starts on the audio
/// thread, at the exact frame where the outgoing one reaches <see cref="TriggerAt"/>; from that frame on both decks
/// read their volume and their bass from here, so the crossfade and the bass swap are sample-accurate.
/// </summary>
internal sealed class MixLink
{
	public const double BassCutDb = -30;

	public required Deck Out { get; init; }

	public required Deck In { get; init; }

	/// <summary>Outgoing deck time (seconds of its track) at which the incoming one starts.</summary>
	public required double TriggerAt { get; init; }

	public required long LengthFrames { get; init; }

	public required long SwapFrames { get; init; }

	public required long SwapRampFrames { get; init; }

	/// <summary>Engine frame where the incoming deck started; -1 until then. Written by the audio thread.</summary>
	public long StartFrame = -1;

	public volatile bool Started;

	public float OutGain(long frame)
	{
		if (StartFrame < 0)
		{
			return 1;
		}
		double x = Progress(frame);
		return (float)Math.Cos(x * Math.PI / 2);
	}

	public float InGain(long frame)
	{
		if (StartFrame < 0)
		{
			return 0;
		}
		double x = Progress(frame);
		return (float)Math.Sin(x * Math.PI / 2);
	}

	/// <summary>Bass of the outgoing deck: full until the swap, then cut.</summary>
	public double OutBassDb(long frame)
	{
		return StartFrame < 0 ? 0 : BassCutDb * SwapProgress(frame);
	}

	/// <summary>Bass of the incoming deck: cut until the swap, then full.</summary>
	public double InBassDb(long frame)
	{
		return StartFrame < 0 ? BassCutDb : BassCutDb * (1 - SwapProgress(frame));
	}

	public bool IsFinished(long frame)
	{
		return StartFrame >= 0 && frame >= StartFrame + LengthFrames;
	}

	private double Progress(long frame)
	{
		return Math.Clamp((frame - StartFrame) / (double)Math.Max(1, LengthFrames), 0, 1);
	}

	private double SwapProgress(long frame)
	{
		return Math.Clamp((frame - StartFrame - SwapFrames) / (double)Math.Max(1, SwapRampFrames), 0, 1);
	}
}
