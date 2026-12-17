package br.com.audial.ui

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.systemBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.QueueMusic
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Favorite
import androidx.compose.material.icons.rounded.FavoriteBorder
import androidx.compose.material.icons.rounded.KeyboardArrowDown
import androidx.compose.material.icons.rounded.Lyrics
import androidx.compose.material.icons.rounded.MoreVert
import androidx.compose.material.icons.rounded.Pause
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Repeat
import androidx.compose.material.icons.rounded.RepeatOne
import androidx.compose.material.icons.rounded.Shuffle
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.material.icons.rounded.SkipPrevious
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.LinearWavyProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.media3.common.Player
import br.com.audial.data.LrcLib
import br.com.audial.data.LyricLine
import br.com.audial.data.Lyrics
import br.com.audial.data.Track
import br.com.audial.data.YouTubeMusic
import br.com.audial.data.formatTime
import br.com.audial.playback.Library
import br.com.audial.playback.PlayerConnection
import br.com.audial.playback.PlayerUi
import br.com.audial.playback.StreamResolver

/**
 * Tocando agora (tela cheia): "⌄" para fechar, capa grande com brilho, título, artista e coração, progresso que dá
 * para arrastar, controles grandes e as pílulas Letra e Fila com o selo de qualidade. Letra e Fila entram no lugar
 * da capa.
 */
