using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Localization;

namespace YtMusic.Services.Library;

/// <summary>
/// "Músicas do PC": lists the audio files of the folders the person picked, with title, artist, album and cover read
/// from their tags (TagLib#), and follows the folders for new, changed or removed files.
/// The index (local-library.json) and the covers (local-covers\) live in the app's data folder; nothing is sent anywhere.
/// </summary>
public sealed class LocalMusicLibrary : ILocalMusicLibrary, IDisposable
{
	public static readonly string[] Extensions = new string[5] { ".mp3", ".flac", ".m4a", ".ogg", ".wav" };

	private const int MaxFiles = 50000;

	private static string UnknownArtist => L.T("Artista desconhecido");

	private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(2.0);

	private readonly string _indexPath = Path.Combine(AppPaths.DataDirectory, "local-library.json");

	private readonly object _gate = new object();

	private readonly SemaphoreSlim _scanLock = new SemaphoreSlim(1, 1);

	private readonly Dictionary<string, FileSystemWatcher> _watchers = new Dictionary<string, FileSystemWatcher>(StringComparer.OrdinalIgnoreCase);

	private List<string> _folders = new List<string>();

	// by full path
	private Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

	// by track id
	private Dictionary<string, Entry> _byId = new Dictionary<string, Entry>(StringComparer.Ordinal);

	private IReadOnlyList<Track> _tracks = Array.Empty<Track>();

	private Timer? _debounce;

	private bool _scanning;

	private bool _disposed;

	// nothing picked yet: the system's Music folder stands in until the person adds or removes a folder
	private bool _usingDefaults;

	/// <summary>Where the covers taken out of the tags are kept (the UI only shows local images from here).</summary>
	public static string CoversDirectory => Path.Combine(AppPaths.DataDirectory, "local-covers");

	public IReadOnlyList<string> Folders
	{
		get
		{
			lock (_gate)
			{
				return _folders.ToArray();
			}
		}
	}

	public IReadOnlyList<Track> Tracks => _tracks;

	public bool UsesDefaultFolders => _usingDefaults;

