using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Localization;

namespace YtMusic.Core.Playback;

public sealed class PlaybackCoordinator
{
	private readonly IPlayer _player;

	private readonly PlaybackQueue _queue;

	private CancellationTokenSource? _loadCts;

	private int _consecutiveFailures;

	/// <summary>Where the restored track had stopped; used only if the first load is the Play button on it.</summary>
	private TimeSpan? _restoredPosition;

	private bool _resumeOnNextLoad;

	private TimeSpan? _seekWhenPlaying;

	private readonly IGaplessPlayer? _gapless;

	private Func<Task>? _remoteNext;

	// audio versions played in place of a music video (song id → the video), and videos whose audio version
	// YouTube refused to play: those go back to the video and are not swapped again
	private readonly Dictionary<string, Track> _swappedFrom = new Dictionary<string, Track>();

	private readonly HashSet<string> _keepVideo = new HashSet<string>();

	/// <summary>The other uploads still to try for the song that YouTube doesn't offer here, and the one being tried.</summary>
	private readonly Queue<Track> _alternatives = new Queue<Track>();

	private string? _tryingAlternative;

	/// <summary>Set while something else drives the queue (phone control, a listening room as guest): the player
	/// then never moves on by itself.</summary>
	public Func<Task>? RemoteNext
	{
		get
		{
			return _remoteNext;
		}
		set
		{
			_remoteNext = value;
			RefreshUpcoming();
		}
	}

	public Func<Task>? RemotePrevious { get; set; }

	/// <summary>
	/// Set while a listening room drives playback on this PC (a guest): play/pause, seeking, starting a list and
	/// adding to the queue go to the room instead of the local player. The room plays them back through
	/// <see cref="PlayFromRoomAsync"/>.
	/// </summary>
	public Func<Task>? RemoteToggle { get; set; }

	public Func<TimeSpan, Task>? RemoteSeek { get; set; }

	public Func<IReadOnlyList<Track>, int, Task>? RemotePlay { get; set; }

	public Func<Track, Task>? RemoteEnqueue { get; set; }

	/// <summary>Finds a better cover for the track that just started, such as the album art instead of a video frame.</summary>
	public Func<Track, CancellationToken, Task<string?>>? ArtworkResolver { get; set; }

	/// <summary>
	/// For a music video, the official audio version of the same song (null to keep the video). The audio version
	/// is played instead, so timed lyrics line up and there is no intro or skit.
	/// </summary>
	public Func<Track, CancellationToken, Task<Track?>>? SongResolver { get; set; }

	/// <summary>
	/// Other uploads of the same song by the same artist. Labels publish one per group of countries, so the one in a
	/// playlist or shared by a friend may not play here while its twin does.
	/// </summary>
	public Func<Track, CancellationToken, Task<IReadOnlyList<Track>>>? AlternativesResolver { get; set; }

	/// <summary>
	/// "Continuar tocando": tracks like the ones that played, for when the queue runs out (null or an empty list to
	/// stop there). Asked as soon as the last track starts, so the Automix can mix into the first one.
	/// </summary>
	public Func<IReadOnlyList<Track>, CancellationToken, Task<IReadOnlyList<Track>>>? ContinueWith { get; set; }

	/// <summary>"Aleatório esperto": a few tracks like the list, mixed into it while shuffle is on.</summary>
	public Func<IReadOnlyList<Track>, CancellationToken, Task<IReadOnlyList<Track>>>? SuggestFor { get; set; }

	private readonly HashSet<string> _suggested = new HashSet<string>();

	/// <summary>Tracks the app added by itself (continuing or the smart shuffle): the queue marks them "sugerida".</summary>
	public bool IsSuggested(string trackId)
	{
		lock (_suggested)
		{
			return _suggested.Contains(trackId);
		}
	}

	private void MarkSuggested(string trackId)
	{
		lock (_suggested)
		{
			_suggested.Add(trackId);
		}
	}

	private CancellationTokenSource? _continueCts;

	/// <summary>The continuation being asked for; a cancelled one (another list started) no longer counts.</summary>
	private CancellationTokenSource? _continuing;

	private bool Continuing => _continuing is { IsCancellationRequested: false };

	private CancellationTokenSource? _suggestCts;

	private bool _smartShuffle;

