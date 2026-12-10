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
		// o som do Audial (equalizador e som espacial do Windows) entra pela saída de áudio, veja SoundProcessor
		_exo = new ExoPlayerBuilder(global::Android.App.Application.Context, new SoundRenderersFactory(global::Android.App.Application.Context))
			// pausa quando outro app toca e quando o fone é tirado
			.SetAudioAttributes(attributes, true)!
			.SetHandleAudioBecomingNoisy(true)!
			.SetWakeMode(C.WakeModeNetwork)!
			// o ExoPlayer só aceita ser usado na thread do looper dele: fica sempre na principal
			.SetLooper(Looper.MainLooper!)!
			.Build()!;
		_exo.AddListener(this);
		Current = this;
		// app de volta na tela: mostra a posição na hora e volta a avisar
		YtMusic.Mobile.Platform.Power.VisibleChanged += visible =>
		{
			if (visible && (_exo.IsPlaying || _state == PlayerState.Loading))
			{
				ReadTimes();
				PositionChanged?.Invoke(this, EventArgs.Empty);
				StartTicking();
			}
		};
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

	// lidos de qualquer thread: guardados aqui na thread principal (o ExoPlayer recusa leitura de fora dela)
	private TimeSpan _position;

	private TimeSpan _duration;

	public TimeSpan Position
	{
		get
		{
			// com o app escondido o tique para: na thread principal (botões da notificação) lê o valor de agora
			if (Looper.MyLooper() == Looper.MainLooper)
			{
				ReadTimes();
			}
			return _position;
		}
	}

	public TimeSpan Duration => _duration > TimeSpan.Zero ? _duration : _track?.Duration ?? TimeSpan.Zero;

	/// <summary>Copia posição e duração do ExoPlayer (só na thread principal).</summary>
	private void ReadTimes()
	{
		_position = TimeSpan.FromMilliseconds(Math.Max(0, _exo.CurrentPosition));
		long ms = _exo.Duration;
		_duration = ms > 0 ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;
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
			// fora da thread principal: a busca do link é toda rede (YoutubeExplode)
			url = await Task.Run(() => _streams.GetAudioUrlAsync(track.Id, ct), ct);
		}
		catch (System.OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex)
		{
			YtMusic.App.App.Diagnose($"Stream de {track.Id} falhou: {ex}");
			SetState(PlayerState.Error);
			Failed?.Invoke(this, new PlaybackFailure(ex.Message, false));
			return;
		}
		ct.ThrowIfCancellationRequested();
		YtMusic.App.App.Diagnose($"Tocando {track.Id} ({track.Title})");
		await OnMainAsync(() =>
		{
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
			_position = TimeSpan.Zero;
			_duration = TimeSpan.Zero;
			_exo.SetMediaItem(item);
			_exo.Prepare();
			_exo.Play();
			StartTicking();
		});
	}

	public Task PauseAsync() => OnMainAsync(() => _exo.Pause());

	public Task ResumeAsync() => OnMainAsync(() =>
	{
		_exo.Play();
		StartTicking();
	});

	public Task SeekAsync(TimeSpan position) => OnMainAsync(() =>
	{
		_exo.SeekTo((long)position.TotalMilliseconds);
		ReadTimes();
		PositionChanged?.Invoke(this, EventArgs.Empty);
	});

	/// <summary>Roda na thread principal (a do ExoPlayer); de outra thread, posta e espera. Erros vão para o log.</summary>
	private Task OnMainAsync(Action action)
	{
		if (Looper.MyLooper() == Looper.MainLooper)
		{
			try
			{
				action();
				return Task.CompletedTask;
			}
			catch (Exception ex)
			{
				YtMusic.App.App.Diagnose("ExoPlayer: " + ex);
				return Task.FromException(ex);
			}
		}
		var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_main.Post(() =>
		{
			try
			{
				action();
				done.SetResult();
			}
			catch (Exception ex)
			{
				YtMusic.App.App.Diagnose("ExoPlayer: " + ex);
				done.SetException(ex);
			}
		});
		return done.Task;
	}

	public Task SetVolumeAsync(double volume) => OnMainAsync(() => _exo.Volume = (float)Math.Clamp(volume, 0, 1));

	void IPlayerListener.OnPlaybackStateChanged(int playbackState)
	{
		ReadTimes();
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

	/// <summary>
	/// Avisa a posição a cada meio segundo enquanto toca e o app está na tela (a barra de progresso e a letra usam).
	/// Escondido, não avisa: ninguém está olhando, e acordar a CPU duas vezes por segundo gasta bateria à toa.
	/// </summary>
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
		ReadTimes();
		PositionChanged?.Invoke(this, EventArgs.Empty);
		if ((_exo.IsPlaying || _state == PlayerState.Loading) && YtMusic.Mobile.Platform.Power.Visible)
		{
			_main.PostDelayed(OnTick, (long)Tick.TotalMilliseconds);
		}
		else
		{
			_ticking = false;
		}
	}
}
