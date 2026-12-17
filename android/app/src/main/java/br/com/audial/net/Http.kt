package br.com.audial.net

import okhttp3.OkHttpClient
import java.util.concurrent.TimeUnit

/**
 * Os clientes HTTP do app. O do YouTube pode ser trocado por um novo ([renewYouTube]): quando a identidade de
 * visitante ou as conexões ficam presas, o YouTube recusa todo vídeo ("not available"/403) até o app fechar. Um
 * cliente novo abre conexões novas e pega outra identidade (a mesma correção do commit db47c77 no C#).
 */
object Http {
    /** Catálogo do YouTube Music, capas, LRCLIB. */
    val client: OkHttpClient = OkHttpClient.Builder()
        .connectTimeout(15, TimeUnit.SECONDS)
        .readTimeout(30, TimeUnit.SECONDS)
        .build()

    @Volatile
    var youtube: OkHttpClient = newYouTube()
        private set

    private fun newYouTube(): OkHttpClient = OkHttpClient.Builder()
        .connectTimeout(15, TimeUnit.SECONDS)
        .readTimeout(30, TimeUnit.SECONDS)
        .build()

    /** Troca o cliente do YouTube, se ainda for [failed] (várias buscas falhando juntas trocam uma vez só). */
    @Synchronized
    fun renewYouTube(failed: OkHttpClient) {
        if (youtube !== failed) return
        youtube = newYouTube()
        // fechar sockets TLS é rede: nunca na thread principal (o Android derruba o app)
        Thread { runCatching { failed.connectionPool.evictAll() } }.start()
    }
}
