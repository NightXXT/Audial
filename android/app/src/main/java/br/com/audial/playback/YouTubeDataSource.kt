package br.com.audial.playback

import android.net.Uri
import androidx.annotation.OptIn
import androidx.media3.common.C
import androidx.media3.common.util.UnstableApi
import androidx.media3.datasource.DataSource
import androidx.media3.datasource.DataSpec
import androidx.media3.datasource.HttpDataSource
import androidx.media3.datasource.TransferListener
import br.com.audial.Log
import java.io.EOFException
import java.io.IOException
import java.io.InterruptedIOException

/**
 * O áudio de uma música do YouTube ("audial://yt/<id>"), pedido em dois pedaços: o começo ([FIRST_PART]) e o resto.
 *
 * Desde o fim de 2026 o YouTube solta parte dos links pela metade: só o primeiro ~1 MB (um minuto) vem, e qualquer pedido
 * que passe disso volta 403. Pedindo a música inteira de uma vez, esses links falhavam antes de tocar. Em dois pedaços, a
 * música começa na hora; se o resto for recusado, outro link entra no mesmo ponto, enquanto o começo ainda toca. São no
 * máximo [PAUSES] links novos, com espera entre eles: depois disso é erro ([LinkRefused]), sem insistir.
 */
@OptIn(UnstableApi::class)
class YouTubeDataSource(private val upstream: HttpDataSource) : DataSource {
    /** Nem com outros links o YouTube liberou o resto da música. */
    class LinkRefused(videoId: String, cause: Throwable) : IOException("O YouTube não liberou a música inteira: $videoId", cause)

    /** O link novo é de outro arquivo (outro formato): não dá para emendar, o player recomeça deste ponto. */
    class OtherFile(videoId: String) : IOException("O link novo de $videoId é de outro formato")

    private lateinit var spec: DataSpec
    private var id = ""
    private var link: String? = null

    /** O próximo byte, o fim do que foi pedido e o fim do pedaço aberto ([UNKNOWN]: até acabar). */
    private var at = 0L
    private var end = UNKNOWN
    private var partEnd = UNKNOWN
    private var total = UNKNOWN

    override fun addTransferListener(transferListener: TransferListener) = upstream.addTransferListener(transferListener)

    override fun getUri(): Uri? = upstream.uri

    override fun getResponseHeaders(): Map<String, List<String>> = upstream.responseHeaders

    override fun open(dataSpec: DataSpec): Long {
        spec = dataSpec
        id = MediaItems.videoIdOf(dataSpec.uri) ?: throw IOException("Endereço desconhecido: ${dataSpec.uri}")
        link = null
        total = UNKNOWN
        at = dataSpec.position
        end = if (dataSpec.length == UNKNOWN) UNKNOWN else at + dataSpec.length
        openPart()
        return if (end == UNKNOWN) UNKNOWN else end - at
    }

    private fun openPart() {
        var refusals = 0
        while (true) {
            val url = link ?: StreamResolver.resolve(id).also { link = it }
            val size = Uri.parse(url).getQueryParameter("clen")?.toLongOrNull() ?: UNKNOWN
            if (total != UNKNOWN && size != total) throw OtherFile(id)
            total = size
            if (end == UNKNOWN) end = total
            // sem saber o tamanho não dá para dividir: pede tudo, como antes
            val first = firstPart(size, Uri.parse(url).getQueryParameter("dur")?.toDoubleOrNull())
            partEnd = if (end != UNKNOWN && at < first && end > first) first else end
            try {
                upstream.open(spec.buildUpon().setUri(url).setPosition(at).setLength(if (partEnd == UNKNOWN) UNKNOWN else partEnd - at).build())
                if (partEnd == end) StreamResolver.linkWhole()
                return
            } catch (e: HttpDataSource.InvalidResponseCodeException) {
                upstream.close()
                if (e.responseCode != 403 && e.responseCode != 410) throw e
                StreamResolver.forget(id)
                StreamResolver.linkRefused()
                link = null
                val wait = if (StreamResolver.onlyBeginnings) null else PAUSES.getOrNull(refusals)
                if (wait == null) {
                    Log.write("Link de $id recusado em ${at / 1000} KB: sem mais tentativas")
                    throw LinkRefused(id, e)
                }
                refusals++
                Log.write("Link de $id recusado em ${at / 1000} KB: peço outro ($refusals de ${PAUSES.size})")
                try {
                    Thread.sleep(wait)
                } catch (_: InterruptedException) {
                    throw InterruptedIOException() // trocou de música: o player cancelou
                }
            }
        }
    }

    override fun read(buffer: ByteArray, offset: Int, length: Int): Int {
        if (length == 0) return 0
        if (end != UNKNOWN && at >= end) return C.RESULT_END_OF_INPUT
        if (partEnd != UNKNOWN && at >= partEnd) {
            upstream.close()
            openPart()
        }
        val read = upstream.read(buffer, offset, if (partEnd == UNKNOWN) length else minOf(length.toLong(), partEnd - at).toInt())
        if (read == C.RESULT_END_OF_INPUT) {
            if (end == UNKNOWN) return read
            throw EOFException("O áudio de $id acabou em $at de $end") // conexão cortada: o player retoma daqui
        }
        at += read
        return read
    }

    override fun close() {
        link = null
        upstream.close()
    }

    companion object {
        private const val UNKNOWN = C.LENGTH_UNSET.toLong()

        /** O começo, com folga: o corte medido fica entre 1,00 e 1,04 MB. */
        const val FIRST_PART = 900_000L

        /**
         * O corte é por tempo de música (cerca de 50 s), não por tamanho: no áudio leve ele cai muito antes de 900 KB, e
         * pedir mais do que isso de uma vez era recusado no primeiro byte (visto em 1/1/2027).
         */
        internal fun firstPart(size: Long, seconds: Double?): Long =
            if (size <= 0 || seconds == null || seconds < 1) FIRST_PART else minOf(FIRST_PART, (size * 40 / seconds).toLong().coerceAtLeast(64_000))

        /** A espera antes de cada link novo. */
        private val PAUSES = longArrayOf(500, 2_000, 5_000)
    }
}
