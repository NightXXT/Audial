using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Core.Localization;

namespace YtMusic.Presentation.ViewModels;

public sealed class TrackListViewModel : LoadableViewModel
{
	private readonly ILibraryProvider _library;

	private readonly PlaybackCoordinator _playback;

	private readonly ILocalPlaylists _local;

	private readonly ILocalMusicLibrary _computer;

	private TrackListRequest _request = new TrackListRequest(TrackListKind.Liked, null, L.T("Músicas curtidas"));

	private string _title = "";

	private string? _nextPageToken;

	private bool _isLoadingMore;

	private CancellationTokenSource? _covers;

	public ObservableCollection<Track> Tracks { get; } = new ObservableCollection<Track>();


	public IAsyncRelayCommand PlayAllCommand { get; }

	public IAsyncRelayCommand<Track> PlayTrackCommand { get; }

	public IRelayCommand<Track> EnqueueCommand { get; }

	public IAsyncRelayCommand LoadMoreCommand { get; }

	public bool HasMore => !string.IsNullOrEmpty(_nextPageToken);

	/// <summary>True for one of Audial's own playlists, which can be renamed, reordered and edited.</summary>
	public bool IsLocal => _request.Kind == TrackListKind.Local;

	/// <summary>True for "Músicas do PC".</summary>
	public bool IsComputer => _request.Kind == TrackListKind.Computer;

	public ILocalMusicLibrary Computer => _computer;

	public string? PlaylistId => _request.PlaylistId;

	public bool IsLoadingMore
	{
		get
		{
			return _isLoadingMore;
		}
		private set
		{
			SetProperty(ref _isLoadingMore, value, "IsLoadingMore");
		}
	}

	public string Title
	{
		get
		{
			return _title;
		}
		private set
		{
			SetProperty(ref _title, value, "Title");
		}
	}

	public TrackListViewModel(IAuthProvider auth, ILibraryProvider library, PlaybackCoordinator playback, ILocalPlaylists local, ILocalMusicLibrary computer)
		: base(auth)
	{
		_library = library;
		_playback = playback;
		_local = local;
		_computer = computer;
		_local.Changed += OnLocalChanged;
		PlayAllCommand = new AsyncRelayCommand(() => PlayFromAsync(0));
		PlayTrackCommand = new AsyncRelayCommand<Track>((Track? t) => ((object)t != null) ? PlayFromAsync(Tracks.IndexOf(t)) : Task.CompletedTask);
		EnqueueCommand = new RelayCommand<Track>(delegate(Track? t)
		{
			if ((object)t != null)
			{
				_playback.Enqueue(t);
			}
		});
		LoadMoreCommand = new AsyncRelayCommand(LoadMoreAsync);
	}

	private void OnLocalChanged(object? sender, EventArgs e)
	{
		if (IsLocal)
		{
			ShowLocal();
		}
	}

	/// <summary>The page is gone: the playlist store is app-wide and would otherwise keep this view model (and the page, with its covers) alive.</summary>
	public void Detach()
	{
		_local.Changed -= OnLocalChanged;
		_covers?.Cancel();
	}

	public Task LoadAsync(TrackListRequest request)
	{
		_request = request;
		_nextPageToken = null;
		OnPropertyChanged("HasMore");
		Tracks.Clear();
		Title = request.Title;
		OnPropertyChanged("IsLocal");
		OnPropertyChanged("IsComputer");
		return ReloadAsync();
	}

	public override Task ReloadAsync()
	{
		_covers?.Cancel();
		if (IsLocal)
		{
			ShowLocal();
			return Task.CompletedTask;
		}
		if (IsComputer)
		{
			ShowComputer();
			return Task.CompletedTask;
		}
		return RunAsync(async delegate(CancellationToken ct)
		{
			Page<Track> page = await GetPageAsync(null, ct);
			Tracks.Clear();
			foreach (Track item in page.Items)
			{
				Tracks.Add(item);
			}
			_nextPageToken = page.NextPageToken;
			OnPropertyChanged("HasMore");
			_covers = CancellationTokenSource.CreateLinkedTokenSource(ct);
			_ = FindCoversAsync(_covers.Token);
			return Tracks.Count > 0;
		}, L.T("Esta lista está vazia (ou não tem faixas disponíveis)."));
	}

