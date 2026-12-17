package br.com.audial.ui

import androidx.activity.compose.BackHandler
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
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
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

/**
 * A casca: abas Início, Buscar e Biblioteca embaixo, mini player logo acima, telas empilhadas por cima das abas e,
 * por cima de tudo, Tocando agora, boas-vindas e as folhas. O Voltar do Android fecha a de cima.
 */
@Composable
fun AudialRoot() {
    val player by PlayerConnection.state.collectAsState()
    BackHandler(enabled = Nav.sheet != null || Nav.nowPlaying || Nav.stack.isNotEmpty() || Nav.tab != 0) { Nav.back() }

    Surface(color = MaterialTheme.colorScheme.surface, modifier = Modifier.fillMaxSize()) {
    Box(Modifier.fillMaxSize()) {
        Column(Modifier.fillMaxSize()) {
            Box(Modifier.weight(1f).fillMaxWidth().statusBarsPadding().imePadding()) {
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
            MessageBar(player)
            AnimatedVisibility(player.track != null, enter = slideInVertically { it } + fadeIn(), exit = slideOutVertically { it } + fadeOut()) {
                MiniPlayer(player)
            }
            NavigationBar(containerColor = MaterialTheme.colorScheme.surfaceContainer) {
                listOf(Triple("Início", Icons.Rounded.Home, 0), Triple("Buscar", Icons.Rounded.Search, 1), Triple("Biblioteca", Icons.Rounded.LibraryMusic, 2))
                    .forEach { (name, icon, index) ->
                        NavigationBarItem(
                            selected = Nav.tab == index && Nav.stack.isEmpty(),
                            onClick = { Nav.selectTab(index) },
                            icon = { Icon(icon, null) },
                            label = { Text(name) },
                        )
                    }
            }
        }
        AnimatedVisibility(Nav.nowPlaying && player.track != null, enter = slideInVertically { it }, exit = slideOutVertically { it }) {
            NowPlayingScreen()
        }
        LaunchedEffect(player.track == null) { if (player.track == null) Nav.nowPlaying = false }
        AnimatedVisibility(Nav.welcome, enter = fadeIn(), exit = fadeOut()) { WelcomeScreen() }
        Sheets()
    }
    }
}

@Composable
private fun MiniPlayer(p: PlayerUi) {
    val track = p.track ?: return
    Surface(
        shape = RoundedCornerShape(24.dp), color = MaterialTheme.colorScheme.surfaceContainerHigh,
        modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 8.dp).clip(RoundedCornerShape(24.dp)).clickable { Nav.openNowPlaying() },
    ) {
        Column {
            Row(Modifier.padding(start = 10.dp, end = 8.dp, top = 10.dp, bottom = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                Cover(track.artworkUrl, 48.dp, 14.dp)
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text(track.title, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(track.artist, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                FilledIconButton(onClick = { PlayerConnection.togglePlay() }) {
                    if (p.isLoading) LoadingIndicator(Modifier.padding(6.dp), color = LocalContentColor.current)
                    else Icon(if (p.isPlaying) Icons.Rounded.Pause else Icons.Rounded.PlayArrow, if (p.isPlaying) "Pausar" else "Tocar")
                }
                IconButton(onClick = { PlayerConnection.next() }) { Icon(Icons.Rounded.SkipNext, "Próxima") }
            }
            LinearProgressIndicator(
                progress = { if (p.durationMs > 0) (p.positionMs.toFloat() / p.durationMs).coerceIn(0f, 1f) else 0f },
                modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp).padding(bottom = 6.dp).height(3.dp),
                drawStopIndicator = {},
            )
        }
    }
}

/** Erro de reprodução ou aviso curto, acima do mini player (tocar fecha). */
@Composable
private fun MessageBar(p: PlayerUi) {
    val text = Nav.message ?: p.error
    LaunchedEffect(Nav.message) { if (Nav.message != null) { delay(4000); Nav.message = null } }
    AnimatedVisibility(text != null, enter = slideInVertically { it } + fadeIn(), exit = fadeOut()) {
        Surface(
            shape = RoundedCornerShape(16.dp),
            color = if (Nav.message != null) MaterialTheme.colorScheme.inverseSurface else MaterialTheme.colorScheme.errorContainer,
            modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp).padding(top = 4.dp).clickable { Nav.message = null },
        ) {
            Text(
                text.orEmpty(), Modifier.padding(16.dp), style = MaterialTheme.typography.bodyMedium,
                color = if (Nav.message != null) MaterialTheme.colorScheme.inverseOnSurface else MaterialTheme.colorScheme.onErrorContainer,
            )
        }
    }
}

