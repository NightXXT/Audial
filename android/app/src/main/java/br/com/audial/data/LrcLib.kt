package br.com.audial.data

import br.com.audial.net.Http
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.Request
import java.net.URLEncoder
import java.text.Normalizer
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.TimeUnit
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.roundToInt

/**
 * Letra sincronizada do LRCLIB (lrclib.net), base aberta e gratuita. Uma versão só é usada se a duração bate com a da
 * música (senão as linhas chegam adiantadas ou atrasadas). Sem conta e sem chave. Porte de LrcLibClient.cs.
 */
object LrcLib {
    private const val MAX_LENGTH_GAP = 2.5
    private val json = Json { ignoreUnknownKeys = true }
    private val client by lazy { Http.client.newBuilder().callTimeout(8, TimeUnit.SECONDS).build() }
    private val cache = ConcurrentHashMap<String, Lyrics>()
    private val none = ConcurrentHashMap.newKeySet<String>()

    /** A melhor letra: sincronizada quando uma versão tem a duração da música; senão, a simples. Null se não há. */
    suspend fun lyrics(track: Track, playerLengthSec: Double? = null): Lyrics? = withContext(Dispatchers.IO) {
        cache[track.id]?.let { return@withContext it }
        br.com.audial.playback.RoadMode.lyricsOf(track.id)?.let { return@withContext it }
        if (track.id in none) return@withContext null
        val (title, artist) = names(track)
        if (title.isEmpty()) return@withContext null
        val length = track.durationSec?.toDouble()?.takeIf { it > 0 } ?: playerLengthSec?.takeIf { it > 0 }
        val names = "?track_name=" + enc(title) + if (artist.isNotEmpty()) "&artist_name=" + enc(artist) else ""
        if (length != null && artist.isNotEmpty()) {
            val exact = fetch("https://lrclib.net/api/get$names&duration=${length.roundToInt()}")
            if (exact is JsonObject) {
                timed(exact.str("syncedLyrics"))?.let { remember(track.id, it); return@withContext it }
            }
        }
        val doc = fetch("https://lrclib.net/api/search$names") ?: return@withContext null
        var lyrics = pick(doc, title, artist, length)
        if ((lyrics == null || !lyrics.isSynced) && artist.isNotEmpty()) {
            val loose = fetch("https://lrclib.net/api/search?q=" + enc("$title $artist"))
            val more = loose?.let { pick(it, title, artist, length) }
            if (more != null && (more.isSynced || lyrics == null)) lyrics = more
        }
        remember(track.id, lyrics)
        lyrics
    }

    private fun remember(id: String, lyrics: Lyrics?) {
        if (cache.size + none.size >= 300) { cache.clear(); none.clear() }
        if (lyrics == null) none.add(id) else cache[id] = lyrics
    }

    private fun fetch(url: String): JsonElement? = runCatching {
        val request = Request.Builder().url(url).header("User-Agent", "Audial/1.0 (+https://audial.com.br)").build()
        client.newCall(request).execute().use { r -> if (r.isSuccessful) json.parseToJsonElement(r.body.string()) else null }
    }.getOrNull()

    private fun JsonElement.str(name: String): String =
        ((this as? JsonObject)?.get(name)?.takeIf { it !is kotlinx.serialization.json.JsonNull })?.jsonPrimitive?.content ?: ""

    private fun timed(synced: String): Lyrics? {
        val lines = if (synced.isNotEmpty()) parseLrc(synced) else emptyList()
        return if (lines.isEmpty()) null else Lyrics(lines.joinToString("\n") { it.text }, "Letra sincronizada: LRCLIB", lines)
    }

    private fun pick(results: JsonElement, title: String, artist: String, length: Double?): Lyrics? {
        if (results !is JsonArray) return null
        val wantTitle = normalize(title)
        val wantArtist = normalize(artist)
        data class C(val synced: String, val plain: String, val gap: Double)
        val candidates = results.mapNotNull { x ->
            val t = normalize(x.str("trackName"))
            val a = normalize(x.str("artistName"))
            if (t.isEmpty() || !(t == wantTitle || t.contains(wantTitle) || wantTitle.contains(t))) return@mapNotNull null
            if (wantArtist.isNotEmpty() && !(a.contains(wantArtist) || wantArtist.contains(a))) return@mapNotNull null
            if (x.str("instrumental") == "true") return@mapNotNull null
            val d = (x as? JsonObject)?.get("duration")?.jsonPrimitive?.doubleOrNull ?: 0.0
            C(x.str("syncedLyrics"), x.str("plainLyrics"), if (length != null && d > 0) abs(d - length) else 999.0)
        }
        for (c in candidates.filter { it.synced.isNotEmpty() && it.gap <= MAX_LENGTH_GAP }.sortedBy { it.gap }) {
            timed(c.synced)?.let { return it }
        }
        val plain = candidates.filter { it.plain.isNotEmpty() }.minByOrNull { it.gap } ?: return null
        return Lyrics(plain.plain.replace("\r\n", "\n").trim(), "Fonte: LRCLIB")
    }

    private val stampPattern = Regex("\\[(\\d{1,3}):(\\d{1,2}(?:[.:]\\d{1,3})?)]")

    /** Linhas "[01:02.34] palavras"; [offset:±ms] desloca todas (positivo: as linhas vêm antes). */
    fun parseLrc(lrc: String): List<LyricLine> {
        val offset = Regex("\\[offset:\\s*([+-]?\\d+)\\s*]", RegexOption.IGNORE_CASE).find(lrc)?.groupValues?.get(1)?.toIntOrNull() ?: 0
        val lines = mutableListOf<LyricLine>()
        for (raw in lrc.replace("\r\n", "\n").split('\n')) {
            val stamps = stampPattern.findAll(raw).toList()
            if (stamps.isEmpty()) continue
            val text = raw.substring(stamps.last().range.last + 1).trim()
            for (m in stamps) {
                val seconds = m.groupValues[1].toInt() * 60 + m.groupValues[2].replace(':', '.').toDouble()
                lines += LyricLine(max(0.0, seconds * 1000 - offset).toLong(), text)
            }
        }
        return lines.sortedBy { it.atMs }
    }

    /** Título sem "(feat. …)", "(Official Video)" e afins, e o primeiro artista. */
    private fun names(track: Track): Pair<String, String> {
        var title = track.title
        var artist = track.artist.split(",", " & ", " e ").first()
            .replace(Regex("(VEVO| - Topic)$", RegexOption.IGNORE_CASE), "").trim()
        val dash = title.indexOf(" - ")
        if (dash > 0 && artist.isNotEmpty()) {
            val left = title.substring(0, dash)
            val l = normalize(left)
            val a = normalize(artist)
            if (l.contains(a) || a.contains(l) || track.artist.endsWith("VEVO", ignoreCase = true)) {
                artist = left.split(Regex("\\s*(,|&| x | feat\\.?| ft\\.?)\\s*", RegexOption.IGNORE_CASE)).first().trim()
                title = title.substring(dash + 3)
            }
        }
        title = title.replace(Regex("\\s*[(\\[][^)\\]]*[)\\]]"), "")
            .replace(Regex("\\s+(feat\\.?|ft\\.?|part\\.?)\\s.*$", RegexOption.IGNORE_CASE), "")
        return title.replace(Regex("\\s+"), " ").trim() to artist
    }

    private fun normalize(text: String): String =
        Normalizer.normalize(text, Normalizer.Form.NFD).filter { it.isLetterOrDigit() }.lowercase()

    private fun enc(s: String) = URLEncoder.encode(s, "UTF-8").replace("+", "%20")
}
