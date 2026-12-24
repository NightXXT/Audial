package br.com.audial.playback

import android.content.Context
import android.util.Log
import br.com.audial.data.Track
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.serialization.Serializable
import kotlinx.serialization.builtins.ListSerializer
import kotlinx.serialization.json.Json
import java.io.File
import java.util.UUID

/** Uma playlist feita no aparelho. */
@Serializable
data class LocalPlaylist(val id: String, val name: String, val tracks: List<Track> = emptyList())

/**
 * O que fica no aparelho, sem conta: curtidas, histórico ("Tocadas recentemente", base do Mix do dia) e as
 * playlists feitas aqui. Arquivos JSON na pasta do app.
 */
object Library {
    private lateinit var dir: File
    private val json = Json { ignoreUnknownKeys = true }

    private val _liked = MutableStateFlow<List<Track>>(emptyList())
    val liked: StateFlow<List<Track>> = _liked

    private val _history = MutableStateFlow<List<Track>>(emptyList())
    val history: StateFlow<List<Track>> = _history

    private val _playlists = MutableStateFlow<List<LocalPlaylist>>(emptyList())
    val playlists: StateFlow<List<LocalPlaylist>> = _playlists

    fun init(context: Context) {
        dir = context.filesDir
        _liked.value = read("liked.json", ListSerializer(Track.serializer())) ?: emptyList()
        _history.value = read("historico.json", ListSerializer(Track.serializer())) ?: emptyList()
        _playlists.value = read("playlists.json", ListSerializer(LocalPlaylist.serializer())) ?: emptyList()
    }

    // ---- curtidas ----

    /**
     * As músicas da pessoa (curtidas, playlists e histórico) que combinam com a busca, sem pedir nada à internet: todas
     * as palavras no título, no artista ou no álbum, sem ligar para acento. As que batem no título vêm primeiro.
     */
    fun search(query: String, max: Int = 50): List<Track> {
        val words = plain(query).split(' ').filter { it.isNotBlank() }
        if (words.isEmpty()) return emptyList()
        val own = (_liked.value + _playlists.value.flatMap { it.tracks } + _history.value).distinctBy { it.id }
        return own.mapNotNull { t ->
            val title = plain(t.title)
            val all = title + " " + plain(t.artist) + " " + plain(t.album.orEmpty())
            if (words.all { it in all }) t to words.all { it in title } else null
        }.sortedByDescending { it.second }.take(max).map { it.first }
    }

    private fun plain(s: String): String =
        java.text.Normalizer.normalize(s.lowercase(), java.text.Normalizer.Form.NFD).replace(marks, "").replace(symbols, " ").trim()

    private val marks = Regex("\\p{M}+")
    private val symbols = Regex("[^\\p{L}\\p{N}]+")

    fun isLiked(id: String?) = id != null && _liked.value.any { it.id == id }

    /** Curte ou descurte; devolve se ficou curtida. */
    fun toggleLike(track: Track): Boolean {
        val liked = !isLiked(track.id)
        _liked.value = if (liked) listOf(track) + _liked.value else _liked.value.filter { it.id != track.id }
        write("liked.json", ListSerializer(Track.serializer()), _liked.value)
        return liked
    }

    // ---- histórico ----

    /** Chamado pelo serviço quando uma música começa: vai para o topo (sem repetir), até 100. */
    fun onPlayed(track: Track) {
        if (track.id.isBlank()) return
        _history.value = (listOf(track) + _history.value.filter { it.id != track.id }).take(100)
        write("historico.json", ListSerializer(Track.serializer()), _history.value)
    }

    fun clearHistory() {
        _history.value = emptyList()
        write("historico.json", ListSerializer(Track.serializer()), emptyList())
    }

    // ---- playlists do aparelho ----

    fun createPlaylist(name: String, first: Track? = null): LocalPlaylist {
        val playlist = LocalPlaylist(UUID.randomUUID().toString(), name.trim().ifBlank { "Minha playlist" }, listOfNotNull(first))
        savePlaylists(_playlists.value + playlist)
        return playlist
    }

    fun addToPlaylist(playlistId: String, track: Track) = savePlaylists(_playlists.value.map {
        if (it.id == playlistId && it.tracks.none { t -> t.id == track.id }) it.copy(tracks = it.tracks + track) else it
    })

    fun removeFromPlaylist(playlistId: String, trackId: String) = savePlaylists(_playlists.value.map {
        if (it.id == playlistId) it.copy(tracks = it.tracks.filter { t -> t.id != trackId }) else it
    })

    fun renamePlaylist(playlistId: String, name: String) = savePlaylists(_playlists.value.map {
        if (it.id == playlistId) it.copy(name = name.trim().ifBlank { it.name }) else it
    })

    fun deletePlaylist(playlistId: String) = savePlaylists(_playlists.value.filter { it.id != playlistId })

    private fun savePlaylists(list: List<LocalPlaylist>) {
        _playlists.value = list
        write("playlists.json", ListSerializer(LocalPlaylist.serializer()), list)
    }

    // ---- arquivos ----

    private fun <T> read(name: String, serializer: kotlinx.serialization.KSerializer<T>): T? = try {
        File(dir, name).takeIf { it.exists() }?.readText()?.let { json.decodeFromString(serializer, it) }
    } catch (e: Exception) {
        Log.w("Audial", "Biblioteca: $name: ${e.message}")
        null
    }

    private fun <T> write(name: String, serializer: kotlinx.serialization.KSerializer<T>, value: T) {
        try {
            val target = File(dir, name)
            val temp = File(dir, "$name.tmp")
            temp.writeText(json.encodeToString(serializer, value))
            temp.renameTo(target)
        } catch (e: Exception) {
            Log.w("Audial", "Biblioteca: $name: ${e.message}")
        }
    }
}
