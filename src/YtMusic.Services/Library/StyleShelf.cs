using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Models;

namespace YtMusic.Services.Library;

/// <summary>What the catalog has for a style: its official playlists and its albums.</summary>
public sealed record StylePage(IReadOnlyList<PlaylistSummary> Playlists, IReadOnlyList<PlaylistSummary> Albums)
{
	public static readonly StylePage None = new StylePage(Array.Empty<PlaylistSummary>(), Array.Empty<PlaylistSummary>());
}

/// <summary>
/// The pages the home is made of (one per style the person picked, or the new albums), kept on disk for a day: going
/// back to the home, or opening the app again, asks nothing. An older page is shown at once while the new one comes.
/// </summary>
public sealed class StyleShelf
{
	private sealed record Kept(long At, StylePage Page);

	private const string NewAlbums = "novos";

	private readonly string _path = Path.Combine(AppPaths.DataDirectory, "home-styles.json");

	private readonly YouTubeMusicLibraryProvider _music;

	private readonly ConcurrentDictionary<string, Kept> _pages = new ConcurrentDictionary<string, Kept>();

	private readonly SemaphoreSlim _one = new SemaphoreSlim(1, 1);

	public StyleShelf(YouTubeMusicLibraryProvider music)
	{
		_music = music;
		try
		{
			if (File.Exists(_path))
			{
				_pages = new ConcurrentDictionary<string, Kept>(JsonSerializer.Deserialize<Dictionary<string, Kept>>(File.ReadAllText(_path)) ?? new Dictionary<string, Kept>());
			}
		}
		catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
		{
		}
	}

	/// <param name="id">the style's id in the app</param>
	/// <param name="names">what the catalog may call it</param>
	public Task<StylePage> GetAsync(string id, IReadOnlyList<string> names, CancellationToken ct)
	{
		return GetAsync(id, (CancellationToken c) => _music.GetStyleAsync(names, c), ct);
	}

	public async Task<IReadOnlyList<PlaylistSummary>> GetNewAlbumsAsync(CancellationToken ct)
	{
		return (await GetAsync(NewAlbums, _music.GetNewAlbumsAsync, ct)).Albums;
	}

	private async Task<StylePage> GetAsync(string id, Func<CancellationToken, Task<StylePage?>> load, CancellationToken ct)
	{
		if (!_pages.TryGetValue(id, out Kept? kept))
		{
			return await LoadAsync(id, load, ct);
		}
		if (Old(kept))
		{
			_ = RefreshAsync(id, load);
		}
		return kept.Page;
	}

	private static bool Old(Kept kept)
	{
		return Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - kept.At) > TimeSpan.FromDays(1).TotalSeconds;
	}

	private async Task RefreshAsync(string id, Func<CancellationToken, Task<StylePage?>> load)
	{
		try
		{
			await LoadAsync(id, load, CancellationToken.None);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			// the older page stays until the next time
		}
	}

	private async Task<StylePage> LoadAsync(string id, Func<CancellationToken, Task<StylePage?>> load, CancellationToken ct)
	{
		await _one.WaitAsync(ct);
		try
		{
			if (_pages.TryGetValue(id, out Kept? kept) && !Old(kept))
			{
				return kept.Page; // it came while waiting
			}
			StylePage? page = await load(ct);
			if (page == null)
			{
				return kept?.Page ?? StylePage.None;
			}
			_pages[id] = new Kept(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), page);
			Save();
			return page;
		}
		finally
		{
			_one.Release();
		}
	}

	private void Save()
	{
		try
		{
			File.WriteAllText(_path, JsonSerializer.Serialize(new Dictionary<string, Kept>(_pages)));
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
	}
}
