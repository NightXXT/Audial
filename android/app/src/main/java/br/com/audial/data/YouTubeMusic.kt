package br.com.audial.data

import br.com.audial.net.Http
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import kotlinx.serialization.json.putJsonArray
import kotlinx.serialization.json.putJsonObject
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.io.IOException
import java.time.LocalDate
import java.time.format.DateTimeFormatter
import java.util.concurrent.ConcurrentHashMap

/** Erro que pode ir para a tela como está. */
class MusicException(message: String, cause: Throwable? = null, val code: Int = 0) : IOException(message, cause) {
    /** O Google recusou por pedidos demais ("consultas automatizadas"): é para esperar, não para insistir. */
    val refused get() = code == 403 || code == 429
}

enum class SearchKind(val params: String) {
    Tracks("EgWKAQIIAWoMEA4QChADEAQQCRAF"),
    Albums("EgWKAQIYAWoMEA4QChADEAQQCRAF"),
    Artists("EgWKAQIgAWoMEA4QChADEAQQCRAF"),
    Playlists("Eg-KAQwIABAAGAAgACgBMABqChAEEAMQCRAFEAo%3D"),
}

/**
 * O catálogo público do YouTube Music (cliente WEB_REMIX do InnerTube, sem conta): busca, sugestões, Início,
 * playlists, álbuns, letra e rádio. Porte do YouTubeMusicLibraryProvider do C#.
 */
object YouTubeMusic {
    private const val ROOT = "https://music.youtube.com/youtubei/v1/"
    private val json = Json { ignoreUnknownKeys = true }
    private val JSON_TYPE = "application/json".toMediaType()

    private fun <V> MutableMap<String, V>.remember(key: String, value: V) {
        if (size >= 300) clear()
        this[key] = value
    }

    private val playerArtwork = ConcurrentHashMap<String, Optional<String>>()
    private val lyricsCache = ConcurrentHashMap<String, Optional<Lyrics>>()
    private val radioCache = ConcurrentHashMap<String, Pair<Long, List<Track>>>()

    /** ConcurrentHashMap não guarda null: "procurei e não tem" fica aqui dentro. */
    @JvmInline
    private value class Optional<T>(val value: T?)

    private val searchCache = ConcurrentHashMap<String, Pair<Long, SearchResults>>()
    private val suggestionCache = ConcurrentHashMap<String, List<String>>()

    /** Buscas e sugestões: nenhum pedido enquanto a recusa descansa ([SearchPause]). */
    private suspend fun <T> asking(ask: suspend () -> T): T {
        if (SearchPause.secondsLeft() > 0) throw MusicException("O YouTube está recusando buscas da sua internet por enquanto. Tente mais tarde.", code = 429)
        return try {
            ask().also { SearchPause.answered() }
        } catch (e: MusicException) {
            if (e.refused) {
                SearchPause.refused()
                SearchTurns.refused()
            }
            throw e
        }
    }

    // ---- chamadas ----

    suspend fun search(query: String, kind: SearchKind): SearchResults {
        if (query.isBlank()) return SearchResults()
        // a mesma busca de novo (voltar um filtro, uma busca recente) não pede outra vez
        val key = kind.name + " " + query.trim().lowercase()
        searchCache[key]?.let { (at, found) -> if (System.currentTimeMillis() - at < 1_800_000 || SearchPause.secondsLeft() > 0) return found }
        val root = asking {
            send("search") {
                put("query", query.trim())
                put("params", kind.params)
            }
        }
        val found = when (kind) {
            SearchKind.Tracks -> SearchResults(tracks = parseTracks(root))
            SearchKind.Artists -> SearchResults(artists = parseArtists(root))
            else -> SearchResults(playlists = parseCollections(root))
        }
        if (found != SearchResults()) searchCache.remember(key, System.currentTimeMillis() to found)
        else if (kind == SearchKind.Tracks || kind == SearchKind.Albums) {
            val country = seenFrom(root)
            // erro, e não "nada encontrado": quem procura a versão de áudio não pode anotar que ela não existe
            // o aparelho pode estar em inglês no Brasil: "BR" nunca é VPN para quem pede o catálogo daqui
            if (country != null && country != "BR" && !country.equals(java.util.Locale.getDefault().country, ignoreCase = true)) throw MusicException(
                "O YouTube não mostrou nenhuma música, e está vendo sua internet como sendo de outro país. Isso acontece com VPN: ele esconde o catálogo. Se você usa uma, desligue e busque de novo.",
            )
        }
        return found
    }

