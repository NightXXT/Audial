using System;
using System.Collections.Generic;

namespace YtMusic.Core.Models;

/// <summary>
/// A playlist made in Audial and kept on this PC (no account needed). <see cref="Link"/> is set when it follows a
/// playlist elsewhere (Spotify or YouTube) and is kept up to date from it.
/// </summary>
public sealed record LocalPlaylist(string Id, string Title, IReadOnlyList<Track> Tracks, DateTimeOffset Created, DateTimeOffset Updated, PlaylistLink? Link = null)
{
	public string? ArtworkUrl => Tracks.Count > 0 ? Tracks[0].ArtworkUrl : null;
}

/// <summary>Where a followed playlist comes from.</summary>
public enum PlaylistLinkKind
{
	Spotify,
	YouTube
}

/// <summary>
/// The playlist elsewhere that a local playlist follows. <see cref="Matches"/> remembers which song of the catalog each
/// of its songs became (source key → track id, "" when none was found), so a sync only searches the new ones.
/// <see cref="SourceTotal"/> is how many songs the source says it has, which can be more than it lets be read.
/// </summary>
public sealed record PlaylistLink(PlaylistLinkKind Kind, string SourceId, string Url, DateTimeOffset? LastSync, int Missing, int SourceTotal, IReadOnlyDictionary<string, string>? Matches);

/// <summary>
/// The words of a song with the credit to show under them (e.g. "Fonte: Musixmatch"). Lines is set when the
/// lyrics are timed (from LRCLIB): each line with the second it starts at.
/// </summary>
public sealed record Lyrics(string Text, string? Source, IReadOnlyList<LyricLine>? Lines = null)
{
	public bool IsSynced => Lines != null && Lines.Count > 0;
}

public sealed record LyricLine(double Seconds, string Text);
