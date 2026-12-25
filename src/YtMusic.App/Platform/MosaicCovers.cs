using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using YtMusic.Core.Models;
using YtMusic.Services;

namespace YtMusic.App.Platform;

/// <summary>
/// The cover of a mix or playlist: a 2x2 mosaic of the album covers of its first songs, saved once in the data folder
/// (covers\&lt;hash&gt;.png). Only real album art goes in: video frames and the catalogue's playlist covers carry other
/// people's photos and text.
/// </summary>
internal static class MosaicCovers
{
	private const int Tile = 256;

	private const int Side = Tile * 2;

	private const int MaxFiles = 300;

	// how far down the list to look for four different albums
	private const int LookAhead = 60;

	private static readonly HttpClient Http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
	{
		Timeout = TimeSpan.FromSeconds(15),
		MaxResponseContentBufferSize = 4 * 1024 * 1024
	};

	// two mosaics made at a time
	private static readonly SemaphoreSlim Gate = new SemaphoreSlim(2, 2);

	private static readonly ConcurrentDictionary<string, Task<string?>> Pending = new ConcurrentDictionary<string, Task<string?>>(StringComparer.OrdinalIgnoreCase);

	public static string Folder => Path.Combine(AppPaths.DataDirectory, "covers");

	/// <summary>True for a file: URI that points inside the covers folder (the only local files a cover may show).</summary>
	public static bool IsCacheFile(Uri uri)
	{
		if (!uri.IsFile || uri.IsUnc)
		{
			return false;
		}
		try
		{
			string folder = Path.GetFullPath(Folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
			string path = Path.GetFullPath(uri.LocalPath);
			return path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
				&& path.IndexOf(Path.DirectorySeparatorChar, folder.Length) < 0
				&& path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			return false;
		}
	}

	/// <summary>Up to four album covers of different albums, from the first songs, already at tile size.</summary>
	public static IReadOnlyList<string> Pick(IEnumerable<Track>? tracks)
	{
		List<string> urls = new List<string>(4);
		if (tracks == null)
		{
			return urls;
		}
		HashSet<string> albums = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (Track track in tracks.Take(LookAhead))
		{
			string? url = track.ArtworkUrl;
			if (track.IsDemo || !ArtworkHosts.IsAllowed(url) || ArtworkHosts.IsVideoFrame(url))
			{
				continue;
			}
			string sized = Sized(url!);
			string album = string.IsNullOrWhiteSpace(track.Album) ? sized : track.Artist + "\n" + track.Album;
			if (!albums.Add(album) || urls.Contains(sized))
			{
				continue;
			}
			urls.Add(sized);
			if (urls.Count == 4)
			{
				break;
			}
		}
		return urls;
	}

	/// <summary>
	/// What to show right now: the mosaic when it is already saved, the one cover when there are fewer than four,
	/// null when the mosaic still has to be made (or there is no cover at all).
	/// </summary>
	public static string? Ready(string listId, IReadOnlyList<string> urls)
	{
		if (urls.Count == 0)
		{
			return null;
		}
		if (urls.Count < 4)
		{
			return urls[0];
		}
		string path = PathFor(listId, urls);
		return File.Exists(path) ? new Uri(path).AbsoluteUri : null;
	}

	/// <summary>The cover to show once it is ready (see <see cref="Ready"/>); null when none could be made. Never throws.</summary>
	public static Task<string?> GetAsync(string listId, IReadOnlyList<string> urls)
	{
		string? ready = Ready(listId, urls);
		if (ready != null || urls.Count == 0)
		{
			return Task.FromResult(ready);
		}
		string path = PathFor(listId, urls);
		string[] copy = urls.ToArray();
		return Pending.GetOrAdd(path, _ => BuildAsync(path, copy));
	}

	private static async Task<string?> BuildAsync(string path, string[] urls)
	{
		await Gate.WaitAsync().ConfigureAwait(false);
		try
		{
			if (File.Exists(path))
			{
				return new Uri(path).AbsoluteUri;
			}
			byte[][] files = await Task.WhenAll(urls.Select(u => Http.GetByteArrayAsync(u))).ConfigureAwait(false);
			byte[] canvas = new byte[Side * Side * 4];
			for (int i = 0; i < 4; i++)
			{
				byte[] tile = await TileAsync(files[i]).ConfigureAwait(false);
				int ox = (i % 2) * Tile;
				int oy = (i / 2) * Tile;
				for (int y = 0; y < Tile; y++)
				{
					System.Buffer.BlockCopy(tile, y * Tile * 4, canvas, ((oy + y) * Side + ox) * 4, Tile * 4);
				}
			}
			byte[] png = await EncodeAsync(canvas).ConfigureAwait(false);
			Directory.CreateDirectory(Folder);
			string temp = path + ".tmp";
			await File.WriteAllBytesAsync(temp, png).ConfigureAwait(false);
			File.Move(temp, path, overwrite: true);
			Trim();
			return new Uri(path).AbsoluteUri;
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("Mosaic failed: " + ex.GetType().Name);
			return null;
		}
		finally
		{
			Gate.Release();
			Pending.TryRemove(path, out _);
		}
	}

	/// <summary>One cover cut to a square in the middle and scaled to a tile, as BGRA pixels.</summary>
	private static async Task<byte[]> TileAsync(byte[] file)
	{
		using IRandomAccessStream stream = new MemoryStream(file, writable: false).AsRandomAccessStream();
		BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);
		uint w = Math.Max(1u, decoder.PixelWidth);
		uint h = Math.Max(1u, decoder.PixelHeight);
		double scale = Math.Max((double)Tile / w, (double)Tile / h);
		uint sw = Math.Max((uint)Tile, (uint)Math.Ceiling(w * scale));
		uint sh = Math.Max((uint)Tile, (uint)Math.Ceiling(h * scale));
		BitmapTransform transform = new BitmapTransform
		{
			ScaledWidth = sw,
			ScaledHeight = sh,
			InterpolationMode = BitmapInterpolationMode.Fant,
			Bounds = new BitmapBounds { X = (sw - Tile) / 2, Y = (sh - Tile) / 2, Width = Tile, Height = Tile }
		};
		PixelDataProvider pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
		byte[] data = pixels.DetachPixelData();
		if (data.Length < Tile * Tile * 4)
		{
			throw new InvalidDataException("tile");
		}
		return data;
	}

