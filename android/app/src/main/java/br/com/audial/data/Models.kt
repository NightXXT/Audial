package br.com.audial.data

import kotlinx.serialization.Serializable

/** Uma música do YouTube Music (o id é o videoId). */
@Serializable
data class Track(
    val id: String,
    val title: String,
    val artist: String,
    val album: String? = null,
    /** segundos; null quando o YouTube não diz */
    val durationSec: Int? = null,
    val artworkUrl: String? = null,
) {
    val durationText: String get() = durationSec?.let { formatTime(it.toLong() * 1000) } ?: ""
}

@Serializable
data class PlaylistSummary(
    val id: String,
    val title: String,
    val subtitle: String? = null,
    val artworkUrl: String? = null,
) {
    val isAlbum: Boolean get() = id.startsWith("MP")
}

@Serializable
data class Artist(val id: String, val name: String, val artworkUrl: String? = null)

/** Uma linha da letra; atMs < 0 quando a letra não tem tempo. */
data class LyricLine(val atMs: Long, val text: String)

data class Lyrics(val text: String, val source: String?, val lines: List<LyricLine> = emptyList()) {
    val isSynced: Boolean get() = lines.isNotEmpty()
}

data class Page<T>(val items: List<T>, val continuation: String?)

/** Uma prateleira do Início do YouTube Music ("Músicas em alta", "Mixes para você"…). */
data class Shelf(val title: String, val playlists: List<PlaylistSummary>, val tracks: List<Track>)

fun formatTime(ms: Long): String {
    val total = (ms.coerceAtLeast(0) / 1000).toInt()
    val h = total / 3600
    val m = (total % 3600) / 60
    val s = total % 60
    return if (h > 0) "%d:%02d:%02d".format(h, m, s) else "%d:%02d".format(m, s)
}
