using System;
using System.Text.Json.Serialization;

namespace YtMusic.Core.Models;

public sealed record Track(string Id, string Title, string Artist, string? Album, TimeSpan? Duration, string? ArtworkUrl, bool IsDemo = false, bool IsExplicit = false)
{
	/// <summary>
	/// A file on this PC ("Músicas do PC"). Its id, tags, cover and path never leave the computer: no catalog lookup,
	/// no server, no listening room; Discord gets only the title and artist.
	/// </summary>
	[JsonIgnore]
	public bool IsLocal => LocalTrackId.IsLocal(Id);
}

/// <summary>Ids of the files in "Músicas do PC": "local:" and a hash of the path (the path itself stays in the library index).</summary>
public static class LocalTrackId
{
	public const string Prefix = "local:";

	public static bool IsLocal(string? id)
	{
		return id != null && id.StartsWith(Prefix, StringComparison.Ordinal);
	}
}
