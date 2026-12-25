package br.com.audial.playback

import br.com.audial.Log
import br.com.audial.net.Http
import org.schabi.newpipe.extractor.MediaFormat
import org.schabi.newpipe.extractor.ServiceList
import org.schabi.newpipe.extractor.exceptions.ContentNotAvailableException
import org.schabi.newpipe.extractor.exceptions.ParsingException
import org.schabi.newpipe.extractor.exceptions.SignInConfirmNotBotException
import org.schabi.newpipe.extractor.services.youtube.YoutubeParsingHelper
import org.schabi.newpipe.extractor.stream.AudioStream
import org.schabi.newpipe.extractor.stream.DeliveryMethod
import org.schabi.newpipe.extractor.stream.StreamInfo
import java.io.IOException
import java.util.concurrent.ConcurrentHashMap

/**
 * Acha o link do áudio de uma música pelo NewPipeExtractor e guarda por um tempo (o link do YouTube vale algumas
 * horas). O melhor é Opus (WebM, ~160 kbps); AAC (M4A) fica de reserva. Com economia de dados, o Opus mais leve.
 */
object StreamResolver {
    private const val KEEP_FOR_MS = 90 * 60 * 1000L

    private class Entry(val url: String, val format: String, val at: Long)

    private val cache = ConcurrentHashMap<String, Entry>()

    /** O YouTube recusou este vídeo de vez ("not available"): tentar de novo não adianta, pula. */
    class Unplayable(videoId: String, cause: Throwable) : IOException("Vídeo indisponível: $videoId", cause)

    /**
     * Vídeos diferentes recusados em seguida, sem nenhum tocar no meio: não é a música, é o YouTube recusando tudo
     * (por um tempo). Pular não adianta (esvaziaria a fila): espera e tenta a mesma de novo.
     */
    class Blocked(cause: Throwable) : IOException("O YouTube está recusando os vídeos agora", cause)

    /** Vídeos que o YouTube recusou (por 30 min): ao chegar a vez deles, pula na hora, sem ir à rede. */
    private val refusedAt = ConcurrentHashMap<String, Long>()
    private const val REFUSED_FOR_MS = 30 * 60 * 1000L

    /** A última música que achou link: serve de prova para saber se a recusa é da música ou geral. */
    @Volatile
    private var lastGoodId: String? = null
    @Volatile
    private var blockedUntil = 0L
    @Volatile
    private var probedAt = 0L

    /**
     * O YouTube pediu "confirme que não é um robô": vale para a internet toda, não para a música. Insistir só
     * prolonga, então por [BOT_PAUSE_MS] nenhum pedido sai daqui (cada recusa nova conta de novo).
     */
    @Volatile
    private var botUntil = 0L
    private const val BOT_PAUSE_MS = 60_000L

    /** Há pouco a prova mostrou o YouTube recusando tudo: não adianta buscar a próxima. */
    val looksBlocked: Boolean get() = System.currentTimeMillis() < blockedUntil

    /**
     * Uma recusa só é da música se uma que tocou há pouco ainda acha link. Trilhas inteiras (uma rádio de filme, por
     * exemplo) podem vir recusadas em sequência, então várias recusas seguidas não bastam para dizer "é geral".
     */
    private fun refused(videoId: String, e: Throwable): IOException {
        val now = System.currentTimeMillis()
        val probe = lastGoodId
        val general = when {
            now < blockedUntil -> true
            probe == null || probe == videoId -> false
            now - probedAt < 60_000L -> false // provou há menos de 1 min que o YouTube responde
            else -> {
                probedAt = now
                val ok = runCatching { StreamInfo.getInfo(ServiceList.YouTube, "https://www.youtube.com/watch?v=$probe") }.isSuccess
                Log.write("Prova com $probe: ${if (ok) "o YouTube responde, a recusa é só de $videoId" else "recusa geral"}")
                !ok
            }
        }
        if (general) {
            blockedUntil = now + 60_000L
            return Blocked(e)
        }
        refusedAt[videoId] = now
        return Unplayable(videoId, e)
    }

    /** Links seguidos que o YouTube soltou pela metade (ver [YouTubeDataSource]), sem nenhum inteiro no meio. */
    private val halfInARow = java.util.concurrent.atomic.AtomicInteger()
    @Volatile
    private var halfAt = 0L
    private const val HALF_LIMIT = 8
    private const val HALF_PAUSE_MS = 10 * 60 * 1000L

    fun linkRefused() { halfAt = System.currentTimeMillis(); halfInARow.incrementAndGet() }
    fun linkWhole() = halfInARow.set(0)

