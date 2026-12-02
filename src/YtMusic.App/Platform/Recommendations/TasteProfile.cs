using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Services;

namespace YtMusic.App.Platform.Recommendations;

/// <summary>What one track taught: how often it was played to the end, skipped, and when it was last heard.</summary>
internal sealed class TrackTaste
{
	public Track Track { get; set; } = null!;

	public int Completed { get; set; }

	public int Partial { get; set; }

	public int Skipped { get; set; }

	public DateTimeOffset LastPlayed { get; set; }
}

/// <summary>
/// The local taste profile: learned on this PC only from how the songs are listened to (skips before 30 s, songs
/// played to the end and again) and from what is saved in the Audial playlists. Saved in taste-profile.json and
/// never sent anywhere.
/// </summary>
internal sealed class TasteProfile
{
	private const int MaxTracks = 3000;

	private readonly string _path = Path.Combine(AppPaths.DataDirectory, "taste-profile.json");

	private readonly object _gate = new object();

	private Dictionary<string, TrackTaste> _tracks = new Dictionary<string, TrackTaste>();

	private readonly PlaybackCoordinator _playback;

	private string? _currentId;

	private Track? _currentTrack;

	private TimeSpan _lastPosition;

	private bool _ended;

	public event EventHandler? Changed;

	public TasteProfile(PlaybackCoordinator playback)
	{
		_playback = playback;
		try
		{
			if (File.Exists(_path))
			{
				List<TrackTaste>? saved = JsonSerializer.Deserialize<List<TrackTaste>>(File.ReadAllText(_path));
				if (saved != null)
				{
					_tracks = saved.Where(t => t.Track != null).GroupBy(t => t.Track.Id).ToDictionary(g => g.Key, g => g.First());
				}
			}
		}
		catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
		{
		}
		_playback.CurrentTrackChanged += OnTrackChanged;
		_playback.Player.PositionChanged += OnPosition;
		_playback.Player.TrackEnded += OnEnded;
		if (_playback.Player is IGaplessPlayer gapless)
		{
			gapless.AdvancedToUpcoming += delegate
			{
				// the Automix moved on: the old track was heard to its end
				lock (_gate)
				{
					_ended = true;
				}
				OnTrackChanged(null, EventArgs.Empty);
			};
		}
	}

	public IReadOnlyList<TrackTaste> Snapshot()
	{
		lock (_gate)
		{
			return _tracks.Values.ToArray();
		}
	}

	public TrackTaste? Get(string id)
	{
		lock (_gate)
		{
			return _tracks.TryGetValue(id, out TrackTaste? t) ? t : null;
		}
	}

	public bool Knows(string id)
	{
		lock (_gate)
		{
			return _tracks.ContainsKey(id);
		}
	}

	/// <summary>Forgets everything learned.</summary>
	public void Clear()
	{
		lock (_gate)
		{
			_tracks.Clear();
			_currentId = null;
			_currentTrack = null;
		}
		try
		{
			File.Delete(_path);
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
		Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>A song was skipped (changed before 30 s): the suggestions react to it right away.</summary>
	public event EventHandler<Track>? SkippedTrack;

	private void OnPosition(object? sender, EventArgs e)
	{
		TimeSpan position = _playback.Player.Position;
		lock (_gate)
		{
			if (_currentId != null && _playback.CurrentTrack?.Id == _currentId && position > _lastPosition)
			{
				_lastPosition = position;
			}
		}
	}

	private void OnEnded(object? sender, EventArgs e)
	{
		lock (_gate)
		{
			_ended = true;
		}
	}

	private void OnTrackChanged(object? sender, EventArgs e)
	{
		Track? now = _playback.CurrentTrack;
		Track? finished;
		TimeSpan heard;
		bool ended;
		lock (_gate)
		{
			if (now?.Id == _currentId)
			{
				if ((object?)now != null)
				{
					_currentTrack = now;
				}
				return;
			}
			finished = _currentTrack;
			heard = _lastPosition;
			ended = _ended;
			_currentId = now?.Id;
			_currentTrack = now;
			_lastPosition = TimeSpan.Zero;
			_ended = false;
		}
		if ((object?)finished != null && !finished.IsDemo)
		{
			Learn(finished, heard, ended);
		}
	}

	private void Learn(Track track, TimeSpan heard, bool ended)
	{
		// a music video swapped for its audio version, or a track changed before it started: nothing to learn
		if (!ended && heard < TimeSpan.FromSeconds(2.0))
		{
			return;
		}
		double length = track.Duration?.TotalSeconds ?? 0;
		// a song the Audial put in the queue by itself ("Continuar tocando", the smart shuffle) only teaches when it is
		// skipped: played through, it says nothing about the person, who didn't choose it. Counting it made every profile
		// drift toward whatever the suggestions brought (1.0.4). Songs the person picks, or comes back to, still count.
		if (_playback.IsSuggested(track.Id) && heard >= TimeSpan.FromSeconds(30.0))
		{
			App.Diagnose($"Taste: {track.Id} sugerida, ouvida {heard.TotalSeconds:0}s, não conta");
			return;
		}
		bool skipped = false;
		lock (_gate)
		{
			if (!_tracks.TryGetValue(track.Id, out TrackTaste? taste))
			{
				taste = new TrackTaste();
				_tracks[track.Id] = taste;
			}
			taste.Track = track;
			taste.LastPlayed = DateTimeOffset.Now;
			if (ended || (length > 0 && heard.TotalSeconds >= length * 0.8))
			{
				taste.Completed++;
			}
			else if (heard < TimeSpan.FromSeconds(30.0))
			{
				taste.Skipped++;
				skipped = true;
			}
			else
			{
				taste.Partial++;
			}
			if (_tracks.Count > MaxTracks)
			{
				foreach (string old in _tracks.Values.OrderBy(t => t.LastPlayed).Take(_tracks.Count - MaxTracks).Select(t => t.Track.Id).ToArray())
				{
					_tracks.Remove(old);
				}
			}
		}
		App.Diagnose($"Taste: {track.Id} ouvida {heard.TotalSeconds:0}s de {length:0}s{(ended ? " (até o fim)" : "")}");
		Save();
		Changed?.Invoke(this, EventArgs.Empty);
		if (skipped)
		{
			SkippedTrack?.Invoke(this, track);
		}
	}

	private void Save()
	{
		try
		{
			string json;
			lock (_gate)
			{
				json = JsonSerializer.Serialize(_tracks.Values.ToList());
			}
			Directory.CreateDirectory(AppPaths.DataDirectory);
			File.WriteAllText(_path, json);
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
	}
}
