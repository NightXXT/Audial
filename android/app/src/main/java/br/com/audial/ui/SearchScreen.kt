package br.com.audial.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.History
import androidx.compose.material.icons.rounded.NorthWest
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextField
import androidx.compose.material3.TextFieldDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import br.com.audial.Log
import br.com.audial.data.Artist
import br.com.audial.data.LinkKind
import br.com.audial.data.MusicException
import br.com.audial.data.PlaylistSummary
import br.com.audial.data.SearchKind
import br.com.audial.data.SearchPause
import br.com.audial.data.formatTime
import br.com.audial.data.Track
import br.com.audial.data.YouTubeLink
import br.com.audial.data.YouTubeMusic
import br.com.audial.playback.Library
import br.com.audial.playback.PlayerConnection
import br.com.audial.playback.Settings
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch

/** O resultado da busca na tela. */
private data class Results(
    val tracks: List<Track> = emptyList(),
    val playlists: List<PlaylistSummary> = emptyList(),
    val artists: List<Artist> = emptyList(),
    /** "Tudo" pede só as músicas; álbuns, playlists e artistas, quando a pessoa chega ao fim delas. */
    val restAsked: Boolean = true,
)

private sealed interface SearchState {
    data object Idle : SearchState
    data object Loading : SearchState
    data class Done(val results: Results) : SearchState
    /** Sem o catálogo: por que, e as músicas da própria pessoa que combinam com a busca. */
    data class Failed(val message: String, val refused: Boolean, val own: List<Track>) : SearchState
}

/** Guarda a busca entre trocas de aba. */
private object SearchMemory {
    var query by mutableStateOf("")
    var searched by mutableStateOf("")
    var chip by mutableStateOf("all")
    var state by mutableStateOf<SearchState>(SearchState.Idle)
}

private val genres = listOf(
    "MPB & Pop" to "MPB", "Eletrônica" to "música eletrônica", "Lo-Fi & Foco" to "lofi",
    "Samba & Pagode" to "pagode", "Sertanejo" to "sertanejo", "Funk" to "funk",
)

/**
 * Buscar: campo grande em pílula com sugestões, chips (Tudo, Músicas, Álbuns, Artistas, Playlists), "Melhor
 * resultado" e as músicas. Antes de buscar: buscas recentes e gêneros. Um link do YouTube abre a música ou a lista.
 */
