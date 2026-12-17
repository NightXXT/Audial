using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Localization;

namespace YtMusic.Services.Settings;

/// <summary>
/// Audial's playlists, in playlists.json next to the settings. Written whole on every change, through a
/// temporary file, so a crash mid-save never leaves half a file behind.
/// </summary>
public sealed class LocalPlaylistStore : ILocalPlaylists
{
	private sealed record Stored(string Id, string Title, List<Track> Tracks, DateTimeOffset Created, DateTimeOffset Updated, PlaylistLink? Link = null);

	private const int MaxTitle = 80;

	private readonly object _gate = new object();

	private readonly string _path;

	private List<LocalPlaylist> _items = new List<LocalPlaylist>();

	public event EventHandler? Changed;

	public IReadOnlyList<LocalPlaylist> All
	{
		get
		{
			lock (_gate)
			{
				return _items.ToArray();
			}
		}
	}

	public LocalPlaylistStore()
		: this(Path.Combine(AppPaths.DataDirectory, "playlists.json"))
	{
	}

	public LocalPlaylistStore(string path)
	{
		_path = path;
		try
		{
			if (File.Exists(_path))
			{
				List<Stored> stored = JsonSerializer.Deserialize<List<Stored>>(File.ReadAllText(_path)) ?? new List<Stored>();
				_items = (from x in stored
					where !string.IsNullOrWhiteSpace(x.Id)
					select new LocalPlaylist(x.Id, CleanTitle(x.Title), (x.Tracks ?? new List<Track>()).Where((Track t) => (object)t != null && !string.IsNullOrWhiteSpace(t.Id)).DistinctBy((Track t) => t.Id).ToArray(), x.Created, x.Updated, x.Link)).ToList();
			}
		}
		catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException || ex is NotSupportedException)
		{
			// A damaged file is kept aside instead of being overwritten by the next save.
			try
			{
				File.Copy(_path, _path + ".danificado", overwrite: true);
			}
			catch (Exception ex2) when (ex2 is IOException || ex2 is UnauthorizedAccessException)
			{
			}
		}
	}

	public LocalPlaylist? Get(string id)
	{
		lock (_gate)
		{
			return _items.FirstOrDefault((LocalPlaylist x) => x.Id == id);
		}
	}

	public LocalPlaylist Create(string title, IEnumerable<Track>? tracks = null)
	{
		DateTimeOffset now = DateTimeOffset.Now;
		Track[] list = (tracks ?? System.Array.Empty<Track>()).Where((Track t) => !t.IsDemo).DistinctBy((Track t) => t.Id).ToArray();
		LocalPlaylist playlist = new LocalPlaylist(Guid.NewGuid().ToString("N"), CleanTitle(title), list, now, now);
		lock (_gate)
		{
			_items.Insert(0, playlist);
		}
		Save();
		return playlist;
	}

	public void Rename(string id, string title)
	{
		Update(id, (LocalPlaylist p) => p with { Title = CleanTitle(title) });
	}

	public void Delete(string id)
	{
		bool removed;
		lock (_gate)
		{
			removed = _items.RemoveAll((LocalPlaylist x) => x.Id == id) > 0;
		}
		if (removed)
		{
			Save();
		}
	}

	public int Add(string id, IEnumerable<Track> tracks)
	{
		int added = 0;
		Update(id, delegate(LocalPlaylist p)
		{
			HashSet<string> have = p.Tracks.Select((Track t) => t.Id).ToHashSet();
			Track[] fresh = tracks.Where((Track t) => (object)t != null && !t.IsDemo && have.Add(t.Id)).ToArray();
			added = fresh.Length;
			return (added == 0) ? p : (p with { Tracks = p.Tracks.Concat(fresh).ToArray() });
		});
		return added;
	}

	public void Remove(string id, string trackId)
	{
		Update(id, (LocalPlaylist p) => p with { Tracks = p.Tracks.Where((Track t) => t.Id != trackId).ToArray() });
	}

	public void Reorder(string id, IReadOnlyList<string> trackIds)
	{
		Update(id, delegate(LocalPlaylist p)
		{
			Dictionary<string, int> rank = new Dictionary<string, int>();
			for (int i = 0; i < trackIds.Count; i++)
			{
				rank.TryAdd(trackIds[i], i);
			}
			return p with { Tracks = p.Tracks.Select((Track t, int i) => (t, i)).OrderBy(((Track t, int i) x) => rank.TryGetValue(x.t.Id, out int r) ? r : (trackIds.Count + x.i)).Select(((Track t, int i) x) => x.t).ToArray() };
		});
	}

	public LocalPlaylist CreateLinked(string title, IEnumerable<Track> tracks, PlaylistLink link)
	{
		DateTimeOffset now = DateTimeOffset.Now;
		LocalPlaylist playlist = new LocalPlaylist(Guid.NewGuid().ToString("N"), CleanTitle(title), Clean(tracks), now, now, link);
		lock (_gate)
		{
			_items.Insert(0, playlist);
		}
		Save();
		return playlist;
	}

	public void ApplySync(string id, IEnumerable<Track> tracks, PlaylistLink link)
	{
		Track[] list = Clean(tracks);
		Update(id, (LocalPlaylist p) => p.Link == null ? p : p with { Tracks = list, Link = link });
	}

	public void Unlink(string id)
	{
		Update(id, (LocalPlaylist p) => p with { Link = null });
	}

	private static Track[] Clean(IEnumerable<Track> tracks)
	{
		return tracks.Where((Track t) => (object)t != null && !t.IsDemo && !string.IsNullOrWhiteSpace(t.Id)).DistinctBy((Track t) => t.Id).ToArray();
	}

	private void Update(string id, Func<LocalPlaylist, LocalPlaylist> change)
	{
		bool changed = false;
		lock (_gate)
		{
			int index = _items.FindIndex((LocalPlaylist x) => x.Id == id);
			if (index >= 0)
			{
				LocalPlaylist before = _items[index];
				LocalPlaylist after = change(before);
				if (after != before)
				{
					_items[index] = after with { Updated = DateTimeOffset.Now };
					changed = true;
				}
			}
		}
		if (changed)
		{
			Save();
		}
	}

	private void Save()
	{
		string json;
		lock (_gate)
		{
			json = JsonSerializer.Serialize(_items.Select((LocalPlaylist p) => new Stored(p.Id, p.Title, p.Tracks.ToList(), p.Created, p.Updated, p.Link)).ToList());
		}
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
			string temp = _path + ".tmp";
			File.WriteAllText(temp, json);
			File.Move(temp, _path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
		Changed?.Invoke(this, EventArgs.Empty);
	}

	private static string CleanTitle(string? title)
	{
		string text = string.Join(' ', (title ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
		if (text.Length == 0)
		{
			text = L.T("Nova playlist");
		}
		return (text.Length > MaxTitle) ? text.Substring(0, MaxTitle) : text;
	}
}