    /**
     * O país que o YouTube acha que é o desta internet, escrito na identidade que ele devolve. Com VPN ele esconde as
     * músicas e os álbuns oficiais: toda busca deles volta vazia, sem erro (visto em 1/1/2027).
     */
    internal fun seenFrom(root: JsonElement): String? {
        val visitor = root["responseContext"]["visitorData"].str ?: return null
        val data = runCatching { java.util.Base64.getUrlDecoder().decode(java.net.URLDecoder.decode(visitor, "UTF-8").trimEnd('=').replace('+', '-').replace('/', '_')) }.getOrNull() ?: return null
        for (i in 0 until data.size - 3) {
            if (data[i].toInt() == 10 && data[i + 1].toInt() == 2 && data[i + 2] in 65..90 && data[i + 3] in 65..90) return "${data[i + 2].toInt().toChar()}${data[i + 3].toInt().toChar()}"
        }
        return null
    }

    suspend fun suggestions(input: String): List<String> {
        if (input.trim().length < 2) return emptyList()
        val key = input.trim().lowercase()
        suggestionCache[key]?.let { return it }
        val root = asking { send("music/get_search_suggestions") { put("input", input.trim()) } }
        val found = mutableListOf<String>()
        for (renderer in root.find("searchSuggestionRenderer")) {
            val text = renderer["suggestion"]["runs"].items.joinToString("") { it["text"].str ?: "" }
            if (text.isNotBlank() && found.none { it.equals(text, ignoreCase = true) }) found += text
            if (found.size >= 8) break
        }
        suggestionCache.remember(key, found)
        return found
    }

    /** As prateleiras do Início (cada uma com título e cartões). */
    suspend fun home(): List<Shelf> {
        val root = send("browse") { put("browseId", "FEmusic_home") }
        val shelves = mutableListOf<Shelf>()
        for (shelf in root.find("musicCarouselShelfRenderer")) {
            val title = shelf["header"]["musicCarouselShelfBasicHeaderRenderer"]["title"].text
            val contents = shelf["contents"]
            val playlists = parseCollections(contents)
            val tracks = parseTracks(contents)
            if (title.isNotBlank() && (playlists.isNotEmpty() || tracks.isNotEmpty())) {
                shelves += Shelf(title, playlists, tracks)
            }
        }
        return shelves
    }

    /** As playlists do Início, juntas (o "Feito pra você" do beta). */
    suspend fun homePlaylists(): List<PlaylistSummary> {
        val root = send("browse") { put("browseId", "FEmusic_home") }
        return parseCollections(root)
    }

    suspend fun charts(country: String): List<PlaylistSummary> {
        val root = send("browse") {
            put("browseId", "FEmusic_charts")
            putJsonObject("formData") { putJsonArray("selectedValues") { add(kotlinx.serialization.json.JsonPrimitive(country)) } }
        }
        return parseCollections(root)
    }

    /** Uma playlist ou álbum: nome e capa do cabeçalho e as primeiras músicas. Null quando não existe. */
    suspend fun playlist(playlistId: String): Pair<PlaylistSummary, List<Track>>? = playlistPage(playlistId)?.let { it.first to it.second.items }

