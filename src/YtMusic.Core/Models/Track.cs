using System;
using System.Text.Json.Serialization;

namespace YtMusic.Core.Models;

/// <param name="Plays">How many times it was played (songs) or watched (<paramref name="PlaysAreViews"/>: music videos), as
/// the catalog rounds it ("2,5 mi"); null when the list did not say.</param>
public sealed record Track(string Id, string Title, string Artist, string? Album, TimeSpan? Duration, string? ArtworkUrl, bool IsDemo = false, bool IsExplicit = false, long? Plays = null, bool PlaysAreViews = false)
{
	/// <summary>"2,5 mi plays" / "178 mi visualizações" ("2.5M plays" / "178M views"), or null.</summary>
	[JsonIgnore]
	public string? PlaysText => Plays is long n ? PlayCount.Format(n, PlaysAreViews) : null;

	[JsonIgnore]
	public bool HasPlays => Plays.HasValue;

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