	/// <summary>Smart shuffle: with shuffle on, suggestions are mixed into the list.</summary>
	public bool SmartShuffle
	{
		get
		{
			return _smartShuffle;
		}
		set
		{
			if (_smartShuffle == value)
			{
				return;
			}
			_smartShuffle = value;
			if (value && _shuffle)
			{
				MixInSuggestions();
			}
			else if (!value)
			{
				RemoveSuggestionsAhead();
			}
			this.ModesChanged?.Invoke(this, EventArgs.Empty);
		}
	}

	/// <summary>Asks for suggestions like the list and spreads them through what is still to play: one every four
	/// tracks, never two in a row.</summary>
	private void MixInSuggestions()
	{
		Func<IReadOnlyList<Track>, CancellationToken, Task<IReadOnlyList<Track>>>? suggest = SuggestFor;
		if (suggest == null || RemotePlay != null || _queue.Items.Count < 2)
		{
			return;
		}
		_suggestCts?.Cancel();
		CancellationTokenSource cts = _suggestCts = new CancellationTokenSource();
		// files on this PC are never sent to the catalog to find similar songs
		Track[] list = _queue.Items.Where(t => !t.IsLocal).ToArray();
		if (list.Length < 2)
		{
			return;
		}
		int wanted = Math.Clamp(list.Length / 4, 1, 15);
		_ = SafeAsync(async delegate
		{
			IReadOnlyList<Track> found = await suggest(list, cts.Token);
			if (cts.IsCancellationRequested || !_shuffle || !_smartShuffle)
			{
				return;
			}
			HashSet<string> inQueue = new HashSet<string>();
			foreach (Track t in _queue.Items)
			{
				inQueue.Add(t.Id);
			}
			int at = _queue.CurrentIndex + 2;
			int added = 0;
			foreach (Track track in found)
			{
				if (added >= wanted || at > _queue.Items.Count)
				{
					break;
				}
				if (!inQueue.Add(track.Id))
				{
					continue;
				}
				MarkSuggested(track.Id);
				_queue.Insert(at, track);
				added++;
				at += 4;
			}
		});
	}

	/// <summary>
	/// A suggestion was skipped: the suggestions still ahead were chosen in the same direction, so they go and new ones
	/// are asked for from what plays now (the person's own songs weigh more there).
	/// </summary>
	public void ReplanSuggestions()
	{
		if (RemotePlay != null || RemoteNext != null)
		{
			return;
		}
		_continueCts?.Cancel();
		for (int i = _queue.Items.Count - 1; i > _queue.CurrentIndex; i--)
		{
			if (IsSuggested(_queue.Items[i].Id))
			{
				_queue.RemoveAt(i);
			}
		}
		if (_shuffle && _smartShuffle)
		{
			MixInSuggestions();
		}
		PrepareContinuation();
	}

	/// <summary>Smart shuffle off (or "Continuar tocando" turned off): the suggestions still ahead leave the queue
	/// (the playing one stays) and the ones on their way are cancelled.</summary>
	public void RemoveSuggestionsAhead()
	{
		_suggestCts?.Cancel();
		_continueCts?.Cancel();
		for (int i = _queue.Items.Count - 1; i > _queue.CurrentIndex; i--)
		{
			if (IsSuggested(_queue.Items[i].Id))
			{
				_queue.RemoveAt(i);
			}
		}
	}

	/// <summary>When the last track of the queue starts, fetches what comes after it so the music never stops.</summary>
	private void PrepareContinuation()
	{
		if (ContinueWith == null || Continuing || RemoteNext != null || RemotePlay != null || _repeat != RepeatMode.Off)
		{
			return;
		}
		if (_queue.CurrentIndex < 0 || _queue.CurrentIndex < _queue.Items.Count - 1)
		{
			return;
		}
		_continueTask = ContinueQueueAsync();
		_ = SafeAsync(() => _continueTask);
	}

	private Task<bool>? _continueTask;

	/// <summary>The end of the queue: waits for the continuation already on its way, or asks now.</summary>
	private async Task<bool> ContinueAtEndAsync()
	{
		try
		{
			Task<bool>? pending = _continueTask;
			if (pending != null && !pending.IsCompleted)
			{
				await pending;
				return _queue.HasNext;
			}
			return await ContinueQueueAsync();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			return false;
		}
	}