    /** O mesmo que [playlist], com o token para buscar o resto ([playlistMore]). */
    suspend fun playlistPage(playlistId: String): Pair<PlaylistSummary, Page<Track>>? {
        val browseId = if (playlistId.startsWith("MP") || playlistId.startsWith("VL")) playlistId else "VL$playlistId"
        val root = send("browse") { put("browseId", browseId) }
        val header = (root.find("musicResponsiveHeaderRenderer") + root.find("musicDetailHeaderRenderer")).firstOrNull()
        val title = header["title"].text
        val isAlbum = browseId.startsWith("MP")
        val tracks = withKnownArtwork(parseTracks(root, isAlbum))
        if (title.isBlank() && tracks.isEmpty()) return null
        val subtitle = listOf(header["subtitle"].text, header["straplineTextOne"].text, header["secondSubtitle"].text)
            .filter { it.isNotBlank() }.joinToString(" • ").ifBlank { null }
        val id = if (browseId.startsWith("VL")) browseId.substring(2) else browseId
        val artwork = artwork(header) ?: tracks.firstOrNull()?.artworkUrl
        return PlaylistSummary(id, title.ifBlank { "Playlist" }, subtitle, artwork) to Page(tracks, continuationOf(root))
    }

    /** A letra da aba "Letra" do YouTube Music, com o crédito ("Fonte: Musixmatch"). Sem tempo. */
    suspend fun lyrics(videoId: String): Lyrics? {
        lyricsCache[videoId]?.let { return it.value }
        val next = send("next") { put("videoId", videoId) }
        val browseId = next.find("browseId").mapNotNull { it.str }.firstOrNull { it.startsWith("MPLY") }
        var lyrics: Lyrics? = null
        if (browseId != null) {
            val page = send("browse") { put("browseId", browseId) }
            val shelf = page.find("musicDescriptionShelfRenderer").firstOrNull()
            val text = shelf["description"].text.replace("\r\n", "\n").trim()
            if (text.isNotEmpty()) lyrics = Lyrics(text, shelf["footer"].text.trim().ifEmpty { null })
        }
        lyricsCache.remember(videoId, Optional(lyrics))
        return lyrics
    }

    /** O rádio da música (o "a seguir" do YouTube Music). Guardado por uma hora. */
    suspend fun radio(videoId: String): List<Track> {
        radioCache[videoId]?.let { (at, list) -> if (System.currentTimeMillis() - at < 3_600_000) return list }
        val doc = send("next") {
            put("videoId", videoId)
            put("playlistId", "RDAMVM$videoId")
            put("isAudioOnly", true)
        }
        val list = mutableListOf<Track>()
        doc.find("playlistPanelRenderer").firstOrNull()?.let { panel ->
            for (item in panel["contents"].items) {
                var row = item["playlistPanelVideoRenderer"]
                if (!row.isObject) row = item["playlistPanelVideoWrapperRenderer"]["primaryRenderer"]["playlistPanelVideoRenderer"]
                val track = parsePanelRow(row)
                if (track != null && track.id != videoId) list += track
            }
        }
        val result = list.distinctBy { it.id }
        radioCache.remember(videoId, System.currentTimeMillis() to result)
        return result
    }

    /**
     * A rádio na sintonia "Em alta" (só sucessos), que o YouTube Music oferece como um chip em cima da rádio comum.
     * Vazia se a sintonia não vier.
     */
    suspend fun hotRadio(videoId: String): List<Track> {
        val first = send("next") {
            put("videoId", videoId)
            put("playlistId", "RDAMVM$videoId")
            put("isAudioOnly", true)
        }
        val chip = first.find("chipCloudChipRenderer").firstOrNull { it["text"].text.equals("Em alta", ignoreCase = true) } ?: return emptyList()
        val endpoint = chip.find("watchEndpoint").firstOrNull() ?: return emptyList()
        val playlist = endpoint["playlistId"].str ?: return emptyList()
        val params = endpoint["params"].str
        val doc = send("next") {
            put("playlistId", playlist)
            if (params != null) put("params", params)
            put("isAudioOnly", true)
        }
        return doc.find("playlistPanelVideoRenderer").mapNotNull { parsePanelRow(it) }.filter { it.id != videoId }.distinctBy { it.id }.toList()
    }

