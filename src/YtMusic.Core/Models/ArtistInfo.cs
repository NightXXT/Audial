namespace YtMusic.Core.Models;

/// <summary>What the artist's page on YouTube Music says about them.</summary>
/// <param name="Description">The biography (in Portuguese when there is one), without the attribution line.</param>
/// <param name="Subscribers">As YouTube Music writes it, e.g. "7,21 mi".</param>
/// <param name="MonthlyListeners">As YouTube Music writes it, e.g. "983 mi ouvintes mensais".</param>
/// <param name="SourceName">Where the biography comes from when YouTube Music says so (e.g. "Wikipédia").</param>
/// <param name="SourceUrl">Link to that source.</param>
/// <param name="SourceLicense">License of the text (e.g. "CC BY-SA 3.0").</param>
public sealed record ArtistInfo(string Id, string Name, string? Description, string? Subscribers, string? MonthlyListeners, string? SourceName, string? SourceUrl, string? SourceLicense)
{
	/// <summary>"Top músicas" of the page (five), and the playlist with the rest of them.</summary>
	public System.Collections.Generic.IReadOnlyList<Track> Top { get; init; } = System.Array.Empty<Track>();

	public string? TopPlaylistId { get; init; }

	public System.Collections.Generic.IReadOnlyList<PlaylistSummary> Albums { get; init; } = System.Array.Empty<PlaylistSummary>();
}