	/// <summary>Adds the next tracks after the last one. True when something was added.</summary>
	private async Task<bool> ContinueQueueAsync()
	{
		Func<IReadOnlyList<Track>, CancellationToken, Task<IReadOnlyList<Track>>>? next = ContinueWith;
		if (next == null || Continuing || _queue.Items.Count == 0)
		{
			return false;
		}
		_continueCts?.Cancel();
		CancellationTokenSource cts = _continueCts = _continuing = new CancellationTokenSource();
		try
		{
			// files on this PC are never sent to the catalog; a list of only local files just ends
			List<Track> all = _queue.Items.Where(t => !t.IsLocal).ToList();
			if (all.Count == 0)
			{
				return false;
			}
			int start = Math.Max(0, all.Count - 10);
			IReadOnlyList<Track> found = await next(all.GetRange(start, all.Count - start), cts.Token);
			if (cts.IsCancellationRequested || _queue.Items.Count == 0)
			{
				return false;
			}
			HashSet<string> inQueue = new HashSet<string>();
			foreach (Track t in _queue.Items)
			{
				inQueue.Add(t.Id);
			}
			int added = 0;
			foreach (Track track in found)
			{
				if (inQueue.Add(track.Id))
				{
					MarkSuggested(track.Id);
					_queue.Add(track);
					added++;
				}
			}
			return added > 0;
		}
		finally
		{
			if (_continuing == cts)
			{
				_continuing = null;
			}
		}
	}

	private bool _shuffle;

	private RepeatMode _repeat;

	/// <summary>Shuffle: the rest of the queue plays in random order (lists started from now on too). Off puts the
	/// original order back.</summary>
	public bool Shuffle
	{
		get
		{
			return _shuffle;
		}
		set
		{
			if (_shuffle == value)
			{
				return;
			}
			_shuffle = value;
			if (value)
			{
				// a room guest plays the room's order: the mode applies again once back on this PC's own queue
				if (RemotePlay == null)
				{
					_queue.Shuffle();
					if (_smartShuffle)
					{
						MixInSuggestions();
					}
				}
			}
			else
			{
				_suggestCts?.Cancel();
				_queue.Unshuffle();
			}
			this.ModesChanged?.Invoke(this, EventArgs.Empty);
		}
	}

	/// <summary>Repeat: off, the whole queue, or the current track.</summary>
	public RepeatMode Repeat
	{
		get
		{
			return _repeat;
		}
		set
		{
			if (_repeat == value)
			{
				return;
			}
			_repeat = value;
			RefreshUpcoming();
			this.ModesChanged?.Invoke(this, EventArgs.Empty);
		}
	}

	/// <summary>Shuffle or Repeat changed.</summary>
	public event EventHandler? ModesChanged;

	public IPlayer Player => _player;

	public PlaybackQueue Queue => _queue;

	public Track? CurrentTrack => _queue.Current;

	public event EventHandler? CurrentTrackChanged;

	/// <summary>Where the queue came from (a playlist, an artist, a search…), or null when nobody said.</summary>
	public PlaySource? Source { get; private set; }

	public event EventHandler? SourceChanged;

	public event EventHandler<string>? PlaybackError;

	public PlaybackCoordinator(IPlayer player, PlaybackQueue queue)
	{
		_player = player;
		_queue = queue;
		_player.TrackEnded += delegate
		{
			SafeAsync(OnTrackEndedAsync);
		};
		_player.Failed += delegate(object? _, PlaybackFailure f)
		{
			PlaybackFailure f2 = f;
			_ = SafeAsync(() => OnFailedAsync(f2));
		};
		_player.StateChanged += delegate(object? _, PlayerState state)
		{
			if (state == PlayerState.Playing)
			{
				_waiting = null;
			}
			if (state == PlayerState.Playing && _seekWhenPlaying is TimeSpan at)
			{
				_seekWhenPlaying = null;
				_ = SafeAsync(() => _player.SeekAsync(at));
			}
		};
		_gapless = player as IGaplessPlayer;
		if (_gapless != null)
		{
			_gapless.AdvancedToUpcoming += OnAdvancedToUpcoming;
			_queue.Changed += delegate
			{
				RefreshUpcoming();
			};
		}
	}

	/// <summary>Tells the player what comes next, so the Automix can prepare the transition.</summary>
	private void RefreshUpcoming()
	{
		if (_gapless == null)
		{
			return;
		}
		int next = AutomaticNextIndex();
		// repeat one plays the same track again from the start, so there is nothing to mix into
		_gapless.SetUpcoming(_remoteNext == null && _repeat != RepeatMode.One && next >= 0 && next != _queue.CurrentIndex ? _queue.Items[next] : null);
	}