    /** Título, artista, duração e capa de uma música só (link compartilhado, por exemplo). */
    suspend fun track(videoId: String): Track? {
        val root = send("player") { put("videoId", videoId) }
        val details = root["videoDetails"]
        val title = details["title"].str
        if (details["videoId"].str != videoId || title.isNullOrBlank()) {
            // o "player" às vezes só responde "confirme que não é um robô"; o "next" ainda descreve a música
            val next = send("next") {
                put("videoId", videoId)
                put("isAudioOnly", true)
            }
            return next.find("playlistPanelVideoRenderer").mapNotNull { parsePanelRow(it) }
                .firstOrNull { it.id == videoId }
                ?.let { it.copy(artworkUrl = it.artworkUrl ?: "https://i.ytimg.com/vi/$videoId/hqdefault.jpg") }
        }
        val artist = (details["author"].str ?: "").replace(Regex(" - Topic$"), "")
        val seconds = details["lengthSeconds"].str?.toIntOrNull()?.takeIf { it in 1..86_399 }
        val art = squareArtworkOf(details)
        playerArtwork.remember(videoId, Optional(art))
        return Track(videoId, title, artist, null, seconds, art ?: "https://i.ytimg.com/vi/$videoId/hqdefault.jpg")
    }

    // ---- capas e versão de áudio ----

    private fun squareArtworkOf(details: JsonElement): String? =
        details.find("thumbnails").flatMap { it.items }.mapNotNull { it["url"].str }.lastOrNull(::isSquareArtwork)
            ?.let(::largeArtwork)

    /** Null quando o YouTube não disse nada da música ("confirme que não é um robô"): pergunta de novo outra hora. */
    private suspend fun playerArtworkOf(videoId: String): Optional<String>? {
        playerArtwork[videoId]?.let { return it }
        val details = send("player") { put("videoId", videoId) }["videoDetails"]
        if (details["videoId"].str != videoId) return null
        return Optional(squareArtworkOf(details)).also { playerArtwork.remember(videoId, it) }
    }

    /**
     * O que há para saber da música que vai tocar: a capa do álbum dela, ou a música de que ela é o clipe. Procura uma vez
     * e guarda. Null quando não dá para perguntar agora ([SearchTurns]).
     */
    private suspend fun lookUp(track: Track): KnownSongs.Entry? {
        KnownSongs[track.id]?.let { return it }
        // a música traz a capa do álbum no "player"; o clipe só tem quadros do vídeo
        val art = playerArtworkOf(track.id) ?: return null // sem resposta: não é motivo para gastar uma busca
        art.value?.let { return KnownSongs.keep(track.id, it, null) }
        findOnArtistPage(track).second?.let { return keep(track, it) }
        return if (SearchTurns.take(playing = true)) keep(track, findSong(track)) else null
    }

    private fun keep(video: Track, song: Track?) =
        KnownSongs.keep(video.id, song?.artworkUrl?.let(::largeArtwork), song?.takeIf { it.id != video.id })

    /**
     * Outro lançamento da mesma música: mesmo título, mesmo artista, quase a mesma duração. As gravadoras publicam um
     * por grupo de países, e a busca responde com o do país da pessoa: ele toca onde o outro não é liberado.
     */
    suspend fun otherUpload(track: Track): Track? {
        val title = sameTitle(track.title)
        val artists = artistNames(track.artist)
        if (title.isEmpty()) return null
        val found = search(track.artist + " " + cleanTitle(track.title), SearchKind.Tracks).tracks
        val twin = found.firstOrNull { x ->
            x.id != track.id && sameTitle(x.title) == title && artistNames(x.artist).any { it in artists } &&
                (track.durationSec == null || x.durationSec == null || kotlin.math.abs(track.durationSec - x.durationSec) <= 8)
        }
        if (twin == null) br.com.audial.Log.write("Outra versão de ${track.id} (${track.title}, ${track.artist}, ${track.durationSec} s): nenhuma em ${found.size}: " +
            found.take(5).joinToString { "${it.id} ${it.title}/${it.artist}/${it.durationSec}" })
        return twin
    }

