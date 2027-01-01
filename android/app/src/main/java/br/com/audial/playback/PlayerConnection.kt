package br.com.audial.playback

import android.content.ComponentName
import android.content.Context
import androidx.media3.common.MediaItem
import androidx.media3.common.Player
import androidx.media3.session.MediaController
import androidx.media3.session.SessionToken
import br.com.audial.data.Track
import br.com.audial.data.YouTubeMusic
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

/** Uma fila vista pela tela. */
data class QueueEntry(val track: Track, val suggested: Boolean)

/** O que a tela mostra do player. */
data class PlayerUi(
    val track: Track? = null,
    val isPlaying: Boolean = false,
    val isLoading: Boolean = false,
    val positionMs: Long = 0,
    val durationMs: Long = 0,
    val shuffle: Boolean = false,
    val repeat: Int = Player.REPEAT_MODE_OFF,
    val queue: List<QueueEntry> = emptyList(),
    val index: Int = 0,
    val source: String? = null,
    val error: String? = null,
)

/**
 * A tela fala com o PlaybackService por um MediaController (o mesmo canal da notificação e do fone). Expõe o estado
 * em [state] e as ações da fila.
 */
object PlayerConnection {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var controller: MediaController? = null
    private var connecting: Job? = null
    private var ticker: Job? = null
    private val _state = MutableStateFlow(PlayerUi())

    /** O que a tela mostra: o player do celular, ou o do PC quando ele está sendo controlado ([PcRemote]). */
    val state: StateFlow<PlayerUi> = kotlinx.coroutines.flow.combine(_state, PcRemote.ui, PcRemote.active) { local, pc, active ->
        if (active != null) pc else local
    }.stateIn(scope, kotlinx.coroutines.flow.SharingStarted.Eagerly, PlayerUi())

    /** "Tocando da playlist …": de onde veio a fila. */
    private var source: String? = null

    fun connect(context: Context) {
        if (controller != null) { startTicking(); return } // ficou aberta pelo keepAlive
        if (connecting?.isActive == true) return
        val app = context.applicationContext
        connecting = scope.launch {
            val token = SessionToken(app, ComponentName(app, PlaybackService::class.java))
            val c = runCatching { MediaController.Builder(app, token).buildAsync().await() }.getOrNull() ?: return@launch
            controller = c
            c.addListener(listener)
            restoreRoadQueue(c)
            refresh()
            startTicking()
        }
    }

    /**
     * A fila que veio do PC está esperando no celular ([Handoff]): a conexão com o serviço fica aberta mesmo com o
     * app fechado, senão o Android encerra o player parado e a fila some.
     */
    @Volatile var keepAlive = false

    fun disconnect() {
        ticker?.cancel()
        if (keepAlive) return
        connecting?.cancel()
        controller?.run { removeListener(listener); release() }
        controller = null
    }

    private suspend fun ready(): MediaController? {
        controller?.let { return it }
        connecting?.join()
        return controller
    }

    private val listener = object : Player.Listener {
        override fun onEvents(player: Player, events: Player.Events) = refresh()
    }

    private fun refresh() {
        val c = controller ?: return
        val queue = (0 until c.mediaItemCount).map { c.getMediaItemAt(it).let { item -> QueueEntry(MediaItems.toTrack(item), MediaItems.isSuggested(item)) } }
        val error = c.playerError?.let { PlaybackProblem.text ?: "Não deu para tocar: o YouTube recusou ou a internet caiu." }
        _state.value = PlayerUi(
            track = c.currentMediaItem?.let(MediaItems::toTrack),
            isPlaying = c.isPlaying,
            isLoading = c.playbackState == Player.STATE_BUFFERING && c.playWhenReady,
            positionMs = c.currentPosition.coerceAtLeast(0),
            durationMs = c.duration.takeIf { it > 0 } ?: (c.currentMediaItem?.mediaMetadata?.durationMs ?: 0),
            shuffle = c.shuffleModeEnabled,
            repeat = c.repeatMode,
            queue = queue,
            index = c.currentMediaItemIndex,
            source = source,
            error = error,
        )
    }

    /** Posição a cada meio segundo, só com o app na tela (o ticker para no onStop). */
    private fun startTicking() {
        ticker?.cancel()
        ticker = scope.launch {
            while (isActive) {
                delay(500)
                val c = controller ?: break
                if (c.isPlaying || c.playbackState == Player.STATE_BUFFERING) {
                    _state.value = _state.value.copy(positionMs = c.currentPosition.coerceAtLeast(0), durationMs = c.duration.takeIf { it > 0 } ?: _state.value.durationMs)
                }
            }
        }
    }

