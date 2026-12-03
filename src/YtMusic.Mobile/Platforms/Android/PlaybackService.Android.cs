using Android.App;
using Android.Content;
using Android.Content.PM;
using AndroidX.Media3.Common;
using AndroidX.Media3.Session;

namespace YtMusic.Mobile.Platforms.Android;

/// <summary>
/// Serviço de primeiro plano da música: mantém o som com a tela desligada e mostra a notificação do Media3
/// (capa, tocar/pausar, próxima/anterior), que também vale para a tela de bloqueio e o fone Bluetooth.
/// </summary>
[Service(Name = "br.com.audial.PlaybackService", Exported = true, ForegroundServiceType = ForegroundService.TypeMediaPlayback)]
[IntentFilter(new[] { "androidx.media3.session.MediaSessionService" })]
public sealed class PlaybackService : MediaSessionService
{
	private MediaSession? _session;

	public override void OnCreate()
	{
		base.OnCreate();
		if (ExoPlayerBackend.Current is ExoPlayerBackend backend)
		{
			_session = new MediaSession.Builder(this, new QueueAwarePlayer(backend)).Build();
		}
	}

	public override MediaSession? OnGetSession(MediaSession.ControllerInfo? controllerInfo) => _session;

	public override void OnTaskRemoved(Intent? rootIntent)
	{
		// tirou o app da lista de recentes com a música parada: o serviço vai junto
		IPlayer? player = _session?.Player;
		if (player == null || !player.PlayWhenReady || player.MediaItemCount == 0)
		{
			StopSelf();
		}
	}

	public override void OnDestroy()
	{
		_session?.Release();
		_session = null;
		base.OnDestroy();
	}

	/// <summary>
	/// O ExoPlayer só conhece a música atual; a fila é do PlaybackCoordinator. Este embrulho liga próxima/anterior
	/// da notificação ao coordenador e mostra esses botões sempre.
	/// </summary>
	private sealed class QueueAwarePlayer : ForwardingPlayer
	{
		private readonly ExoPlayerBackend _backend;

		public QueueAwarePlayer(ExoPlayerBackend backend)
			: base(backend.Exo)
		{
			_backend = backend;
		}

		public override PlayerCommands? AvailableCommands => base.AvailableCommands?.BuildUpon()!
			.Add(global::AndroidX.Media3.Common.ForwardingPlayer.InterfaceConsts.CommandSeekToNext)!
			.Add(global::AndroidX.Media3.Common.ForwardingPlayer.InterfaceConsts.CommandSeekToPrevious)!
			.Build();

		public override bool IsCommandAvailable(int command) =>
			command == global::AndroidX.Media3.Common.ForwardingPlayer.InterfaceConsts.CommandSeekToNext
			|| command == global::AndroidX.Media3.Common.ForwardingPlayer.InterfaceConsts.CommandSeekToPrevious
			|| base.IsCommandAvailable(command);

		public override void SeekToNext() => _ = _backend.NextRequested?.Invoke();

		public override void SeekToPrevious() => _ = _backend.PreviousRequested?.Invoke();
	}
}