    /** O título sem "(feat. X)" ou "(part. X)". "(Ao Vivo)" e "(Remix)" ficam: são outra gravação. */
    private fun sameTitle(title: String) =
        normalize(title.replace(Regex("[(\\[]\\s*(feat|ft|part|with|com)\\b[^)\\]]*[)\\]]", RegexOption.IGNORE_CASE), ""))

    private fun artistNames(artist: String): Set<String> =
        (artist.split(Regex(",| & | e | x | feat\\.? | ft\\.? ", RegexOption.IGNORE_CASE)) + artist).map(::normalize).filter { it.isNotEmpty() }.toSet()

    /** Para um clipe, a versão de áudio oficial da mesma música (null para uma música, ou quando nenhuma bate). */
    suspend fun songVersion(track: Track): Track? = lookUp(track)?.song

    private val otherTake = Regex("remix|live|ao vivo|acoustic|ac[uú]stic|cover|karaok|instrumental|sped|slowed|reverb|8d", RegexOption.IGNORE_CASE)

    /** Os canais dos artistas de cada linha que o catálogo mostrou: do clipe dá para chegar à página do artista. */
    private val artistIds = ConcurrentHashMap<String, List<String>>()
    private val artistTop = ConcurrentHashMap<String, Pair<Long, List<Track>>>()

    private fun rememberArtists(videoId: String, runs: List<JsonElement>) {
        val ids = runs.map(::browseIdOf).filter { it.startsWith("UC") }.distinct().take(2)
        if (ids.isEmpty()) return
        if (artistIds.size >= 3000) artistIds.clear()
        artistIds[videoId] = ids
    }

    /**
     * A música de que o clipe é, entre as mais tocadas da página do artista. Não é busca (são as buscas que fazem o YouTube
     * recusar a internet): achou 15 de 16 músicas de duas paradas em 1/1/2027. O primeiro é false sem artista para abrir.
     */
    private suspend fun findOnArtistPage(track: Track): Pair<Boolean, Track?> {
        val ids = artistIds[track.id] ?: return false to null
        for (id in ids) {
            val top = artistTop[id]?.takeIf { System.currentTimeMillis() - it.first < 3_600_000 }?.second ?: run {
                val page = send("browse") { put("browseId", id) }
                val songs = page.find("musicShelfRenderer").firstOrNull()?.let { parseTracks(it) }.orEmpty()
                artistTop.remember(id, System.currentTimeMillis() to songs)
                songs
            }
            onPage(track, top)?.let { return true to it }
        }
        return true to null
    }

    /** Mesmo título (o artista é o da página). Ao vivo ou remix nunca entra no lugar da original. */
    internal fun onPage(video: Track, songs: List<Track>): Track? {
        fun bare(title: String) = normalize(cleanTitle(title).substringBefore(" | ")
            .replace(Regex("\\s*[(\\[][^)\\]]*[)\\]]|\\s(feat|ft|part)\\.?\\s.*$", RegexOption.IGNORE_CASE), "")).ifEmpty { normalize(title) }
        val names = listOfNotNull(video.title, video.title.substringAfter(" - ", "").ifEmpty { null }).map(::bare).filter { it.isNotEmpty() }
        val other = otherTake.containsMatchIn(video.title)
        val fit = songs.filter { isSquareArtwork(it.artworkUrl) && (other || !otherTake.containsMatchIn(it.title)) }
        return fit.firstOrNull { bare(it.title) in names }
            ?: fit.firstOrNull { x -> bare(x.title).let { b -> b.length >= 5 && names.any { it.startsWith(b) } } }
    }

