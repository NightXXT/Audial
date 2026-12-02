namespace YtMusic.App.Platform;

/// <summary>
/// The lives build (dotnet publish -p:AudialLives=true) is the streamer's own copy: the requests overlay, the
/// visualizer, the gift rule and the plan the pages follow on their own. The public build leaves them out:
/// its overlay gets one message per song, which the published overlay page expects.
/// </summary>
internal static class LivesBuild
{
#if AUDIAL_LIVES
	public const bool On = true;
#else
	public const bool On = false;
#endif
}
