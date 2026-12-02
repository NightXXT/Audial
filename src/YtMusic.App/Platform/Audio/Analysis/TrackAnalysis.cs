using System;

namespace YtMusic.App.Platform.Audio.Analysis;

/// <summary>
/// What the Automix knows about a track, all times in seconds of the track itself.
/// Saved as JSON in the data folder (analysis\&lt;id&gt;.json), so a track is only analysed once.
/// </summary>
internal sealed class TrackAnalysis
{
	public const int CurrentVersion = 1;

	public int Version { get; set; } = CurrentVersion;

	public double Duration { get; set; }

	/// <summary>Tempo; 0 when the track has no steady beat.</summary>
	public double Bpm { get; set; }

	/// <summary>0–1: how clear and steady the beat is. Below <see cref="ReliableBeat"/> the Automix does not align beats.</summary>
	public double BeatConfidence { get; set; }

	public double[] Beats { get; set; } = Array.Empty<double>();

	/// <summary>Which beat (0–3) of every four tends to be the first of the bar (where the kick is strongest).</summary>
	public int DownbeatPhase { get; set; }

	/// <summary>First audible sound (after any leading silence).</summary>
	public double IntroStart { get; set; }

	/// <summary>Where the track reaches its normal energy (end of a soft intro).</summary>
	public double BodyStart { get; set; }

	/// <summary>Where the ending begins: after this point the energy stays below half of the track's normal level.</summary>
	public double OutroStart { get; set; }

	/// <summary>Last audible sound (before any trailing silence).</summary>
	public double AudibleEnd { get; set; }

	/// <summary>Integrated loudness, approximately LUFS (measured on the mono mix; what the Automix levels with).</summary>
	public double Loudness { get; set; }

	/// <summary>BS.1770 integrated loudness on both channels (analyses made since "Volume igual"; null before).</summary>
	public double? StereoLoudness { get; set; }

	/// <summary>
	/// The loudness "Volume igual" levels with. Older analyses only have the mono estimate, which reads on average
	/// 1.0 dB below the stereo measurement (7 tracks compared: 0.4–1.6 dB).
	/// </summary>
	[System.Text.Json.Serialization.JsonIgnore]
	public double IntegratedLoudness => StereoLoudness ?? Loudness + 1.0;

	public const double ReliableBeat = 0.35;

	public bool HasReliableBeat => Bpm > 0 && BeatConfidence >= ReliableBeat && Beats.Length >= 16;
}
