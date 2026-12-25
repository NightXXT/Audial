package br.com.audial.ui

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.spring
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.LibraryMusic
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Shuffle
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import br.com.audial.Log
import br.com.audial.data.Track
import br.com.audial.data.YouTubeMusic
import br.com.audial.playback.Library
import br.com.audial.playback.PlayerConnection

/**
 * Playlist/Álbum: capa grande com brilho, nome, total de músicas e tempo, Tocar e Aleatório, e as faixas. Também
 * mostra listas do aparelho (curtidas, playlists locais), que se atualizam sozinhas.
 */
@Composable
fun PlaylistScreen(screen: Screen.Playlist) {
    val summary = screen.summary
    val player by PlayerConnection.state.collectAsState()
    val liked by Library.liked.collectAsState()
    val locals by Library.playlists.collectAsState()
    var loaded by remember(summary.id) { mutableStateOf<List<Track>?>(null) }
    var failed by remember(summary.id) { mutableStateOf(false) }
    var attempt by remember { mutableIntStateOf(0) }
    var title by remember(summary.id) { mutableStateOf(summary.title) }
    var subtitle by remember(summary.id) { mutableStateOf(summary.subtitle) }
    var artwork by remember(summary.id) { mutableStateOf(summary.artworkUrl) }

    // listas do aparelho seguem a biblioteca (tirar uma música de uma playlist some na hora)
    val tracks: List<Track>? = when (screen.localId) {
        null -> loaded
        "liked" -> liked
        else -> locals.firstOrNull { it.id == screen.localId }?.tracks ?: screen.tracks
    }
    val kind = if (summary.isAlbum) "Álbum" else "Playlist"
    val from = if (summary.isAlbum) "do álbum $title" else "da playlist $title"

    LaunchedEffect(summary.id, attempt) {
        if (screen.localId != null || screen.tracks != null) { loaded = screen.tracks; return@LaunchedEffect }
        failed = false
        try {
            val (s, page) = YouTubeMusic.playlistPage(summary.id) ?: throw IllegalStateException("Lista vazia")
            title = s.title
            if (s.subtitle != null) subtitle = s.subtitle
            if (artwork == null) artwork = s.artworkUrl
            val all = page.items.toMutableList()
            loaded = all.toList()
            if (screen.playNow && all.isNotEmpty()) PlayerConnection.playQueue(all, 0, from)
            var token = page.continuation
            while (token != null && all.size < 500) {
                val more = YouTubeMusic.playlistMore(token, summary.isAlbum)
                all += more.items.filter { t -> all.none { it.id == t.id } }
                loaded = all.toList()
                token = more.continuation
            }
            // as capas de álbum dos primeiros clipes entram uma a uma, com a lista aberta
            YouTubeMusic.findCovers(all, 12).collect { (id, cover) ->
                loaded = loaded?.map { if (it.id == id) it.copy(artworkUrl = cover) else it }
            }
        } catch (e: kotlinx.coroutines.CancellationException) {
            throw e
        } catch (e: Exception) {
            Log.write("Playlist ${summary.id}: $e")
            if (loaded == null) failed = true
        }
    }

    val scale = remember { Animatable(0.85f) }
    LaunchedEffect(Unit) { scale.animateTo(1f, spring(dampingRatio = 0.5f, stiffness = 300f)) }

    Column(Modifier.fillMaxSize()) {
        BackBar()
        LazyColumn(contentPadding = PaddingValues(start = 16.dp, end = 16.dp, bottom = 24.dp + LocalBottomBar.current), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            item {
                Box(Modifier.fillMaxWidth().height(240.dp), contentAlignment = Alignment.Center) {
                    Glow(Modifier.size(320.dp))
                    Cover(artwork, 200.dp, 24.dp, Modifier.graphicsLayer { scaleX = scale.value; scaleY = scale.value })
                }
            }
            item {
                Column(Modifier.padding(top = 16.dp, bottom = 12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Text(kind, style = MaterialTheme.typography.labelLarge, color = MaterialTheme.colorScheme.primary)
                    Text(title, style = MaterialTheme.typography.headlineMedium, fontWeight = FontWeight.Bold, maxLines = 2, overflow = TextOverflow.Ellipsis)
                    val list = tracks.orEmpty()
                    val seconds = list.sumOf { it.durationSec ?: 0 }
                    // o YouTube Music já diz quantas e quanto tempo no subtítulo; nas listas do aparelho, conta aqui
                    val header = subtitle?.takeIf { screen.localId == null }
                    val meta = if (header != null) header else listOfNotNull(
                        if (list.isEmpty()) null else songs(list.size),
                        if (seconds > 0) length(seconds) else null,
                    ).joinToString(" • ")
                    Text(meta, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 2, overflow = TextOverflow.Ellipsis)
                }
            }
            item {
                Row(Modifier.padding(bottom = 12.dp), horizontalArrangement = Arrangement.spacedBy(12.dp), verticalAlignment = Alignment.CenterVertically) {
                    FilledIconButton(onClick = { tracks?.let { PlayerConnection.playQueue(it, 0, from) } }, modifier = Modifier.size(56.dp)) {
                        Icon(Icons.Rounded.PlayArrow, "Tocar")
                    }
                    FilledTonalButton(onClick = { tracks?.let { PlayerConnection.playShuffled(it, from) } }) {
                        Icon(Icons.Rounded.Shuffle, null, Modifier.padding(end = 8.dp))
                        Text("Aleatório")
                    }
                }
            }
            when {
                failed -> item { Notice(Icons.Rounded.LibraryMusic, "Não deu para abrir esta lista", "Confira a internet e tente de novo.", "Tentar de novo") { attempt++ } }
                tracks == null -> item { SkeletonRows(6) }
                tracks.isEmpty() -> item { Notice(Icons.Rounded.MusicNote, "Lista vazia", "Não tem nenhuma música aqui ainda.") }
                else -> itemsIndexed(tracks, key = { _, t -> t.id }) { i, t ->
                    TrackRow(
                        t, { PlayerConnection.playQueue(tracks, i, from) },
                        { Nav.sheet = Sheet.TrackMenu(t, playlistId = screen.localId?.takeIf { it != "liked" }) },
                        t.id == player.track?.id,
                    )
                }
            }
        }
    }
}

private fun length(seconds: Int): String {
    val h = seconds / 3600
    val m = (seconds % 3600) / 60
    return if (h > 0) "${h}h %02dmin".format(m) else "${m}min"
}
