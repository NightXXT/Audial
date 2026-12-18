package br.com.audial.ui

import android.content.Intent
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.PlaylistAdd
import androidx.compose.material.icons.automirrored.rounded.QueueMusic
import androidx.compose.material.icons.rounded.Album
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.Delete
import androidx.compose.material.icons.rounded.Edit
import androidx.compose.material.icons.rounded.Favorite
import androidx.compose.material.icons.rounded.FavoriteBorder
import androidx.compose.material.icons.rounded.LibraryMusic
import androidx.compose.material.icons.rounded.Person
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.PlaylistRemove
import androidx.compose.material.icons.rounded.Radio
import androidx.compose.material.icons.rounded.Share
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.material3.Button
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import br.com.audial.data.Track
import br.com.audial.playback.Library
import br.com.audial.playback.LocalPlaylist
import br.com.audial.playback.PlayerConnection

/** A folha que estiver aberta (menu da música, adicionar à playlist, menu da playlist). */
@Composable
fun Sheets() {
    val sheet = Nav.sheet ?: return
    val state = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    ModalBottomSheet(onDismissRequest = { Nav.sheet = null }, sheetState = state, containerColor = MaterialTheme.colorScheme.surfaceContainerLow) {
        Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).navigationBarsPadding().padding(horizontal = 8.dp).padding(bottom = 16.dp)) {
            when (sheet) {
                is Sheet.TrackMenu -> TrackMenu(sheet.track, sheet.playlistId)
                is Sheet.AddToPlaylist -> AddToPlaylist(sheet.track)
                is Sheet.PlaylistMenu -> PlaylistMenu(sheet.playlist)
                Sheet.Devices -> DevicesSheet()
            }
        }
    }
}

private fun close() { Nav.sheet = null }

@Composable
private fun Heading(title: String, subtitle: String, artwork: String?) {
    Row(Modifier.padding(start = 12.dp, end = 12.dp, bottom = 12.dp), verticalAlignment = Alignment.CenterVertically) {
        Cover(artwork, 56.dp, 16.dp)
        Spacer(Modifier.width(12.dp))
        Column {
            Text(title, style = MaterialTheme.typography.titleMedium, maxLines = 2, overflow = TextOverflow.Ellipsis)
            Text(subtitle, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
    HorizontalDivider(Modifier.padding(bottom = 4.dp))
}

@Composable
private fun Option(icon: ImageVector, text: String, tint: Color? = null, onClick: () -> Unit) {
    Row(
        Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).clickable(onClick = onClick).padding(horizontal = 16.dp, vertical = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(icon, null, tint = tint ?: MaterialTheme.colorScheme.onSurfaceVariant)
        Spacer(Modifier.width(16.dp))
        Text(text, style = MaterialTheme.typography.titleMedium, color = tint ?: MaterialTheme.colorScheme.onSurface)
    }
}

@Composable
private fun TrackMenu(track: Track, playlistId: String?) {
    val liked by Library.liked.collectAsState()
    val context = LocalContext.current
    Heading(track.title, track.artist, track.artworkUrl)
    Option(Icons.Rounded.SkipNext, "Tocar a seguir") { PlayerConnection.playNext(track); Nav.message = "Vai tocar depois desta"; close() }
    Option(Icons.AutoMirrored.Rounded.QueueMusic, "Adicionar à fila") { PlayerConnection.enqueue(track); Nav.message = "Adicionada à fila"; close() }
    Option(Icons.Rounded.Radio, "Tocar rádio da música") { PlayerConnection.playRadio(track); close() }
    val isLiked = liked.any { it.id == track.id }
    Option(if (isLiked) Icons.Rounded.Favorite else Icons.Rounded.FavoriteBorder, if (isLiked) "Tirar das curtidas" else "Curtir", if (isLiked) MaterialTheme.colorScheme.primary else null) {
        Library.toggleLike(track); close()
    }
    Option(Icons.AutoMirrored.Rounded.PlaylistAdd, "Adicionar à playlist") { Nav.sheet = Sheet.AddToPlaylist(track) }
    if (playlistId != null) {
        Option(Icons.Rounded.PlaylistRemove, "Tirar desta playlist") { Library.removeFromPlaylist(playlistId, track.id); close() }
    }
    Option(Icons.Rounded.Person, "Ir para o artista") { Nav.searchFor(track.artist.split(',').first().trim()) }
    if (!track.album.isNullOrBlank()) {
        Option(Icons.Rounded.Album, "Ir para o álbum") { Nav.searchFor("${track.album} ${track.artist}") }
    }
    Option(Icons.Rounded.Share, "Compartilhar") {
        close()
        val send = Intent(Intent.ACTION_SEND).setType("text/plain")
            .putExtra(Intent.EXTRA_SUBJECT, "${track.title} – ${track.artist}")
            .putExtra(Intent.EXTRA_TEXT, "${track.title} – ${track.artist}\nhttps://music.youtube.com/watch?v=${track.id}")
        context.startActivity(Intent.createChooser(send, "Compartilhar música"))
    }
}

@Composable
private fun AddToPlaylist(track: Track) {
    val playlists by Library.playlists.collectAsState()
    var name by remember { mutableStateOf("") }
    Heading("Adicionar à playlist", track.title, track.artworkUrl)
    Row(Modifier.padding(horizontal = 8.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        OutlinedTextField(name, { name = it }, placeholder = { Text("Nome da nova playlist") }, singleLine = true, shape = RoundedCornerShape(24.dp), modifier = Modifier.weight(1f))
        Spacer(Modifier.width(8.dp))
        Button(onClick = {
            if (name.isNotBlank()) {
                Library.createPlaylist(name, track)
                Nav.message = "Playlist \"${name.trim()}\" criada"
                close()
            }
        }, enabled = name.isNotBlank()) { Text("Criar") }
    }
    playlists.reversed().forEach { p ->
        val has = p.tracks.any { it.id == track.id }
        Option(if (has) Icons.Rounded.Check else Icons.Rounded.LibraryMusic, if (has) "${p.name} (já está)" else p.name) {
            if (!has) { Library.addToPlaylist(p.id, track); Nav.message = "Adicionada a \"${p.name}\"" }
            close()
        }
    }
}

@Composable
private fun PlaylistMenu(playlist: LocalPlaylist) {
    var renaming by remember { mutableStateOf(false) }
    var name by remember { mutableStateOf(playlist.name) }
    Heading(playlist.name, songs(playlist.tracks.size), playlist.tracks.firstOrNull()?.artworkUrl)
    if (renaming) {
        Row(Modifier.padding(horizontal = 8.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            OutlinedTextField(name, { name = it }, singleLine = true, shape = RoundedCornerShape(24.dp), modifier = Modifier.weight(1f))
            Spacer(Modifier.width(8.dp))
            Button(onClick = { Library.renamePlaylist(playlist.id, name); close() }, enabled = name.isNotBlank()) { Text("Salvar") }
        }
        return
    }
    Option(Icons.Rounded.PlayArrow, "Tocar") {
        if (playlist.tracks.isNotEmpty()) PlayerConnection.playQueue(playlist.tracks, 0, "da playlist ${playlist.name}")
        close()
    }
    Option(Icons.Rounded.Edit, "Renomear") { renaming = true }
    Option(Icons.Rounded.Delete, "Apagar playlist", MaterialTheme.colorScheme.error) { Library.deletePlaylist(playlist.id); close() }
}
