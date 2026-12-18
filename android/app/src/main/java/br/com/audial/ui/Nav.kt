package br.com.audial.ui

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import br.com.audial.data.PlaylistSummary
import br.com.audial.data.Track
import br.com.audial.playback.LocalPlaylist
import br.com.audial.playback.Settings

/** Telas que entram por cima das abas (as abas e o mini player continuam embaixo). */
sealed interface Screen {
    /** Playlist ou álbum do YouTube Music ([tracks] null) ou lista do aparelho (curtidas, playlist local). */
    data class Playlist(
        val summary: PlaylistSummary,
        val tracks: List<Track>? = null,
        val playNow: Boolean = false,
        val localId: String? = null,
    ) : Screen
    data object Settings : Screen
    data object Sound : Screen
    data object Log : Screen
}

/** Folhas que sobem de baixo. */
sealed interface Sheet {
    data class TrackMenu(val track: Track, val playlistId: String? = null) : Sheet
    data class AddToPlaylist(val track: Track) : Sheet
    data class PlaylistMenu(val playlist: LocalPlaylist) : Sheet
    /** "Tocar em": este celular, a saída Bluetooth ou um PC da casa. */
    data object Devices : Sheet
}

/** A navegação do app: aba, pilha de telas, tela cheia (Tocando agora, boas-vindas), folha e busca pedida. */
object Nav {
    var tab by mutableIntStateOf(0)
    val stack = mutableStateListOf<Screen>()
    var nowPlaying by mutableStateOf(false)
    /** "lyrics" ou "queue" para abrir o Tocando agora já nessa vista. */
    var nowPlayingMode by mutableStateOf("cover")
    var welcome by mutableStateOf(!Settings.welcomed)
    var sheet by mutableStateOf<Sheet?>(null)
    /** Busca pedida de fora (ir para o artista, link compartilhado); a aba Buscar consome. */
    var pendingSearch by mutableStateOf<String?>(null)
    var message by mutableStateOf<String?>(null)

    fun selectTab(index: Int) {
        stack.clear()
        tab = index
    }

    fun push(screen: Screen) { stack.add(screen) }

    fun pop() { if (stack.isNotEmpty()) stack.removeAt(stack.lastIndex) }

    fun searchFor(query: String) {
        sheet = null
        nowPlaying = false
        selectTab(1)
        pendingSearch = query
    }

    fun openNowPlaying(mode: String = "cover") {
        nowPlayingMode = mode
        nowPlaying = true
    }

    /** Voltar do Android: fecha o que está em cima; nas abas, volta ao Início; no Início, deixa sair. */
    fun back(): Boolean {
        when {
            sheet != null -> sheet = null
            nowPlaying -> nowPlaying = false
            stack.isNotEmpty() -> pop()
            tab != 0 -> tab = 0
            else -> return false
        }
        return true
    }
}
