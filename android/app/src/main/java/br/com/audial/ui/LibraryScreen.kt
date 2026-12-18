package br.com.audial.ui

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.List
import androidx.compose.material.icons.automirrored.rounded.Sort
import androidx.compose.material.icons.rounded.Favorite
import androidx.compose.material.icons.rounded.GridView
import androidx.compose.material.icons.rounded.LibraryMusic
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import br.com.audial.data.PlaylistSummary
import br.com.audial.data.Track
import br.com.audial.playback.Library
import br.com.audial.playback.PlayerConnection
import java.text.Collator
import java.util.Locale

private data class Item(val title: String, val subtitle: String, val artwork: String?, val open: () -> Unit, val more: (() -> Unit)? = null)

/**
 * Biblioteca: chips (Playlists, Álbuns, Artistas, Curtidas), "Ordenar" e grade/lista. Tudo fica no aparelho: curtidas,
 * playlists criadas no Audial, e álbuns/artistas tirados do que foi curtido e ouvido.
 */
@Composable
fun LibraryScreen() {
    val liked by Library.liked.collectAsState()
    val history by Library.history.collectAsState()
    val playlists by Library.playlists.collectAsState()
    var tab by rememberSaveable { mutableStateOf("playlists") }
    var recentFirst by rememberSaveable { mutableStateOf(true) }
    var grid by rememberSaveable { mutableStateOf(false) }

    val known = (liked + history).distinctBy { it.id }
    var items = when (tab) {
        "liked" -> liked.mapIndexed { i, t -> Item(t.title, t.artist, t.artworkUrl, { PlayerConnection.playQueue(liked, i, "das músicas curtidas") }, { Nav.sheet = Sheet.TrackMenu(t) }) }
        "albums" -> known.filter { !it.album.isNullOrBlank() }.groupBy { it.album!! to it.artist }.map { (key, g) ->
            Item(key.first, "Álbum • ${key.second}", g.first().artworkUrl, { Nav.searchFor("${key.first} ${key.second}") })
        }
        "artists" -> known.groupBy { it.artist.split(',').first().trim() }.map { (name, g) ->
            Item(name, "Artista • ${songs(g.size)} ouvidas", g.first().artworkUrl, { Nav.searchFor(name) })
        }
        else -> buildList {
            if (liked.isNotEmpty()) add(
                Item("Músicas curtidas", "Playlist • ${songs(liked.size)}", liked.first().artworkUrl, {
                    Nav.push(Screen.Playlist(PlaylistSummary("liked", "Músicas curtidas", null, liked.first().artworkUrl), tracks = liked, localId = "liked"))
                }),
            )
            (if (recentFirst) playlists.reversed() else playlists).forEach { p ->
                add(
                    Item(p.name, "Playlist • ${songs(p.tracks.size)}", p.tracks.firstOrNull()?.artworkUrl, {
                        Nav.push(Screen.Playlist(PlaylistSummary(p.id, p.name, null, p.tracks.firstOrNull()?.artworkUrl), tracks = p.tracks, localId = p.id))
                    }, { Nav.sheet = Sheet.PlaylistMenu(p) }),
                )
            }
        }
    }
    if (!recentFirst) {
        val collator = Collator.getInstance(Locale.forLanguageTag("pt-BR"))
        items = items.sortedWith { a, b -> collator.compare(a.title, b.title) }
    }

    Column(Modifier.fillMaxSize()) {
        TabHeader("Biblioteca")
        LazyRow(contentPadding = PaddingValues(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            items(listOf("playlists" to "Playlists", "albums" to "Álbuns", "artists" to "Artistas", "liked" to "Curtidas")) { (key, name) ->
                Chip(name, tab == key, { tab = key })
            }
        }
        Row(Modifier.fillMaxWidth().padding(horizontal = 8.dp)) {
            TextButton(onClick = { recentFirst = !recentFirst }) {
                Icon(Icons.AutoMirrored.Rounded.Sort, null, Modifier.padding(end = 8.dp))
                Text(if (recentFirst) "Ordenar: Recentes" else "Ordenar: A–Z")
            }
            Box(Modifier.weight(1f))
            IconButton(onClick = { grid = !grid }) {
                Icon(if (grid) Icons.AutoMirrored.Rounded.List else Icons.Rounded.GridView, if (grid) "Lista" else "Grade")
            }
        }
        LazyVerticalGrid(
            columns = GridCells.Fixed(if (grid) 2 else 1),
            contentPadding = PaddingValues(start = 16.dp, end = 16.dp, bottom = 24.dp + LocalBottomBar.current),
            horizontalArrangement = Arrangement.spacedBy(12.dp),
            verticalArrangement = Arrangement.spacedBy(if (grid) 16.dp else 4.dp),
        ) {
            if (items.isEmpty()) {
                item(span = { GridItemSpan(maxLineSpan) }) {
                    when (tab) {
                        "liked" -> Notice(Icons.Rounded.Favorite, "Suas músicas curtidas aparecem aqui", "Toque no coração em qualquer música para salvar na sua coleção sem precisar criar conta.", "Explorar músicas") { Nav.selectTab(1) }
                        "playlists" -> Notice(Icons.Rounded.LibraryMusic, "Nenhuma playlist ainda", "No menu ⋮ de uma música, escolha \"Adicionar à playlist\" para criar a primeira.", "Explorar músicas") { Nav.selectTab(1) }
                        else -> Notice(Icons.Rounded.LibraryMusic, "Nada por aqui ainda", "Os álbuns e artistas que você ouvir e curtir aparecem aqui.", "Explorar músicas") { Nav.selectTab(1) }
                    }
                }
            }
            items(items, key = { it.title + it.subtitle }) { item ->
                if (grid) {
                    Column(Modifier.clip(RoundedCornerShape(16.dp)).clickable(onClick = item.open)) {
                        Cover(item.artwork, null, 16.dp, Modifier.fillMaxWidth().aspectRatio(1f))
                        Text(item.title, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 8.dp))
                        Text(item.subtitle, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                } else {
                    TrackRow(Track(item.title, item.title, item.subtitle, artworkUrl = item.artwork), item.open, item.more, subtitle = item.subtitle)
                }
            }
        }
    }
}
