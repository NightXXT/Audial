package br.com.audial.data

import br.com.audial.net.Http
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import kotlinx.serialization.json.putJsonObject
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.io.IOException
import java.text.Normalizer
import java.time.LocalDate
import java.time.format.DateTimeFormatter
import kotlin.math.log10

/**
 * "Pedrada atrás da outra": a reprodução automática do YouTube (o site), sem conta.
 *
 * O site escolhe a próxima entre as sugestões ao lado do vídeo que está tocando. Sem histórico de conta isso repete
 * e cai em show completo e coletânea, então aqui: tira o que já tocou, vídeos fora de 1:30–8 min, coletâneas, covers
 * e afins; fica só com artistas do mesmo estilo (quem diz o estilo é a rádio do YouTube Music, que nisso acerta) e,
 * entre esses, pega a mais vista. Sem nenhuma boa, a primeira da rádio "Em alta" do YouTube Music.
 */
class Autoplay(seedArtists: Collection<String>) {
    private val style = seedArtists.flatMap(::names).toMutableSet()
    private val playedCores = mutableSetOf<String>()
    private var lastChannel: String? = null

    /** O que sobrou da última "Em alta": serve às próximas reservas sem pedir de novo. */
    private var hot: List<Track> = emptyList()

    /** Os artistas das duas últimas: nada do mesmo artista tão perto (três Tim Maia seguidos parecia playlist dele). */
    private val recentArtists = ArrayDeque<String>()

    /** Artistas de uma rádio do YouTube Music: o "bairro" do estilo da música de partida. */
    companion object {
        suspend fun forSeed(seed: Track): Autoplay {
            val radio = orEmpty { YouTubeMusic.radio(seed.id) }
            return Autoplay(radio.map { it.artist } + seed.artist)
        }

        /** Falha comum vira lista vazia; recusa por pedidos demais sobe: pedir outra coisa em seguida só piora. */
        private suspend fun <T> orEmpty(ask: suspend () -> List<T>): List<T> =
            try {
                ask()
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                if ((e as? MusicException)?.refused == true) throw e
                emptyList()
            }

        /**
         * O YouTube está recusando há tempo demais: a próxima sai das curtidas e do histórico da pessoa, sem pedir nada a
         * ninguém. Primeiro o mesmo artista de [seed] ou do estilo de [auto]; depois o que ela ouviu ou curtiu perto deles
         * (quem ouve house, gospel e música infantil não quer uma atrás da outra); por fim, o mais recente. Sem repetir o que
         * está na fila ([queue], na ordem) nem o artista das duas últimas. Null se ela ainda não tem músicas.
         */
        fun fromLibrary(seed: Track, auto: Autoplay?, queue: List<Track>, liked: List<Track>, history: List<Track>): Track? {
            // curtida é escolha da pessoa e vale sempre; o histórico guarda também o que o app sugeriu
            val heard = history.filter { !notASong.containsMatchIn(it.title) && !isAi(it.title, it.artist) }
            val own = (heard + liked).distinctBy { it.id }
            val inQueue = queue.map { it.id }.toSet()
            val cores = queue.map { core(it.title) }.toSet()
            val justPlayed = history.take(15).map { it.id }.toSet()
            val tail = queue.takeLast(10).map { it.id }.toSet()
            val fresh = own.filter { it.id !in inQueue && core(it.title) !in cores }
            // biblioteca pequena: melhor repetir algo de mais cedo do que parar
            val pool = fresh.filter { it.id !in justPlayed }.ifEmpty { fresh }.ifEmpty { own.filter { it.id !in tail } }

            fun by(t: Track, artists: Set<String>) = names(t.artist).any { it in artists }
            val style = names(seed.artist).toSet() + auto?.style.orEmpty()
            val around = style + queue.takeLast(3).flatMap { names(it.artist) }
            val neighbours = listOf(heard, liked).flatMap { list ->
                list.indices.filter { by(list[it], around) }.flatMap { i -> list.subList(maxOf(0, i - 3), minOf(list.size, i + 4)) }
            }.map { it.id }.toSet()
            val near = queue.takeLast(2).flatMap { names(it.artist) }.toSet()
            val varied = pool.filterNot { by(it, near) }.ifEmpty { pool }
            return varied.filter { by(it, style) }.randomOrNull()
                ?: varied.filter { it.id in neighbours }.randomOrNull()
                ?: varied.take(10).randomOrNull()
        }

        private val JSON_TYPE = "application/json".toMediaType()

        private val notASong = Regex(
            "(?i)(show completo|dvd completo|ao vivo completo|full album|[áa]lbum completo|\\bmix\\b|medley|pout ?pourri|playlist|colet[âa]nea|" +
                "greatest hits|best of|grandes sucessos|\\bminutos\\b|\\bhours?\\b|\\bhoras\\b|\\bloop\\b|extended|estendid|live stream|transmiss|" +
                "\\bcover\\b|drum|guitar|piano|tradu[çc][ãa]o|legendad|karaok|instrumental|rea[çc][ãa]o|react|tutorial|#shorts|slowed|sped up|\\b8d\\b|" +
                "nightcore|remix by|vlog|making of|bastidores|entrevista| / .+ / )",
        )

        /** Música feita por IA (o YouTube está cheio): pelo título ou pelo canal, nunca "Ai Se Eu Te Pego" ou "Eu Ia". */
        private val madeByAi = Regex(
            "(?i)(\\bsuno\\b|\\budio\\b|intelig[êe]ncia artificial|artificial intelligence|\\bai[- ]?(generated|cover|version|song|music|vocals?)\\b|\\b(ia|ai) (cover|vers[ãa]o|music|m[úu]sica|song)\\b|(gerad[ao]|feit[ao]|criad[ao]|cantad[ao]|vers[ãa]o|voz|vocal) (com|por|de|em|na|pela) (ia|ai)\\b|vers[ãa]o (ia|ai)\\b|[(\\[](ia|ai|a\\.i\\.)[)\\]]|#(ia|ai)\\b|\\bai music\\b|\\baimusic\\b|\\bmade with ai\\b)",
        )

        private fun isAi(title: String, channel: String) = madeByAi.containsMatchIn(title) || madeByAi.containsMatchIn(channel)

        private fun norm(s: String): String =
            Normalizer.normalize(s.lowercase(), Normalizer.Form.NFD).replace(Regex("\\p{M}"), "")
                .replace(Regex("oficial|official|vevo|topic|music|records"), "")
                .replace(Regex("[^a-z0-9]"), "")

        /** "Hugo e Guilherme, Zé Vaqueiro" → {"hugoeguilherme", "zevaqueiro"…}: cada nome que dá para comparar. */
        private fun names(by: String): List<String> =
            (listOf(by) + by.split(Regex(",| e | & | ft\\.? | feat\\.? | part\\.? | x ", RegexOption.IGNORE_CASE)))
                .map(::norm).filter { it.length >= 4 }

        /** O nome da música, sem artista nem "(Ao Vivo)": a mesma música em outra versão não toca de novo. */
        private fun core(title: String): String {
            // "(Ao Vivo)", "[Clipe]" e "#NoSentimento" não fazem parte do nome
            var t = title.replace(Regex("#\\S+"), "").replace(Regex("[(\\[].*?[)\\]]"), "")
            if (" - " in t) t = t.substringAfterLast(" - ")
            return norm(t).take(20)
        }
    }

