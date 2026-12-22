package br.com.audial.ui

import androidx.compose.material.icons.rounded.Computer
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.basicMarquee
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.draw.blur
import androidx.compose.material.icons.rounded.MoreHoriz
import androidx.compose.material.icons.rounded.FastRewind
import androidx.compose.material.icons.rounded.FastForward
import androidx.compose.material.icons.automirrored.rounded.VolumeMute
import androidx.compose.material.icons.automirrored.rounded.VolumeUp
import kotlin.math.roundToInt
import androidx.compose.foundation.layout.fillMaxHeight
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
        CoverBackdrop(track.artworkUrl, dense = mode != "cover", vivid = true)
        val isLiked = liked.any { it.id == track.id }
        val compact = mode != "cover"
        Column(Modifier.fillMaxSize().systemBarsPadding().padding(horizontal = 28.dp).padding(bottom = 12.dp)) {
            // a "alça" no topo, como no Apple Music: tocar ou arrastar fecha
            Box(Modifier.fillMaxWidth().height(28.dp).clickable(interactionSource = null, indication = null) { Nav.nowPlaying = false }, contentAlignment = Alignment.Center) {
                Box(Modifier.size(40.dp, 5.dp).clip(RoundedCornerShape(50)).background(Color.White.copy(alpha = 0.45f)))
            }
            androidx.compose.animation.SharedTransitionLayout(Modifier.weight(1f).fillMaxWidth()) {
                AnimatedContent(
                    compact,
                    transitionSpec = { fadeIn(tween(300)) togetherWith fadeOut(tween(200)) },
                    label = "stage",
                ) { small ->
                    val shared = Modifier.sharedElement(rememberSharedContentState("cover"), this@AnimatedContent)
                    if (!small) {
                        Column(Modifier.fillMaxSize()) {
                            BigCover(track, p.isPlaying || p.isLoading, shared, Modifier.weight(1f))
                            TitleRow(track, isLiked, big = true)
                        }
                    } else {
                        Column(Modifier.fillMaxSize()) {
                            Row(Modifier.fillMaxWidth().padding(top = 8.dp, bottom = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                                Cover(track.artworkUrl, 64.dp, 10.dp, shared.shadow(12.dp, RoundedCornerShape(10.dp)))
                                Spacer(Modifier.width(14.dp))
                                Box(Modifier.weight(1f)) { TitleRow(track, isLiked, big = false) }
                            }
                            AnimatedContent(mode, transitionSpec = { fadeIn() togetherWith fadeOut() }, label = "panel", modifier = Modifier.weight(1f)) { m ->
                                if (m == "queue") QueueView(p) else LyricsView(lyrics, lyricsLoaded, p.positionMs, p.isPlaying)
                            }
                        }
                    }
                }
            }
            Spacer(Modifier.height(14.dp))
            ThinSeekBar(p, if (br.com.audial.playback.PcRemote.active.collectAsState().value != null) null else StreamResolver.formatOf(track.id))
            Spacer(Modifier.height(6.dp))
            PlainTransport(p)
            Spacer(Modifier.height(6.dp))
            VolumeBar()
            Spacer(Modifier.height(10.dp))
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                RoundToggle(Icons.Rounded.Lyrics, "Letra", mode == "lyrics") { mode = if (mode == "lyrics") "cover" else "lyrics" }
                Spacer(Modifier.weight(1f))
                OutputPill()
                Spacer(Modifier.weight(1f))
                RoundToggle(Icons.AutoMirrored.Rounded.QueueMusic, "Fila", mode == "queue") { mode = if (mode == "queue") "cover" else "queue" }
            }
        }
    }
}

/** Capa grande com sombra; pausada, encolhe um pouco (como no Apple Music). */
@Composable
private fun BigCover(track: Track, playing: Boolean, shared: Modifier, modifier: Modifier) {
    val scale by animateFloatAsState(if (playing) 1f else 0.82f, spring(dampingRatio = 0.6f, stiffness = 180f), label = "cover")
    BoxWithConstraints(modifier.fillMaxWidth(), contentAlignment = Alignment.Center) {
        val side = minOf(maxWidth, maxHeight - 16.dp, 420.dp)
        Cover(
            track.artworkUrl, side, 14.dp,
            shared.graphicsLayer { scaleX = scale; scaleY = scale }
                .shadow((28 * scale).dp, RoundedCornerShape(14.dp), ambientColor = Color.Black, spotColor = Color.Black),
        )
    }
}

