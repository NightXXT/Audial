package br.com.audial.ui

import androidx.compose.material.icons.rounded.Computer
import androidx.compose.foundation.layout.offset
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.draw.blur
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.onSizeChanged
import dev.chrisbanes.haze.HazeInput
import dev.chrisbanes.haze.HazeState
import dev.chrisbanes.haze.hazeSource
import dev.chrisbanes.haze.rememberHazeState
import dev.chrisbanes.haze.glass.ContinuousRoundedCornerShape
import dev.chrisbanes.haze.glass.GlassStyle
import dev.chrisbanes.haze.glass.OpticalSizeValue
import dev.chrisbanes.haze.glass.hazeGlass
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.animation.slideOutVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Home
import androidx.compose.material.icons.rounded.LibraryMusic
import androidx.compose.material.icons.rounded.Pause
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.LoadingIndicator
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import br.com.audial.playback.PlayerConnection
import br.com.audial.playback.PlayerUi
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import androidx.compose.material.icons.rounded.DirectionsCar

/**
 * A casca: abas Início, Buscar e Biblioteca embaixo, mini player logo acima, telas empilhadas por cima das abas e,
 * por cima de tudo, Tocando agora, boas-vindas e as folhas. O Voltar do Android fecha a de cima.
 */
@Composable
fun AudialRoot() {
    val player by PlayerConnection.state.collectAsState()
    BackHandler(enabled = Nav.sheet != null || Nav.nowPlaying || Nav.stack.isNotEmpty() || Nav.tab != 0) { Nav.back() }

    val history by br.com.audial.playback.Library.history.collectAsState()
    val haze = rememberHazeState()
    val density = androidx.compose.ui.platform.LocalDensity.current
    var barHeight by remember { mutableStateOf(0.dp) }

    Surface(color = MaterialTheme.colorScheme.surface, modifier = Modifier.fillMaxSize()) {
    Box(Modifier.fillMaxSize()) {
        // tudo o que rola passa por trás das barras de vidro: é isto que o vidro refrata
        Box(Modifier.fillMaxSize().hazeSource(haze)) {
            AmbientBackdrop(player.track?.artworkUrl ?: history.firstOrNull()?.artworkUrl)
            androidx.compose.runtime.CompositionLocalProvider(LocalBottomBar provides barHeight) {
                Box(Modifier.fillMaxSize().statusBarsPadding().imePadding()) {
                    AnimatedContent(Nav.tab, transitionSpec = { fadeIn() togetherWith fadeOut() }, label = "tab") { tab ->
                        when (tab) {
                            0 -> HomeScreen()
                            1 -> SearchScreen()
                            else -> LibraryScreen()
                        }
                    }
                    AnimatedContent(
                        Nav.stack.lastOrNull(),
                        transitionSpec = { slideInHorizontally { it } + fadeIn() togetherWith slideOutHorizontally { it } + fadeOut() },
                        label = "stack",
                    ) { screen ->
                        if (screen != null) {
                            Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.surface).clickable(enabled = false) {}) {
                                when (screen) {
                                    is Screen.Playlist -> PlaylistScreen(screen)
                                    Screen.Settings -> SettingsScreen()
                                    Screen.Sound -> SoundScreen()
                                    Screen.Log -> LogScreen()
                                }
                            }
                        }
                    }
                }
            }
        }
        // barras flutuantes de vidro (estilo "Liquid Glass"): aviso, mini player e abas
        Column(
            Modifier.align(Alignment.BottomCenter).fillMaxWidth().navigationBarsPadding().padding(bottom = 8.dp)
                .onSizeChanged { barHeight = with(density) { it.height.toDp() } + 8.dp },
        ) {
            UpdateBar()
            PcOfferBar(haze)
            RoadStatusBar(haze)
            MessageBar(player)
            AnimatedVisibility(player.track != null, enter = slideInVertically { it } + fadeIn(), exit = slideOutVertically { it } + fadeOut()) {
                MiniPlayer(player, haze)
            }
            GlassTabs(haze)
        }
        AnimatedVisibility(Nav.nowPlaying && player.track != null, enter = slideInVertically { it }, exit = slideOutVertically { it }) {
            NowPlayingScreen()
        }
        // na tela cheia as barras ficam escondidas: o aviso de erro aparece por cima dela
        if (Nav.nowPlaying) Box(Modifier.align(Alignment.BottomCenter).navigationBarsPadding()) { MessageBar(player) }
        LaunchedEffect(player.track == null) { if (player.track == null) Nav.nowPlaying = false }
        AnimatedVisibility(Nav.welcome, enter = fadeIn(), exit = fadeOut()) { WelcomeScreen() }
        Sheets()
    }
    }
}