@Composable
fun SearchScreen() {
    val scope = rememberCoroutineScope()
    val focus = LocalFocusManager.current
    val player by PlayerConnection.state.collectAsState()
    var suggestions by remember { mutableStateOf(emptyList<String>()) }
    var job by remember { mutableStateOf<Job?>(null) }
    val m = SearchMemory
    val changes by Settings.changes.collectAsState()
    val snow = changes.let { Settings.searchSnow }

    fun run(query: String, chip: String = m.chip) {
        val q = query.trim()
        if (q.isEmpty()) return
        focus.clearFocus()
        suggestions = emptyList()
        m.query = q
        m.searched = q
        m.chip = chip
        Settings.addRecentSearch(q)
        Log.write("Buscar \"$q\" ($chip)")
        job?.cancel()
        m.state = SearchState.Loading
        job = scope.launch {
            m.state = try {
                SearchState.Done(search(q, chip))
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                Log.write("Busca falhou: $e")
                SearchState.Failed(
                    e.message ?: "Tente de novo quando a internet voltar.", (e as? MusicException)?.refused == true,
                    if (YouTubeLink.parse(q) != null || chip !in listOf("all", "tracks")) emptyList() else Library.search(q),
                )
            }
        }
    }

    LaunchedEffect(Nav.pendingSearch) {
        Nav.pendingSearch?.let { run(it, "all"); Nav.pendingSearch = null }
    }

    Column(Modifier.fillMaxSize()) {
        TabHeader("Buscar")
        TextField(
            value = m.query,
            onValueChange = { text ->
                m.query = text
                if (text.isEmpty()) { m.searched = ""; m.state = SearchState.Idle }
                job?.takeIf { m.state !is SearchState.Loading }?.cancel()
                scope.launch {
                    delay(400)
                    if (m.query == text && text.isNotBlank() && YouTubeLink.parse(text) == null && text != m.searched) {
                        val found = runCatching { YouTubeMusic.suggestions(text) }.getOrDefault(emptyList())
                        if (m.query == text) suggestions = found // a resposta de um texto antigo não troca a de agora
                    } else if (text.isBlank()) suggestions = emptyList()
                }
            },
            placeholder = { Text("Músicas, artistas, álbuns ou link") },
            leadingIcon = { Icon(Icons.Rounded.Search, null) },
            trailingIcon = {
                if (m.query.isNotEmpty()) IconButton(onClick = { m.query = ""; m.searched = ""; m.state = SearchState.Idle; suggestions = emptyList() }) {
                    Icon(Icons.Rounded.Close, "Limpar")
                }
            },
            singleLine = true,
            shape = RoundedCornerShape(28.dp),
            colors = TextFieldDefaults.colors(
                focusedIndicatorColor = Color.Transparent, unfocusedIndicatorColor = Color.Transparent,
                focusedContainerColor = Color.Transparent, unfocusedContainerColor = Color.Transparent,
            ),
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
            keyboardActions = KeyboardActions(onSearch = { run(m.query) }),
            modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp).padding(bottom = 12.dp)
                .clip(RoundedCornerShape(28.dp)).background(MaterialTheme.colorScheme.surfaceContainerHigh)
                .then(if (snow) Modifier.searchSnow() else Modifier),
        )
        if (suggestions.isNotEmpty() && m.query != m.searched) {
            LazyColumn(contentPadding = PaddingValues(start = 8.dp, end = 8.dp, bottom = LocalBottomBar.current)) {
                items(suggestions) { s ->
                    Row(
                        Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).clickable { run(s) }.padding(horizontal = 12.dp, vertical = 14.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Icon(Icons.Rounded.Search, null, tint = MaterialTheme.colorScheme.onSurfaceVariant)
                        Spacer(Modifier.width(16.dp))
                        Text(s, Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                        IconButton(onClick = { m.query = s }) { Icon(Icons.Rounded.NorthWest, "Completar", tint = MaterialTheme.colorScheme.onSurfaceVariant) }
                    }
                }
            }
            return@Column
        }
        if (m.searched.isEmpty()) {
            EmptySearch(onSearch = { run(it, "all") })
            return@Column
        }
        LazyRow(contentPadding = PaddingValues(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            items(listOf("all" to "Tudo", "tracks" to "Músicas", "albums" to "Álbuns", "artists" to "Artistas", "playlists" to "Playlists")) { (key, name) ->
                Chip(name, m.chip == key, onClick = { if (m.chip != key) run(m.searched, key) })
            }
        }
        Spacer(Modifier.height(8.dp))
        when (val s = m.state) {
            SearchState.Idle -> Unit
            SearchState.Loading -> Box(Modifier.padding(16.dp)) { SkeletonRows(6) }
            is SearchState.Failed -> FailedResults(s, m.searched, player.track?.id) { run(m.searched) }
            is SearchState.Done -> ResultsList(s.results, m.chip, m.searched, player.track?.id, ::run) {
                // os que faltam do "Tudo", um pedido por vez; falhou, a lista fica só com as músicas
                val query = m.searched
                val more = runCatching { YouTubeMusic.search(query, SearchKind.Playlists).playlists }
                val artists = if (more.isSuccess) runCatching { YouTubeMusic.search(query, SearchKind.Artists).artists }.getOrNull() else null
                kotlinx.coroutines.currentCoroutineContext().ensureActive()
                if (m.state === s) m.state = SearchState.Done(s.results.copy(playlists = more.getOrDefault(emptyList()), artists = artists.orEmpty(), restAsked = true))
            }
        }
    }
}

private suspend fun search(query: String, chip: String): Results {
    YouTubeLink.parse(query)?.let { return openLink(it) }
    return when (chip) {
        "tracks" -> Results(tracks = YouTubeMusic.search(query, SearchKind.Tracks).tracks)
        "albums" -> Results(playlists = YouTubeMusic.search(query, SearchKind.Albums).playlists)
        "artists" -> Results(artists = YouTubeMusic.search(query, SearchKind.Artists).artists)
        "playlists" -> Results(playlists = YouTubeMusic.search(query, SearchKind.Playlists).playlists)
        else -> Results(YouTubeMusic.search(query, SearchKind.Tracks).tracks, restAsked = false)
    }
}

/** A busca falhou: o aviso certo e, embaixo, o que a pessoa já tem que combina. */
@Composable
private fun FailedResults(failed: SearchState.Failed, query: String, playingId: String?, retry: () -> Unit) {
    // a espera conta na tela; o botão só aparece quando já dá para pedir
    val left by produceState(if (failed.refused) SearchPause.secondsLeft() else 0, failed) {
        while (failed.refused) {
            value = SearchPause.secondsLeft()
            if (value == 0) break
            delay(500)
        }
    }
    LazyColumn(contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 8.dp, bottom = 24.dp + LocalBottomBar.current), verticalArrangement = Arrangement.spacedBy(4.dp)) {
        item {
            Notice(
                Icons.Rounded.Search, if (failed.refused) "O YouTube não está aceitando buscas" else "A busca não funcionou",
                when {
                    !failed.refused -> failed.message
                    left > 0 -> "Ele está recusando buscas da sua internet. Não é o seu aparelho. Dá para tentar de novo em ${formatTime(left * 1000L)}."
                    else -> "Ele estava recusando buscas da sua internet. Já dá para tentar de novo."
                },
                if (left > 0) null else "Tentar de novo", retry,
            )
        }
        if (failed.own.isNotEmpty()) {
            item { SectionTitle("Do que você já tem", Modifier.padding(top = 16.dp, bottom = 8.dp)) }
            items(failed.own, key = { it.id }) { t ->
                TrackRow(t, { PlayerConnection.playQueue(listOf(t), 0, "da busca \"$query\"") }, { Nav.sheet = Sheet.TrackMenu(t) }, t.id == playingId)
            }
        }
    }
}

