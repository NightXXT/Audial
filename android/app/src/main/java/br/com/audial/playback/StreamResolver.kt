package br.com.audial.playback

import android.util.Log
import br.com.audial.net.Http
import org.schabi.newpipe.extractor.MediaFormat
import org.schabi.newpipe.extractor.ServiceList
import org.schabi.newpipe.extractor.exceptions.ContentNotAvailableException
import org.schabi.newpipe.extractor.exceptions.ParsingException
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
    private const val TAG = "Audial"
    private const val KEEP_FOR_MS = 90 * 60 * 1000L

    private class Entry(val url: String, val format: String, val at: Long)

    private val cache = ConcurrentHashMap<String, Entry>()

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
        Log.i(TAG, "Stream de $videoId: $format (opus ${opus.size}, aac ${aac.size}${if (light) ", economia" else ""})")
        cache[k] = Entry(pick.content, format, System.currentTimeMillis())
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
                val retryable = e is ContentNotAvailableException || e is IOException || e is ParsingException
                if (attempt >= 3 || !retryable) throw e
                Log.w(TAG, "Stream de $videoId, tentativa $attempt: ${e.javaClass.simpleName}: ${e.message} (conexão nova com o YouTube)")
                Http.renewYouTube(client)
                runCatching { YoutubeParsingHelper.resetClientVersion() }
                Thread.sleep(attempt * 400L)
                attempt++
            }
        }
    }
}
