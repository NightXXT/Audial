using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Core.Localization;

namespace YtMusic.Presentation.ViewModels;

public sealed class SearchViewModel : LoadableViewModel
{
	private readonly ILibraryProvider _library;

	private readonly PlaybackCoordinator _playback;

	private string _query = "";

	private SearchKind _kind;

	private bool _hasSearched;

	private bool _all = true;

	private PlaylistSummary? _best;

	public ObservableCollection<Track> Tracks { get; } = new ObservableCollection<Track>();


	public ObservableCollection<Track> TopTracks { get; } = new ObservableCollection<Track>();


	public PlaylistSummary? Best
	{
		get
		{
			return _best;
		}
		private set
		{
			if (SetProperty(ref _best, value, "Best"))
			{
				OnPropertyChanged("HasBest");
			}
		}
	}

	public bool HasBest => (object)_best != null;

	public bool ShowAll => _all;

	public bool HasTopTracks => TopTracks.Count > 0;

	public bool HasPlaylists => Playlists.Count > 0;

	public bool HasChannels => Channels.Count > 0;


	public ObservableCollection<PlaylistSummary> Playlists { get; } = new ObservableCollection<PlaylistSummary>();


	public ObservableCollection<ChannelSummary> Channels { get; } = new ObservableCollection<ChannelSummary>();


	public IAsyncRelayCommand SearchCommand { get; }

	public IRelayCommand CancelCommand { get; }

	public IAsyncRelayCommand<Track> PlayTrackCommand { get; }

	public IRelayCommand<Track> EnqueueCommand { get; }

	public bool CanSearchAlbums => (_library.Capabilities & LibraryCapabilities.SearchAlbums) != 0;

	/// <summary>Finds one song by its video id (a YouTube link pasted into the search box). Null in demo mode.</summary>
	public Func<string, CancellationToken, Task<Track?>>? TrackResolver { get; init; }

	/// <summary>Finds a playlist or album by id: its name, cover and first tracks. Null in demo mode.</summary>
	public Func<string, CancellationToken, Task<(PlaylistSummary Summary, IReadOnlyList<Track> Tracks)?>>? PlaylistResolver { get; init; }

	/// <summary>"Músicas do PC": searched on this PC too, and shown first. Null when there is no local library.</summary>
	public ILocalMusicLibrary? Computer { get; init; }

	/// <summary>The person's own songs (playlists and history), searched here when the catalog doesn't answer.</summary>
	public Func<IEnumerable<Track>>? Own { get; init; }

	/// <summary>"Tudo" asks for the songs only; the page calls <see cref="LoadRestAsync"/> when the person gets to the
	/// end of them. Off, playlists and artists follow the songs at once.</summary>
	public bool LazyRest { get; init; }

	/// <summary>Playlists and artists of this search were not asked for yet.</summary>
	public bool RestPending
	{
		get
		{
			return _restPending;
		}
		private set
		{
			SetProperty(ref _restPending, value, "RestPending");
		}
	}

	private bool _restPending;

	/// <summary>Why the catalog didn't answer, over what was found without it. Null when it did.</summary>
	public string? Notice
	{
		get
		{
			return _notice;
		}
		private set
		{
			if (SetProperty(ref _notice, value, "Notice"))
			{
				OnPropertyChanged("HasNotice");
				OnPropertyChanged("TracksTitle");
			}
		}
	}

	private string? _notice;

	private bool _refused;

	public bool HasNotice => _notice != null;

	/// <summary>Searches are resting: "Tentar de novo" would ask nothing.</summary>
	public bool CanRetry => SearchPause.SecondsLeft == 0;

	public string NoticeTitle => _refused ? L.T("O YouTube não está aceitando buscas") : L.T("A busca não funcionou");

	public string TracksTitle => HasNotice ? L.T("Do que você já tem") : L.T("Músicas");

	/// <summary>Counts the wait down; the page calls it every second while a refusal is on screen.</summary>
	public void RefreshNotice()
	{
		if (!_refused || !HasNotice)
		{
			return;
		}
		int left = SearchPause.SecondsLeft;
		Notice = left > 0
			? string.Format(L.T("Ele está recusando buscas da sua internet. Não é o seu PC. Dá para tentar de novo em {0}."), $"{left / 60}:{left % 60:00}")
			: L.T("Ele estava recusando buscas da sua internet. Já dá para tentar de novo.");
		OnPropertyChanged("CanRetry");
	}

	private void SetNotice(Exception? ex)
	{
		_refused = ex is RefusedException;
		Notice = ex == null ? null : ex is ProviderException ? ex.Message : L.T("Algo deu errado ao carregar. Tente novamente.");
		OnPropertyChanged("NoticeTitle");
		OnPropertyChanged("CanRetry");
		RefreshNotice();
	}