    private suspend fun findSong(track: Track): Track? {
        var title = cleanTitle(track.title)
        val channel = track.artist.replace(Regex("(VEVO|Official)$", RegexOption.IGNORE_CASE), "").trim()
        var artist = channel
        val dash = title.indexOf(" - ")
        if (dash > 0) {
            artist = title.substring(0, dash).trim()
            title = title.substring(dash + 3).trim()
        }
        title = title.replace(Regex("\\s+(feat\\.?|ft\\.?)\\s.*$", RegexOption.IGNORE_CASE), "").trim()
        val results = search("$artist $title", SearchKind.Tracks).tracks
        val credits = normalize("$channel $artist")
        val want = normalize(title)
        val videoIsOther = otherTake.containsMatchIn(track.title)
        val matches = results.take(5).filter { x ->
            isSquareArtwork(x.artworkUrl) && overlaps(normalize(x.title), want) &&
                (videoIsOther || !otherTake.containsMatchIn(x.title)) &&
                (overlaps(normalize(x.artist), normalize(artist)) ||
                    x.artist.split(',').any { n -> normalize(n).length >= 3 && credits.contains(normalize(n)) })
        }
        return matches.firstOrNull { normalize(it.title.replace(Regex("\\s*[(\\[].*$"), "")) == want } ?: matches.firstOrNull()
    }

    /** Quadros de vídeo dão lugar às capas já achadas. Não pede nada: uma capa nova custa uma busca, e uma parada tem cem
     *  clipes ([findCovers]). */
    private fun withKnownArtwork(tracks: List<Track>): List<Track> = tracks.map { track ->
        if (isSquareArtwork(track.artworkUrl)) track else KnownSongs[track.id]?.cover?.let { track.copy(artworkUrl = it) } ?: track
    }

    /**
     * As capas que faltam nos primeiros clipes de uma lista (id e capa), uma a uma conforme são achadas nas páginas dos
     * artistas, e ficam guardadas. Capa nunca gasta busca.
     */
    fun findCovers(tracks: List<Track>, want: Int): Flow<Pair<String, String>> = flow {
        var left = want
        var pages = 0
        for (track in tracks) {
            if (left <= 0) return@flow
            if (isSquareArtwork(track.artworkUrl)) continue
            val known = KnownSongs[track.id] ?: run {
                if (pages >= 12 || SearchPause.secondsLeft() > 0) return@flow
                val (asked, song) = try { findOnArtistPage(track) } catch (_: MusicException) { return@flow }
                if (asked) { pages++; keep(track, song) } else null
            } ?: continue
            val cover = known.cover ?: continue
            left--
            emit(track.id to cover)
        }
    }

    fun isSquareArtwork(url: String?): Boolean =
        url != null && url.startsWith("https://") && url.contains(".googleusercontent.com/")

    fun largeArtwork(url: String): String = url.replace(Regex("=w\\d+-h\\d+"), "=w544-h544")

    private fun cleanTitle(title: String): String =
        title.replace(Regex("[(\\[][^)\\]]*(official|oficial|video|vídeo|clipe|clip|lyric|letra|audio|áudio|visualizer|4k|hd|remaster)[^)\\]]*[)\\]]", RegexOption.IGNORE_CASE), "")
            .replace(Regex("\\s+"), " ").trim()

    private fun normalize(text: String): String = text.lowercase().filter { it.isLetterOrDigit() }

    private fun overlaps(a: String, b: String) = a.length >= 3 && b.length >= 3 && (a.contains(b) || b.contains(a))

    // ---- rede ----