/** Título e artista à esquerda; curtir e "…" em botões redondos de vidro. */
@Composable
private fun TitleRow(track: Track, isLiked: Boolean, big: Boolean) {
    Row(Modifier.fillMaxWidth().padding(top = if (big) 20.dp else 0.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            Text(
                track.title, color = Color.White, fontWeight = FontWeight.Bold, maxLines = 1, overflow = TextOverflow.Ellipsis,
                fontSize = if (big) 22.sp else 17.sp, modifier = Modifier.basicMarquee(),
            )
            Text(
                track.artist, color = Color.White.copy(alpha = 0.62f), fontSize = if (big) 20.sp else 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
                modifier = Modifier.clickable(interactionSource = null, indication = null) { Nav.searchFor(track.artist.split(',').first().trim()) },
            )
        }
        val heart by animateFloatAsState(if (isLiked) 1.1f else 1f, spring(dampingRatio = 0.35f), label = "heart")
        GlassCircle(onClick = { Library.toggleLike(track) }) {
            Icon(
                if (isLiked) Icons.Rounded.Favorite else Icons.Rounded.FavoriteBorder, if (isLiked) "Tirar das curtidas" else "Curtir",
                tint = Color.White, modifier = Modifier.size(20.dp).graphicsLayer { scaleX = heart; scaleY = heart },
            )
        }
        Spacer(Modifier.width(10.dp))
        GlassCircle(onClick = { Nav.sheet = Sheet.TrackMenu(track) }) { Icon(Icons.Rounded.MoreHoriz, "Mais opções", tint = Color.White, modifier = Modifier.size(22.dp)) }
    }
}

@Composable
private fun GlassCircle(onClick: () -> Unit, content: @Composable () -> Unit) {
    Box(
        Modifier.size(36.dp).clip(CircleShape).background(Color.White.copy(alpha = 0.16f)).clickable(onClick = onClick),
        contentAlignment = Alignment.Center,
    ) { content() }
}

/**
 * Barra fina do Apple Music: branca sobre branco translúcido, engrossa enquanto o dedo arrasta. Embaixo, os
 * tempos e, no meio, o formato do áudio (onde o Apple Music mostra "Lossless").
 */
