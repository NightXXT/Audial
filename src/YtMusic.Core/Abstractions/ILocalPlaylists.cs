using System;
using System.Collections.Generic;
using YtMusic.Core.Models;

namespace YtMusic.Core.Abstractions;

/// <summary>Audial's own playlists, saved on this PC. Every change is saved at once and raises <see cref="Changed"/>.</summary>
public interface ILocalPlaylists
{
	IReadOnlyList<LocalPlaylist> All { get; }

	event EventHandler? Changed;

	LocalPlaylist? Get(string id);

	LocalPlaylist Create(string title, IEnumerable<Track>? tracks = null);

	void Rename(string id, string title);

	void Delete(string id);

	/// <summary>Adds the tracks that are not in the playlist yet; returns how many were added.</summary>
	int Add(string id, IEnumerable<Track> tracks);

	void Remove(string id, string trackId);

	/// <summary>Puts the playlist's tracks in this order (ids missing from the list keep their place at the end).</summary>
	void Reorder(string id, IReadOnlyList<string> trackIds);

	/// <summary>A playlist that follows one on Spotify or YouTube (see <see cref="PlaylistLink"/>).</summary>
	LocalPlaylist CreateLinked(string title, IEnumerable<Track> tracks, PlaylistLink link);

	/// <summary>What a sync found: the followed playlist's songs, in its order, and the link's new state.</summary>
	void ApplySync(string id, IEnumerable<Track> tracks, PlaylistLink link);

	/// <summary>Stops following the source: the playlist stays as it is, as an ordinary Audial playlist.</summary>
	void Unlink(string id);
}
