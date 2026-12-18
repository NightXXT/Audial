package br.com.audial.ui

import androidx.compose.foundation.interaction.collectIsDraggedAsState
import kotlinx.coroutines.launch
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.foundation.gestures.draggable
import androidx.compose.ui.input.nestedscroll.nestedScroll
import androidx.compose.material3.LoadingIndicator
import androidx.compose.ui.text.withStyle
import androidx.compose.animation.core.tween
import androidx.compose.ui.graphics.Color
import androidx.compose.runtime.mutableLongStateOf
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

    // arrastar para baixo fecha: em qualquer ponto da tela, e na letra/fila quando a lista já está no topo
    val drag = remember { androidx.compose.animation.core.Animatable(0f) }
    val dragScope = androidx.compose.runtime.rememberCoroutineScope()
    var height by remember { mutableStateOf(1f) }
    fun release(velocity: Float) {
        val close = drag.value > height * 0.22f || velocity > 1800f
        if (close) Nav.nowPlaying = false
        else dragScope.launch { drag.animateTo(0f, androidx.compose.animation.core.spring(dampingRatio = 0.8f, stiffness = 400f)) }
    }
    val pull = remember {
        object : androidx.compose.ui.input.nestedscroll.NestedScrollConnection {
            override fun onPreScroll(available: androidx.compose.ui.geometry.Offset, source: androidx.compose.ui.input.nestedscroll.NestedScrollSource): androidx.compose.ui.geometry.Offset {
                // já puxado e o dedo sobe: o painel volta antes de a lista rolar
                if (available.y < 0 && drag.value > 0f) {
                    val used = maxOf(available.y, -drag.value)
                    dragScope.launch { drag.snapTo(drag.value + used) }
                    return androidx.compose.ui.geometry.Offset(0f, used)
                }
                return androidx.compose.ui.geometry.Offset.Zero
            }
            override fun onPostScroll(consumed: androidx.compose.ui.geometry.Offset, available: androidx.compose.ui.geometry.Offset, source: androidx.compose.ui.input.nestedscroll.NestedScrollSource): androidx.compose.ui.geometry.Offset {
                // a lista chegou ao topo e o dedo continua descendo: puxa o player
                if (available.y > 0 && source == androidx.compose.ui.input.nestedscroll.NestedScrollSource.UserInput) {
                    dragScope.launch { drag.snapTo(drag.value + available.y) }
                    return androidx.compose.ui.geometry.Offset(0f, available.y)
                }
                return androidx.compose.ui.geometry.Offset.Zero
            }
            override suspend fun onPreFling(available: androidx.compose.ui.unit.Velocity): androidx.compose.ui.unit.Velocity {
                if (drag.value > 0f) { release(available.y); return available }
                return androidx.compose.ui.unit.Velocity.Zero
            }
        }
    }
    Box(
        Modifier.fillMaxSize()
            .onSizeChanged { height = it.height.toFloat() }
            .graphicsLayer {
                translationY = drag.value
                val k = (drag.value / height).coerceIn(0f, 1f)
                scaleX = 1f - k * 0.08f; scaleY = 1f - k * 0.08f
                shape = RoundedCornerShape((k * 160).dp); clip = k > 0f
            }
            .nestedScroll(pull)
            .draggable(
                state = androidx.compose.foundation.gestures.rememberDraggableState { d -> dragScope.launch { drag.snapTo((drag.value + d).coerceAtLeast(0f)) } },
                orientation = androidx.compose.foundation.gestures.Orientation.Vertical,
                onDragStopped = { v -> release(v) },
            )
            .clickable(enabled = false) {},
    ) {
        CoverBackdrop(track.artworkUrl, dense = mode != "cover")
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
                        "lyrics" -> Box(Modifier.fillMaxSize().glass().padding(start = 20.dp, top = 4.dp, end = 4.dp)) { LyricsView(lyrics, lyricsLoaded, p.positionMs, p.isPlaying) }
                        "queue" -> Box(Modifier.fillMaxSize().glass().padding(horizontal = 12.dp, vertical = 8.dp)) { QueueView(p) }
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
                GlassChip("Letra", mode == "lyrics", { mode = if (mode == "lyrics") "cover" else "lyrics" }, Icons.Rounded.Lyrics)
                Spacer(Modifier.width(8.dp))
                GlassChip("Fila", mode == "queue", { mode = if (mode == "queue") "cover" else "queue" }, Icons.AutoMirrored.Rounded.QueueMusic)
            }
            val format = StreamResolver.formatOf(track.id)
            Text(
                format?.replace(" · ", " ") ?: " ", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                modifier = Modifier.fillMaxWidth().padding(top = 8.dp), textAlign = androidx.compose.ui.text.style.TextAlign.Center,
            )
        }
    }
}