	/// <summary>The track that follows the current one by itself (after the last one, the first again with repeat
	/// queue), or -1.</summary>
	private int AutomaticNextIndex()
	{
		if (_queue.CurrentIndex < 0 || _queue.Items.Count == 0)
		{
			return -1;
		}
		if (_repeat == RepeatMode.One)
		{
			return _queue.CurrentIndex;
		}
		int next = _queue.CurrentIndex + 1;
		if (next < _queue.Items.Count)
		{
			return next;
		}
		return _repeat == RepeatMode.All ? 0 : -1;
	}

	/// <summary>The player mixed into the next track by itself: follow it in the queue without reloading anything.</summary>
	private void OnAdvancedToUpcoming(object? sender, Track track)
	{
		int index = -1;
		int count = _queue.Items.Count;
		// look forward from the current track, wrapping to the top only with repeat queue
		int span = _repeat == RepeatMode.All ? count - 1 : count - 1 - _queue.CurrentIndex;
		for (int k = 1; k <= span; k++)
		{
			int i = (_queue.CurrentIndex + k) % count;
			if (_queue.Items[i].Id == track.Id)
			{
				index = i;
				break;
			}
		}
		if (index < 0)
		{
			return;
		}
		_consecutiveFailures = 0;
		_loadCts?.Cancel();
		_loadCts = new CancellationTokenSource();
		_queue.MoveTo(index);
		this.CurrentTrackChanged?.Invoke(this, EventArgs.Empty);
		PrepareContinuation();
		Track? current = _queue.Current;
		if ((object?)current != null)
		{
			_ = RefreshArtworkAsync(current, _loadCts.Token);
		}
	}

	/// <summary>"Continuar tocando quando a fila acabar" (null counts as on).</summary>
	public Func<bool>? KeepsGoing { get; set; }

	/// <summary>
	/// One song picked from a list the person didn't make (search results, charts, an artist's songs, recently played).
	/// The rest of that list follows it, so the music goes on; with "Continuar tocando" off, only the picked song plays:
	/// nothing gets into the queue that wasn't chosen.
	/// </summary>
	public Task PlayPickedAsync(IReadOnlyList<Track> list, int index, PlaySource? source = null)
	{
		return index >= 0 && index < list.Count && KeepsGoing?.Invoke() == false
			? PlayQueueAsync(new[] { list[index] }, 0, source)
			: PlayQueueAsync(list, index, source);
	}

	public async Task PlayQueueAsync(IReadOnlyList<Track> tracks, int startIndex, PlaySource? source = null)
	{
		if (Source != source)
		{
			Source = source;
			this.SourceChanged?.Invoke(this, EventArgs.Empty);
		}
		if (RemotePlay != null)
		{
			await RemotePlay(tracks, startIndex);
			return;
		}
		_consecutiveFailures = 0;
		_continueCts?.Cancel();
		_queue.Replace(tracks, startIndex);
		if (_shuffle)
		{
			_queue.Shuffle();
			if (_smartShuffle)
			{
				MixInSuggestions();
			}
		}
		await LoadCurrentAsync();
	}

	/// <summary>
	/// "Mix desta música": the queue becomes the song and a mix like it. The mix enters marked as suggested (only a skip
	/// teaches the taste). When the song is the one playing, it goes on playing and only what comes after it changes.
	/// </summary>
	public async Task PlayMixAsync(Track seed, IReadOnlyList<Track> mix, PlaySource? source = null)
	{
		foreach (Track t in mix)
		{
			MarkSuggested(t.Id);
		}
		List<Track> tracks = new List<Track>(mix.Count + 1) { seed };
		tracks.AddRange(mix.Where(t => t.Id != seed.Id));
		Track? current = _queue.Current;
		if (RemotePlay != null || (object?)current == null || current.Id != seed.Id)
		{
			await PlayQueueAsync(tracks, 0, source);
			return;
		}
		if (Source != source)
		{
			Source = source;
			this.SourceChanged?.Invoke(this, EventArgs.Empty);
		}
		_continueCts?.Cancel();
		_suggestCts?.Cancel();
		tracks[0] = current;
		_queue.Replace(tracks, 0);
		PrepareContinuation();
	}

