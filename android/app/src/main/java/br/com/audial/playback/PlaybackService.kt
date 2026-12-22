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
import kotlinx.coroutines.withContext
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
    private var blockedWait: Job? = null
    private var blockedTries = 0
    /** Músicas recusadas puladas em seguida: depois de [MAX_SKIPS], para (uma rádio inteira pode vir recusada). */
    private var skipsInARow = 0

    /** Uma nova tentativa por música quando o link falha (403, link vencido). */
    private val retried = HashSet<String>()

    override fun onCreate() {
        super.onCreate()
        // cada abertura usa o cliente do YouTube da vez (ele é trocado quando as conexões ficam presas)
        val http = DataSource.Factory { OkHttpDataSource.Factory(Http.youtube).createDataSource() }
        // o que o modo estrada adiantou toca do arquivo (com ou sem rede); o resto, do link do YouTube
        val any = androidx.media3.datasource.DefaultDataSource.Factory(this, http)
        val resolving = ResolvingDataSource.Factory(any) { spec ->
            val id = MediaItems.videoIdOf(spec.uri) ?: return@Factory spec
            RoadMode.fileFor(id)?.let { return@Factory spec.withUri(android.net.Uri.fromFile(it)) }
            spec.withUri(android.net.Uri.parse(StreamResolver.resolve(id)))
        }
        player = ExoPlayer.Builder(this, Sound.renderersFactory(this))
            .setMediaSourceFactory(DefaultMediaSourceFactory(resolving).setLoadErrorHandlingPolicy(noBlindRetries))
            .setAudioAttributes(
                AudioAttributes.Builder().setUsage(C.USAGE_MEDIA).setContentType(C.AUDIO_CONTENT_TYPE_MUSIC).build(),
                true,
            )
            .setHandleAudioBecomingNoisy(true)
            .setWakeMode(C.WAKE_MODE_NETWORK)
            .build()
        player.addListener(listener)
        // ligou o modo estrada com a fila já tocando: adianta na hora, sem esperar a troca de música
        scope.launch { Settings.changes.collect { roadQueueChanged() } }
        scope.launch { RoadMode.online.collect { online -> if (!online) skipToRoadReady() } }
        scope.launch {
            while (true) { kotlinx.coroutines.delay(15_000); if (player.isPlaying) saveForRoad() }
        }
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

    /**
     * O ExoPlayer tenta o mesmo carregamento de novo sozinho (com o mesmo link). Para link recusado (403/410) ou
     * vídeo recusado isso só gasta tempo e pedidos: o erro sobe na hora e o [listener] decide (link novo, pular, esperar).
     */
    private companion object { const val MAX_SKIPS = 5 }

    private val noBlindRetries = object : androidx.media3.exoplayer.upstream.DefaultLoadErrorHandlingPolicy() {
        override fun getRetryDelayMsFor(info: androidx.media3.exoplayer.upstream.LoadErrorHandlingPolicy.LoadErrorInfo): Long {
            val final = generateSequence<Throwable>(info.exception) { it.cause }.any {
                it is StreamResolver.Unplayable || it is StreamResolver.Blocked ||
                    (it is androidx.media3.datasource.HttpDataSource.InvalidResponseCodeException && it.responseCode in setOf(403, 410))
            }
            return if (final) C.TIME_UNSET else super.getRetryDelayMsFor(info)
        }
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
            blockedWait?.cancel()
            mediaItem?.let { Library.onPlayed(MediaItems.toTrack(it)) }
            roadQueueChanged()
            skipToRoadReady()
            if (player.currentMediaItemIndex >= player.mediaItemCount - 3) continuePlaying()
            swapNextForSongVersion()
        }

        override fun onTimelineChanged(timeline: androidx.media3.common.Timeline, reason: Int) {
            if (reason == Player.TIMELINE_CHANGE_REASON_PLAYLIST_CHANGED && player.mediaItemCount > 0 &&
                player.currentMediaItemIndex >= player.mediaItemCount - 3
            ) continuePlaying()
            if (reason == Player.TIMELINE_CHANGE_REASON_PLAYLIST_CHANGED) roadQueueChanged()
        }

        override fun onIsPlayingChanged(isPlaying: Boolean) {
            if (isPlaying) { blockedTries = 0; skipsInARow = 0 } else saveForRoad()
        }

        override fun onPlayerError(error: PlaybackException) {
            val item = player.currentMediaItem ?: return
            Log.w("Audial", "ExoPlayer: ${error.errorCodeName} ${error.message}")
            StreamResolver.forget(item.mediaId)
            // sem sinal: pula para a próxima que o modo estrada adiantou (sem erro e sem mexer na fila)
            if (!RoadMode.online.value && RoadMode.enabled) { skipToRoadReady(force = true); return }
            val causes = generateSequence<Throwable>(error) { it.cause }.toList()
            if (causes.any { it is StreamResolver.Blocked }) return waitForYouTube()
            val unplayable = causes.any { it is StreamResolver.Unplayable }
            // o link pode ter vencido ou a conexão ficou presa: uma tentativa com link e conexão novos
            // (vídeo recusado de vez pula direto: o resolvedor já tentou com identidade nova)
            if (!unplayable && retried.add(item.mediaId)) {
                Http.renewYouTube(Http.youtube)
                val at = player.currentPosition
                player.prepare()
                player.seekTo(at) // sem play(): quem estava pausado continua pausado
            } else if (unplayable && ++skipsInARow > MAX_SKIPS) {
                Log.w("Audial", "$MAX_SKIPS músicas recusadas seguidas: parei")
                skipsInARow = 0
            } else if (player.hasNextMediaItem()) {
                player.seekToNextMediaItem()
                player.prepare()
            }
        }
    }

    /**
     * O YouTube está recusando tudo: fica nesta música e tenta de novo com espera crescente (15 s, 30 s, 1 min, 2 min),
     * em vez de pular a fila inteira. Se continuar recusando, para e deixa o erro na tela.
     */
    private fun waitForYouTube() {
        if (blockedWait?.isActive == true) return
        if (blockedTries >= 4) { blockedTries = 0; Log.w("Audial", "YouTube segue recusando: parei"); return }
        val wait = 15_000L shl blockedTries++
        Log.w("Audial", "YouTube recusando tudo: nova tentativa em ${wait / 1000} s")
        blockedWait = scope.launch {
            kotlinx.coroutines.delay(wait)
            player.prepare()
        }
    }

    /** O autoplay da sessão: começa no estilo da música escolhida e continua enquanto as sugeridas tocam. */
    private var autoplay: br.com.audial.data.Autoplay? = null

    /**
     * "Continuar tocando": quando começa a última da fila, entram as próximas no jeito do YouTube (pedrada atrás da
     * outra, no mesmo estilo), uma a uma, 8 por vez, quando faltam 3; marcadas como sugeridas. Se o autoplay não achar nada, a
     * rádio do YouTube Music.
     */
    private fun continuePlaying() {
        if (!Settings.continuePlaying || continueJob?.isActive == true) return
        if (player.mediaItemCount == 0 || player.repeatMode != Player.REPEAT_MODE_OFF) return
        // continua do fim da fila (faltando 3, a fila ganha mais 8: sempre tem o que vem a seguir)
        val last = player.getMediaItemAt(player.mediaItemCount - 1)
        continueJob = scope.launch {
            val seed = MediaItems.toTrack(last)
            // a última da fila foi escolhida pela pessoa: o estilo recomeça dela
            val auto = autoplay.takeIf { MediaItems.isSuggested(last) } ?: br.com.audial.data.Autoplay.forSeed(seed).also { autoplay = it }
            val skip = ((0 until player.mediaItemCount).map { player.getMediaItemAt(it).mediaId } +
                Library.history.value.take(30).map { it.id }).toMutableSet()
            var current = seed
            var added = 0
            while (added < 8 && player.currentMediaItem != null) {
                val next = kotlinx.coroutines.withTimeoutOrNull(12_000) { auto.next(current, skip) } ?: break
                skip += next.id
                player.addMediaItem(MediaItems.fromTrack(next, suggested = true))
                if (player.currentMediaItemIndex + 1 == player.mediaItemCount - 1) swapNextForSongVersion()
                current = next
                added++
            }
            Log.i("Audial", "Continuar tocando: $added no jeito do YouTube depois de ${seed.title}")
            if (added == 0) {
                val radio = runCatching { YouTubeMusic.radio(seed.id) }.getOrDefault(emptyList()).filter { it.id !in skip }.take(20)
                if (radio.isNotEmpty() && player.mediaItemCount > 0 && player.getMediaItemAt(player.mediaItemCount - 1).mediaId == seed.id) {
                    player.addMediaItems(radio.map { MediaItems.fromTrack(it, suggested = true) })
                    swapNextForSongVersion()
                }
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
        // já adiantada pelo modo estrada: fica como está (trocar jogaria fora o arquivo)
        if (RoadMode.has(next.mediaId)) return prefetchNext(index)
        scope.launch {
            val track = MediaItems.toTrack(next)
            val song = withTimeoutOrNull(6_000) { runCatching { YouTubeMusic.songVersion(track) }.getOrNull() } ?: return@launch
            if (index < player.mediaItemCount && player.getMediaItemAt(index).mediaId == next.mediaId) {
                player.replaceMediaItem(index, MediaItems.fromTrack(song.copy(album = song.album ?: track.album), MediaItems.isSuggested(next)))
            }
        }.invokeOnCompletion { prefetchNext(index) }
    }

    /** Avisa o modo estrada da fila (da que toca em diante) e salva a fila inteira para sobreviver ao app morto. */
    private fun roadQueueChanged() {
        if (!RoadMode.enabled) return
        val from = player.currentMediaItemIndex.coerceAtLeast(0)
        RoadMode.queueChanged((from until player.mediaItemCount).map { MediaItems.toTrack(player.getMediaItemAt(it)) })
        saveForRoad()
    }

    private fun saveForRoad() {
        if (!RoadMode.enabled || player.mediaItemCount == 0) return
        val items = (0 until player.mediaItemCount).map(player::getMediaItemAt)
        RoadMode.saveQueue(RoadMode.SavedQueue(items.map(MediaItems::toTrack), items.map(MediaItems::isSuggested), player.currentMediaItemIndex, player.currentPosition))
    }

    /**
     * Sem sinal e a música da vez não foi adiantada: vai para a próxima que foi (a ordem da fila não muda). Sem
     * [force], só se ela ainda não começou a tocar (o que já carregou toca até o fim).
     */
    private fun skipToRoadReady(force: Boolean = false) {
        if (RoadMode.online.value || !RoadMode.enabled || player.mediaItemCount == 0) return
        val cur = player.currentMediaItemIndex
        if (RoadMode.has(player.getMediaItemAt(cur).mediaId)) return
        if (!force && player.isPlaying && player.bufferedPosition > player.currentPosition + 5_000) return
        val next = (cur + 1 until player.mediaItemCount).firstOrNull { RoadMode.has(player.getMediaItemAt(it).mediaId) }
        if (next == null) { Log.i("Audial", "Sem sinal e nada adiantado depois desta"); return }
        Log.i("Audial", "Sem sinal: pulei para a próxima adiantada (${next - cur} à frente)")
        val play = player.playWhenReady
        player.seekTo(next, 0)
        player.prepare()
        player.playWhenReady = play
    }

    /** Busca já o link da próxima, para a troca de faixa ser instantânea (uma só, sem insistir). */
    private fun prefetchNext(index: Int) {
        if (index >= player.mediaItemCount || StreamResolver.looksBlocked) return
        val id = player.getMediaItemAt(index).mediaId
        if (RoadMode.has(id) || !RoadMode.online.value) return
        scope.launch(Dispatchers.IO) { runCatching { StreamResolver.resolve(id) } }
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