/** Pílula de vidro (Letra, Fila): acesa fica mais clara. */
@Composable
private fun GlassChip(label: String, selected: Boolean, onClick: () -> Unit, icon: androidx.compose.ui.graphics.vector.ImageVector) {
    val shape = RoundedCornerShape(18.dp)
    Row(
        Modifier.glass(shape, if (selected) 2.4f else 1f).clickable(onClick = onClick).padding(horizontal = 16.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(icon, null, Modifier.size(18.dp), tint = if (selected) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurface)
        Spacer(Modifier.width(8.dp))
        Text(label, style = MaterialTheme.typography.labelLarge)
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

/**
 * Letra como no Audial do PC: a linha cantada acesa (as outras a 38%) e um pouco maior, pintada palavra por palavra
 * de branco para a cor do tema, a um terço da altura; tocar numa linha pula para ela. O LRCLIB marca linhas, não
 * palavras: as palavras dividem o tempo da linha pelo tamanho delas (a mesma conta do PC).
 */
@Composable
private fun LyricsView(lyrics: Lyrics?, loaded: Boolean, positionMs: Long, isPlaying: Boolean) {
    if (!loaded || lyrics == null) {
        Column(Modifier.fillMaxSize().padding(top = 48.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(12.dp)) {
            if (!loaded) LoadingIndicator(Modifier.size(40.dp))
            Text(if (!loaded) "Buscando a letra…" else "Letra indisponível", style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
            if (loaded) Text("Não achamos a letra desta música.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        return
    }
    val list = rememberLazyListState()
    if (!lyrics.isSynced) {
        LazyColumn(state = list, contentPadding = PaddingValues(bottom = 48.dp)) {
            item { Text(lyrics.text, fontSize = 24.sp, lineHeight = 36.sp, fontWeight = FontWeight.SemiBold) }
            item { Text(lyrics.source ?: "", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.outline, modifier = Modifier.padding(top = 16.dp)) }
        }
        return
    }
    val lines = lyrics.lines
    // posição entre as atualizações do player (a cada 0,5 s): a última informada mais o tempo desde então
    val reportedAt = remember(positionMs) { android.os.SystemClock.uptimeMillis() }
    var frame by remember { mutableLongStateOf(0L) }
    LaunchedEffect(isPlaying) { while (isPlaying) androidx.compose.runtime.withFrameMillis { frame = it } }
    frame // relê a cada quadro enquanto toca
    val since = if (isPlaying) minOf(android.os.SystemClock.uptimeMillis() - reportedAt, 1000L) else 0L
    val now = positionMs + since + 150
    val current = lines.indexOfLast { it.atMs <= now }

    val density = androidx.compose.ui.platform.LocalDensity.current
    // mexeu na letra com o dedo: ela para de seguir a música por 4 s (dá para ler à frente, ou rolar até o topo e fechar)
    var touchedAt by remember { mutableLongStateOf(0L) }
    val dragged by list.interactionSource.collectIsDraggedAsState()
    LaunchedEffect(dragged, list.isScrollInProgress) { if (dragged) touchedAt = android.os.SystemClock.uptimeMillis() }
    val following = android.os.SystemClock.uptimeMillis() - touchedAt > 4000 && !dragged
    LaunchedEffect(current, following) {
        if (!following) return@LaunchedEffect
        if (current < 0) { list.animateScrollToItem(0); return@LaunchedEffect }
        val third = list.layoutInfo.viewportSize.height / 3
        list.animateScrollToItem(current + 1, -third)
    }
    val off = MaterialTheme.colorScheme.onSurface
    val on = MaterialTheme.colorScheme.primary
    LazyColumn(state = list, contentPadding = PaddingValues(top = 0.dp, bottom = 240.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        item { Spacer(Modifier.height(with(density) { (list.layoutInfo.viewportSize.height / 3).toDp() })) }
        itemsIndexed(lines) { i, line ->
            val lit = i == current
            val alpha by animateFloatAsState(if (lit) 1f else 0.38f, tween(280), label = "alpha")
            val scale by animateFloatAsState(if (lit) 1.06f else 1f, tween(280), label = "scale")
            val text = if (lit) sungText(line.text.ifEmpty { "♪" }, line.atMs, lines.getOrNull(i + 1)?.atMs, now, off, on)
            else androidx.compose.ui.text.AnnotatedString(line.text.ifEmpty { "♪" })
            Text(
                text, fontSize = 26.sp, lineHeight = 34.sp, fontWeight = FontWeight.Bold, color = off,
                modifier = Modifier.fillMaxWidth()
                    .graphicsLayer {
                        this.alpha = alpha; scaleX = scale; scaleY = scale
                        transformOrigin = androidx.compose.ui.graphics.TransformOrigin(0f, 0.5f)
                    }
                    .clickable(interactionSource = null, indication = null) { PlayerConnection.seekTo(line.atMs) }
                    .padding(end = 16.dp),
            )
        }
        item { Text(lyrics.source ?: "", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.outline, modifier = Modifier.padding(top = 16.dp)) }
    }
}

/** A linha cantada: cada palavra passa de [off] para [on] conforme o tempo dela (proporcional ao tamanho). */
private fun sungText(text: String, startMs: Long, nextMs: Long?, nowMs: Long, off: Color, on: Color): androidx.compose.ui.text.AnnotatedString {
    val chars = maxOf(1, text.length)
    val next = (nextMs ?: (startMs + 4000)).toDouble()
    val span = (minOf((next - startMs) * 0.92, 600.0 + chars * 85.0)).coerceAtLeast(400.0)
    val sung = ((nowMs - startMs) / span).coerceIn(0.0, 1.0) * chars
    val words = text.split(' ').filter { it.isNotEmpty() }
    var at = 0.0
    return androidx.compose.ui.text.buildAnnotatedString {
        words.forEachIndexed { w, word ->
            val k = ((sung - at) / maxOf(1, word.length)).coerceIn(0.0, 1.0).toFloat()
            at += word.length + 1
            withStyle(androidx.compose.ui.text.SpanStyle(color = androidx.compose.ui.graphics.lerp(off, on, k))) {
                append(if (w < words.size - 1) "$word " else word)
            }
        }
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