    // ---- ações ----

    /** A última coisa escolhida: uma escolha nova cancela a que ainda procurava, senão a antiga entrava por cima dela. */
    private var picking: Job? = null

    /** Toca a lista a partir de [index]. Um clipe na primeira posição dá lugar à versão de áudio (até 1,5 s). */
    fun playQueue(tracks: List<Track>, index: Int = 0, from: String? = null) {
        RoadMode.userPickedQueue()
        if (tracks.isEmpty()) return
        picking?.cancel()
        if (PcRemote.isActive) return PcRemote.play(tracks, index)
        picking = scope.launch {
            val c = ready() ?: return@launch
            source = from
            val list = tracks.toMutableList()
            val start = index.coerceIn(0, list.lastIndex)
            withTimeoutOrNull(1_500) { runCatching { YouTubeMusic.songVersion(list[start]) }.getOrNull() }?.let {
                list[start] = it.copy(album = it.album ?: list[start].album)
            }
            ensureActive()
            c.setMediaItems(list.map { MediaItems.fromTrack(it) }, start, 0)
            c.shuffleModeEnabled = false
            c.prepare()
            c.play()
        }
    }

    fun play(track: Track, from: String? = null) = playQueue(listOf(track), 0, from)

    /** O rádio da música: ela e as parecidas. */
    fun playRadio(seed: Track, from: String? = null) {
        picking?.cancel()
        picking = scope.launch {
            val radio = runCatching { YouTubeMusic.radio(seed.id) }.getOrDefault(emptyList())
            ensureActive()
            playQueue(listOf(seed) + radio, 0, from ?: "do mix ${seed.title}")
        }
    }

    fun playShuffled(tracks: List<Track>, from: String? = null) {
        if (tracks.isEmpty()) return
        picking?.cancel()
        if (PcRemote.isActive) return PcRemote.play(tracks.shuffled(), 0)
        picking = scope.launch {
            val c = ready() ?: return@launch
            source = from
            c.setMediaItems(tracks.map { MediaItems.fromTrack(it) }, (tracks.indices).random(), 0)
            c.shuffleModeEnabled = true
            c.prepare()
            c.play()
        }
    }

    fun playNext(track: Track) = if (PcRemote.isActive) PcRemote.playNext(track) else act { c ->
        val at = if (c.mediaItemCount == 0) 0 else c.currentMediaItemIndex + 1
        c.addMediaItem(at, MediaItems.fromTrack(track))
        if (c.mediaItemCount == 1) { c.prepare(); c.play() }
    }

    fun enqueue(track: Track) = if (PcRemote.isActive) PcRemote.enqueue(track) else act { c ->
        c.addMediaItem(MediaItems.fromTrack(track))
        if (c.mediaItemCount == 1) { c.prepare(); c.play() }
    }

    fun togglePlay() = if (PcRemote.isActive) PcRemote.togglePlay() else act { c ->
        if (c.isPlaying) c.pause() else {
            if (c.playbackState == Player.STATE_IDLE) c.prepare()
            if (c.playbackState == Player.STATE_ENDED) c.seekToDefaultPosition()
            c.play()
        }
    }

    fun next() = if (PcRemote.isActive) PcRemote.next() else act { it.seekToNextMediaItem() }

    /** Anterior: depois de 3 s volta ao começo da mesma (como o Media3 faz). */
    fun previous() = if (PcRemote.isActive) PcRemote.previous() else act { it.seekToPrevious() }

    fun seekTo(ms: Long) = if (PcRemote.isActive) PcRemote.seekTo(ms) else act {
        it.seekTo(ms)
        _state.value = _state.value.copy(positionMs = ms)
    }

    fun skipTo(index: Int) = if (PcRemote.isActive) PcRemote.skipTo(index) else act { c -> if (index in 0 until c.mediaItemCount) { c.seekToDefaultPosition(index); c.play() } }

    fun removeAt(index: Int) = if (PcRemote.isActive) PcRemote.removeAt(index) else act { c -> if (index in 0 until c.mediaItemCount) c.removeMediaItem(index) }

    fun move(from: Int, to: Int) = act { c -> if (from in 0 until c.mediaItemCount && to in 0 until c.mediaItemCount) c.moveMediaItem(from, to) }

