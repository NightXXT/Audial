package br.com.audial.playback

import android.app.PendingIntent
import android.content.Intent
import android.util.Log
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.datasource.DataSource
import androidx.media3.datasource.ResolvingDataSource
import androidx.media3.datasource.okhttp.OkHttpDataSource
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.source.DefaultMediaSourceFactory
import androidx.media3.session.MediaSession
import androidx.media3.session.MediaSessionService
import br.com.audial.MainActivity
import br.com.audial.data.YouTubeMusic
import br.com.audial.net.Http
import com.google.common.util.concurrent.Futures
import com.google.common.util.concurrent.ListenableFuture
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Serviço de primeiro plano da música: o ExoPlayer com a fila toda, a MediaSession (notificação, tela de bloqueio,
 * fone Bluetooth, Android Auto) e o "continuar tocando" quando a fila acaba. Fica vivo com a tela desligada.
 */
class PlaybackService : MediaSessionService() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var session: MediaSession? = null
    private lateinit var player: ExoPlayer
    private var continueJob: Job? = null
    /** Uma nova tentativa por música quando o link falha (403, link vencido). */
    private val retried = HashSet<String>()

    override fun onCreate() {
        super.onCreate()
        // cada abertura usa o cliente do YouTube da vez (ele é trocado quando as conexões ficam presas)
        val http = DataSource.Factory { OkHttpDataSource.Factory(Http.youtube).createDataSource() }
        val resolving = ResolvingDataSource.Factory(http) { spec ->
            val id = MediaItems.videoIdOf(spec.uri) ?: return@Factory spec
            spec.withUri(android.net.Uri.parse(StreamResolver.resolve(id)))
        }
        player = ExoPlayer.Builder(this, Sound.renderersFactory(this))
            .setMediaSourceFactory(DefaultMediaSourceFactory(resolving))
            .setAudioAttributes(
                AudioAttributes.Builder().setUsage(C.USAGE_MEDIA).setContentType(C.AUDIO_CONTENT_TYPE_MUSIC).build(),
                true,
            )
            .setHandleAudioBecomingNoisy(true)
            .setWakeMode(C.WAKE_MODE_NETWORK)
            .build()
        player.addListener(listener)
        val open = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        // o "A" do Audial na barra de status
        setMediaNotificationProvider(
            androidx.media3.session.DefaultMediaNotificationProvider.Builder(this).build().apply { setSmallIcon(br.com.audial.R.drawable.ic_notification) },
        )
        session = MediaSession.Builder(this, player)
            .setSessionActivity(open)
            .setCallback(callback)
            .build()
    }

    override fun onGetSession(controllerInfo: MediaSession.ControllerInfo): MediaSession? = session

    private val callback = object : MediaSession.Callback {
        // os itens chegam do controlador sem endereço: refaz o "audial://yt/<id>" de cada um
        override fun onAddMediaItems(
            mediaSession: MediaSession,
            controller: MediaSession.ControllerInfo,
            mediaItems: MutableList<MediaItem>,
        ): ListenableFuture<MutableList<MediaItem>> =
            Futures.immediateFuture(mediaItems.map(MediaItems::withUri).toMutableList())
    }

    private val listener = object : Player.Listener {
        override fun onMediaItemTransition(mediaItem: MediaItem?, reason: Int) {
            retried.clear()
            mediaItem?.let { Library.onPlayed(MediaItems.toTrack(it)) }
            if (player.currentMediaItemIndex >= player.mediaItemCount - 1) continuePlaying()
            swapNextForSongVersion()
        }

        override fun onTimelineChanged(timeline: androidx.media3.common.Timeline, reason: Int) {
            if (reason == Player.TIMELINE_CHANGE_REASON_PLAYLIST_CHANGED && player.mediaItemCount > 0 &&
                player.currentMediaItemIndex >= player.mediaItemCount - 1
            ) continuePlaying()
        }

        override fun onPlayerError(error: PlaybackException) {
            val item = player.currentMediaItem ?: return
            Log.w("Audial", "ExoPlayer: ${error.errorCodeName} ${error.message}")
            StreamResolver.forget(item.mediaId)
            // o link pode ter vencido ou a conexão ficou presa: uma tentativa com link e conexão novos
            if (retried.add(item.mediaId)) {
                Http.renewYouTube(Http.youtube)
                val at = player.currentPosition
                player.prepare()
                player.seekTo(at)
                player.play()
            } else if (player.hasNextMediaItem()) {
                player.seekToNextMediaItem()
                player.prepare()
                player.play()
            }
        }
    }

    /** "Continuar tocando": quando começa a última da fila, o rádio dela entra depois (marcado como sugerido). */
    private fun continuePlaying() {
        if (!Settings.continuePlaying || continueJob?.isActive == true) return
        val last = player.currentMediaItem ?: return
        if (player.repeatMode != Player.REPEAT_MODE_OFF) return
        continueJob = scope.launch {
            val inQueue = (0 until player.mediaItemCount).map { player.getMediaItemAt(it).mediaId }.toSet()
            val radio = runCatching { YouTubeMusic.radio(last.mediaId) }.getOrDefault(emptyList())
                .filter { it.id !in inQueue }.take(20)
            if (radio.isNotEmpty() && player.currentMediaItem?.mediaId == last.mediaId) {
                player.addMediaItems(radio.map { MediaItems.fromTrack(it, suggested = true) })
            }
        }
    }

    /**
     * Um clipe na fila dá lugar à versão de áudio oficial da mesma música (sem introdução nem esquete, e a letra
     * sincronizada bate com ela). Feito para a próxima da fila, enquanto a atual toca.
     */
    private fun swapNextForSongVersion() {
        val index = player.currentMediaItemIndex + 1
        if (index >= player.mediaItemCount) return
        val next = player.getMediaItemAt(index)
        scope.launch {
            val track = MediaItems.toTrack(next)
            val song = withTimeoutOrNull(6_000) { runCatching { YouTubeMusic.songVersion(track) }.getOrNull() } ?: return@launch
            if (index < player.mediaItemCount && player.getMediaItemAt(index).mediaId == next.mediaId) {
                player.replaceMediaItem(index, MediaItems.fromTrack(song.copy(album = song.album ?: track.album), MediaItems.isSuggested(next)))
            }
        }
    }

    override fun onTaskRemoved(rootIntent: Intent?) {
        // tirou o app dos recentes com a música parada: o serviço vai junto
        val p = session?.player
        if (p == null || !p.playWhenReady || p.mediaItemCount == 0) stopSelf()
    }

    override fun onDestroy() {
        scope.cancel()
        session?.run {
            player.release()
            release()
        }
        session = null
        super.onDestroy()
    }
}
