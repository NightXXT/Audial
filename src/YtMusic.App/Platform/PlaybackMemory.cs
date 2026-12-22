using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Services;

namespace YtMusic.App.Platform;

/// <summary>
/// Remembers the queue, the current track and where it stopped (last-played.json in the data folder), so reopening the
/// app shows the last song in the player bar, ready to continue with Play. Demo songs and room playback are not saved.
/// </summary>
public sealed class PlaybackMemory : IDisposable
{
	private const int MaxTracks = 500;

	private static readonly TimeSpan PositionEvery = TimeSpan.FromSeconds(15.0);

	/// <param name="Suggested">Ids of the tracks the app added by itself (null in files from before 1.0.31).</param>
	private sealed record Saved(List<Track> Tracks, int Index, double Position, List<string>? Suggested = null);

	private readonly PlaybackCoordinator _playback;

	private readonly Timer _timer;

	private readonly object _gate = new object();

	private bool _restored;

	/// <summary>Where the restored track stopped, kept while it has not been played yet (the player reports 0 then).</summary>
	private double _idlePosition;

	private static string FilePath => Path.Combine(AppPaths.DataDirectory, "last-played.json");

	public PlaybackMemory(PlaybackCoordinator playback)
	{
		_playback = playback;
		_playback.CurrentTrackChanged += OnChanged;
		_playback.Queue.Changed += OnChanged;
		_playback.Player.StateChanged += OnStateChanged;
		// a crash or a power cut loses at most these seconds of position
		_timer = new Timer(delegate
		{
			if (_playback.Player.State == PlayerState.Playing)
			{
				Save();
			}
		}, null, PositionEvery, PositionEvery);
	}

	/// <summary>Puts the last session back once, at startup, if nothing is playing yet.</summary>
	public void Restore()
	{
		if (_restored)
		{
			return;
		}
		try
		{
			if (!File.Exists(FilePath))
			{
				return;
			}
			Saved? saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath));
			List<Track>? tracks = saved?.Tracks?.Where(t => t != null && !string.IsNullOrEmpty(t.Id) && !t.IsDemo).ToList();
			if (saved == null || tracks == null || tracks.Count == 0)
			{
				return;
			}
			double position = double.IsFinite(saved.Position) ? Math.Max(0.0, saved.Position) : 0.0;
			_playback.RestoreQueue(tracks, saved.Index, TimeSpan.FromSeconds(position), saved.Suggested);
			_idlePosition = position;
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is NotSupportedException)
		{
		}
		finally
		{
			// only now: the restore itself raises change events that would save position 0 over the file
			_restored = true;
		}
	}

	private void OnChanged(object? sender, EventArgs e)
	{
		Save();
	}

	private void OnStateChanged(object? sender, PlayerState state)
	{
		if (state == PlayerState.Playing)
		{
			_idlePosition = 0.0;
		}
		else if (state == PlayerState.Paused)
		{
			Save();
		}
	}

	public void Save()
	{
		// nothing to remember before the restore ran (it would overwrite the file with an empty queue), in a room
		// (the host's queue is not this person's) or in the demo
		if (!_restored || _playback.RemotePlay != null)
		{
			return;
		}
		IReadOnlyList<Track> items = _playback.Queue.Items;
		int index = _playback.Queue.CurrentIndex;
		if (items.Count == 0 || index < 0 || items.Any(t => t.IsDemo))
		{
			return;
		}
		// long queues keep the part around the current track
		int start = Math.Max(0, Math.Min(index - MaxTracks / 2, items.Count - MaxTracks));
		List<Track> tracks = items.Skip(start).Take(MaxTracks).ToList();
		PlayerState state = _playback.Player.State;
		double position = state == PlayerState.Playing || state == PlayerState.Paused ? _playback.Player.Position.TotalSeconds : _idlePosition;
		Saved saved = new Saved(tracks, index - start, position, tracks.Where(t => _playback.IsSuggested(t.Id)).Select(t => t.Id).Distinct().ToList());
		lock (_gate)
		{
			try
			{
				string temp = FilePath + ".tmp";
				File.WriteAllText(temp, JsonSerializer.Serialize(saved));
				File.Move(temp, FilePath, overwrite: true);
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
			}
		}
	}

	public void Dispose()
	{
		_timer.Dispose();
		Save();
		_playback.CurrentTrackChanged -= OnChanged;
		_playback.Queue.Changed -= OnChanged;
		_playback.Player.StateChanged -= OnStateChanged;
	}
}