    private suspend fun send(
        endpoint: String,
        continuation: String? = null,
        body: kotlinx.serialization.json.JsonObjectBuilder.() -> Unit,
    ): JsonElement =
        withContext(Dispatchers.IO) {
            val payload = buildJsonObject {
                body()
                putJsonObject("context") {
                    putJsonObject("client") {
                        put("clientName", "WEB_REMIX")
                        put("clientVersion", "1." + LocalDate.now().format(DateTimeFormatter.BASIC_ISO_DATE) + ".01.00")
                        put("hl", "pt")
                        put("gl", "BR")
                    }
                    putJsonObject("user") {}
                }
            }
            val request = Request.Builder()
                .url("$ROOT$endpoint?alt=json" + (continuation?.let { "&ctoken=${enc(it)}&continuation=${enc(it)}" } ?: ""))
                .header("Referer", "https://music.youtube.com/")
                .header("Origin", "https://music.youtube.com")
                .header("X-Goog-Request-Time", (System.currentTimeMillis() / 1000).toString())
                .header("User-Agent", "AudialAndroid/0.3")
                .post(payload.toString().toRequestBody(JSON_TYPE))
                .build()
            try {
                Http.client.newCall(request).execute().use { response ->
                    if (response.code == 403 || response.code == 429) {
                        throw MusicException("O YouTube está recusando pedidos da sua internet por enquanto. Tente mais tarde.", code = response.code)
                    }
                    if (!response.isSuccessful) {
                        throw MusicException("O YouTube Music não respondeu (HTTP ${response.code}). Tente novamente.", code = response.code)
                    }
                    json.parseToJsonElement(response.body.string())
                }
            } catch (e: MusicException) {
                throw e
            } catch (e: IOException) {
                throw MusicException("Não foi possível conectar ao YouTube Music. Confira sua conexão.", e)
            } catch (e: kotlinx.serialization.SerializationException) {
                throw MusicException("O formato da resposta do YouTube Music mudou.", e)
            }
        }

    private fun enc(s: String) = java.net.URLEncoder.encode(s, "UTF-8")

    private fun continuationOf(root: JsonElement): String? =
        root.find("nextContinuationData").mapNotNull { it["continuation"].str }.firstOrNull()
            ?: root.find("continuationCommand").mapNotNull { it["token"].str }.firstOrNull()

    /** Mais músicas de uma playlist longa (a partir do token da página anterior). */
    suspend fun playlistMore(continuation: String, isAlbum: Boolean): Page<Track> {
        val root = send("browse", continuation) {}
        return Page(withKnownArtwork(parseTracks(root, isAlbum)), continuationOf(root))
    }

    // ---- leitura das respostas ----

    private fun renderers(node: JsonElement?): Sequence<JsonElement> = sequence {
        when (node) {
            is JsonObject -> for ((key, value) in node) {
                if (key == "musicResponsiveListItemRenderer" || key == "musicTwoRowItemRenderer" || key == "musicMultiRowListItemRenderer") {
                    yield(value)
                } else {
                    yieldAll(renderers(value))
                }
            }
            is kotlinx.serialization.json.JsonArray -> for (item in node) yieldAll(renderers(item))
            else -> Unit
        }
    }

    private fun flex(row: JsonElement): List<JsonElement> =
        row["flexColumns"].items.map { it["musicResponsiveListItemFlexColumnRenderer"]["text"] }

    private fun artwork(row: JsonElement?): String? =
        (row["thumbnail"].find("thumbnails") + row["thumbnailRenderer"].find("thumbnails"))
            .flatMap { it.items }.mapNotNull { it["url"].str }.lastOrNull { it.startsWith("https://") }

    private val durationPattern = Regex("^\\d{1,3}:\\d{2}(?::\\d{2})?$")

    private fun firstDuration(node: JsonElement?): String? =
        node.find("text").map { it.str ?: it.text }.firstOrNull { durationPattern.matches(it) }

    private fun parseDuration(text: String?): Int? {
        if (text == null) return null
        val parts = text.split(':').mapNotNull { it.toIntOrNull() }
        return when (parts.size) {
            3 -> parts[0] * 3600 + parts[1] * 60 + parts[2]
            2 -> parts[0] * 60 + parts[1]
            else -> null
        }
    }

    private fun browseIdOf(run: JsonElement) = run["navigationEndpoint"].firstString("browseId") ?: ""