	private static async Task<byte[]> EncodeAsync(byte[] canvas)
	{
		using InMemoryRandomAccessStream output = new InMemoryRandomAccessStream();
		BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
		encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, Side, Side, 96, 96, canvas);
		await encoder.FlushAsync();
		byte[] png = new byte[output.Size];
		output.Seek(0);
		using Stream reader = output.AsStreamForRead();
		reader.ReadExactly(png);
		return png;
	}

	/// <summary>Google's image servers scale on request: a tile only needs 256 px.</summary>
	private static string Sized(string url)
	{
		Uri uri = new Uri(url);
		string host = uri.IdnHost.ToLowerInvariant();
		if (!host.EndsWith(".googleusercontent.com", StringComparison.Ordinal) && !host.EndsWith(".ggpht.com", StringComparison.Ordinal))
		{
			return url;
		}
		string bare = url.Split('?', '#')[0];
		int eq = bare.LastIndexOf('=');
		int slash = bare.LastIndexOf('/');
		if (eq > slash)
		{
			bare = bare.Substring(0, eq);
		}
		return bare + "=w256-h256-l90-rj";
	}

	private sealed record KeptCover(long At, string Cover);

	private static readonly Lazy<Dictionary<string, KeptCover>> Lists = new Lazy<Dictionary<string, KeptCover>>(LoadLists);

	private static string ListsPath => Path.Combine(Folder, "lists.json");

	/// <summary>The cover made for a catalogue list in the last three days (null: none). Making it again means opening the
	/// list, and the home has fifteen of them.</summary>
	public static string? Kept(string listId)
	{
		lock (Lists)
		{
			return Lists.Value.TryGetValue(listId, out KeptCover? kept) && Fresh(kept)
				&& (!kept.Cover.StartsWith("file:", StringComparison.Ordinal) || File.Exists(new Uri(kept.Cover).LocalPath)) ? kept.Cover : null;
		}
	}

	public static void Keep(string listId, string cover)
	{
		lock (Lists)
		{
			foreach (string old in Lists.Value.Where((KeyValuePair<string, KeptCover> x) => !Fresh(x.Value)).Select((KeyValuePair<string, KeptCover> x) => x.Key).ToArray())
			{
				Lists.Value.Remove(old);
			}
			Lists.Value[listId] = new KeptCover(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), cover);
			try
			{
				Directory.CreateDirectory(Folder);
				File.WriteAllText(ListsPath, JsonSerializer.Serialize(Lists.Value));
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
			}
		}
	}

	private static bool Fresh(KeptCover kept)
	{
		return Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - kept.At) < TimeSpan.FromDays(3).TotalSeconds;
	}

	private static Dictionary<string, KeptCover> LoadLists()
	{
		try
		{
			if (File.Exists(ListsPath))
			{
				return JsonSerializer.Deserialize<Dictionary<string, KeptCover>>(File.ReadAllText(ListsPath)) ?? new Dictionary<string, KeptCover>();
			}
		}
		catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
		{
		}
		return new Dictionary<string, KeptCover>();
	}

	private static string PathFor(string listId, IReadOnlyList<string> urls)
	{
		string key = listId + "\n" + string.Join("\n", urls);
		string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)), 0, 12).ToLowerInvariant();
		return Path.Combine(Folder, hash + ".png");
	}

	/// <summary>Keeps the folder small: the oldest mosaics go first.</summary>
	private static void Trim()
	{
		try
		{
			FileInfo[] files = new DirectoryInfo(Folder).GetFiles("*.png");
			if (files.Length <= MaxFiles)
			{
				return;
			}
			foreach (FileInfo file in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length - MaxFiles))
			{
				file.Delete();
			}
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
	}
}
