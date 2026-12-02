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
}