	/// <summary>The folders listed while the person has picked none: the Music folder (Windows' "Música", ~/Music on Linux).</summary>
	public static IReadOnlyList<string> DefaultFolders()
	{
		List<string> list = new List<string>();
		try
		{
			string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
			if (!string.IsNullOrEmpty(music) && Directory.Exists(music))
			{
				list.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(music)));
			}
		}
		catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is NotSupportedException || ex is System.Security.SecurityException || ex is PlatformNotSupportedException)
		{
		}
		return list;
	}

	public bool IsScanning => _scanning;

	public event EventHandler? Changed;

	/// <summary>Optional log line writer (AUDIAL_DIAGNOSTICS).</summary>
	public Action<string>? Log { get; set; }

	public LocalMusicLibrary()
	{
		Load();
		Publish();
		foreach (string folder in Folders)
		{
			Watch(folder);
		}
		if (_folders.Count > 0)
		{
			// files may have changed while the app was closed
			_ = RescanAsync();
		}
	}

	public void AddFolder(string path)
	{
		string full;
		try
		{
			full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
		}
		catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is NotSupportedException || ex is System.Security.SecurityException)
		{
			return;
		}
		lock (_gate)
		{
			// a folder already inside a picked one (or containing one) would list the same files twice
			if (_folders.Any(f => IsInside(full, f)))
			{
				return;
			}
			_folders.RemoveAll(f => IsInside(f, full));
			_folders.Add(full);
			_usingDefaults = false;
		}
		Watch(full);
		Save();
		Changed?.Invoke(this, EventArgs.Empty);
		_ = RescanAsync();
	}

	public void RemoveFolder(string path)
	{
		lock (_gate)
		{
			if (_folders.RemoveAll(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase)) == 0)
			{
				return;
			}
			_usingDefaults = false;
			if (_watchers.Remove(path, out FileSystemWatcher? w))
			{
				w.Dispose();
			}
			foreach (string file in _entries.Keys.Where(k => IsInside(k, path)).ToArray())
			{
				_entries.Remove(file);
			}
		}
		Publish();
		Save();
		Changed?.Invoke(this, EventArgs.Empty);
	}

	public string? PathOf(string trackId)
	{
		lock (_gate)
		{
			return _byId.TryGetValue(trackId, out Entry? e) ? e.Path : null;
		}
	}

	public IReadOnlyList<Track> Search(string query, int max)
	{
		string[] words = Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (words.Length == 0)
		{
			return Array.Empty<Track>();
		}
		List<(Track Track, int Score)> found = new List<(Track, int)>();
		foreach (Track t in _tracks)
		{
			string title = Normalize(t.Title);
			string all = title + " " + Normalize(t.Artist) + " " + Normalize(t.Album ?? "");
			if (words.All(w => all.Contains(w, StringComparison.Ordinal)))
			{
				// title matches first, then the ones whose title starts with the query
				int score = (words.All(w => title.Contains(w, StringComparison.Ordinal)) ? 2 : 0) + (title.StartsWith(words[0], StringComparison.Ordinal) ? 1 : 0);
				found.Add((t, score));
			}
		}
		return found.OrderByDescending(x => x.Score).Take(max).Select(x => x.Track).ToArray();
	}

	public async Task RescanAsync()
	{
		if (_disposed)
		{
			return;
		}
		await _scanLock.WaitAsync();
		try
		{
			SetScanning(true);
			await Task.Run(Scan);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			Log?.Invoke("Local library: scan failed (" + ex.GetType().Name + ")");
		}
		finally
		{
			_scanLock.Release();
			SetScanning(false);
		}
	}

	private void SetScanning(bool value)
	{
		_scanning = value;
		Changed?.Invoke(this, EventArgs.Empty);
	}

	private void Scan()
	{
		System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
		HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		Dictionary<string, Entry> old;
		lock (_gate)
		{
			old = new Dictionary<string, Entry>(_entries, StringComparer.OrdinalIgnoreCase);
		}
		Dictionary<string, Entry> next = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
		int read = 0;
		foreach (string folder in Folders)
		{
			foreach (string file in EnumerateAudio(folder))
			{
				if (next.Count >= MaxFiles)
				{
					break;
				}
				if (!seen.Add(file))
				{
					continue;
				}
				FileInfo info;
				try
				{
					info = new FileInfo(file);
					if (!info.Exists)
					{
						continue;
					}
				}
				catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
				{
					continue;
				}
				long stamp = info.LastWriteTimeUtc.Ticks;
				if (old.TryGetValue(file, out Entry? known) && known.Size == info.Length && known.Modified == stamp && (known.Cover == null || File.Exists(Path.Combine(CoversDirectory, known.Cover))))
				{
					next[file] = known;
					continue;
				}
				next[file] = Read(file, info.Length, stamp);
				read++;
				// show what is ready while a big folder is still being read
				if (read % 200 == 0)
				{
					Commit(next, partial: true, old);
				}
			}
		}
		Commit(next, partial: false, old);
		Save();
		RemoveOrphanCovers();
		Log?.Invoke($"Local library: {next.Count} files in {_folders.Count} folders, {read} read from tags, in {watch.ElapsedMilliseconds} ms");
	}

	private void Commit(Dictionary<string, Entry> next, bool partial, Dictionary<string, Entry> old)
	{
		lock (_gate)
		{
			Dictionary<string, Entry> entries = new Dictionary<string, Entry>(next, StringComparer.OrdinalIgnoreCase);
			if (partial)
			{
				// keep the ones not reached yet
				foreach (KeyValuePair<string, Entry> kv in old)
				{
					entries.TryAdd(kv.Key, kv.Value);
				}
			}
			// a folder removed meanwhile
			foreach (string key in entries.Keys.Where(k => !_folders.Any(f => IsInside(k, f))).ToArray())
			{
				entries.Remove(key);
			}
			_entries = entries;
		}
		Publish();
		Changed?.Invoke(this, EventArgs.Empty);
	}

	private void Publish()
	{
		lock (_gate)
		{
			_byId = new Dictionary<string, Entry>(StringComparer.Ordinal);
			foreach (Entry e in _entries.Values)
			{
				_byId[e.Id] = e;
			}
			_tracks = _entries.Values
				// files without an artist go after the rest
				.OrderBy(e => e.AlbumArtist == null && e.Artist == UnknownArtist ? 1 : 0)
				.ThenBy(e => SortKey(e.AlbumArtist ?? e.Artist), StringComparer.Ordinal)
				.ThenBy(e => SortKey(e.Album ?? ""), StringComparer.Ordinal)
				.ThenBy(e => e.Disc)
				.ThenBy(e => e.Number)
				.ThenBy(e => SortKey(e.Title), StringComparer.Ordinal)
				.Select(ToTrack)
				.ToArray();
		}
	}

	private static Track ToTrack(Entry e)
	{
		string? art = e.Cover == null ? null : new Uri(Path.Combine(CoversDirectory, e.Cover)).AbsoluteUri;
		return new Track(e.Id, e.Title, e.Artist, e.Album, e.Seconds > 0 ? TimeSpan.FromSeconds(e.Seconds) : null, art);
	}

	public static string IdFor(string path)
	{
		byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant()));
		return LocalTrackId.Prefix + Convert.ToHexString(hash, 0, 10).ToLowerInvariant();
	}

	private Entry Read(string path, long size, long stamp)
	{
		Entry e = new Entry
		{
			Path = path,
			Id = IdFor(path),
			Size = size,
			Modified = stamp,
			Title = Path.GetFileNameWithoutExtension(path),
			Artist = UnknownArtist
		};
		try
		{
			using TagLib.File file = TagLib.File.Create(new ReadOnlyFile(path), TagLib.ReadStyle.Average);
			TagLib.Tag tag = file.Tag;
			if (!string.IsNullOrWhiteSpace(tag.Title))
			{
				e.Title = Clean(tag.Title);
			}
			string[] performers = (tag.Performers ?? Array.Empty<string>()).Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
			string[] albumArtists = (tag.AlbumArtists ?? Array.Empty<string>()).Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
			if (performers.Length > 0 || albumArtists.Length > 0)
			{
				e.Artist = Clean(string.Join(", ", performers.Length > 0 ? performers : albumArtists));
			}
			e.AlbumArtist = albumArtists.Length > 0 ? Clean(albumArtists[0]) : null;
			e.Album = string.IsNullOrWhiteSpace(tag.Album) ? null : Clean(tag.Album);
			e.Number = (int)tag.Track;
			e.Disc = (int)tag.Disc;
			e.Seconds = file.Properties?.Duration.TotalSeconds ?? 0;
			TagLib.IPicture? picture = tag.Pictures?.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? tag.Pictures?.FirstOrDefault();
			if (picture?.Data?.Data is byte[] bytes && bytes.Length > 0)
			{
				e.Cover = SaveCover(bytes);
			}
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			// unreadable tags: the file name stands in for the title
		}
		e.Cover ??= FolderCover(path);
		return e;
	}

	private static string Clean(string text)
	{
		text = text.Replace('\0', ' ').Trim();
		return text.Length > 200 ? text.Substring(0, 200) : text;
	}

	/// <summary>Saves the embedded cover once per image (an album's songs share it), named by its hash.</summary>
	private static string? SaveCover(byte[] bytes)
	{
		string? ext = bytes.Length > 3 && bytes[0] == 0x89 && bytes[1] == 0x50 ? ".png"
			: bytes.Length > 2 && bytes[0] == 0xFF && bytes[1] == 0xD8 ? ".jpg"
			: null;
		if (ext == null || bytes.Length > 16 * 1024 * 1024)
		{
			return null;
		}
		string name = Convert.ToHexString(SHA256.HashData(bytes), 0, 12).ToLowerInvariant() + ext;
		try
		{
			Directory.CreateDirectory(CoversDirectory);
			string target = Path.Combine(CoversDirectory, name);
			if (!File.Exists(target))
			{
				string temp = target + ".tmp";
				File.WriteAllBytes(temp, bytes);
				File.Move(temp, target, overwrite: true);
			}
			return name;
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>No cover in the tags: cover.jpg / folder.jpg next to the file, copied into the covers folder.</summary>
	private static string? FolderCover(string path)
	{
		string? dir = Path.GetDirectoryName(path);
		if (dir == null)
		{
			return null;
		}
		foreach (string name in new[] { "cover.jpg", "folder.jpg", "front.jpg", "cover.png", "folder.png", "front.png", "albumart.jpg" })
		{
			string candidate = Path.Combine(dir, name);
			try
			{
				if (File.Exists(candidate) && new FileInfo(candidate).Length < 16 * 1024 * 1024)
				{
					return SaveCover(File.ReadAllBytes(candidate));
				}
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
			}
		}
		return null;
	}

	private void RemoveOrphanCovers()
	{
		try
		{
			if (!Directory.Exists(CoversDirectory))
			{
				return;
			}
			HashSet<string> used;
			lock (_gate)
			{
				used = new HashSet<string>(_entries.Values.Where(e => e.Cover != null).Select(e => e.Cover!), StringComparer.OrdinalIgnoreCase);
			}
			foreach (string file in Directory.EnumerateFiles(CoversDirectory))
			{
				if (!used.Contains(Path.GetFileName(file)))
				{
					File.Delete(file);
				}
			}
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
	}

	private static IEnumerable<string> EnumerateAudio(string folder)
	{
		if (!Directory.Exists(folder))
		{
			return Array.Empty<string>();
		}
		EnumerationOptions options = new EnumerationOptions
		{
			RecurseSubdirectories = true,
			IgnoreInaccessible = true,
			AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
			MaxRecursionDepth = 12
		};
		try
		{
			return Directory.EnumerateFiles(folder, "*", options).Where(IsAudio);
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
			return Array.Empty<string>();
		}
	}

	public static bool IsAudio(string path)
	{
		string ext = Path.GetExtension(path);
		return Extensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase));
	}

	private static bool IsInside(string path, string folder)
	{
		if (string.Equals(path, folder, StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		string prefix = folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar;
		return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
	}

	// ---------- watching ----------

	private void Watch(string folder)
	{
		lock (_gate)
		{
			if (_disposed || _watchers.ContainsKey(folder) || !Directory.Exists(folder))
			{
				return;
			}
			try
			{
				FileSystemWatcher w = new FileSystemWatcher(folder)
				{
					IncludeSubdirectories = true,
					NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
					InternalBufferSize = 64 * 1024
				};
				w.Created += OnFileEvent;
				w.Changed += OnFileEvent;
				w.Deleted += OnFileEvent;
				w.Renamed += OnFileEvent;
				w.Error += (_, _) => ScheduleRescan();
				w.EnableRaisingEvents = true;
				_watchers[folder] = w;
			}
			catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException)
			{
			}
		}
	}

	private void OnFileEvent(object sender, FileSystemEventArgs e)
	{
		// a renamed or deleted folder carries no extension, so any change without one counts too
		if (IsAudio(e.FullPath) || (e is RenamedEventArgs r && IsAudio(r.OldFullPath)) || !Path.HasExtension(e.FullPath))
		{
			ScheduleRescan();
		}
	}

	private void ScheduleRescan()
	{
		lock (_gate)
		{
			if (_disposed)
			{
				return;
			}
			_debounce ??= new Timer(_ => _ = RescanAsync(), null, Timeout.Infinite, Timeout.Infinite);
			_debounce.Change(Debounce, Timeout.InfiniteTimeSpan);
		}
	}

	// ---------- index on disk ----------

	private sealed class Entry
	{
		public string Path { get; set; } = "";

		public string Id { get; set; } = "";

		public long Size { get; set; }

		public long Modified { get; set; }

		public string Title { get; set; } = "";

		public string Artist { get; set; } = "";

		public string? AlbumArtist { get; set; }

		public string? Album { get; set; }

		public int Number { get; set; }

		public int Disc { get; set; }

		public double Seconds { get; set; }

		public string? Cover { get; set; }
	}

	private sealed class Index
	{
		public int Version { get; set; } = 1;

		/// <summary>False while the folders are only the defaults (indexes saved before this field count as picked).</summary>
		public bool Configured { get; set; } = true;

		public List<string> Folders { get; set; } = new List<string>();

		public List<Entry> Files { get; set; } = new List<Entry>();
	}

	private void Load()
	{
		try
		{
			Index? index = File.Exists(_indexPath) ? JsonSerializer.Deserialize<Index>(File.ReadAllText(_indexPath)) : null;
			// an index from before 1.0.9 (Version 1) with no folder in it means nothing was picked: the defaults apply too
			if (index != null && index.Version < 2 && !index.Folders.Any(f => !string.IsNullOrWhiteSpace(f)))
			{
				index.Configured = false;
			}
			if (index == null || !index.Configured)
			{
				_usingDefaults = true;
				_folders = DefaultFolders().ToList();
			}
			if (index == null)
			{
				return;
			}
			if (index.Configured)
			{
				_folders = index.Folders.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
			}
			foreach (Entry e in index.Files)
			{
				if (!string.IsNullOrEmpty(e.Path) && _folders.Any(f => IsInside(e.Path, f)))
				{
					e.Id = IdFor(e.Path);
					_entries[e.Path] = e;
				}
			}
		}
		catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
		{
			if (_folders.Count == 0 && !File.Exists(_indexPath))
			{
				_usingDefaults = true;
				_folders = DefaultFolders().ToList();
			}
		}
	}

	private void Save()
	{
		try
		{
			Index index;
			lock (_gate)
			{
				index = new Index { Version = 2, Configured = !_usingDefaults, Folders = _folders.ToList(), Files = _entries.Values.ToList() };
			}
			string temp = _indexPath + ".tmp";
			File.WriteAllText(temp, JsonSerializer.Serialize(index));
			File.Move(temp, _indexPath, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
	}

	// ---------- text ----------

	private static string SortKey(string text)
	{
		string n = Normalize(text);
		return n.StartsWith("the ", StringComparison.Ordinal) ? n.Substring(4) : n;
	}

	public static string Normalize(string? text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return "";
		}
		string decomposed = text.Normalize(NormalizationForm.FormD);
		StringBuilder sb = new StringBuilder(decomposed.Length);
		foreach (char c in decomposed)
		{
			UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
			if (cat == UnicodeCategory.NonSpacingMark)
			{
				continue;
			}
			sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
		}
		return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
	}

	public void Dispose()
	{
		lock (_gate)
		{
			_disposed = true;
			_debounce?.Dispose();
			foreach (FileSystemWatcher w in _watchers.Values)
			{
				w.Dispose();
			}
			_watchers.Clear();
		}
	}

	/// <summary>
	/// What a music file is, for the quality badge: "FLAC · 16 bits · 44,1 kHz" for lossless files, "MP3 · 320 kbps"
	/// for the others. Null when the file can't be read.
	/// </summary>
	public static string? DescribeFile(string path)
	{
		try
		{
			using TagLib.File file = TagLib.File.Create(new ReadOnlyFile(path), TagLib.ReadStyle.Average);
			TagLib.Properties p = file.Properties;
			string ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
			string desc = (p.Description ?? "").ToLowerInvariant();
			bool alac = desc.Contains("alac") || desc.Contains("apple lossless");
			string name = ext switch
			{
				"flac" => "FLAC",
				"wav" => "WAV",
				"aif" or "aiff" => "AIFF",
				"m4a" or "mp4" => alac ? "ALAC" : "AAC",
				"ogg" or "oga" => desc.Contains("opus") ? "Opus" : "Ogg",
				"opus" => "Opus",
				"mp3" => "MP3",
				"wma" => "WMA",
				_ => ext.ToUpperInvariant(),
			};
			bool lossless = name is "FLAC" or "WAV" or "AIFF" or "ALAC";
			if (lossless && p.BitsPerSample > 0)
			{
				string khz = (p.AudioSampleRate / 1000.0).ToString(p.AudioSampleRate % 1000 == 0 ? "0" : "0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
				return $"{name} · {p.BitsPerSample} bits · {khz} kHz";
			}
			return p.AudioBitrate > 0 ? $"{name} · {p.AudioBitrate} kbps" : name;
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is TagLib.CorruptFileException || ex is TagLib.UnsupportedFormatException || ex is NotSupportedException)
		{
			return null;
		}
	}

	/// <summary>Opens the file for reading only and lets other programs keep using it.</summary>
	private sealed class ReadOnlyFile : TagLib.File.IFileAbstraction
	{
		public ReadOnlyFile(string path)
		{
			Name = path;
		}

		public string Name { get; }

		public Stream ReadStream => new FileStream(Name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

		public Stream WriteStream => throw new NotSupportedException();

		public void CloseStream(Stream stream)
		{
			stream.Dispose();
		}
	}
}
