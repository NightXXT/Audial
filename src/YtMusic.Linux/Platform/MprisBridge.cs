using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;

namespace YtMusic.Linux.Platform;

/// <summary>
/// Liga o <see cref="MprisServer"/> ao app: guarda uma foto do que está tocando (o D-Bus lê de outra thread) e leva
/// os comandos das teclas de mídia para a thread da tela. Começa sozinho no App.OnLaunched; no Windows não há
/// D-Bus e ele só fica quieto.
/// </summary>
public sealed class MprisBridge : IMprisHost, IDisposable
{
	private readonly PlaybackCoordinator _playback;
	private readonly ISound _player;
	private readonly IUiDispatcher _ui;
	private readonly AppSettings _settings;
	private readonly MprisServer _server;

	private volatile string _status = "Stopped";
	private volatile string _loop = "None";
	private volatile bool _shuffle;
	private volatile MprisTrack? _track;
	private double _volume;
	private long _positionUs;
	private TimeSpan _lastPosition;
	private DateTime _lastPositionAt = DateTime.UtcNow;

	public MprisBridge(PlaybackCoordinator playback, ISound player, IUiDispatcher ui, AppSettings settings)
	{
		_playback = playback;
		_player = player;
		_ui = ui;
		_settings = settings;
		_server = new MprisServer(this) { Log = YtMusic.App.App.Diagnose };
		_player.StateChanged += (_, _) => Refresh();
		_player.PositionChanged += (_, _) => OnPosition();
		_playback.CurrentTrackChanged += (_, _) => Refresh();
		_playback.ModesChanged += (_, _) => Refresh();
		Refresh();
	}

	public Task<bool> StartAsync() => _server.StartAsync();

	/// <summary>Chame depois de mudar o volume pela barra do app.</summary>
	public void Refresh()
	{
		Track? t = _playback.CurrentTrack;
		_track = t == null ? null : new MprisTrack(t.Id, t.Title, t.Artist, t.Album ?? "",
			(long)((_player.Duration > TimeSpan.Zero ? _player.Duration : t.Duration ?? TimeSpan.Zero).TotalMilliseconds * 1000), t.ArtworkUrl);
		_status = _player.State switch
		{
			PlayerState.Playing or PlayerState.Loading => "Playing",
			PlayerState.Paused => "Paused",
			_ => t == null ? "Stopped" : "Paused",
		};
		_loop = _playback.Repeat switch
		{
			RepeatMode.One => "Track",
			RepeatMode.All => "Playlist",
			_ => "None",
		};
		_shuffle = _playback.Shuffle;
		Volatile.Write(ref _volume, _settings.Volume);
		Interlocked.Exchange(ref _positionUs, (long)(_player.Position.TotalMilliseconds * 1000));
		_server.NotifyChanged();
		Changed?.Invoke();
	}

	/// <summary>Depois de cada <see cref="Refresh"/> (música, tocar/pausar, modos, volume): a bandeja se atualiza por aqui.</summary>
	public event Action? Changed;

	/// <summary>A posição anda sozinha (o MPRIS não quer aviso por segundo); só um pulo vira o sinal Seeked.</summary>
	private void OnPosition()
	{
		TimeSpan now = _player.Position;
		Interlocked.Exchange(ref _positionUs, (long)(now.TotalMilliseconds * 1000));
		TimeSpan expected = _lastPosition + (_status == "Playing" ? DateTime.UtcNow - _lastPositionAt : TimeSpan.Zero);
		bool jumped = Math.Abs((now - expected).TotalSeconds) > 1.5;
		_lastPosition = now;
		_lastPositionAt = DateTime.UtcNow;
		if (_track != null && _player.Duration > TimeSpan.Zero && _track.LengthUs != (long)(_player.Duration.TotalMilliseconds * 1000))
		{
			Refresh(); // a duração real chegou depois da música começar
		}
		if (jumped)
		{
			_server.NotifySeeked();
		}
	}

	public string PlaybackStatus => _status;

	public string LoopStatus => _loop;

	public bool Shuffle => _shuffle;

	public double Volume => Volatile.Read(ref _volume);

	public long PositionUs => Interlocked.Read(ref _positionUs);

	public MprisTrack? Track => _track;

	public bool CanGoNext => _track != null;

	public bool CanGoPrevious => _track != null;

	private void OnUi(Func<Task> action)
	{
		_ui.Post(async () =>
		{
			try
			{
				await action();
			}
			catch (Exception ex)
			{
				YtMusic.App.App.Diagnose("MPRIS: comando falhou: " + ex.Message);
			}
		});
	}

	public void Raise() => _ui.Post(App.ShowMainWindow);

	public void Quit() => _ui.Post(App.Quit);

	public void Play() => OnUi(() => _status == "Playing" || _track == null ? Task.CompletedTask : _playback.TogglePlayPauseAsync());

	public void Pause() => OnUi(() => _status != "Playing" ? Task.CompletedTask : _playback.TogglePlayPauseAsync());

	public void PlayPause() => OnUi(() => _track == null ? Task.CompletedTask : _playback.TogglePlayPauseAsync());

	public void Stop() => Pause();

	public void Next() => OnUi(() => _playback.NextAsync());

	public void Previous() => OnUi(() => _playback.PreviousAsync());

	public void SeekBy(long offsetUs)
	{
		OnUi(() =>
		{
			TimeSpan target = _player.Position + TimeSpan.FromMilliseconds(offsetUs / 1000.0);
			if (_player.Duration > TimeSpan.Zero && target >= _player.Duration)
			{
				return _playback.NextAsync(); // a especificação: passar do fim = próxima
			}
			return _playback.SeekAsync(target < TimeSpan.Zero ? TimeSpan.Zero : target);
		});
	}

	public void SetPosition(string trackId, long positionUs)
	{
		OnUi(() =>
		{
			MprisTrack? t = _track;
			TimeSpan target = TimeSpan.FromMilliseconds(positionUs / 1000.0);
			// pedido para outra música (velho) ou fora da duração: ignorar, como manda a especificação
			if (t == null || trackId != MprisServer.TrackPath(t.Id) || target < TimeSpan.Zero || (_player.Duration > TimeSpan.Zero && target > _player.Duration))
			{
				return Task.CompletedTask;
			}
			return _playback.SeekAsync(target);
		});
	}

	public void SetLoopStatus(string status)
	{
		_ui.Post(() =>
		{
			_playback.Repeat = status switch
			{
				"Track" => RepeatMode.One,
				"Playlist" => RepeatMode.All,
				_ => RepeatMode.Off,
			};
		});
	}

	public void SetShuffle(bool on) => _ui.Post(() => _playback.Shuffle = on);

	public void SetVolume(double volume)
	{
		OnUi(async () =>
		{
			_settings.Volume = volume;
			await _playback.SetVolumeAsync(volume);
			Refresh();
		});
	}

	public void Dispose() => _server.Dispose();
}
