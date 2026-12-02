using System;
using System.Collections.Generic;

namespace YtMusic.Core.Models;

/// <summary>A playlist made in Audial and kept on this PC (no account needed).</summary>
public sealed record LocalPlaylist(string Id, string Title, IReadOnlyList<Track> Tracks, DateTimeOffset Created, DateTimeOffset Updated)
{
	public string? ArtworkUrl => Tracks.Count > 0 ? Tracks[0].ArtworkUrl : null;
}

/// <summary>
/// The words of a song with the credit to show under them (e.g. "Fonte: Musixmatch"). Lines is set when the
/// lyrics are timed (from LRCLIB): each line with the second it starts at.
/// </summary>
public sealed record Lyrics(string Text, string? Source, IReadOnlyList<LyricLine>? Lines = null)
{
	public bool IsSynced => Lines != null && Lines.Count > 0;
}

public sealed record LyricLine(double Seconds, string Text);
