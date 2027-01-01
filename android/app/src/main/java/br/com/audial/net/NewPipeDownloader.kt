package br.com.audial.net

import okhttp3.RequestBody.Companion.toRequestBody
import org.schabi.newpipe.extractor.downloader.Downloader
import org.schabi.newpipe.extractor.downloader.Request
import org.schabi.newpipe.extractor.downloader.Response
import org.schabi.newpipe.extractor.exceptions.ReCaptchaException

/** O acesso à rede do NewPipeExtractor, sobre o cliente do YouTube de [Http] (trocável). */
object NewPipeDownloader : Downloader() {
    private const val USER_AGENT =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:140.0) Gecko/20100101 Firefox/140.0"

    /**
     * Para cada música o NewPipe também pede a página do vídeo (relacionados, descrição, curtidas), que o Audial não usa.
     * Ela é maior que o resto junto: numa rede lotada era boa parte da espera, e é um pedido a menos ao YouTube.
     * Se um dia ele precisar dela para achar o áudio, o [br.com.audial.playback.StreamResolver] desliga isto e tenta de novo.
     */
    @Volatile
    var onlyAudio = true

    private val SAME_FOR_ALL = listOf("/youtubei/v1/visitor_id", "/sw.js_data")
    private const val KEEP_MS = 20 * 60 * 1000L
    private val kept = java.util.concurrent.ConcurrentHashMap<String, Pair<Long, Response>>()

    /** O NewPipe recusa respostas com menos de 50 letras. */
    private val EMPTY = "{\"audial\":\"" + "-".repeat(60) + "\"}"

    /** A identidade deixou de servir: a próxima música pede outra. */
    fun forgetIdentity() = kept.clear()

    override fun execute(request: Request): Response {
        if (onlyAudio && request.url().contains("/youtubei/v1/next")) {
            return Response(200, "OK", emptyMap(), EMPTY, request.url())
        }
        // a cada música ele pedia de novo a identidade de visitante e a versão do site, que não mudam: 6 pedidos por música
        val key = if (SAME_FOR_ALL.any { it in request.url() }) request.url() + "\n" + (request.dataToSend()?.decodeToString() ?: "") else null
        key?.let { kept[it] }?.let { (at, answer) -> if (System.currentTimeMillis() - at < KEEP_MS) return answer }
        val body = request.dataToSend()?.toRequestBody()
        val builder = okhttp3.Request.Builder()
            .url(request.url())
            .method(request.httpMethod(), body)
            .header("User-Agent", USER_AGENT)
        for ((name, values) in request.headers()) {
            builder.removeHeader(name)
            values.forEach { builder.addHeader(name, it) }
        }
        Http.youtube.newCall(builder.build()).execute().use { response ->
            if (response.code == 429) {
                throw ReCaptchaException("reCaptcha Challenge requested", request.url())
            }
            val answer = Response(
                response.code,
                response.message,
                response.headers.toMultimap(),
                response.body.string(),
                response.request.url.toString(),
            )
            if (key != null && response.code == 200) kept[key] = System.currentTimeMillis() to answer
            return answer
        }
    }
}