/** Um link colado: a música (e a playlist de onde ela foi compartilhada), ou a playlist/álbum. */
private suspend fun openLink(link: YouTubeLink): Results {
    if (link.kind == LinkKind.Channel) throw IllegalStateException("Links de canal ainda não abrem aqui. Busque pelo nome do artista.")
    val tracks = mutableListOf<Track>()
    val playlists = mutableListOf<PlaylistSummary>()
    if (link.kind == LinkKind.Video) YouTubeMusic.track(link.id)?.let { tracks += it }
    val listId = if (link.kind == LinkKind.Playlist) link.id else link.playlistId
    if (listId != null && !listId.startsWith("RD")) {
        runCatching { YouTubeMusic.playlist(listId) }.getOrNull()?.let { (summary, list) ->
            playlists += summary
            tracks += list.filter { t -> tracks.none { it.id == t.id } }
        }
    }
    if (tracks.isEmpty() && playlists.isEmpty()) {
        throw IllegalStateException(
            if (link.kind == LinkKind.Playlist) "Não encontrei essa playlist ou álbum no YouTube Music. Ela pode ser privada."
            else "Não encontrei essa música no YouTube Music. O vídeo pode ser privado ou ter sido removido.",
        )
    }
    return Results(tracks, playlists)
}

@Composable
private fun ResultsList(r: Results, chip: String, query: String, playingId: String?, search: (String, String) -> Unit, loadRest: suspend () -> Unit) {
    val from = if (YouTubeLink.parse(query) != null) "do link compartilhado" else "da busca \"$query\""
    val empty = r.tracks.isEmpty() && r.playlists.isEmpty() && r.artists.isEmpty()
    LazyColumn(contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 4.dp, bottom = 24.dp + LocalBottomBar.current), verticalArrangement = Arrangement.spacedBy(4.dp)) {
        if (empty && !r.restAsked) {
            item(key = "resto") { LaunchedEffect(query) { loadRest() }; SkeletonRows(4) }
            return@LazyColumn
        }
        if (empty) {
            item { Notice(Icons.Rounded.Search, "Nada encontrado", "Tente outro nome ou confira a escrita.") }
            return@LazyColumn
        }
        if (chip == "all") {
            if (r.tracks.isNotEmpty()) item { SectionTitle("Músicas", Modifier.padding(vertical = 8.dp)) }
            itemsIndexed(r.tracks, key = { _, t -> "t" + t.id }) { i, t ->
                TrackRow(t, { PlayerConnection.playQueue(listOf(t), 0, from) }, { Nav.sheet = Sheet.TrackMenu(t) }, t.id == playingId)
            }
            // chegou ao fim das músicas: agora sim pede o resto
            if (!r.restAsked) item(key = "resto") { LaunchedEffect(query) { loadRest() }; Box(Modifier.padding(top = 16.dp)) { SkeletonRows(2) } }
            r.playlists.firstOrNull()?.let { best ->
                item { SectionTitle("Álbuns e playlists", Modifier.padding(top = 16.dp, bottom = 8.dp)) }
                item { BestCard(best) }
            }
            if (r.playlists.size > 1) {
                item {
                    LazyRow(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                        items(r.playlists.drop(1).take(10)) { p ->
                            SquareCard(p.title, p.subtitle ?: "Álbum ou playlist", p.artworkUrl, { Nav.push(Screen.Playlist(p)) })
                        }
                    }
                }
            }
            if (r.artists.isNotEmpty()) {
                item { SectionTitle("Artistas", Modifier.padding(top = 16.dp, bottom = 8.dp)) }
                item {
                    LazyRow(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                        items(r.artists.take(10)) { a -> SquareCard(a.name, "Artista", a.artworkUrl, { search(a.name, "all") }, 120.dp) }
                    }
                }
            }
        } else if (chip == "tracks") {
            itemsIndexed(r.tracks, key = { _, t -> t.id }) { i, t ->
                TrackRow(t, { PlayerConnection.playQueue(listOf(t), 0, from) }, { Nav.sheet = Sheet.TrackMenu(t) }, t.id == playingId)
            }
        } else if (chip == "artists") {
            items(r.artists, key = { it.id }) { a ->
                TrackRow(Track(a.id, a.name, "Artista", artworkUrl = a.artworkUrl), { search(a.name, "all") })
            }
        } else {
            items(r.playlists, key = { it.id }) { p ->
                TrackRow(Track(p.id, p.title, p.subtitle ?: if (chip == "albums") "Álbum" else "Playlist", artworkUrl = p.artworkUrl), { Nav.push(Screen.Playlist(p)) })
            }
        }
    }
}