    private class Candidate(val id: String, val title: String, val channel: String, val seconds: Int?, val views: Double)

    /**
     * A próxima depois de [current]. [skip] são os ids que já estão na fila ou tocaram.
     * Null se nem o YouTube nem a reserva tiverem nada que sirva.
     */
    suspend fun next(current: Track, skip: Set<String>): Track? {
        playedCores += core(current.title)
        val pick = orEmpty { related(current.id) }
            .take(15)
            .filter { c ->
                c.id !in skip && core(c.title) !in playedCores && c.seconds != null && c.seconds in 90..480 &&
                    !notASong.containsMatchIn(c.title) && !isAi(c.title, c.channel) && c.channel != lastChannel && c.views >= 1e6 && inStyle(c) && !recent(c.channel + " " + c.title)
            }
            .maxByOrNull { log10(it.views) }
        if (pick != null) {
            accept(pick.channel, pick.title)
            return Track(pick.id, pick.title, cleanChannel(pick.channel), null, pick.seconds, "https://i.ytimg.com/vi/${pick.id}/hqdefault.jpg")
        }
        fun fits(t: Track) = t.id !in skip && core(t.title) !in playedCores && !notASong.containsMatchIn(t.title) &&
            !isAi(t.title, t.artist) && !recent(t.artist + " " + t.title)
        val fallback = hot.firstOrNull(::fits)
            ?: orEmpty { YouTubeMusic.hotRadio(current.id) }.also { hot = it }.firstOrNull(::fits)
            ?: return null
        accept(fallback.artist, fallback.title)
        return fallback
    }