@Composable
private fun ThinSeekBar(p: PlayerUi, format: String?) {
    var drag by remember { mutableStateOf<Float?>(null) }
    val fraction = drag ?: if (p.durationMs > 0) (p.positionMs.toFloat() / p.durationMs).coerceIn(0f, 1f) else 0f
    Column {
        ThinBar(fraction, onChange = { drag = it }, onDone = { drag?.let { f -> PlayerConnection.seekTo((f * p.durationMs).toLong()) }; drag = null })
        Row(Modifier.fillMaxWidth().padding(top = 2.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(formatTime((fraction * p.durationMs).toLong()), fontSize = 12.sp, color = Color.White.copy(alpha = 0.55f), fontWeight = FontWeight.SemiBold)
            Spacer(Modifier.weight(1f))
            if (format != null) {
                Text(
                    format.replace(" · ", " "), fontSize = 11.sp, fontWeight = FontWeight.Bold, color = Color.White.copy(alpha = 0.7f),
                    modifier = Modifier.clip(RoundedCornerShape(6.dp)).background(Color.White.copy(alpha = 0.14f)).padding(horizontal = 7.dp, vertical = 2.dp),
                )
            }
            Spacer(Modifier.weight(1f))
            val left = (p.durationMs - (fraction * p.durationMs).toLong()).coerceAtLeast(0)
            Text("-" + formatTime(left), fontSize = 12.sp, color = Color.White.copy(alpha = 0.55f), fontWeight = FontWeight.SemiBold)
        }
    }
}

/** Trilho fino que dá para tocar e arrastar (seek e volume). */
@Composable
private fun ThinBar(fraction: Float, onChange: (Float) -> Unit, onDone: () -> Unit, modifier: Modifier = Modifier) {
    // o toque fica vivo entre as músicas: sem isto a barra usaria a duração da anterior
    val change by androidx.compose.runtime.rememberUpdatedState(onChange)
    val done by androidx.compose.runtime.rememberUpdatedState(onDone)
    var active by remember { mutableStateOf(false) }
    val thick by animateDpAsState(if (active) 12.dp else 7.dp, spring(stiffness = 600f), label = "thick")
    val glow by animateFloatAsState(if (active) 1f else 0.8f, label = "glow")
    Box(
        modifier.fillMaxWidth().height(28.dp)
            .pointerInput(Unit) {
                detectTapGestures(
                    onPress = { o -> active = true; change((o.x / size.width).coerceIn(0f, 1f)); tryAwaitRelease(); active = false; done() },
                )
            }
            .pointerInput(Unit) {
                detectHorizontalDragGestures(
                    onDragStart = { o -> active = true; change((o.x / size.width).coerceIn(0f, 1f)) },
                    onDragEnd = { active = false; done() },
                    onDragCancel = { active = false; done() },
                    onHorizontalDrag = { pointer, _ -> change((pointer.position.x / size.width).coerceIn(0f, 1f)) },
                )
            },
        contentAlignment = Alignment.CenterStart,
    ) {
        Box(Modifier.fillMaxWidth().height(thick).clip(RoundedCornerShape(50)).background(Color.White.copy(alpha = 0.22f))) {
            Box(Modifier.fillMaxWidth(fraction).fillMaxHeight().background(Color.White.copy(alpha = glow)))
        }
    }
}

/** Anterior, tocar/pausar e próxima: ícones brancos grandes, sem fundo; ao tocar aparece um círculo de vidro. */
@Composable
private fun PlainTransport(p: PlayerUi) {
    val playing = p.isPlaying || p.isLoading
    Row(Modifier.fillMaxWidth().height(84.dp), horizontalArrangement = Arrangement.SpaceEvenly, verticalAlignment = Alignment.CenterVertically) {
        PressIcon(Icons.Rounded.FastRewind, "Anterior", 44.dp) { PlayerConnection.previous() }
        AnimatedContent(playing, transitionSpec = { (fadeIn() + scaleIn(initialScale = 0.6f)) togetherWith fadeOut() }, label = "play") { on ->
            PressIcon(if (on) Icons.Rounded.Pause else Icons.Rounded.PlayArrow, if (on) "Pausar" else "Tocar", 60.dp) { PlayerConnection.togglePlay() }
        }
        PressIcon(Icons.Rounded.FastForward, "Próxima", 44.dp) { PlayerConnection.next() }
    }
}

@Composable
private fun PressIcon(icon: androidx.compose.ui.graphics.vector.ImageVector, label: String, size: androidx.compose.ui.unit.Dp, onClick: () -> Unit) {
    val source = remember { androidx.compose.foundation.interaction.MutableInteractionSource() }
    val pressed by source.collectIsPressedAsState()
    val scale by animateFloatAsState(if (pressed) 0.86f else 1f, spring(dampingRatio = 0.5f, stiffness = 500f), label = "press")
    val halo by animateFloatAsState(if (pressed) 0.18f else 0f, tween(150), label = "halo")
    Box(
        Modifier.size(size + 32.dp).graphicsLayer { scaleX = scale; scaleY = scale }.clip(CircleShape)
            .background(Color.White.copy(alpha = halo))
            .clickable(interactionSource = source, indication = null, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) { Icon(icon, label, tint = Color.White, modifier = Modifier.size(size)) }
}

/** Volume da música (o mesmo dos botões do aparelho), com os alto-falantes nas pontas. */
@Composable
private fun VolumeBar() {
    val context = androidx.compose.ui.platform.LocalContext.current
    val audio = remember { context.getSystemService(android.content.Context.AUDIO_SERVICE) as android.media.AudioManager }
    val max = remember { audio.getStreamMaxVolume(android.media.AudioManager.STREAM_MUSIC).coerceAtLeast(1) }
    var level by remember { mutableStateOf(audio.getStreamVolume(android.media.AudioManager.STREAM_MUSIC).toFloat() / max) }
    var dragging by remember { mutableStateOf(false) }
    // acompanha os botões físicos de volume
    LaunchedEffect(Unit) {
        while (true) {
            kotlinx.coroutines.delay(400)
            if (!dragging) level = audio.getStreamVolume(android.media.AudioManager.STREAM_MUSIC).toFloat() / max
        }
    }
    val pc by br.com.audial.playback.PcRemote.active.collectAsState()
    val pcVolume by br.com.audial.playback.PcRemote.volume.collectAsState()
    if (pc != null) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.AutoMirrored.Rounded.VolumeMute, null, tint = Color.White.copy(alpha = 0.6f), modifier = Modifier.size(18.dp))
            ThinBar(
                (pcVolume / 100).toFloat().coerceIn(0f, 1f),
                onChange = { f -> br.com.audial.playback.PcRemote.setVolume(f * 100.0) },
                onDone = {},
                modifier = Modifier.weight(1f).padding(horizontal = 10.dp),
            )
            Icon(Icons.AutoMirrored.Rounded.VolumeUp, null, tint = Color.White.copy(alpha = 0.6f), modifier = Modifier.size(18.dp))
        }
        return
    }
    Row(verticalAlignment = Alignment.CenterVertically) {
        Icon(Icons.AutoMirrored.Rounded.VolumeMute, null, tint = Color.White.copy(alpha = 0.6f), modifier = Modifier.size(18.dp))
        ThinBar(
            level,
            onChange = { f ->
                dragging = true; level = f
                audio.setStreamVolume(android.media.AudioManager.STREAM_MUSIC, (f * max).roundToInt(), 0)
            },
            onDone = { dragging = false },
            modifier = Modifier.weight(1f).padding(horizontal = 10.dp),
        )
        Icon(Icons.AutoMirrored.Rounded.VolumeUp, null, tint = Color.White.copy(alpha = 0.6f), modifier = Modifier.size(18.dp))
    }
}

