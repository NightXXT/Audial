namespace YtMusic.Core.Models;

public sealed record PlaybackFailure(string Message, bool IsNotEmbeddable, bool IsNotAvailable = false);