    /** Só vem o começo de qualquer música: pedir mais links não adianta (vale por [HALF_PAUSE_MS]). */
    val onlyBeginnings: Boolean get() = halfInARow.get() >= HALF_LIMIT && System.currentTimeMillis() - halfAt < HALF_PAUSE_MS

    /** Fora do ar por um tempo, a identidade de visitante vence e o primeiro link volta 403: renova antes. */
    private const val STALE_AFTER_MS = 20 * 60 * 1000L

    @Volatile
    private var lastResolveAt = 0L

    @Volatile
    var dataSaver: Boolean = false

    private fun key(videoId: String) = if (dataSaver) "$videoId|leve" else videoId

    /** "Opus · 160 kbps", depois que o link foi buscado. */
    fun formatOf(videoId: String): String? = cache[key(videoId)]?.format

    /** Esquece o link (ele falhou ao tocar): a próxima vez pede outro. */
    fun forget(videoId: String) {
        cache.remove(videoId)
        cache.remove("$videoId|leve")
    }

    /** Bloqueia (rede): chame fora da thread principal. */
    fun resolve(videoId: String): String {
        val k = key(videoId)
        cache[k]?.let { if (System.currentTimeMillis() - it.at < KEEP_FOR_MS) return it.url }
        val now = System.currentTimeMillis()
        if (now < botUntil) throw Blocked(IOException("o YouTube pediu confirmação há pouco"))
        refusedAt[videoId]?.let { if (now - it < REFUSED_FOR_MS) throw Unplayable(videoId, IOException("recusado há pouco")) }
        if (lastResolveAt != 0L && now - lastResolveAt > STALE_AFTER_MS) {
            Log.write("Muito tempo parado: conexão e identidade novas com o YouTube")
            Http.renewYouTube(Http.youtube)
            runCatching { YoutubeParsingHelper.resetClientVersion() }
        }
        lastResolveAt = now
        val info = infoWithRetry(videoId)
        val audio = info.audioStreams.filter { it.isUrl && it.deliveryMethod == DeliveryMethod.PROGRESSIVE_HTTP }
        val opus = audio.filter { it.format == MediaFormat.WEBMA_OPUS }
        val aac = audio.filter { it.format == MediaFormat.M4A }
        val light = k.endsWith("|leve")
        val pick: AudioStream = (if (light) opus.minByOrNull(::bitrate) ?: aac.minByOrNull(::bitrate)
        else opus.maxByOrNull(::bitrate) ?: aac.maxByOrNull(::bitrate))
            ?: audio.maxByOrNull(::bitrate)
            ?: throw IOException("Áudio indisponível")
        val codec = if (pick.format == MediaFormat.M4A) "AAC" else "Opus"
        val format = "$codec · ${bitrate(pick) / 1000} kbps"
        Log.write("Stream de $videoId: $format (opus ${opus.size}, aac ${aac.size}${if (light) ", economia" else ""})")
        cache[k] = Entry(pick.content, format, System.currentTimeMillis())
        lastGoodId = videoId
        blockedUntil = 0L
        return pick.content
    }

    private fun bitrate(s: AudioStream): Int = if (s.averageBitrate > 0) s.averageBitrate * 1000 else s.bitrate

    /**
     * Três tentativas. Às vezes a identidade de visitante ou as conexões com o YouTube ficam presas e todo vídeo
     * passa a vir "not available" (ou 403) até o app fechar — e no Android o processo fica vivo. Um cliente HTTP
     * novo e uma identidade nova (o NewPipe pede outra depois do reset) voltam a tocar em uma ou duas tentativas.
     */
    private fun infoWithRetry(videoId: String): StreamInfo {
        var attempt = 1
        while (true) {
            val client = Http.youtube
            try {
                return StreamInfo.getInfo(ServiceList.YouTube, "https://www.youtube.com/watch?v=$videoId")
            } catch (e: Exception) {
                if (e is SignInConfirmNotBotException) {
                    Log.write("O YouTube pediu para confirmar que não é um robô: sem insistir")
                    botUntil = System.currentTimeMillis() + BOT_PAUSE_MS
                    blockedUntil = botUntil
                    throw Blocked(e)
                }
                // "not available" de um vídeo só: uma tentativa com identidade nova basta para saber se é dele
                if (e is ContentNotAvailableException && attempt >= 2) throw refused(videoId, e)
                val retryable = e is ContentNotAvailableException || e is IOException || e is ParsingException
                if (attempt >= 3 || !retryable) throw e
                Log.write("Stream de $videoId, tentativa $attempt: ${e.javaClass.simpleName}: ${e.message} (conexão nova com o YouTube)")
                Http.renewYouTube(client)
                runCatching { YoutubeParsingHelper.resetClientVersion() }
                Thread.sleep(attempt * 400L)
                attempt++
            }
        }
    }
}
