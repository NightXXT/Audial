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
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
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
    val state: StateFlow<PlayerUi> = _state

    /** "Tocando da playlist …": de onde veio a fila. */
    private var source: String? = null

    fun connect(context: Context) {
        if (controller != null || connecting?.isActive == true) return
        val app = context.applicationContext
        connecting = scope.launch {
            val token = SessionToken(app, ComponentName(app, PlaybackService::class.java))
            val c = runCatching { MediaController.Builder(app, token).buildAsync().await() }.getOrNull() ?: return@launch
            controller = c
            c.addListener(listener)
            refresh()
            startTicking()
        }
    }

    fun disconnect() {
        ticker?.cancel()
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
        val error = c.playerError?.let { "Não deu para tocar: o YouTube recusou ou a internet caiu." }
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

    /** Toca a lista a partir de [index]. Um clipe na primeira posição dá lugar à versão de áudio (até 1,5 s). */
    fun playQueue(tracks: List<Track>, index: Int = 0, from: String? = null) {
        if (tracks.isEmpty()) return
        scope.launch {
            val c = ready() ?: return@launch
            source = from
            val list = tracks.toMutableList()
            val start = index.coerceIn(0, list.lastIndex)
            withTimeoutOrNull(1_500) { runCatching { YouTubeMusic.songVersion(list[start]) }.getOrNull() }?.let {
                list[start] = it.copy(album = it.album ?: list[start].album)
            }
            c.setMediaItems(list.map { MediaItems.fromTrack(it) }, start, 0)
            c.shuffleModeEnabled = false
            c.prepare()
            c.play()
        }
    }

    fun play(track: Track, from: String? = null) = playQueue(listOf(track), 0, from)

    /** O rádio da música: ela e as parecidas. */
    fun playRadio(seed: Track, from: String? = null) {
        scope.launch {
            val radio = runCatching { YouTubeMusic.radio(seed.id) }.getOrDefault(emptyList())
            playQueue(listOf(seed) + radio, 0, from ?: "do mix ${seed.title}")
        }
    }

    fun playShuffled(tracks: List<Track>, from: String? = null) {
        if (tracks.isEmpty()) return
        scope.launch {
            val c = ready() ?: return@launch
            source = from
            c.setMediaItems(tracks.map { MediaItems.fromTrack(it) }, (tracks.indices).random(), 0)
            c.shuffleModeEnabled = true
            c.prepare()
            c.play()
        }
    }

    fun playNext(track: Track) = act { c ->
        val at = if (c.mediaItemCount == 0) 0 else c.currentMediaItemIndex + 1
        c.addMediaItem(at, MediaItems.fromTrack(track))
        if (c.mediaItemCount == 1) { c.prepare(); c.play() }
    }

    fun enqueue(track: Track) = act { c ->
        c.addMediaItem(MediaItems.fromTrack(track))
        if (c.mediaItemCount == 1) { c.prepare(); c.play() }
    }

    fun togglePlay() = act { c ->
        if (c.isPlaying) c.pause() else {
            if (c.playbackState == Player.STATE_IDLE) c.prepare()
            if (c.playbackState == Player.STATE_ENDED) c.seekToDefaultPosition()
            c.play()
        }
    }

    fun next() = act { it.seekToNextMediaItem() }

    /** Anterior: depois de 3 s volta ao começo da mesma (como o Media3 faz). */
    fun previous() = act { it.seekToPrevious() }

    fun seekTo(ms: Long) = act {
        it.seekTo(ms)
        _state.value = _state.value.copy(positionMs = ms)
    }

    fun skipTo(index: Int) = act { c -> if (index in 0 until c.mediaItemCount) { c.seekToDefaultPosition(index); c.play() } }

    fun removeAt(index: Int) = act { c -> if (index in 0 until c.mediaItemCount) c.removeMediaItem(index) }

    fun move(from: Int, to: Int) = act { c -> if (from in 0 until c.mediaItemCount && to in 0 until c.mediaItemCount) c.moveMediaItem(from, to) }

    fun toggleShuffle() = act { it.shuffleModeEnabled = !it.shuffleModeEnabled }

    fun cycleRepeat() = act {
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

    private fun act(block: (MediaController) -> Unit) {
        scope.launch { ready()?.let(block) }
    }

    @Suppress("unused")
    private fun items(c: MediaController): List<MediaItem> = (0 until c.mediaItemCount).map(c::getMediaItemAt)
}
