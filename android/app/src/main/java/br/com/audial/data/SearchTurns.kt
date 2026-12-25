package br.com.audial.data

import kotlinx.coroutines.delay
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.io.File

/**
 * As buscas que o Audial faz sozinho: a capa do álbum ou a versão de áudio de um clipe. O YouTube recusa todas as buscas
 * de uma rede que pede demais, as que a pessoa digita também, então estas são poucas: uma por vez, algumas por hora e
 * nenhuma por horas depois de uma recusa. A conta fica gravada: abrir o app de novo não começa do zero. O que elas acham
 * também fica ([KnownSongs]), e nada é perguntado duas vezes.
 */
object SearchTurns {
    /** As capas de uma lista podem esperar; a música que vai tocar usa o que elas deixam de [PER_HOUR]. */
    private const val COVERS_PER_HOUR = 12
    private const val PER_HOUR = 20
    private const val PER_DAY = 80
    private const val HOUR = 3_600_000L

    @Serializable
    private data class Kept(val refused: Long = 0, val asked: List<Long> = emptyList())

    private var file: File? = null
    private var kept = Kept()

    fun init(dir: File) {
        file = File(dir, "buscas-sozinho.json")
        kept = runCatching { Json.decodeFromString<Kept>(file!!.readText()) }.getOrDefault(Kept())
    }

    /** Espera a vez de uma busca. False quando não há vez agora: fica sem. [playing]: é para a música que vai tocar. */
    suspend fun take(playing: Boolean): Boolean {
        while (true) {
            val wait = synchronized(this) {
                val now = System.currentTimeMillis()
                val asked = kept.asked.filter { now - it in 0 until 24 * HOUR }
                if (SearchPause.secondsLeft() > 0 || now - kept.refused in 0 until 6 * HOUR || asked.size >= PER_DAY ||
                    asked.count { now - it < HOUR } >= (if (playing) PER_HOUR else COVERS_PER_HOUR)
                ) return false
                val ready = (asked.maxOrNull() ?: 0L) + (if (playing) 1_000 else 4_000)
                if (ready <= now) {
                    save(kept.copy(asked = asked + now))
                    return true
                }
                ready - now
            }
            delay(wait)
        }
    }

    /** O YouTube recusou uma busca, digitada ou não. */
    @Synchronized
    fun refused() = save(kept.copy(refused = System.currentTimeMillis()))

    private fun save(now: Kept) {
        kept = now
        runCatching { file?.writeText(Json.encodeToString(now)) }
    }
}