	/// <summary>The album covers of the first music videos come in one by one while the list is open.</summary>
	private async Task FindCoversAsync(CancellationToken ct)
	{
		if (!(_library is ICoverFinder finder))
		{
			return;
		}
		try
		{
			await foreach ((string id, string cover) in finder.FindCoversAsync(Tracks.ToArray(), 12, ct))
			{
				int at = Tracks.Select((Track t) => t.Id).ToList().IndexOf(id);
				if (at >= 0)
				{
					Tracks[at] = Tracks[at] with { ArtworkUrl = cover };
				}
			}
		}
		catch (OperationCanceledException)
		{
		}
	}

	// Audial's own playlists are on this PC: no account, no network, so they skip the loading states.
	private void ShowLocal()
	{
		LocalPlaylist? playlist = (_request.PlaylistId == null) ? null : _local.Get(_request.PlaylistId);
		if ((object?)playlist == null)
		{
			Tracks.Clear();
			StateMessage = L.T("Esta playlist foi apagada.");
			State = ViewState.Empty;
			return;
		}
		Title = playlist.Title;
		if (!Tracks.Select((Track t) => t.Id).SequenceEqual(playlist.Tracks.Select((Track t) => t.Id)))
		{
			Tracks.Clear();
			foreach (Track track in playlist.Tracks)
			{
				Tracks.Add(track);
			}
		}
		if (Tracks.Count > 0)
		{
			State = ViewState.Content;
			return;
		}
		StateMessage = L.T("Esta playlist está vazia. Clique com o botão direito numa música (ou use o botão ⋯) e escolha \"Adicionar à playlist\".");
		State = ViewState.Empty;
	}

	/// <summary>One place the PC's songs can be shown from: a picked folder's own files, or one folder inside it.</summary>
	public sealed record ComputerFolder(string Path, string Name, int Count, bool DirectOnly)
	{
		public bool Holds(string file)
		{
			string? dir = System.IO.Path.GetDirectoryName(file);
			if (dir == null)
			{
				return false;
			}
			return DirectOnly
				? string.Equals(System.IO.Path.TrimEndingDirectorySeparator(dir), Path, StringComparison.OrdinalIgnoreCase)
				: string.Equals(System.IO.Path.TrimEndingDirectorySeparator(dir), Path, StringComparison.OrdinalIgnoreCase)
					|| dir.StartsWith(Path + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
		}
	}

	// the folder picked in "Músicas do PC" stays picked while the app is open (null: every folder)
	private static string? _computerFolderKey;

	/// <summary>The places "Músicas do PC" can show apart: every folder right inside a picked one, and its loose files.</summary>
	public IReadOnlyList<ComputerFolder> ComputerFolders { get; private set; } = Array.Empty<ComputerFolder>();

	/// <summary>The place shown now, or null for all of them.</summary>
	public ComputerFolder? SelectedComputerFolder => ComputerFolders.FirstOrDefault(f => f.Path + "|" + f.DirectOnly == _computerFolderKey);

	/// <summary>How many songs every folder has together.</summary>
	public int ComputerTotal { get; private set; }

	public void SelectComputerFolder(ComputerFolder? folder)
	{
		_computerFolderKey = folder == null ? null : folder.Path + "|" + folder.DirectOnly;
		ShowComputer();
	}