	/// <summary>
	/// Puts back the queue from the last time the app was open, without playing: the track shows in the player bar and
	/// the Play button continues it from where it stopped. The app's own suggestions (<paramref name="suggested"/>) come
	/// back marked as such, and the ones ahead don't come back at all with "Continuar tocando" off.
	/// </summary>
	public void RestoreQueue(IReadOnlyList<Track> tracks, int index, TimeSpan position, IReadOnlyCollection<string>? suggested = null)
	{
		if (tracks.Count == 0 || _queue.Items.Count != 0)
		{
			return;
		}
		foreach (string id in suggested ?? Array.Empty<string>())
		{
			MarkSuggested(id);
		}
		_queue.Replace(tracks, Math.Clamp(index, 0, tracks.Count - 1));
		if (KeepsGoing?.Invoke() == false)
		{
			RemoveSuggestionsAhead();
		}
		_restoredPosition = position > TimeSpan.FromSeconds(3.0) ? position : null;
		this.CurrentTrackChanged?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>Plays a list here, even while a room drives playback (the room itself uses this).</summary>
	public async Task PlayFromRoomAsync(IReadOnlyList<Track> tracks, int startIndex)
	{
		_consecutiveFailures = 0;
		// what was being looked for was for this PC's own queue
		_continueCts?.Cancel();
		_suggestCts?.Cancel();
		_queue.Replace(tracks, startIndex);
		await LoadCurrentAsync();
	}

	public async Task PlayIndexAsync(int index)
	{
		_consecutiveFailures = 0;
		if (_queue.MoveTo(index))
		{
			await LoadCurrentAsync();
		}
	}

	/// <summary>A song asked for in the live chat: after the current one and the other requests, before any song the
	/// app suggested by itself (continuing or the smart shuffle), so it does not wait behind them.</summary>
	public void EnqueueRequest(Track track)
	{
		if (RemoteEnqueue != null)
		{
			_ = RemoteEnqueue(track);
			return;
		}
		int at = _queue.Items.Count;
		for (int i = Math.Max(0, _queue.CurrentIndex + 1); i < _queue.Items.Count; i++)
		{
			if (IsSuggested(_queue.Items[i].Id))
			{
				at = i;
				break;
			}
		}
		if (at >= _queue.Items.Count)
		{
			_queue.Add(track);
		}
		else
		{
			_queue.Insert(at, track);
		}
	}

	public void Enqueue(Track track)
	{
		if (RemoteEnqueue != null)
		{
			_ = RemoteEnqueue(track);
			return;
		}
		_queue.Add(track);
	}

	public async Task ClearAsync()
	{
		_loadCts?.Cancel();
		_continueCts?.Cancel();
		_suggestCts?.Cancel();
		await _player.PauseAsync();
		_queue.Clear();
		this.CurrentTrackChanged?.Invoke(this, EventArgs.Empty);
	}

	public async Task RemoveAsync(int index)
	{
		if (index < 0 || index >= _queue.Items.Count)
		{
			return;
		}
		bool removingCurrent = index == _queue.CurrentIndex;
		if (removingCurrent)
		{
			await _player.PauseAsync();
		}
		_queue.RemoveAt(index);
		if (removingCurrent)
		{
			if ((object)_queue.Current != null)
			{
				await LoadCurrentAsync();
			}
			else
			{
				this.CurrentTrackChanged?.Invoke(this, EventArgs.Empty);
			}
		}
	}

	public async Task TogglePlayPauseAsync()
	{
		if (RemoteToggle != null)
		{
			await RemoteToggle();
			return;
		}
		if ((object)_queue.Current == null)
		{
			if (_queue.Items.Count != 0)
			{
				_queue.MoveTo(0);
				await LoadCurrentAsync();
			}
			return;
		}
		switch (_player.State)
		{
		case PlayerState.Playing:
			await _player.PauseAsync();
			return;
		case PlayerState.Paused:
			await _player.ResumeAsync();
			return;
		case PlayerState.Loading:
			// it opens paused, instead of starting to load all over again
			await _player.PauseAsync();
			return;
		case PlayerState.Error:
			KeepPlace();
			break;
		}
		if ((object)_queue.Current == null && _queue.Items.Count > 0)
		{
			_queue.MoveTo(0);
		}
		if ((object)_queue.Current != null)
		{
			_resumeOnNextLoad = true;
			await LoadCurrentAsync();
		}
	}

	public async Task NextAsync()
	{
		if (RemoteNext != null)
		{
			await RemoteNext();
		}
		else if (_queue.MoveNext())
		{
			await LoadCurrentAsync();
		}
		else if (_repeat != RepeatMode.Off && _queue.Items.Count > 0 && _queue.MoveTo(0))
		{
			// the end of the list with repeat on: start it again
			await LoadCurrentAsync();
		}
		else if (ContinueWith != null && _queue.Items.Count > 0)
		{
			// the end of the list: "Continuar tocando" finds more, unless something else was played while it looked
			int loads = _loads;
			if (await ContinueAtEndAsync() && loads == _loads && _queue.MoveNext())
			{
				await LoadCurrentAsync();
			}
		}
	}

	/// <summary>A track played to the end: the same one again with repeat one, otherwise the next.</summary>
	private async Task OnTrackEndedAsync()
	{
		if (RemoteNext == null && _repeat == RepeatMode.One && (object?)_queue.Current != null)
		{
			await LoadCurrentAsync();
			return;
		}
		await NextAsync();
	}

	public async Task PreviousAsync()
	{
		if (RemotePrevious != null)
		{
			await RemotePrevious();
		}
		else if (!_queue.HasPrevious && _repeat == RepeatMode.All && _queue.Items.Count > 1 && _player.Position <= TimeSpan.FromSeconds(3.0))
		{
			// the top of the list with repeat queue: back to the last track
			if (_queue.MoveTo(_queue.Items.Count - 1))
			{
				await LoadCurrentAsync();
			}
		}
		else if (_player.Position > TimeSpan.FromSeconds(3.0) || !_queue.HasPrevious)
		{
			await _player.SeekAsync(TimeSpan.Zero);
		}
		else if (_queue.MovePrevious())
		{
			await LoadCurrentAsync();
		}
	}

	public Task SeekAsync(TimeSpan position)
	{
		if (RemoteSeek != null)
		{
			return RemoteSeek(position);
		}
		return _player.SeekAsync(position);
	}

	public Task SetVolumeAsync(double volume)
	{
		return _player.SetVolumeAsync(Math.Clamp(volume, 0.0, 1.0));
	}

	/// <summary>Counts the songs loaded, to notice that another one started during a wait.</summary>
	private int _loads;

	private async Task LoadCurrentAsync()
	{
		_loads++;
		_loadCts?.Cancel();
		_loadCts = new CancellationTokenSource();
		CancellationToken token = _loadCts.Token;
		// the restored position only applies when Play continues the restored track; any other start forgets it
		_seekWhenPlaying = _resumeOnNextLoad ? _restoredPosition : null;
		_restoredPosition = null;
		_resumeOnNextLoad = false;
		this.CurrentTrackChanged?.Invoke(this, EventArgs.Empty);
		Track current = _queue.Current;
		if ((object)current == null)
		{
			return;
		}
		PrepareContinuation();
		if (SongResolver != null && !current.IsDemo && !current.IsLocal && !_keepVideo.Contains(current.Id))
		{
			try
			{
				using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(token);
				budget.CancelAfter(TimeSpan.FromSeconds(3.0));
				Track? song = await SongResolver(current, budget.Token);
				if (token.IsCancellationRequested)
				{
					return;
				}
				if ((object?)song != null && (object?)_queue.Current == current)
				{
					// the audio version of a suggestion is still a suggestion (the "sugerida" mark and what seeds the next ones)
					if (IsSuggested(current.Id))
					{
						MarkSuggested(song.Id);
					}
					_queue.Update(_queue.CurrentIndex, song);
					// only the playing song's way back matters: keep the map from growing over days of listening
					if (_swappedFrom.Count >= 256)
					{
						_swappedFrom.Clear();
					}
					_swappedFrom[song.Id] = current;
					current = song;
					this.CurrentTrackChanged?.Invoke(this, EventArgs.Empty);
				}
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
				if (token.IsCancellationRequested)
				{
					return; // another song was picked meanwhile
				}
				// no audio version found in time: the video plays
			}
		}
		_ = RefreshArtworkAsync(current, token);
		try
		{
			await _player.LoadAndPlayAsync(current, token);
			_consecutiveFailures = 0;
		}
		catch (OperationCanceledException)
		{
		}
	}

	private async Task RefreshArtworkAsync(Track track, CancellationToken ct)
	{
		if (ArtworkResolver == null || track.IsDemo || track.IsLocal)
		{
			return;
		}
		try
		{
			string? artwork = await ArtworkResolver(track, ct);
			if (artwork == null || artwork == track.ArtworkUrl || ct.IsCancellationRequested || (object?)_queue.Current != track)
			{
				return;
			}
			_queue.Update(_queue.CurrentIndex, track with { ArtworkUrl = artwork });
			this.CurrentTrackChanged?.Invoke(this, EventArgs.Empty);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
		}
	}

	/// <summary>The next load goes on from where the song stopped.</summary>
	private void KeepPlace()
	{
		if (_player.Position > TimeSpan.FromSeconds(3.0))
		{
			_restoredPosition = _player.Position;
			_resumeOnNextLoad = true;
		}
	}

	/// <summary>The song that waits for YouTube or the internet to come back, and since when.</summary>
	private (string Id, DateTime Since)? _waiting;

	/// <summary>Music starting by itself long after it stopped would be a fright.</summary>
	private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(10);

	/// <summary>It isn't the song: stays on it and asks again when the wait is over, unless the person does something else.</summary>
	private async Task WaitAndRetryAsync(Track failed, string message, TimeSpan wait)
	{
		CancellationToken token = _loadCts?.Token ?? CancellationToken.None;
		bool first = _waiting?.Id != failed.Id;
		if (first)
		{
			_waiting = (failed.Id, DateTime.UtcNow);
		}
		if (DateTime.UtcNow + wait - _waiting!.Value.Since > LongestWait)
		{
			_waiting = null;
			this.PlaybackError?.Invoke(this, message);
			return;
		}
		if (first)
		{
			this.PlaybackError?.Invoke(this, message + " " + L.F("Tento de novo sozinho em {0}.", $"{(int)wait.TotalMinutes}:{wait.Seconds:00}"));
		}
		await Task.Delay(wait, token);
		if (!token.IsCancellationRequested && _queue.Current?.Id == failed.Id && _player.State == PlayerState.Error)
		{
			KeepPlace();
			await LoadCurrentAsync();
		}
	}

	private async Task OnFailedAsync(PlaybackFailure failure)
	{
		Track? failed = _queue.Current;
		if (failure.RetryAfter is TimeSpan wait && (object?)failed != null)
		{
			await WaitAndRetryAsync(failed, failure.Message, wait);
			return;
		}
		_waiting = null;
		if ((object?)failed != null && _swappedFrom.TryGetValue(failed.Id, out Track? video))
		{
			// the audio version would not play: go back to the music video, quietly
			_swappedFrom.Remove(failed.Id);
			if (_keepVideo.Count >= 2048)
			{
				_keepVideo.Clear();
			}
			_keepVideo.Add(video.Id);
			_queue.Update(_queue.CurrentIndex, video);
			await LoadCurrentAsync();
			return;
		}
		string message = failure.Message;
		if (failure.IsNotAvailable && AlternativesResolver != null && (object?)failed != null && !failed.IsDemo && !failed.IsLocal)
		{
			if (_tryingAlternative != failed.Id)
			{
				_alternatives.Clear();
				CancellationToken token = _loadCts?.Token ?? CancellationToken.None;
				try
				{
					foreach (Track other in await AlternativesResolver(failed, token))
					{
						_alternatives.Enqueue(other);
					}
				}
				catch (Exception ex) when (!(ex is OutOfMemoryException))
				{
					// no search right now: the error below is shown
				}
				if (token.IsCancellationRequested || (object?)_queue.Current != failed)
				{
					return; // another song was picked meanwhile
				}
			}
			if (_alternatives.TryDequeue(out Track? twin))
			{
				_tryingAlternative = twin.Id;
				if (IsSuggested(failed.Id))
				{
					MarkSuggested(twin.Id);
				}
				_keepVideo.Add(twin.Id);
				_queue.Update(_queue.CurrentIndex, twin);
				await LoadCurrentAsync();
				return;
			}
			_tryingAlternative = null;
			message = L.T("O YouTube não libera esta versão da música para a sua internet, e não encontrei outra igual.");
		}
		_consecutiveFailures++;
		this.PlaybackError?.Invoke(this, message);
		if (failure.IsNotEmbeddable && _queue.HasNext && _consecutiveFailures < _queue.Items.Count)
		{
			await NextAsync();
		}
	}

	private async Task SafeAsync(Func<Task> action)
	{
		try
		{
			await action();
		}
		catch (OperationCanceledException)
		{
			// another song or list took its place
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			this.PlaybackError?.Invoke(this, L.T("Falha ao controlar a reprodução."));
		}
	}
}