/** Altura das barras de vidro: as telas somam isto ao fim das listas, para o último item não ficar escondido. */
val LocalBottomBar = androidx.compose.runtime.compositionLocalOf { 0.dp }

/** Vidro das barras: refrata o que passa por trás, com um véu da cor do tema para o texto ficar legível. */
@Composable
private fun barGlass(): GlassStyle {
    val surface = MaterialTheme.colorScheme.surfaceContainer
    // vidro claro (não acrílico): pouco véu, desfoque médio, borda que refrata e brilho de reflexo
    return remember(surface) {
        GlassStyle.clear.then {
            shape(ContinuousRoundedCornerShape(50))
            optics { copy(blurRadius = OpticalSizeValue.Fixed(9.dp)) }
            tint(surface.copy(alpha = 0.36f))
            fallbackColor(surface.copy(alpha = 0.94f))
            specularIntensity(0.45f)
            // sem as linhas brancas em cima e embaixo nem o contorno escuro dos lados
            rimHighlight(0f, 0.dp, 0f)
            edgeOutline(Color.Transparent, 0.dp)
        }
    }
}

/** Abas numa cápsula de vidro flutuante; a aba atual ganha uma pílula clara. */
@Composable
private fun GlassTabs(haze: HazeState) {
    Row(
        Modifier.padding(horizontal = 20.dp).fillMaxWidth().height(64.dp)
            .hazeGlass(HazeInput.Sources(haze), barGlass())
            .connectionFlash(ContinuousRoundedCornerShape(50))
            .padding(6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        listOf(Triple("Início", Icons.Rounded.Home, 0), Triple("Buscar", Icons.Rounded.Search, 1), Triple("Biblioteca", Icons.Rounded.LibraryMusic, 2))
            .forEach { (name, icon, index) ->
                val selected = Nav.tab == index && Nav.stack.isEmpty()
                val pill by androidx.compose.animation.animateColorAsState(
                    if (selected) MaterialTheme.colorScheme.primary.copy(alpha = 0.22f) else Color.Transparent, label = "pill",
                )
                val tint by androidx.compose.animation.animateColorAsState(
                    if (selected) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurface, label = "tint",
                )
                Column(
                    Modifier.weight(1f).fillMaxHeight().clip(RoundedCornerShape(50)).background(pill)
                        .clickable { Nav.selectTab(index) },
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.Center,
                ) {
                    // sombra escura atrás do ícone e do texto: continuam legíveis com uma capa branca passando por trás
                    Box(contentAlignment = Alignment.Center) {
                        Icon(icon, null, tint = Color.Black.copy(alpha = 0.45f), modifier = Modifier.size(22.dp).offset(y = 1.dp).blur(3.dp, androidx.compose.ui.draw.BlurredEdgeTreatment.Unbounded))
                        Icon(icon, null, tint = tint, modifier = Modifier.size(22.dp))
                    }
                    Text(
                        name, color = tint,
                        style = MaterialTheme.typography.labelSmall.copy(
                            shadow = androidx.compose.ui.graphics.Shadow(Color.Black.copy(alpha = 0.6f), androidx.compose.ui.geometry.Offset(0f, 1.5f), 6f),
                        ),
                    )
                }
            }
    }
}

/** Modo estrada sem sinal: "Sem sinal · mais 32 min de música". */
@Composable
private fun RoadStatusBar(haze: HazeState) {
    val status by br.com.audial.playback.RoadMode.status.collectAsState()
    var shown by remember { mutableStateOf("") }
    status?.let { shown = it }
    AnimatedVisibility(status != null, enter = slideInVertically { it } + fadeIn(), exit = slideOutVertically { it } + fadeOut()) {
        Row(
            Modifier.fillMaxWidth().padding(horizontal = 12.dp).padding(bottom = 10.dp)
                .hazeGlass(HazeInput.Sources(haze), barGlass())
                .padding(horizontal = 18.dp, vertical = 12.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(androidx.compose.material.icons.Icons.Rounded.DirectionsCar, null, tint = MaterialTheme.colorScheme.primary, modifier = Modifier.size(20.dp))
            Spacer(Modifier.width(12.dp))
            Text(shown, style = MaterialTheme.typography.titleSmall, maxLines = 1)
        }
    }
}

/** "Conectar ao PC?": ao abrir o app com o último PC ligado na rede. */
@Composable
private fun PcOfferBar(haze: HazeState) {
    val pc by br.com.audial.playback.PcRemote.offer.collectAsState()
    val scope = androidx.compose.runtime.rememberCoroutineScope()
    var shown by remember { mutableStateOf<br.com.audial.playback.PcRemote.Pc?>(null) }
    if (pc != null) shown = pc
    AnimatedVisibility(pc != null, enter = slideInVertically { it } + fadeIn(), exit = slideOutVertically { it } + fadeOut()) {
        val name = shown?.name.orEmpty()
        Row(
            Modifier.fillMaxWidth().padding(horizontal = 12.dp).padding(bottom = 10.dp)
                .hazeGlass(HazeInput.Sources(haze), barGlass())
                .connectionFlash(ContinuousRoundedCornerShape(50))
                .padding(start = 18.dp, end = 8.dp, top = 6.dp, bottom = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(androidx.compose.material.icons.Icons.Rounded.Computer, null, tint = MaterialTheme.colorScheme.primary, modifier = Modifier.size(22.dp))
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                Text("Conectar ao PC?", style = MaterialTheme.typography.titleSmall, maxLines = 1)
                Text(name, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = androidx.compose.ui.text.style.TextOverflow.Ellipsis)
            }
            androidx.compose.material3.TextButton(onClick = { scope.launch { br.com.audial.playback.PcRemote.answerOffer(false) } }) { Text("Agora não") }
            androidx.compose.material3.Button(onClick = {
                scope.launch { br.com.audial.playback.PcRemote.answerOffer(true)?.let { Nav.message = it } }
            }) { Text("Conectar") }
        }
    }
}

@Composable
private fun MiniPlayer(p: PlayerUi, haze: HazeState) {
    val track = p.track ?: return
    Box(
        Modifier.fillMaxWidth().padding(horizontal = 12.dp).padding(bottom = 10.dp)
            .hazeGlass(HazeInput.Sources(haze), barGlass())
            .connectionFlash(ContinuousRoundedCornerShape(50))
            .clip(RoundedCornerShape(50)).clickable { Nav.openNowPlaying() },
    ) {
        Row(Modifier.padding(start = 8.dp, end = 8.dp, top = 8.dp, bottom = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(contentAlignment = Alignment.Center) {
                // anel de progresso em volta da capa redonda
                androidx.compose.material3.CircularProgressIndicator(
                    progress = { if (p.durationMs > 0) (p.positionMs.toFloat() / p.durationMs).coerceIn(0f, 1f) else 0f },
                    modifier = Modifier.size(52.dp), strokeWidth = 2.5.dp, trackColor = Color.White.copy(alpha = 0.12f), gapSize = 0.dp,
                )
                Cover(track.artworkUrl, 44.dp, 22.dp)
            }
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                Text(track.title, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                val output by br.com.audial.playback.OutputDevices.current.collectAsState()
                val pc by br.com.audial.playback.PcRemote.active.collectAsState()
                if (pc == null && output.kind == br.com.audial.playback.OutputDevices.Kind.Phone) {
                    Text(track.artist, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                } else {
                    // tocando no fone, na caixa ou no carro: mostra onde, como no Spotify
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Icon(if (pc != null) androidx.compose.material.icons.Icons.Rounded.Computer else outputIcon(output.kind), null, tint = MaterialTheme.colorScheme.primary, modifier = Modifier.size(14.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(pc?.name ?: output.name, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.primary, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                }
            }
            FilledIconButton(onClick = { PlayerConnection.togglePlay() }) {
                if (p.isLoading) LoadingIndicator(Modifier.padding(6.dp), color = LocalContentColor.current)
                else Icon(if (p.isPlaying) Icons.Rounded.Pause else Icons.Rounded.PlayArrow, if (p.isPlaying) "Pausar" else "Tocar")
            }
            IconButton(onClick = { PlayerConnection.next() }) { Icon(Icons.Rounded.SkipNext, "Próxima") }
        }
    }
}

/** Fundo da tela principal: a capa da vez, bem desfocada, como uma luz no topo que some no escuro. */
@Composable
private fun AmbientBackdrop(artworkUrl: String?) {
    val surface = MaterialTheme.colorScheme.surface
    Box(Modifier.fillMaxSize()) {
        androidx.compose.animation.Crossfade(artworkUrl, animationSpec = androidx.compose.animation.core.tween(900), label = "ambient") { url ->
            coil3.compose.AsyncImage(
                model = coil3.request.ImageRequest.Builder(androidx.compose.ui.platform.LocalContext.current).data(url).size(64).build(),
                contentDescription = null, contentScale = androidx.compose.ui.layout.ContentScale.Crop,
                modifier = Modifier.fillMaxWidth().fillMaxHeight(0.55f).graphicsLayer { scaleX = 1.6f; scaleY = 1.6f; alpha = 0.55f }
                    .then(if (android.os.Build.VERSION.SDK_INT >= 31) Modifier.blur(70.dp, androidx.compose.ui.draw.BlurredEdgeTreatment.Unbounded) else Modifier),
            )
        }
        Box(
            Modifier.fillMaxSize().background(
                androidx.compose.ui.graphics.Brush.verticalGradient(
                    0f to surface.copy(alpha = 0.35f), 0.35f to surface.copy(alpha = 0.8f), 0.6f to surface,
                ),
            ),
        )
    }
}

/** "Atualização pronta": aparece quando o app já baixou e conferiu uma versão nova. */
@Composable
private fun UpdateBar() {
    val state by br.com.audial.update.Updater.state.collectAsState()
    val ready = state as? br.com.audial.update.Updater.State.Ready
    val context = androidx.compose.ui.platform.LocalContext.current
    AnimatedVisibility(ready != null && !Nav.nowPlaying, enter = slideInVertically { it } + fadeIn(), exit = fadeOut()) {
        val version = ready?.update?.version.orEmpty()
        Surface(
            shape = RoundedCornerShape(24.dp), color = MaterialTheme.colorScheme.primaryContainer,
            modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp).padding(bottom = 8.dp),
        ) {
            Row(Modifier.padding(start = 16.dp, end = 8.dp, top = 6.dp, bottom = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Text("Audial $version pronto", style = MaterialTheme.typography.titleSmall, color = MaterialTheme.colorScheme.onPrimaryContainer)
                    Text("Toque em Atualizar para instalar", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onPrimaryContainer.copy(alpha = 0.75f))
                }
                androidx.compose.material3.TextButton(onClick = { br.com.audial.update.Updater.dismiss() }) { Text("Depois") }
                androidx.compose.material3.Button(onClick = {
                    if (!br.com.audial.update.Updater.install(context)) Nav.message = "Libere \"instalar apps\" para o Audial e toque em Atualizar de novo"
                }) { Text("Atualizar") }
            }
        }
    }
}

/** Erro de reprodução ou aviso curto, acima do mini player (tocar fecha). */
@Composable
private fun MessageBar(p: PlayerUi) {
    val problem by br.com.audial.playback.PlaybackProblem.now.collectAsState()
    val text = Nav.message ?: problem ?: p.error
    LaunchedEffect(Nav.message) { if (Nav.message != null) { delay(4000); Nav.message = null } }
    AnimatedVisibility(text != null, enter = slideInVertically { it } + fadeIn(), exit = fadeOut()) {
        Surface(
            shape = RoundedCornerShape(16.dp),
            color = if (Nav.message != null) MaterialTheme.colorScheme.inverseSurface else MaterialTheme.colorScheme.errorContainer,
            modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp).padding(bottom = 8.dp).clickable { Nav.message = null },
        ) {
            Text(
                text.orEmpty(), Modifier.padding(16.dp), style = MaterialTheme.typography.bodyMedium,
                color = if (Nav.message != null) MaterialTheme.colorScheme.inverseOnSurface else MaterialTheme.colorScheme.onErrorContainer,
            )
        }
    }
}