@Composable
private fun BestCard(best: PlaylistSummary) {
    Surface(
        shape = RoundedCornerShape(28.dp), color = MaterialTheme.colorScheme.surfaceContainer,
        modifier = Modifier.fillMaxWidth().clip(RoundedCornerShape(28.dp)).clickable { Nav.push(Screen.Playlist(best)) },
    ) {
        Box {
            CornerGlow(Modifier.matchParentSize())
            Row(Modifier.padding(16.dp), verticalAlignment = Alignment.CenterVertically) {
                Cover(best.artworkUrl, 72.dp, 14.dp)
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text(best.title, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.SemiBold, maxLines = 2, overflow = TextOverflow.Ellipsis)
                    Text(best.subtitle ?: "Álbum ou playlist", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                FilledIconButton(onClick = { Nav.push(Screen.Playlist(best, playNow = true)) }) { Icon(Icons.Rounded.PlayArrow, "Tocar") }
            }
        }
    }
}

@Composable
private fun EmptySearch(onSearch: (String) -> Unit) {
    val changes by Settings.changes.collectAsState()
    val recent = remember(changes) { Settings.recentSearches }
    val c = MaterialTheme.colorScheme
    val tiles = listOf(
        c.primary to c.onPrimary, c.tertiary to c.onTertiary, c.primaryContainer to c.onPrimaryContainer,
        c.secondaryContainer to c.onSecondaryContainer, c.surfaceContainerHigh to c.onSurface, c.surfaceContainerHighest to c.onSurface,
    )
    LazyColumn(contentPadding = PaddingValues(start = 16.dp, top = 16.dp, end = 16.dp, bottom = 16.dp + LocalBottomBar.current), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        if (recent.isNotEmpty()) {
            item { SectionTitle("Buscas recentes") }
            item {
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    recent.forEach { q ->
                        Row(
                            Modifier.clip(RoundedCornerShape(22.dp)).background(c.surfaceContainerHigh).clickable { onSearch(q) }.padding(start = 14.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Icon(Icons.Rounded.History, null, Modifier.padding(end = 6.dp), tint = c.onSurfaceVariant)
                            Text(q, style = MaterialTheme.typography.labelLarge)
                            IconButton(onClick = { Settings.removeRecentSearch(q) }) { Icon(Icons.Rounded.Close, "Tirar", tint = c.onSurfaceVariant) }
                        }
                    }
                }
            }
        }
        item { SectionTitle("Explorar gêneros", Modifier.padding(top = 8.dp)) }
        items(genres.chunked(2).withIndex().toList()) { (row, pair) ->
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                pair.forEachIndexed { i, (name, query) ->
                    val (bg, fg) = tiles[(row * 2 + i) % tiles.size]
                    Box(
                        Modifier.weight(1f).height(96.dp).clip(RoundedCornerShape(28.dp)).background(bg).clickable { onSearch(query) }.padding(16.dp),
                        contentAlignment = Alignment.BottomStart,
                    ) { Text(name, color = fg, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold) }
                }
            }
        }
    }
}
