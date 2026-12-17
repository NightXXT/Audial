using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Services.Import;
using YtMusic.Services.Library;

namespace YtMusic.App.Platform;

/// <summary>
/// Playlists that follow one on Spotify or YouTube: "Trazer playlist" makes them, and they are brought up to date
/// at startup and every few hours (songs added there show up here, the ones taken out leave). One read at a time,
/// so a sync never runs over another or over the person bringing a new playlist.
/// </summary>
public static class PlaylistFollowService
{
	/// <summary>How old a sync can be before the background pass reads the source again.</summary>
	private static readonly TimeSpan Fresh = TimeSpan.FromHours(6);

	private static readonly SemaphoreSlim One = new SemaphoreSlim(1, 1);

	private static int _started;

	private static PlaylistFollower Follower()
	{
		YouTubeMusicLibraryProvider music = App.GetService<YouTubeMusicLibraryProvider>();
		PlaylistImporter importer = new PlaylistImporter(async (string q, CancellationToken ct) => (await music.SearchAsync(q, SearchKind.Tracks, ct)).Tracks, music.GetTrackAsync);
		return new PlaylistFollower(importer, music.GetPlaylistAsync, music.GetPlaylistTracksAsync);
	}

	/// <summary>
	/// Brings a playlist from its link. When this PC already follows it, that playlist is brought up to date and
	/// returned instead of making a second copy. Null when the link can't be read (private, deleted, offline).
	/// </summary>
	public static async Task<LocalPlaylist?> FollowAsync(PlaylistLinkInfo source, IProgress<ImportProgress>? progress, CancellationToken ct)
	{
		ILocalPlaylists store = App.GetService<ILocalPlaylists>();
		LocalPlaylist? existing = store.All.FirstOrDefault((LocalPlaylist p) => p.Link != null && p.Link.Kind == source.Kind && p.Link.SourceId == source.Id);
		if ((object?)existing != null)
		{
			return await SyncAsync(existing, retryMissing: true, progress, ct) ? store.Get(existing.Id) : existing;
		}
		await One.WaitAsync(ct);
		try
		{
			FollowResult? result = await Follower().ReadAsync(source, null, Array.Empty<Track>(), retryMissing: false, progress, ct);
			if (result == null)
			{
				return null;
			}
			App.Diagnose($"Playlist follow: {source.Kind} {result.Tracks.Count} songs, {result.Link.Missing} missing, source total {result.Link.SourceTotal}");
			return store.CreateLinked(result.Title, result.Tracks, result.Link);
		}
		finally
		{
			One.Release();
		}
	}

	/// <summary>Reads the source again and puts its songs in the playlist. False when the source couldn't be read.</summary>
	public static async Task<bool> SyncAsync(LocalPlaylist playlist, bool retryMissing, IProgress<ImportProgress>? progress, CancellationToken ct)
	{
		PlaylistLink? link = playlist.Link;
		if (link == null)
		{
			return false;
		}
		await One.WaitAsync(ct);
		try
		{
			ILocalPlaylists store = App.GetService<ILocalPlaylists>();
			LocalPlaylist current = store.Get(playlist.Id) ?? playlist;
			if (current.Link == null)
			{
				return false; // stopped following while waiting
			}
			FollowResult? result = await Follower().ReadAsync(new PlaylistLinkInfo(link.Kind, link.SourceId, link.Url), current.Link, current.Tracks, retryMissing, progress, ct);
			if (result == null)
			{
				App.Diagnose($"Playlist sync: {link.Kind} could not be read");
				return false;
			}
			store.ApplySync(current.Id, result.Tracks, result.Link);
			App.Diagnose($"Playlist sync: {link.Kind} {current.Tracks.Count} -> {result.Tracks.Count} songs, {result.Link.Missing} missing");
			return true;
		}
		finally
		{
			One.Release();
		}
	}

	/// <summary>Starts the background passes: one shortly after startup, then every hour for the ones gone stale.</summary>
	public static void Start()
	{
		if (Interlocked.Exchange(ref _started, 1) == 1)
		{
			return;
		}
		_ = Task.Run(async () =>
		{
			await Task.Delay(TimeSpan.FromSeconds(30));
			while (true)
			{
				try
				{
					await SyncStaleAsync(CancellationToken.None);
				}
				catch (Exception ex) when (!(ex is OutOfMemoryException))
				{
					App.Diagnose("Playlist sync pass failed: " + ex.GetType().Name);
				}
				await Task.Delay(TimeSpan.FromHours(1));
			}
		});
	}

	private static async Task SyncStaleAsync(CancellationToken ct)
	{
		ILocalPlaylists store = App.GetService<ILocalPlaylists>();
		IEnumerable<LocalPlaylist> stale = store.All.Where((LocalPlaylist p) => p.Link != null && (p.Link.LastSync == null || DateTimeOffset.Now - p.Link.LastSync.Value >= Fresh));
		foreach (LocalPlaylist playlist in stale.ToArray())
		{
			await SyncAsync(playlist, retryMissing: false, null, ct);
		}
	}
}
