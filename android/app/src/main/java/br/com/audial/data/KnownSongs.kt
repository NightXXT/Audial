package br.com.audial.data

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.io.File

/**
 * O que já se achou de cada vídeo, gravado no aparelho: a capa do álbum da música e, quando é um clipe, a versão de áudio
 * dela. Achar custa uma busca ([SearchTurns]), então cada um é procurado uma vez só.
 */
object KnownSongs {
    /** [cover] null: procurou e nada bateu. [song] null: o vídeo já é a música, ou nada bateu. */
    @Serializable
    data class Entry(val at: Long, val cover: String? = null, val song: Track? = null)

    private const val MOST = 4_000
    private const val DAY = 86_400_000L

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val json = Json { ignoreUnknownKeys = true }
    private var file: File? = null
    private var saving: Job? = null
    private val items: MutableMap<String, Entry> by lazy {
        runCatching { json.decodeFromString<Map<String, Entry>>(file!!.readText()).toMutableMap() }.getOrDefault(mutableMapOf())
    }

    fun init(dir: File) {
        file = File(dir, "musicas-achadas.json")
        scope.launch { synchronized(this@KnownSongs) { items } } // lê fora da thread da tela
    }

    /** O que se sabe do vídeo; null se ainda não se procurou (o que não bateu com nada é procurado de novo depois de uns dias). */
    @Synchronized
    operator fun get(videoId: String): Entry? =
        items[videoId]?.takeIf { System.currentTimeMillis() - it.at < (if (it.cover == null) 20 else 120) * DAY }

    @Synchronized
    fun keep(videoId: String, cover: String?, song: Track?): Entry {
        val entry = Entry(System.currentTimeMillis(), cover, song)
        items[videoId] = entry
        if (items.size > MOST) items.entries.sortedBy { it.value.at }.take(MOST / 8).map { it.key }.forEach(items::remove)
        if (saving?.isActive != true) saving = scope.launch {
            delay(1_000) // várias achadas em seguida: grava uma vez
            val text = synchronized(this@KnownSongs) { saving = null; json.encodeToString(items.toMap()) }
            runCatching {
                val temp = File(file!!.path + ".tmp")
                temp.writeText(text)
                temp.renameTo(file!!)
            }
        }
        return entry
    }
}