    fun parseTracks(root: JsonElement, isAlbum: Boolean = false): List<Track> {
        val list = mutableListOf<Track>()
        val header = (root.find("musicResponsiveHeaderRenderer") + root.find("musicDetailHeaderRenderer")).firstOrNull()
        val headerTitle = header["title"].text
        val headerArt = artwork(header)
        for (item in renderers(root)) {
            val columns = flex(item)
            val first = columns.firstOrNull()
            val title = item["title"].text.ifBlank { first.text }
            val id = item["playlistItemData"]["videoId"].str
                ?: first["runs"].firstString("videoId")
                ?: item["overlay"].firstString("videoId")
                ?: item["navigationEndpoint"].firstString("videoId")
            if (title.isBlank() || id.isNullOrBlank() || item["isUnavailable"].toString() == "true") continue
            val rest = columns.drop(1)
            val runs = rest.flatMap { it["runs"].items }
            rememberArtists(id, runs)
            val artists = runs.filter { browseIdOf(it).startsWith("UC") }.mapNotNull { it["text"].str?.takeIf(String::isNotBlank) }
            val albumRun = runs.firstOrNull { browseIdOf(it).startsWith("MP") }
            val artist = (if (artists.isNotEmpty()) artists.joinToString(", ") else rest.firstOrNull()?.text?.split('•')?.first()?.trim() ?: "")
                .ifBlank { "Artista" }
            val duration = parseDuration(firstDuration(item["fixedColumns"]) ?: rest.firstNotNullOfOrNull { firstDuration(it) })
            val album = albumRun["text"].str ?: if (isAlbum && headerTitle.isNotBlank()) headerTitle else null
            list += Track(id, title, artist, album, duration, artwork(item) ?: headerArt)
        }
        return list.distinctBy { it.id }
    }

    fun parseCollections(root: JsonElement): List<PlaylistSummary> {
        val list = mutableListOf<PlaylistSummary>()
        for (item in renderers(root)) {
            var node = item["title"]
            var title = node.text
            if (title.isBlank()) {
                node = flex(item).firstOrNull() ?: node
                title = node.text
            }
            var id = item["navigationEndpoint"].firstString("browseId") ?: node.firstString("browseId") ?: continue
            if (title.isBlank() || !(id.startsWith("VL") || id.startsWith("MP"))) continue
            if (id.startsWith("VL")) id = id.substring(2)
            if (id == "LM" || id == "SE") continue
            val subtitle = item["subtitle"].text.ifBlank { flex(item).drop(1).joinToString(" • ") { it.text } }.ifBlank { null }
            list += PlaylistSummary(id, title, subtitle, artwork(item))
        }
        return list.distinctBy { it.id }
    }

    private fun parseArtists(root: JsonElement): List<Artist> {
        val list = mutableListOf<Artist>()
        for (item in renderers(root)) {
            var node = item["title"]
            var title = node.text
            if (title.isBlank()) {
                node = flex(item).firstOrNull() ?: node
                title = node.text
            }
            val id = item["navigationEndpoint"].firstString("browseId") ?: node.firstString("browseId") ?: continue
            if (title.isNotBlank() && id.startsWith("UC")) list += Artist(id, title, artwork(item))
        }
        return list.distinctBy { it.id }
    }

    private fun parsePanelRow(row: JsonElement): Track? {
        if (!row.isObject || row["unplayableText"].isObject) return null
        val id = row["videoId"].str
        val title = row["title"].text
        if (id.isNullOrBlank() || title.isBlank()) return null
        val runs = row["longBylineText"]["runs"].items
        rememberArtists(id, runs)
        val artists = runs.filter { browseIdOf(it).startsWith("UC") }.mapNotNull { it["text"].str?.takeIf(String::isNotBlank) }
        val artist = (if (artists.isNotEmpty()) artists.joinToString(", ") else row["shortBylineText"].text.split('•').first().trim())
            .ifBlank { "Artista" }
        val album = runs.firstOrNull { browseIdOf(it).startsWith("MP") }?.get("text")?.str
        return Track(id, title, artist, album, parseDuration(row["lengthText"].text.ifBlank { null }), artwork(row))
    }

}

data class SearchResults(
    val tracks: List<Track> = emptyList(),
    val playlists: List<PlaylistSummary> = emptyList(),
    val artists: List<Artist> = emptyList(),
)