    private fun recent(text: String): Boolean {
        val hay = norm(text)
        return recentArtists.any { it in hay }
    }

    private fun inStyle(c: Candidate): Boolean {
        val hay = norm(c.channel + " " + c.title)
        return style.any { it in hay }
    }

    /** O que tocou entra no estilo: ele anda devagar, sem pular de gênero. */
    private fun accept(channel: String, title: String) {
        style += names(cleanChannel(channel))
        playedCores += core(title)
        lastChannel = channel
        // só o nome principal ("Tim Maia", não cada parte com "e"/"feat."): dueto com outro parceiro ainda conta
        val main = norm(cleanChannel(channel).split(Regex(",| & | e | feat\\.? | ft\\.? ", RegexOption.IGNORE_CASE))[0])
        if (main.length >= 4) {
            recentArtists.addLast(main)
            if (recentArtists.size > 2) recentArtists.removeFirst()
        }
    }

    private fun cleanChannel(channel: String) =
        channel.replace(Regex("(?i)\\s*(- topic|vevo|oficial|official|channel|tv)$"), "").trim().ifBlank { channel }

    /** As sugestões que o site mostra ao lado do vídeo, na ordem dele, com a que ele tocaria em seguida primeiro. */
    private suspend fun related(videoId: String): List<Candidate> = withContext(Dispatchers.IO) {
        val payload = buildJsonObject {
            put("videoId", videoId)
            putJsonObject("context") {
                putJsonObject("client") {
                    put("clientName", "WEB")
                    put("clientVersion", "2." + LocalDate.now().format(DateTimeFormatter.BASIC_ISO_DATE) + ".01.00")
                    put("hl", "pt")
                    put("gl", "BR")
                }
            }
        }
        val request = Request.Builder()
            .url("https://www.youtube.com/youtubei/v1/next?prettyPrint=false")
            .header("Origin", "https://www.youtube.com")
            .header("Referer", "https://www.youtube.com/")
            .post(payload.toString().toRequestBody(JSON_TYPE))
            .build()
        val root: JsonElement = Http.client.newCall(request).execute().use { r ->
            if (!r.isSuccessful) throw MusicException("YouTube respondeu ${r.code}", code = r.code)
            Json.parseToJsonElement(r.body.string())
        }
        val autoplay = root.find("autoplayVideo").firstOrNull()?.get("watchEndpoint")?.get("videoId")?.str
        val list = mutableListOf<Candidate>()
        // formato novo das sugestões
        for (lockup in root.find("lockupViewModel")) {
            if (lockup["contentType"].str != "LOCKUP_CONTENT_TYPE_VIDEO") continue
            val id = lockup["contentId"].str ?: continue
            val meta = lockup["metadata"]["lockupMetadataViewModel"]
            val title = meta["title"]["content"].str ?: continue
            val parts = meta["metadata"]["contentMetadataViewModel"]["metadataRows"].items
                .flatMap { it["metadataParts"].items }.mapNotNull { it["text"]["content"].str }
            val badge = lockup.find("thumbnailBadgeViewModel").mapNotNull { it["text"].str }.firstOrNull { ':' in it }
            list += Candidate(id, title, parts.getOrElse(0) { "" }, seconds(badge), views(parts.getOrNull(1)))
        }
        // formato antigo, se ainda vier
        for (row in root.find("compactVideoRenderer")) {
            val id = row["videoId"].str ?: continue
            list += Candidate(id, row["title"].text, row["longBylineText"].text, seconds(row["lengthText"].text), views(row["viewCountText"].text))
        }
        list.distinctBy { it.id }.sortedBy { if (it.id == autoplay) 0 else 1 }
    }

    private fun seconds(text: String?): Int? {
        if (text.isNullOrBlank() || ':' !in text) return null
        return text.trim().split(':').fold(0) { acc, p -> acc * 60 + (p.trim().toIntOrNull() ?: return null) }
    }

    /** "1,4 bi", "271 mi", "31 mil", "1.234 visualizações" → número. */
    private fun views(text: String?): Double {
        if (text == null) return 0.0
        val m = Regex("(\\d[\\d.,]*)\\s*(mil|mi|bi)?").find(text.lowercase()) ?: return 0.0
        val unit = when (m.groupValues[2]) { "mil" -> 1e3; "mi" -> 1e6; "bi" -> 1e9; else -> 1.0 }
        val number = if (unit == 1.0) m.groupValues[1].replace(".", "").replace(",", "") else m.groupValues[1].replace(".", "").replace(',', '.')
        return (number.toDoubleOrNull() ?: 0.0) * unit
    }
}