	/// <summary>The person's songs with every word of the query in the title, artist or album, accents aside; title matches first.</summary>
	private IReadOnlyList<Track> SearchOwn()
	{
		string[] words = Plain(_query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (Own == null || words.Length == 0)
		{
			return Array.Empty<Track>();
		}
		return (from t in Own().Where((Track t) => !t.IsLocal && !t.IsDemo).DistinctBy((Track t) => t.Id)
			let title = Plain(t.Title)
			let all = title + " " + Plain(t.Artist) + " " + Plain(t.Album ?? "")
			where words.All((string w) => all.Contains(w, StringComparison.Ordinal))
			orderby words.All((string w) => title.Contains(w, StringComparison.Ordinal)) descending
			select t).Take(50).ToArray();
	}

	private static string Plain(string text)
	{
		StringBuilder sb = new StringBuilder(text.Length);
		foreach (char c in text.Normalize(NormalizationForm.FormD))
		{
			if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
			{
				sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
			}
		}
		return sb.ToString();
	}

	/// <summary>The playlists, then the artists of the search on screen: one request at a time, and none after a failure.</summary>
	public async Task LoadRestAsync()
	{
		if (!RestPending)
		{
			return;
		}
		RestPending = false;
		string query = _query;
		int search = _search;
		try
		{
			SearchResults lists = await _library.SearchAsync(query, SearchKind.Playlists, CancellationToken.None);
			if (search != _search)
			{
				return;
			}
			foreach (PlaylistSummary playlist in lists.Playlists)
			{
				Playlists.Add(playlist);
			}
			OnPropertyChanged("HasPlaylists");
			SearchResults artists = await _library.SearchAsync(query, SearchKind.Artists, CancellationToken.None);
			if (search != _search)
			{
				return;
			}
			foreach (ChannelSummary channel in artists.Channels)
			{
				Channels.Add(channel);
			}
			OnPropertyChanged("HasChannels");
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			// the songs are what matters; they stay
		}
	}

	/// <summary>Which search the lists belong to: a slower one that ends later must not add to them.</summary>
	private int _search;

	public string Query
	{
		get
		{
			return _query;
		}
		set
		{
			SetProperty(ref _query, value, "Query");
		}
	}

	public SearchKind Kind
	{
		get
		{
			return _kind;
		}
		set
		{
			if (SetProperty(ref _kind, value, "Kind"))
			{
				OnPropertyChanged("ShowTracks");
				OnPropertyChanged("ShowPlaylists");
				OnPropertyChanged("ShowChannels");
				if (_hasSearched && !string.IsNullOrWhiteSpace(_query))
				{
					ReloadAsync();
				}
			}
		}
	}

	public bool ShowTracks => !_all && Kind == SearchKind.Tracks;

	public bool ShowPlaylists
	{
		get
		{
			SearchKind kind = Kind;
			if (!_all && (kind == SearchKind.Playlists || kind == SearchKind.Albums))
			{
				return true;
			}
			return false;
		}
	}

	public bool ShowChannels => !_all && Kind == SearchKind.Artists;

	public void SelectAll()
	{
		_all = true;
		ApplySelection();
	}

	public void SelectKind(SearchKind kind)
	{
		_all = false;
		_kind = kind;
		ApplySelection();
	}

	private void ApplySelection()
	{
		OnPropertyChanged("ShowAll");
		OnPropertyChanged("ShowTracks");
		OnPropertyChanged("ShowPlaylists");
		OnPropertyChanged("ShowChannels");
		if (_hasSearched && !string.IsNullOrWhiteSpace(_query))
		{
			ReloadAsync();
		}
	}

	/// <summary>A pasted playlist link shows that playlist: it plays on like one. Search results are only results.</summary>
	private Task PlayFound(Track t, PlaySource? source)
	{
		bool playlist = YouTubeLink.TryParse(_query, out _) && Playlists.Count > 0;
		return playlist ? _playback.PlayQueueAsync(Tracks.ToList(), Tracks.IndexOf(t), source) : _playback.PlayPickedAsync(Tracks.ToList(), Tracks.IndexOf(t), source);
	}

	public SearchViewModel(IAuthProvider auth, ILibraryProvider library, PlaybackCoordinator playback)
		: base(auth)
	{
		_library = library;
		_playback = playback;
		SearchCommand = new AsyncRelayCommand(ReloadAsync);
		CancelCommand = new RelayCommand(base.CancelWork);
		PlayTrackCommand = new AsyncRelayCommand<Track>((Track? t) => ((object)t != null) ? PlayFound(t, string.IsNullOrWhiteSpace(Query) ? null : new PlaySource(PlaySourceKind.Search, Query.Trim())) : Task.CompletedTask);
		EnqueueCommand = new RelayCommand<Track>(delegate(Track? t)
		{
			if ((object)t != null)
			{
				_playback.Enqueue(t);
			}
		});
		base.State = ViewState.Empty;
		base.StateMessage = L.T("Digite algo ou cole um link do YouTube e pressione Enter.");
	}

	public override Task ReloadAsync()
	{
		if (string.IsNullOrWhiteSpace(_query))
		{
			base.State = ViewState.Empty;
			base.StateMessage = L.T("Digite algo ou cole um link do YouTube e pressione Enter.");
			return Task.CompletedTask;
		}
		_hasSearched = true;
		_search++;
		RestPending = false;
		if (YouTubeLink.TryParse(_query, out YouTubeLink? link) && TrackResolver != null && PlaylistResolver != null)
		{
			return OpenLinkAsync(link!);
		}
		return RunAsync(async delegate(CancellationToken ct)
		{
			// the files on this PC that match, searched here (the query is what was typed; no tag leaves the PC)
			IReadOnlyList<Track> local = (Computer != null && (_all || _kind == SearchKind.Tracks)) ? Computer.Search(_query, 30) : Array.Empty<Track>();
			SearchResults found;
			Exception? failure = null;
			bool all = _all;
			try
			{
				found = await _library.SearchAsync(_query, all ? SearchKind.Tracks : _kind, ct);
			}
			catch (Exception ex) when (!ct.IsCancellationRequested && !(ex is OperationCanceledException) && !(ex is OutOfMemoryException))
			{
				// the catalog failed or is out of reach: what the person already has that matches still shows
				found = (all || _kind == SearchKind.Tracks) ? SearchResults.Empty with { Tracks = SearchOwn() } : SearchResults.Empty;
				if (!(ex is RefusedException) && local.Count + found.Tracks.Count == 0)
				{
					throw;
				}
				failure = ex;
			}
			if (ct.IsCancellationRequested)
			{
				return false; // a newer search is already on
			}
			SetNotice(failure);
			Tracks.Clear();
			foreach (Track track in local)
			{
				Tracks.Add(track);
			}
			TopTracks.Clear();
			Playlists.Clear();
			Channels.Clear();
			foreach (Track track in found.Tracks)
			{
				Tracks.Add(track);
			}
			foreach (PlaylistSummary playlist in found.Playlists)
			{
				Playlists.Add(playlist);
			}
			foreach (ChannelSummary channel in found.Channels)
			{
				Channels.Add(channel);
			}
			foreach (Track top in Tracks.Take(LazyRest ? 10 : 5))
			{
				TopTracks.Add(top);
			}
			Best = null;
			RestPending = all && failure == null;
			if (RestPending && (!LazyRest || Tracks.Count == 0))
			{
				await LoadRestAsync();
				Best = LazyRest ? null : Playlists.FirstOrDefault();
			}
			OnPropertyChanged("HasTopTracks");
			OnPropertyChanged("HasPlaylists");
			OnPropertyChanged("HasChannels");
			return HasNotice || Tracks.Count + Playlists.Count + Channels.Count > 0;
		}, L.T("Nada encontrado para \"") + _query + "\".");
	}

	/// <summary>
	/// A pasted YouTube / YouTube Music link: shows that song (and the playlist it was shared from), or that playlist
	/// or album, instead of searching for the text of the link.
	/// </summary>
	private Task OpenLinkAsync(YouTubeLink link)
	{
		string empty = link.Kind switch
		{
			YouTubeLinkKind.Channel => L.T("Links de canal ainda não abrem aqui. Cole o link de uma música, álbum ou playlist, ou busque pelo nome do artista."),
			YouTubeLinkKind.Playlist => L.T("Não encontrei essa playlist ou álbum no YouTube Music. Ela pode ser privada."),
			_ => L.T("Não encontrei essa música no YouTube Music. O vídeo pode ser privado ou ter sido removido."),
		};
		return RunAsync(async delegate(CancellationToken ct)
		{
			Tracks.Clear();
			TopTracks.Clear();
			Playlists.Clear();
			Channels.Clear();
			Best = null;
			SetNotice(null);
			if (link.Kind == YouTubeLinkKind.Video)
			{
				Track? track = await TrackResolver!(link.Id, ct);
				if ((object?)track != null)
				{
					Tracks.Add(track);
				}
			}
			// a song shared from a playlist also brings the playlist (mixes "RD…" are made per person, so not those)
			string? listId = link.Kind == YouTubeLinkKind.Playlist ? link.Id : link.PlaylistId;
			if (link.Kind != YouTubeLinkKind.Channel && listId != null && !listId.StartsWith("RD", StringComparison.Ordinal))
			{
				try
				{
					(PlaylistSummary Summary, IReadOnlyList<Track> Tracks)? found = await PlaylistResolver!(listId, ct);
					if (found.HasValue)
					{
						Playlists.Add(found.Value.Summary);
						foreach (Track track in found.Value.Tracks)
						{
							if (!Tracks.Any((Track x) => x.Id == track.Id))
							{
								Tracks.Add(track);
							}
						}
					}
				}
				catch (Exception) when (link.Kind == YouTubeLinkKind.Video && Tracks.Count > 0)
				{
					// the song is what was asked for; a playlist that fails to load is not worth an error
				}
			}
			foreach (Track top in Tracks.Take(5))
			{
				TopTracks.Add(top);
			}
			Best = Playlists.FirstOrDefault();
			OnPropertyChanged("HasTopTracks");
			OnPropertyChanged("HasPlaylists");
			OnPropertyChanged("HasChannels");
			return Tracks.Count + Playlists.Count > 0;
		}, empty);
	}
}
