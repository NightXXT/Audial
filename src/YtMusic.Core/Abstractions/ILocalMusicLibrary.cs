using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using YtMusic.Core.Models;

namespace YtMusic.Core.Abstractions;

/// <summary>
/// "Músicas do PC": the audio files in folders the person picked, read from their tags and watched for changes.
/// Everything stays on this computer.
/// </summary>
public interface ILocalMusicLibrary
{
	IReadOnlyList<string> Folders { get; }

	/// <summary>True while the person has picked no folder and the system's Music folder is listed in its place.</summary>
	bool UsesDefaultFolders => false;

	/// <summary>Every track found, sorted by artist, album and track number.</summary>
	IReadOnlyList<Track> Tracks { get; }

	bool IsScanning { get; }

	/// <summary>Raised (on any thread) when the folders, the tracks or the scanning state change.</summary>
	event EventHandler? Changed;

	void AddFolder(string path);

	void RemoveFolder(string path);

	Task RescanAsync();

	/// <summary>Tracks whose title, artist or album contain every word of the query (accents and case ignored).</summary>
	IReadOnlyList<Track> Search(string query, int max);

	/// <summary>The file of a local track, or null when it is not (or no longer) in the library.</summary>
	string? PathOf(string trackId);
}
