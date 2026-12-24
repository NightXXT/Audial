package br.com.audial.data

import android.net.Uri

enum class LinkKind { Video, Playlist, Channel }

/** Um link do YouTube ou do YouTube Music colado na busca ou compartilhado com o app. Porte de YouTubeLink.cs. */
data class YouTubeLink(val kind: LinkKind, val id: String, val playlistId: String? = null) {
    companion object {
        private val VIDEO_ID = Regex("^[A-Za-z0-9_-]{11}$")
        private val LIST_ID = Regex("^[A-Za-z0-9_-]{2,64}$")

        /** O primeiro link do YouTube num texto (o "compartilhar" de outros apps manda título + link). */
        fun find(text: String?): YouTubeLink? =
            text?.split(Regex("\\s+"))?.firstNotNullOfOrNull { parse(it) }

        fun parse(text: String?): YouTubeLink? {
            var value = text?.trim().orEmpty()
            if (value.isEmpty() || value.length > 2000 || value.contains(' ')) return null
            if (!value.contains("://")) value = "https://$value"
            val uri = runCatching { Uri.parse(value) }.getOrNull() ?: return null
            if (uri.scheme?.lowercase() !in setOf("https", "http")) return null // o teclado às vezes começa com maiúscula
            var host = uri.host?.lowercase() ?: return null
            for (prefix in listOf("www.", "m.", "music.")) if (host.startsWith(prefix)) host = host.removePrefix(prefix)
            val path = uri.pathSegments ?: emptyList()
            val list = runCatching { uri.getQueryParameter("list") }.getOrNull()?.takeIf { LIST_ID.matches(it) }
            if (host == "youtu.be") return path.firstOrNull()?.let { video(it, list) }
            if (host != "youtube.com" && host != "youtube-nocookie.com") return null
            val first = path.firstOrNull()?.lowercase() ?: ""
            return when (first) {
                "watch" -> runCatching { uri.getQueryParameter("v") }.getOrNull()?.let { video(it, list) } ?: list?.let(::playlist)
                "shorts", "live", "embed", "v" -> path.getOrNull(1)?.let { video(it, list) }
                "playlist" -> list?.let(::playlist)
                "browse" -> path.getOrNull(1)?.let { if (it.startsWith("UC")) YouTubeLink(LinkKind.Channel, it) else playlist(it) }
                "channel" -> path.getOrNull(1)?.takeIf { it.startsWith("UC") && LIST_ID.matches(it) }?.let { YouTubeLink(LinkKind.Channel, it) }
                else -> if (first.startsWith("@") && first.length > 1) YouTubeLink(LinkKind.Channel, path[0]) else null
            }
        }

        private fun video(id: String, list: String?) = if (VIDEO_ID.matches(id)) YouTubeLink(LinkKind.Video, id, list) else null

        private fun playlist(raw: String): YouTubeLink? {
            val id = raw.removePrefix("VL")
            return if (LIST_ID.matches(id)) YouTubeLink(LinkKind.Playlist, id) else null
        }
    }
}