	private List<ComputerFolder> BuildComputerFolders(IReadOnlyList<Track> tracks)
	{
		Dictionary<string, (string Path, string Name, bool Direct, int Count)> places = new(StringComparer.OrdinalIgnoreCase);
		List<string> roots = _computer.Folders.ToList();
		foreach (Track track in tracks)
		{
			string? file = _computer.PathOf(track.Id);
			string? dir = file == null ? null : System.IO.Path.GetDirectoryName(file);
			if (dir == null)
			{
				continue;
			}
			dir = System.IO.Path.TrimEndingDirectorySeparator(dir);
			string? root = roots.FirstOrDefault(r => string.Equals(dir, r, StringComparison.OrdinalIgnoreCase) || dir.StartsWith(r + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
			if (root == null)
			{
				continue;
			}
			string path;
			string name;
			bool direct;
			if (string.Equals(dir, root, StringComparison.OrdinalIgnoreCase))
			{
				path = root;
				name = System.IO.Path.GetFileName(root) is { Length: > 0 } n ? n : root;
				direct = true;
			}
			else
			{
				string first = dir.Substring(root.Length + 1).Split(System.IO.Path.DirectorySeparatorChar)[0];
				path = System.IO.Path.Combine(root, first);
				name = first;
				direct = false;
			}
			string key = path + "|" + direct;
			places[key] = places.TryGetValue(key, out var p) ? (p.Path, p.Name, p.Direct, p.Count + 1) : (path, name, direct, 1);
		}
		// the same name in two picked folders: say which one
		HashSet<string> twice = places.Values.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
		return places.Values
			.Select(p => new ComputerFolder(p.Path, twice.Contains(p.Name) ? p.Name + " (" + System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(p.Path) ?? p.Path) + ")" : p.Name, p.Count, p.Direct))
			.OrderBy(f => f.DirectOnly ? 0 : 1)
			.ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
			.ToList();
	}

	/// <summary>"Músicas do PC": the library is on this PC and needs no account. Call on the UI thread when it changes.</summary>
	public void ShowComputer()
	{
		if (!IsComputer)
		{
			return;
		}
		IReadOnlyList<Track> all = _computer.Tracks;
		ComputerTotal = all.Count;
		ComputerFolders = BuildComputerFolders(all);
		ComputerFolder? selected = SelectedComputerFolder;
		if (selected == null)
		{
			_computerFolderKey = null;
		}
		IReadOnlyList<Track> tracks = selected == null ? all : all.Where(t => _computer.PathOf(t.Id) is string f && selected.Holds(f)).ToList();
		if (!Tracks.Select((Track t) => t).SequenceEqual(tracks))
		{
			Tracks.Clear();
			foreach (Track track in tracks)
			{
				Tracks.Add(track);
			}
		}
		if (Tracks.Count > 0)
		{
			State = ViewState.Content;
			return;
		}
		StateMessage = _computer.Folders.Count == 0
			? L.T("Escolha uma pasta com músicas (mp3, flac, m4a, ogg ou wav) para elas aparecerem aqui. Os arquivos tocam do seu PC e nunca saem dele.")
			: (_computer.IsScanning ? L.T("Lendo as músicas das pastas…") : L.T("Nenhuma música encontrada nas pastas escolhidas."));
		State = (_computer.IsScanning && _computer.Folders.Count > 0) ? ViewState.Loading : ViewState.Empty;
	}

	private async Task LoadMoreAsync()
	{
		if (!HasMore || IsLoadingMore)
		{
			return;
		}
		IsLoadingMore = true;
		try
		{
			Page<Track> page = await GetPageAsync(_nextPageToken, CancellationToken.None);
			foreach (Track track in page.Items)
			{
				if (Tracks.All((Track existing) => existing.Id != track.Id))
				{
					Tracks.Add(track);
				}
			}
			_nextPageToken = page.NextPageToken;
			OnPropertyChanged("HasMore");
		}
		catch (ProviderException ex)
		{
			base.StateMessage = ex.Message;
		}
		finally
		{
			IsLoadingMore = false;
		}
	}

	/// <summary>Lists the app makes on this PC (weekly discoveries, daily mixes), by id; set by the app.</summary>
	public static Func<string, IReadOnlyList<Track>?>? GeneratedLists { get; set; }

	private Task<Page<Track>> GetPageAsync(string? token, CancellationToken ct)
	{
		if (_request.PlaylistId != null && _request.PlaylistId.StartsWith("audial:", StringComparison.Ordinal))
		{
			IReadOnlyList<Track> generated = GeneratedLists?.Invoke(_request.PlaylistId) ?? System.Array.Empty<Track>();
			return Task.FromResult(new Page<Track>(generated, null));
		}
		if (_request.Kind != TrackListKind.Liked)
		{
			return _library.GetPlaylistTracksAsync(_request.PlaylistId, token, ct);
		}
		return _library.GetLikedTracksAsync(token, ct);
	}

	private Task PlayFromAsync(int index)
	{
		if (Tracks.Count != 0 && index >= 0)
		{
			PlaySource source = _request.Kind switch
			{
				TrackListKind.Liked => new PlaySource(PlaySourceKind.Liked, _request.Title),
				TrackListKind.Local => new PlaySource(PlaySourceKind.LocalPlaylist, _request.Title, _request.PlaylistId),
				TrackListKind.Computer => new PlaySource(PlaySourceKind.Computer, _request.Title),
				_ => new PlaySource(PlaySourceKind.Playlist, _request.Title, _request.PlaylistId),
			};
			return _playback.PlayQueueAsync(Tracks.ToList(), index, source);
		}
		return Task.CompletedTask;
	}
}
