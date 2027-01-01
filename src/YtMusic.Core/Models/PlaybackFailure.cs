namespace YtMusic.Core.Models;

/// <param name="RetryAfter">It isn't about the song (YouTube is refusing this network, no internet): the same one may
/// play after this long, and another one wouldn't play now either.</param>
public sealed record PlaybackFailure(string Message, bool IsNotEmbeddable, bool IsNotAvailable = false, System.TimeSpan? RetryAfter = null);
