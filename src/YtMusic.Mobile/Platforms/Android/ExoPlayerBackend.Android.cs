using Android.OS;
using AndroidX.Media3.Common;
using AndroidX.Media3.ExoPlayer;
using YtMusic.App.Platform.Audio;
using YtMusic.Core.Models;
// as constantes do Player do Java (STATE_*, COMMAND_*) ficam em XxxPlayer.InterfaceConsts na ligação C#
using AudialPlayer = YtMusic.Core.Abstractions.IPlayer;

namespace YtMusic.Mobile.Platforms.Android;

/// <summary>
/// O IPlayer do Audial sobre o ExoPlayer (Media3). Toca o mesmo áudio que o Windows (Opus/AAC do StreamResolver).
/// Mora na thread principal; o PlaybackService publica este mesmo ExoPlayer na MediaSession, então a notificação,
/// a tela de bloqueio e o fone Bluetooth mandam nele.
/// </summary>
internal sealed class ExoPlayerBackend : Java.Lang.Object, AudialPlayer, IPlayerListener
{
	private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(500);

	private readonly StreamResolver _streams;

	private readonly Handler _main = new Handler(Looper.MainLooper!);

	private readonly IExoPlayer _exo;

	private PlayerState _state = PlayerState.Idle;

	private Track? _track;

	private bool _ticking;

	public ExoPlayerBackend(StreamResolver streams)
	{
		_streams = streams;
		var attributes = new AudioAttributes.Builder()
			.SetUsage(C.UsageMedia)!
			.SetContentType(C.AudioContentTypeMusic)!
			.Build()!;
		_exo = new ExoPlayerBuilder(global::Android.App.Application.Context)
			// pausa quando outro app toca e quando o fone é tirado
			.SetAudioAttributes(attributes, true)!
			.SetHandleAudioBecomingNoisy(true)!
			.SetWakeMode(C.WakeModeNetwork)!
			.Build()!;
		_exo.AddListener(this);
		Current = this;
	}

	/// <summary>O player vivo (o PlaybackService pega daqui para a MediaSession).</summary>
	public static ExoPlayerBackend? Current { get; private set; }

	/// <summary>O ExoPlayer em si, para a MediaSession.</summary>
	public IExoPlayer Exo => _exo;

	/// <summary>Próxima/anterior pedidas pela notificação, tela de bloqueio ou fone (o coordenador decide o que tocar).</summary>
	public Func<Task>? NextRequested { get; set; }

	public Func<Task>? PreviousRequested { get; set; }

	public string Name => "ExoPlayer";

	public PlayerState State => _state;

	public TimeSpan Position => TimeSpan.FromMilliseconds(Math.Max(0, _exo.CurrentPosition));

	public TimeSpan Duration
	{
		get
		{
			long ms = _exo.Duration;
			return ms > 0 ? TimeSpan.FromMilliseconds(ms) : _track?.Duration ?? TimeSpan.Zero;
		}
	}

	public event EventHandler<PlayerState>? StateChanged;

	public event EventHandler? PositionChanged;

	public event EventHandler? TrackEnded;

	public event EventHandler<PlaybackFailure>? Failed;

	public async Task LoadAndPlayAsync(Track track, CancellationToken ct)
	{
		_track = track;
		SetState(PlayerState.Loading);
		string url;
		try
		{
			url = await _streams.GetAudioUrlAsync(track.Id, ct);
		}
		catch (System.OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex)
		{
			YtMusic.App.App.Diagnose($"Stream de {track.Id} falhou: {ex.Message}");
			SetState(PlayerState.Error);
			Failed?.Invoke(this, new PlaybackFailure(ex.Message, false));
			return;
		}
		ct.ThrowIfCancellationRequested();
		var metadata = new MediaMetadata.Builder()
			.SetTitle(track.Title)!
			.SetArtist(track.Artist)!
			.SetAlbumTitle(track.Album)!;
		if (track.ArtworkUrl != null)
		{
			metadata.SetArtworkUri(global::Android.Net.Uri.Parse(track.ArtworkUrl));
		}
		var item = new MediaItem.Builder()
			.SetMediaId(track.Id)!
			.SetUri(url)!
			.SetMediaMetadata(metadata.Build()!)!
			.Build()!;
		_exo.SetMediaItem(item);
		_exo.Prepare();
		_exo.Play();
		StartTicking();
	}

	public Task PauseAsync()
	{
		_exo.Pause();
		return Task.CompletedTask;
	}

	public Task ResumeAsync()
	{
		_exo.Play();
		StartTicking();
		return Task.CompletedTask;
	}

	public Task SeekAsync(TimeSpan position)
	{
		_exo.SeekTo((long)position.TotalMilliseconds);
		PositionChanged?.Invoke(this, EventArgs.Empty);
		return Task.CompletedTask;
	}

	public Task SetVolumeAsync(double volume)
	{
		_exo.Volume = (float)Math.Clamp(volume, 0, 1);
		return Task.CompletedTask;
	}

	void IPlayerListener.OnPlaybackStateChanged(int playbackState)
	{
		if (playbackState == global::AndroidX.Media3.Common.ForwardingPlayer.InterfaceConsts.StateEnded)
		{
			SetState(PlayerState.Ended);
			TrackEnded?.Invoke(this, EventArgs.Empty);
		}
		else if (playbackState == global::AndroidX.Media3.Common.ForwardingPlayer.InterfaceConsts.StateBuffering && _exo.PlayWhenReady)
		{
			SetState(PlayerState.Loading);
		}
		else if (playbackState == global::AndroidX.Media3.Common.ForwardingPlayer.InterfaceConsts.StateReady)
		{
			SetState(_exo.IsPlaying ? PlayerState.Playing : PlayerState.Paused);
		}
	}

	void IPlayerListener.OnIsPlayingChanged(bool isPlaying)
	{
		if (isPlaying)
		{
			SetState(PlayerState.Playing);
			StartTicking();
		}
		else if (_exo.PlaybackState == global::AndroidX.Media3.Common.ForwardingPlayer.InterfaceConsts.StateReady)
		{
			SetState(PlayerState.Paused);
		}
	}

	void IPlayerListener.OnPlayerError(PlaybackException? error)
	{
		YtMusic.App.App.Diagnose($"ExoPlayer: {error?.ErrorCodeName} {error?.Message}");
		if (_track != null)
		{
			// o link do YouTube pode ter vencido: a próxima tentativa pede outro
			_streams.Forget(_track.Id);
		}
		SetState(PlayerState.Error);
		Failed?.Invoke(this, new PlaybackFailure(error?.Message ?? error?.ErrorCodeName ?? "erro", false));
	}

	private void SetState(PlayerState state)
	{
		if (_state == state)
		{
			return;
		}
		_state = state;
		StateChanged?.Invoke(this, state);
	}

	/// <summary>Avisa a posição a cada meio segundo enquanto toca (a barra de progresso e a letra usam).</summary>
	private void StartTicking()
	{
		if (_ticking)
		{
			return;
		}
		_ticking = true;
		_main.PostDelayed(OnTick, (long)Tick.TotalMilliseconds);
	}

	private void OnTick()
	{
		PositionChanged?.Invoke(this, EventArgs.Empty);
		if (_exo.IsPlaying || _state == PlayerState.Loading)
		{
			_main.PostDelayed(OnTick, (long)Tick.TotalMilliseconds);
		}
		else
		{
			_ticking = false;
		}
	}
}
