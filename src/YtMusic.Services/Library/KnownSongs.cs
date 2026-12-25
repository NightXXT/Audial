using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Models;

namespace YtMusic.Services.Library;

/// <summary>
/// What was already found about each video, kept on disk: the album cover of its song and, for a music video, the
/// audio version of it. Finding one costs a search (<see cref="SearchTurns"/>), so it is asked once.
/// </summary>
public sealed class KnownSongs
{
	/// <param name="Cover">The square album cover; null when nothing was found.</param>
	/// <param name="Song">The audio version of a music video; null for a song, or when none matches.</param>
	/// <param name="Explicit">Which version was preferred when it was found ("Mostrar versões explícitas").</param>
	public sealed record Entry(long At, string? Cover, Track? Song, bool Explicit);

	private const int Most = 4000;

	private static readonly TimeSpan FoundLasts = TimeSpan.FromDays(120);

	/// <summary>Nothing matched: the song may come out later.</summary>
	private static readonly TimeSpan NothingLasts = TimeSpan.FromDays(20);

	private readonly object _gate = new object();

	private readonly string _path;

	private readonly Lazy<Dictionary<string, Entry>> _items;

	private bool _saving;

	public KnownSongs(string path)
	{
		_path = path;
		_items = new Lazy<Dictionary<string, Entry>>(Load);
	}

	private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

	public bool TryGet(string videoId, out Entry entry)
	{
		lock (_gate)
		{
			return _items.Value.TryGetValue(videoId, out entry!)
				&& Now - entry.At < (entry.Cover == null ? NothingLasts : FoundLasts).TotalSeconds
				&& (entry.Song == null || entry.Explicit == ExplicitVersions.Prefer());
		}
	}

	public Entry Keep(string videoId, string? cover, Track? song)
	{
		Entry entry = new Entry(Now, cover, song, ExplicitVersions.Prefer());
		lock (_gate)
		{
			Dictionary<string, Entry> items = _items.Value;
			items[videoId] = entry;
			if (items.Count > Most)
			{
				foreach (string old in items.OrderBy((KeyValuePair<string, Entry> x) => x.Value.At).Take(Most / 8).Select((KeyValuePair<string, Entry> x) => x.Key).ToArray())
				{
					items.Remove(old);
				}
			}
			if (!_saving)
			{
				_saving = true;
				_ = SaveSoonAsync();
			}
		}
		return entry;
	}

	/// <summary>Several found in a row are written once.</summary>
	private async Task SaveSoonAsync()
	{
		await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
		string json;
		lock (_gate)
		{
			_saving = false;
			json = JsonSerializer.Serialize(_items.Value);
		}
		try
		{
			string temp = _path + ".tmp";
			await File.WriteAllTextAsync(temp, json, CancellationToken.None).ConfigureAwait(false);
			File.Move(temp, _path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
	}

	private Dictionary<string, Entry> Load()
	{
		try
		{
			if (File.Exists(_path))
			{
				return JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(_path)) ?? new Dictionary<string, Entry>();
			}
		}
		catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
		{
		}
		return new Dictionary<string, Entry>();
	}
}