/**
 * Onde o som está saindo (fone, caixa ou carro por Bluetooth, fone com fio, o próprio celular). Tocar abre a escolha
 * de saída do Android. Fora do celular, fica destacado, como no Spotify.
 */
@Composable
private fun OutputPill() {
    val output by br.com.audial.playback.OutputDevices.current.collectAsState()
    val pc by br.com.audial.playback.PcRemote.active.collectAsState()
    val away = pc != null || output.kind != br.com.audial.playback.OutputDevices.Kind.Phone
    val tint = if (away) MaterialTheme.colorScheme.primaryFixedDim else Color.White.copy(alpha = 0.75f)
    Row(
        Modifier.clip(RoundedCornerShape(50)).background(Color.White.copy(alpha = if (away) 0.14f else 0f))
            .connectionFlash()
            .clickable { Nav.sheet = Sheet.Devices }
            .padding(horizontal = 14.dp, vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(if (pc != null) Icons.Rounded.Computer else outputIcon(output.kind), null, tint = tint, modifier = Modifier.size(20.dp))
        Spacer(Modifier.width(8.dp))
        Text(pc?.name ?: output.name, color = tint, fontSize = 14.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.widthIn(max = 180.dp))
    }
}

/** Botão redondo de baixo (Letra, Fila): aceso fica branco com o ícone escuro. */
@Composable
private fun RoundToggle(icon: androidx.compose.ui.graphics.vector.ImageVector, label: String, selected: Boolean, onClick: () -> Unit) {
    val bg by androidx.compose.animation.animateColorAsState(if (selected) Color.White.copy(alpha = 0.9f) else Color.Transparent, label = "bg")
    val fg by androidx.compose.animation.animateColorAsState(if (selected) Color.Black.copy(alpha = 0.75f) else Color.White.copy(alpha = 0.75f), label = "fg")
    Box(Modifier.size(44.dp).clip(CircleShape).background(bg).clickable(onClick = onClick), contentAlignment = Alignment.Center) {
        Icon(icon, label, tint = fg, modifier = Modifier.size(24.dp))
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
    // como no Apple Music: a linha cantada começa branco apagado e cada palavra acende para branco puro
    val off = Color.White.copy(alpha = 0.45f)
    val on = Color.White
    LazyColumn(state = list, contentPadding = PaddingValues(top = 0.dp, bottom = 240.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        item { Spacer(Modifier.height(with(density) { (list.layoutInfo.viewportSize.height / 3).toDp() })) }
        itemsIndexed(lines) { i, line ->
            val lit = i == current
            val alpha by animateFloatAsState(if (lit) 1f else 0.32f, tween(280), label = "alpha")
            // linhas longe da cantada ficam desfocadas (Android 12+), como no Apple Music
            val far = if (current < 0) 0 else minOf(kotlin.math.abs(i - current), 4)
            val blurDp by animateDpAsState(if (following && android.os.Build.VERSION.SDK_INT >= 31) (far * 1.2f).dp else 0.dp, tween(400), label = "blur")
            val scale by animateFloatAsState(if (lit) 1.06f else 1f, tween(280), label = "scale")
            val text = if (lit) sungText(line.text.ifEmpty { "♪" }, line.atMs, lines.getOrNull(i + 1)?.atMs, now, off, on)
            else androidx.compose.ui.text.AnnotatedString(line.text.ifEmpty { "♪" })
            Text(
                text, fontSize = 30.sp, lineHeight = 38.sp, fontWeight = FontWeight.ExtraBold, color = on,
                modifier = Modifier.fillMaxWidth()
                    .then(if (blurDp > 0.dp) Modifier.blur(blurDp, androidx.compose.ui.draw.BlurredEdgeTreatment.Unbounded) else Modifier)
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

/** Pílula da fila (aleatório, repetir), como no Apple Music: acesa fica branca. */
@Composable
private fun QueuePill(icon: androidx.compose.ui.graphics.vector.ImageVector, label: String, on: Boolean, onClick: () -> Unit) {
    val bg by androidx.compose.animation.animateColorAsState(if (on) Color.White.copy(alpha = 0.9f) else Color.White.copy(alpha = 0.14f), label = "bg")
    Box(Modifier.size(52.dp, 34.dp).clip(RoundedCornerShape(50)).background(bg).clickable(onClick = onClick), contentAlignment = Alignment.Center) {
        Icon(icon, label, tint = if (on) Color.Black.copy(alpha = 0.75f) else Color.White, modifier = Modifier.size(20.dp))
    }
}

/** A seguir: a atual e as próximas (o "x" tira da fila; as sugeridas vêm marcadas). */
@Composable
private fun QueueView(p: PlayerUi) {
    val list = rememberLazyListState()
    LazyColumn(state = list, verticalArrangement = Arrangement.spacedBy(4.dp)) {
        item {
            Row(Modifier.fillMaxWidth().padding(bottom = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                Text("A seguir", color = Color.White, fontSize = 18.sp, fontWeight = FontWeight.Bold, modifier = Modifier.weight(1f))
                QueuePill(Icons.Rounded.Shuffle, "Aleatório", p.shuffle) { PlayerConnection.toggleShuffle() }
                Spacer(Modifier.width(8.dp))
                QueuePill(if (p.repeat == Player.REPEAT_MODE_ONE) Icons.Rounded.RepeatOne else Icons.Rounded.Repeat, "Repetir", p.repeat != Player.REPEAT_MODE_OFF) { PlayerConnection.cycleRepeat() }
            }
        }
        item {
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
                TextButton(onClick = { for (i in p.queue.lastIndex downTo p.index + 1) PlayerConnection.removeAt(i) }) { Text("Limpar fila", color = Color.White.copy(alpha = 0.7f)) }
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
