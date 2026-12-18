package br.com.audial.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowForward
import androidx.compose.material.icons.rounded.CloudOff
import androidx.compose.material.icons.rounded.Headphones
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.foundation.clickable
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import br.com.audial.Log
import br.com.audial.data.Shelf
import br.com.audial.data.Track
import br.com.audial.data.YouTubeMusic
import br.com.audial.playback.Library
import br.com.audial.playback.PlayerConnection
import kotlinx.coroutines.launch
import java.time.LocalTime

private object HomeMemory {
    var shelves by mutableStateOf<List<Shelf>?>(null)
    var failed by mutableStateOf(false)
}

/**
 * Início: saudação com Configurações, "Continuar ouvindo", "Tocadas recentemente" (histórico do aparelho), "Mix do
 * dia" (rádio da última música, com mosaico de capas) e as prateleiras do Início do YouTube Music.
 */
@Composable
fun HomeScreen() {
    val player by PlayerConnection.state.collectAsState()
    val history by Library.history.collectAsState()
    val scope = rememberCoroutineScope()

    suspend fun load() {
        HomeMemory.failed = false
        HomeMemory.shelves = try {
            YouTubeMusic.home()
        } catch (e: Exception) {
            Log.write("Início: $e")
            HomeMemory.failed = true
            null
        }
    }
    LaunchedEffect(Unit) { if (HomeMemory.shelves == null) load() }

    val hour = LocalTime.now().hour
    val hello = when { hour < 5 -> "Boa madrugada"; hour < 12 -> "Bom dia"; hour < 18 -> "Boa tarde"; else -> "Boa noite" }
    val last = player.track ?: history.firstOrNull()

    LazyColumn(contentPadding = PaddingValues(bottom = 24.dp + LocalBottomBar.current), verticalArrangement = Arrangement.spacedBy(24.dp)) {
        item {
            TabHeader(hello) {
                IconButton(onClick = { Nav.push(Screen.Settings) }) { Icon(Icons.Rounded.Settings, "Configurações") }
            }
        }
        if (last == null) {
            item {
                Box(Modifier.padding(horizontal = 16.dp)) {
                    Notice(Icons.Rounded.Headphones, "Sua música, no bolso", "Busque qualquer música, álbum ou artista e já sai tocando.", "Buscar música") { Nav.selectTab(1) }
                }
            }
        } else {
            item {
                Section("Continuar ouvindo") { ContinueCard(last, player.track != null, history) }
            }
            if (history.isNotEmpty()) {
                val list = history.take(12)
                item {
                    Section("Tocadas recentemente") {
                        LazyRow(contentPadding = PaddingValues(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                            itemsIndexed(list, key = { _, t -> t.id }) { i, t ->
                                SquareCard(t.title, t.artist, t.artworkUrl, { PlayerConnection.playQueue(list, i, "das tocadas recentemente") })
                            }
                        }
                    }
                }
            }
            if (history.size >= 2) item { Section("Mix do dia") { MixCard(history) } }
        }
        val shelves = HomeMemory.shelves
        when {
            HomeMemory.failed -> item {
                Box(Modifier.padding(horizontal = 16.dp)) {
                    Notice(Icons.Rounded.CloudOff, "Sem conexão", "Tente de novo quando a internet voltar.", "Tentar de novo") { scope.launch { load() } }
                }
            }
            shelves == null -> item { Box(Modifier.padding(horizontal = 16.dp)) { SkeletonRows(3) } }
            else -> items(shelves, key = { it.title }) { shelf ->
                Section(shelf.title) {
                    LazyRow(contentPadding = PaddingValues(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                        items(shelf.playlists.take(15), key = { "p" + it.id }) { p ->
                            SquareCard(p.title, p.subtitle ?: "Mix e playlists", p.artworkUrl, { Nav.push(Screen.Playlist(p)) })
                        }
                        itemsIndexed(shelf.tracks.take(20), key = { _, t -> "t" + t.id }) { i, t ->
                            SquareCard(t.title, t.artist, t.artworkUrl, { PlayerConnection.playQueue(shelf.tracks, i, "do Início") })
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun Section(title: String, content: @Composable () -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
        SectionTitle(title, Modifier.padding(horizontal = 16.dp))
        content()
    }
}

@Composable
private fun ContinueCard(track: Track, current: Boolean, history: List<Track>) {
    GlowCard(onClick = { if (current) Nav.openNowPlaying() else PlayerConnection.playQueue(history, 0, "das tocadas recentemente") }) {
        Row(Modifier.padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
            Cover(track.artworkUrl, 64.dp, 12.dp)
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                Text(track.title, style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(if (current) "${track.artist} • tocando agora" else track.artist, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            FilledIconButton(onClick = { if (current) Nav.openNowPlaying() else PlayerConnection.playQueue(history, 0, "das tocadas recentemente") }, modifier = Modifier.size(48.dp)) {
                Icon(if (current) Icons.AutoMirrored.Rounded.ArrowForward else Icons.Rounded.PlayArrow, null)
            }
        }
    }
}

@Composable
private fun MixCard(recent: List<Track>) {
    val seed = recent.first()
    GlowCard(raised = true, onClick = { PlayerConnection.playRadio(seed, "do Mix do dia") }) {
        Row(Modifier.padding(16.dp), verticalAlignment = Alignment.CenterVertically) {
            Mosaic(recent.map { it.artworkUrl }.distinct().take(4), 96.dp)
            Spacer(Modifier.width(16.dp))
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text("Mix do dia", style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.SemiBold)
                Text(recent.map { it.artist }.distinct().take(3).joinToString(", ") + " e mais", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 2, overflow = TextOverflow.Ellipsis)
                Text("Parecidas com ${seed.title}", style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.primary, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            FilledIconButton(onClick = { PlayerConnection.playRadio(seed, "do Mix do dia") }, modifier = Modifier.size(56.dp)) { Icon(Icons.Rounded.PlayArrow, "Tocar") }
        }
    }
}

/** Cartão com o brilho rosa/roxo saindo do canto. */
@Composable
fun GlowCard(raised: Boolean = false, onClick: () -> Unit, content: @Composable () -> Unit) {
    Surface(
        shape = RoundedCornerShape(28.dp),
        color = if (raised) MaterialTheme.colorScheme.surfaceContainerHigh else MaterialTheme.colorScheme.surfaceContainer,
        modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp).clip(RoundedCornerShape(28.dp)).clickable(onClick = onClick),
    ) {
        Box {
            CornerGlow(Modifier.matchParentSize())
            content()
        }
    }
}

