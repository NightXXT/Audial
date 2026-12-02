namespace YtMusic.Core.Playback;

/// <summary>What happens at the end of a track: go on and stop at the end of the list, start the list again, or play
/// the same track again.</summary>
public enum RepeatMode
{
	Off,
	All,
	One
}
