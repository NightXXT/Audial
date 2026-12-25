using System.Collections.Generic;
using System.Threading;
using YtMusic.Core.Models;

namespace YtMusic.Core.Abstractions;

/// <summary>Finds the album covers missing in a list of music videos: few and slowly, since each one costs a search.</summary>
public interface ICoverFinder
{
	/// <summary>Up to <paramref name="want"/> covers for the first songs that have none, as they are found.</summary>
	IAsyncEnumerable<(string Id, string Cover)> FindCoversAsync(IReadOnlyList<Track> tracks, int want, CancellationToken ct);
}