    fun toggleShuffle() = if (PcRemote.isActive) PcRemote.toggleShuffle() else act { it.shuffleModeEnabled = !it.shuffleModeEnabled }

    fun cycleRepeat() = if (PcRemote.isActive) PcRemote.cycleRepeat() else act {
        it.repeatMode = when (it.repeatMode) {
            Player.REPEAT_MODE_OFF -> Player.REPEAT_MODE_ALL
            Player.REPEAT_MODE_ALL -> Player.REPEAT_MODE_ONE
            else -> Player.REPEAT_MODE_OFF
        }
    }

    /** Troca os dados da música na fila (capa melhor, por exemplo), sem parar o som. */
    fun updateItem(index: Int, track: Track) = act { c ->
        if (index in 0 until c.mediaItemCount && c.getMediaItemAt(index).mediaId == track.id) {
            val old = c.getMediaItemAt(index)
            c.replaceMediaItem(index, MediaItems.fromTrack(track, MediaItems.isSuggested(old)))
        }
    }

    /**
     * Passa a tocar no PC: o que está tocando aqui (a música atual e as próximas, da mesma posição) vai para lá, e o
     * celular pausa. Retorna o motivo se não deu.
     */
    suspend fun moveToPc(pc: PcRemote.Pc, code: String?): String? {
        PcRemote.connect(pc, code)?.let { return it }
        val local = _state.value
        val c = controller
        if (local.track != null && c != null) {
            val upcoming = local.queue.drop(local.index).map { it.track }.take(100)
            val at = local.positionMs
            val wasPlaying = local.isPlaying
            c.pause()
            if (wasPlaying && upcoming.isNotEmpty()) {
                PcRemote.play(upcoming, 0)
                if (at > 3_000) scope.launch { kotlinx.coroutines.delay(2_500); PcRemote.seekTo(at) }
            }
        }
        return null
    }

    /** Volta a tocar no celular (o PC continua com a dele; aqui fica a fila que estava antes). */
    fun moveToPhone() = PcRemote.leave()

    // ---- continuar entre o PC e o celular ([Handoff]); funcionam também com o app fechado ----

    /** Conecta ao serviço (se a tela não estiver aberta) e espera ficar pronto. */
    suspend fun ensure(context: Context): MediaController? {
        if (controller == null) connect(context)
        return ready()
    }

    /** Põe [tracks] no player do celular a partir de [startMs]; toca já só se [play]. */
    suspend fun loadHere(context: Context, tracks: List<Track>, startMs: Long, play: Boolean, from: String?) {
        val c = ensure(context) ?: return
        source = from
        c.setMediaItems(tracks.map { MediaItems.fromTrack(it) }, 0, startMs.coerceAtLeast(0))
        c.shuffleModeEnabled = false
        c.prepare()
        if (play) c.play()
        keepAlive = !play
        refresh()
    }

    /** O app foi morto com o modo estrada ligado: a fila volta como estava, parada, para tocar sem sinal. */
    private fun restoreRoadQueue(c: MediaController) {
        if (c.mediaItemCount > 0 || PcRemote.isActive) return
        val q = RoadMode.savedQueue() ?: return
        val items = q.tracks.mapIndexed { i, t -> MediaItems.fromTrack(t, q.suggested.getOrElse(i) { false }) }
        c.setMediaItems(items, q.index.coerceIn(0, items.size - 1), q.positionMs.coerceAtLeast(0))
        c.prepare()
        br.com.audial.Log.write("Estrada: Fila de volta depois do app fechado: ${items.size} músicas, na ${q.index + 1}")
    }

    /** Toca o que estiver carregado no celular (a fila que veio do PC). */
    suspend fun resumeHere(context: Context) {
        val c = ensure(context) ?: return
        keepAlive = false
        if (c.mediaItemCount == 0) return
        if (c.playbackState == Player.STATE_IDLE) c.prepare()
        c.play()
    }

    /** O celular está tocando sozinho agora? */
    suspend fun playingHere(context: Context): Boolean = ensure(context)?.isPlaying == true

    private fun act(block: (MediaController) -> Unit) {
        scope.launch { ready()?.let(block) }
    }

    @Suppress("unused")
    private fun items(c: MediaController): List<MediaItem> = (0 until c.mediaItemCount).map(c::getMediaItemAt)
}