@Composable
fun NowPlayingScreen() {
    val p by PlayerConnection.state.collectAsState()
    val track = p.track ?: return
    val liked by Library.liked.collectAsState()
    var mode by remember { mutableStateOf(Nav.nowPlayingMode) }
    LaunchedEffect(Nav.nowPlayingMode) { mode = Nav.nowPlayingMode }
    var lyrics by remember(track.id) { mutableStateOf<Lyrics?>(null) }
    var lyricsLoaded by remember(track.id) { mutableStateOf(false) }
    LaunchedEffect(track.id) {
        val length = p.durationMs.takeIf { it > 0 }?.let { it / 1000.0 }
        lyrics = runCatching { LrcLib.lyrics(track, length) }.getOrNull()
            ?: runCatching { YouTubeMusic.lyrics(track.id) }.getOrNull()
        lyricsLoaded = true
    }

    Surface(color = MaterialTheme.colorScheme.surface, modifier = Modifier.fillMaxSize().clickable(enabled = false) {}) {
        Column(Modifier.fillMaxSize().systemBarsPadding().padding(horizontal = 24.dp).padding(bottom = 16.dp)) {
            Row(Modifier.fillMaxWidth().padding(top = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                IconButton(onClick = { Nav.nowPlaying = false }, Modifier.padding(start = 0.dp)) { Icon(Icons.Rounded.KeyboardArrowDown, "Fechar") }
                Column(Modifier.weight(1f), horizontalAlignment = Alignment.CenterHorizontally) {
                    Text("TOCANDO DA FILA", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    Text(p.source?.replaceFirstChar { it.uppercase() } ?: "Sua fila", style = MaterialTheme.typography.labelLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                IconButton(onClick = { Nav.sheet = Sheet.TrackMenu(track) }) { Icon(Icons.Rounded.MoreVert, "Mais opções") }
            }
            Box(Modifier.weight(1f).fillMaxWidth().padding(vertical = 12.dp)) {
                AnimatedContent(mode, transitionSpec = { fadeIn() togetherWith fadeOut() }, label = "stage") { m ->
                    when (m) {
                        "lyrics" -> LyricsView(lyrics, lyricsLoaded, p.positionMs)
                        "queue" -> QueueView(p)
                        else -> CoverView(track, p.isPlaying || p.isLoading)
                    }
                }
            }
            Row(verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Text(track.title, style = MaterialTheme.typography.headlineSmall, fontWeight = FontWeight.Bold, maxLines = 2, overflow = TextOverflow.Ellipsis)
                    Text(
                        track.artist, style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.clickable { Nav.searchFor(track.artist.split(',').first().trim()) },
                    )
                }
                val isLiked = liked.any { it.id == track.id }
                val heart by animateFloatAsState(if (isLiked) 1f else 0.9f, spring(dampingRatio = 0.35f), label = "heart")
                IconButton(onClick = { Library.toggleLike(track) }) {
                    Icon(
                        if (isLiked) Icons.Rounded.Favorite else Icons.Rounded.FavoriteBorder, if (isLiked) "Tirar das curtidas" else "Curtir",
                        tint = if (isLiked) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant,
                        modifier = Modifier.graphicsLayer { scaleX = heart * 1.1f; scaleY = heart * 1.1f },
                    )
                }
            }
            Spacer(Modifier.height(16.dp))
            SeekBar(p)
            Spacer(Modifier.height(12.dp))
            Transport(p)
            Spacer(Modifier.height(16.dp))
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.Center, verticalAlignment = Alignment.CenterVertically) {
                Chip("Letra", mode == "lyrics", { mode = if (mode == "lyrics") "cover" else "lyrics" }, Icons.Rounded.Lyrics)
                Spacer(Modifier.width(8.dp))
                Chip("Fila", mode == "queue", { mode = if (mode == "queue") "cover" else "queue" }, Icons.AutoMirrored.Rounded.QueueMusic)
            }
            val format = StreamResolver.formatOf(track.id)
            Text(
                format?.replace(" · ", " ") ?: " ", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                modifier = Modifier.fillMaxWidth().padding(top = 8.dp), textAlign = androidx.compose.ui.text.style.TextAlign.Center,
            )
        }
    }
}

@Composable
private fun CoverView(track: Track, playing: Boolean) {
    val scale by animateFloatAsState(if (playing) 1f else 0.86f, spring(dampingRatio = 0.5f, stiffness = 200f), label = "cover")
    BoxWithConstraints(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        val side = minOf(maxWidth, maxHeight, 360.dp)
        Glow(Modifier.size(side + 96.dp))
        AnimatedContent(track.artworkUrl, transitionSpec = { (fadeIn() + scaleIn(initialScale = 0.8f)) togetherWith fadeOut() }, label = "art") { url ->
            Cover(url, side, 32.dp, Modifier.graphicsLayer { scaleX = scale; scaleY = scale })
        }
    }
}

/** Progresso ondulado (Material 3 Expressive): tocar ou arrastar muda a posição. */
@Composable
private fun SeekBar(p: PlayerUi) {
    var drag by remember { mutableStateOf<Float?>(null) }
    var width by remember { mutableStateOf(1f) }
    val fraction = drag ?: if (p.durationMs > 0) (p.positionMs.toFloat() / p.durationMs).coerceIn(0f, 1f) else 0f
    Column {
        Box(
            Modifier.fillMaxWidth().height(32.dp)
                .pointerInput(p.durationMs) {
                    width = size.width.toFloat()
                    detectTapGestures { o -> PlayerConnection.seekTo(((o.x / size.width).coerceIn(0f, 1f) * p.durationMs).toLong()) }
                }
                .pointerInput(p.durationMs) {
                    detectHorizontalDragGestures(
                        onDragStart = { o -> drag = (o.x / size.width).coerceIn(0f, 1f) },
                        onDragEnd = { drag?.let { PlayerConnection.seekTo((it * p.durationMs).toLong()) }; drag = null },
                        onDragCancel = { drag = null },
                        onHorizontalDrag = { change, _ -> drag = (change.position.x / size.width).coerceIn(0f, 1f) },
                    )
                },
            contentAlignment = Alignment.Center,
        ) {
            LinearWavyProgressIndicator(
                progress = { fraction },
                modifier = Modifier.fillMaxWidth(),
                amplitude = { if (p.isPlaying) 1f else 0f },
            )
        }
        Row(Modifier.fillMaxWidth()) {
            Text(formatTime((fraction * p.durationMs).toLong()), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Spacer(Modifier.weight(1f))
            Text(formatTime(p.durationMs), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

/** Aleatório, anterior, tocar/pausar (o maior; muda de forma), próxima, repetir. */
@Composable
private fun Transport(p: PlayerUi) {
    val playing = p.isPlaying || p.isLoading
    val radius by animateDpAsState(if (playing) 28.dp else 36.dp, spring(dampingRatio = 0.5f), label = "shape")
    val on = MaterialTheme.colorScheme.primary
    val off = MaterialTheme.colorScheme.onSurfaceVariant
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        IconButton(onClick = { PlayerConnection.toggleShuffle() }) {
            Icon(Icons.Rounded.Shuffle, "Aleatório", tint = if (p.shuffle) on else off)
        }
        Spacer(Modifier.weight(1f))
        IconButton(onClick = { PlayerConnection.previous() }, Modifier.size(56.dp)) { Icon(Icons.Rounded.SkipPrevious, "Anterior", Modifier.size(32.dp)) }
        Spacer(Modifier.width(8.dp))
        Box(
            Modifier.width(96.dp).height(72.dp).clip(RoundedCornerShape(radius)).background(MaterialTheme.colorScheme.primary)
                .clickable { PlayerConnection.togglePlay() },
            contentAlignment = Alignment.Center,
        ) {
            Icon(
                if (playing) Icons.Rounded.Pause else Icons.Rounded.PlayArrow, if (playing) "Pausar" else "Tocar",
                tint = MaterialTheme.colorScheme.onPrimary, modifier = Modifier.size(36.dp),
            )
        }
        Spacer(Modifier.width(8.dp))
        IconButton(onClick = { PlayerConnection.next() }, Modifier.size(56.dp)) { Icon(Icons.Rounded.SkipNext, "Próxima", Modifier.size(32.dp)) }
        Spacer(Modifier.weight(1f))
        IconButton(onClick = { PlayerConnection.cycleRepeat() }, colors = IconButtonDefaults.iconButtonColors()) {
            Icon(
                if (p.repeat == Player.REPEAT_MODE_ONE) Icons.Rounded.RepeatOne else Icons.Rounded.Repeat, "Repetir",
                tint = if (p.repeat != Player.REPEAT_MODE_OFF) on else off,
            )
        }
    }
}

/** Letra sincronizada: a linha atual clara e perto do topo; tocar numa linha pula para ela. */
@Composable
private fun LyricsView(lyrics: Lyrics?, loaded: Boolean, positionMs: Long) {
    if (!loaded || lyrics == null) {
        Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
            Text(if (!loaded) "Procurando a letra…" else "Não achamos a letra desta música.", style = MaterialTheme.typography.bodyLarge, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        return
    }
    val lines: List<LyricLine> = lyrics.lines.ifEmpty { lyrics.text.split('\n').map { LyricLine(-1, it.trim()) } }
    val synced = lyrics.isSynced
    val now = positionMs + 200
    val current = if (synced) lines.indexOfLast { it.atMs <= now } else -1
    val list = rememberLazyListState()
    LaunchedEffect(current) { if (current >= 0) list.animateScrollToItem(maxOf(0, current - 1)) }
    LazyColumn(state = list, contentPadding = PaddingValues(top = 8.dp, bottom = 160.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
        itemsIndexed(lines) { i, line ->
            Text(
                line.text.ifEmpty { "♪" },
                fontSize = if (synced) 24.sp else 18.sp,
                fontWeight = FontWeight.Bold,
                color = when {
                    !synced -> MaterialTheme.colorScheme.onSurfaceVariant
                    i == current -> MaterialTheme.colorScheme.onSurface
                    else -> MaterialTheme.colorScheme.outline
                },
                modifier = if (synced) Modifier.clickable { PlayerConnection.seekTo(line.atMs) } else Modifier,
            )
        }
        item { Text(lyrics.source ?: "", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.outline) }
    }
}

/** A seguir: a atual e as próximas (o "x" tira da fila; as sugeridas vêm marcadas). */
@Composable
private fun QueueView(p: PlayerUi) {
    val list = rememberLazyListState()
    LazyColumn(state = list, verticalArrangement = Arrangement.spacedBy(4.dp)) {
        item {
            Row(Modifier.fillMaxWidth().padding(bottom = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                SectionTitle("A seguir", Modifier.weight(1f))
                TextButton(onClick = { for (i in p.queue.lastIndex downTo p.index + 1) PlayerConnection.removeAt(i) }) { Text("Limpar fila") }
            }
        }
        p.queue.getOrNull(p.index)?.let { current ->
            item { TrackRow(current.track, { }, playing = true) }
        }
        if (p.index + 1 >= p.queue.size) {
            item { Text("Nada na fila depois desta música.", style = MaterialTheme.typography.bodyLarge, color = MaterialTheme.colorScheme.onSurfaceVariant) }
        }
        val upcoming = p.queue.withIndex().drop(p.index + 1)
        itemsIndexed(upcoming, key = { _, e -> "${e.index}-${e.value.track.id}" }) { _, entry ->
            val sub = listOf(entry.value.track.artist, if (entry.value.suggested) "sugerida" else "").filter { it.isNotEmpty() }.joinToString(" • ")
            TrackRow(entry.value.track, { PlayerConnection.skipTo(entry.index) }, { PlayerConnection.removeAt(entry.index) }, subtitle = sub, moreIcon = Icons.Rounded.Close)
        }
    }
}
