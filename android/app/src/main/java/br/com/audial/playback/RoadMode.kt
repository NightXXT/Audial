package br.com.audial.playback

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import br.com.audial.Log
import br.com.audial.R
import br.com.audial.data.LrcLib
import br.com.audial.data.LyricLine
import br.com.audial.data.Lyrics
import br.com.audial.data.Track
import br.com.audial.net.Http
import coil3.SingletonImageLoader
import coil3.request.ImageRequest
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.isActive
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import okhttp3.Request
import java.io.File
import java.io.FileOutputStream
import java.io.IOException

/**
 * Modo estrada: adianta as próximas músicas da fila (o áudio de verdade, a capa e a letra) para a música não parar
 * quando o sinal some. É invisível: não cria playlist, não mexe na fila nem na biblioteca e não aparece como baixada.
 *
 * - Fica em noBackupFilesDir/estrada (fora do backup). Só as próximas [Settings.roadCount] da fila; o que sai da fila,
 *   o que já tocou e tudo ao desligar o modo é apagado. Quando volta uma internet estável (Wi-Fi ou dados móveis)
 *   depois de um trecho sem sinal, a viagem acabou: apaga tudo (menos a que toca) e descansa até a pessoa escolher
 *   outra fila. Sobra de app morto vence em [EXPIRE_MS].
 * - Ritmo: as 10 primeiras logo, o resto uma por vez com pausa. Se o YouTube recusar tudo ("not a bot"), para e só
 *   tenta [BLOCKED_PAUSE_MS] depois: não tenta driblar.
 */
object RoadMode {
    private const val QUICK = 10
    private const val QUICK_GAP_MS = 5_000L
    private const val SLOW_GAP_MS = 30_000L
    private const val BLOCKED_PAUSE_MS = 2 * 60 * 60 * 1000L
    private const val EXPIRE_MS = 3 * 24 * 60 * 60 * 1000L
    private const val STABLE_WIFI_MS = 3 * 60 * 1000L
    private const val STABLE_MOBILE_MS = 15 * 60 * 1000L
    private const val REST_MS = 6 * 60 * 60 * 1000L
    private const val CHUNK = 2L * 1024 * 1024
    /** Espaço que fica sempre livre no aparelho. */
    private const val KEEP_FREE = 500L * 1024 * 1024

    private lateinit var app: Context
    private lateinit var dir: File
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val json = Json { ignoreUnknownKeys = true }

    /** A fila de agora, da que toca em diante (o serviço avisa a cada mudança). */
    @Volatile private var window: List<Track> = emptyList()
    @Volatile private var playingId: String? = null
    private var work: Job? = null
    private var stable: Job? = null
    /** Até quando não adianta nada porque o YouTube recusou (sobrevive ao app fechado: não volta a insistir). */
    private var blockedUntil: Long
        get() = app.getSharedPreferences("audial", Context.MODE_PRIVATE).getLong("estrada_pausa", 0L)
        set(v) { app.getSharedPreferences("audial", Context.MODE_PRIVATE).edit().putLong("estrada_pausa", v).apply() }
    /** Recusadas pelo YouTube (ou que falharam duas vezes): não tenta de novo por [SKIP_FOR_MS]. */
    private val refused = java.util.concurrent.ConcurrentHashMap<String, Long>()
    private val failures = java.util.concurrent.ConcurrentHashMap<String, Int>()
    private const val SKIP_FOR_MS = 30 * 60 * 1000L
    /** Já passou por um trecho sem sinal desde que adiantou: a próxima internet estável é a chegada. */
    @Volatile private var wentOffline = false

    private val _online = MutableStateFlow(true)
    /** Há internet de verdade (rede validada). */
    val online: StateFlow<Boolean> = _online
    @Volatile private var unmetered = false

    /** Para o log: a rede de agora. */
    fun networkNow(): String = if (!_online.value) "sem internet" else if (unmetered) "Wi-Fi" else "dados móveis"

    private val _status = MutableStateFlow<String?>(null)
    /** "Sem sinal · mais 32 min de música", só sem rede e com o modo ligado. */
    val status: StateFlow<String?> = _status

    val enabled: Boolean get() = Settings.roadMode

    fun init(context: Context) {
        app = context.applicationContext
        dir = File(app.noBackupFilesDir, "estrada").apply { mkdirs() }
        dir.listFiles()?.forEach { if (it.name.endsWith(".part")) it.delete() }
        if (!enabled) clearAll(null) else expire()
        val cm = app.getSystemService(ConnectivityManager::class.java)
        _online.value = cm.getNetworkCapabilities(cm.activeNetwork)?.hasCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED) == true
        if (!_online.value && files().isNotEmpty()) wentOffline = true
        cm.registerDefaultNetworkCallback(object : ConnectivityManager.NetworkCallback() {
            override fun onCapabilitiesChanged(network: Network, caps: NetworkCapabilities) {
                network(caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED),
                    caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_METERED))
            }
            override fun onLost(network: Network) = network(false, false)
        })
    }

    private fun network(isOnline: Boolean, isUnmetered: Boolean) {
        val was = _online.value
        val wasUnmetered = unmetered
        _online.value = isOnline
        unmetered = isOnline && isUnmetered
        if (!isOnline) {
            if (files().isNotEmpty()) wentOffline = true
            stable?.cancel()
        } else if (wentOffline && (stable?.isActive != true || wasUnmetered != unmetered)) {
            // internet estável de novo depois de um trecho sem sinal: a viagem acabou. No Wi-Fi bastam 3 min; nos
            // dados móveis 15 (na estrada o sinal vai e volta). Caiu no meio, a contagem zera.
            stable?.cancel()
            val wait = if (unmetered) stableWifiMs() else stableMobileMs()
            stable = scope.launch {
                delay(wait)
                if (!_online.value) return@launch
                Log.write("Estrada: internet estável há ${wait / 60_000} min depois da viagem: apaguei o adiantado")
                wentOffline = false
                restingSince = System.currentTimeMillis()
                clearAll(playingId)
            }
        }
        if (was != isOnline) Log.write("Estrada: " + if (isOnline) "Rede de volta${if (isUnmetered) " (Wi-Fi)" else " (dados móveis)"}" else "Sem rede")
        updateStatus()
        kick()
    }

    /** Teste (só no debug): "estrada_teste_estavel_s" encurta as duas esperas. */
    private fun testStableMs(): Long? = if (br.com.audial.BuildConfig.DEBUG)
        app.getSharedPreferences("audial", Context.MODE_PRIVATE).getInt("estrada_teste_estavel_s", 0).takeIf { it > 0 }?.let { it * 1000L } else null
    private fun stableWifiMs() = testStableMs() ?: STABLE_WIFI_MS
    private fun stableMobileMs() = testStableMs() ?: STABLE_MOBILE_MS

    /**
     * Depois de apagar na chegada, não adianta de novo (senão baixaria e apagaria em círculo): volta quando a pessoa
     * escolhe outra fila, liga o modo de novo ou depois de [REST_MS]. Sobrevive ao app fechado.
     */
    private var restingSince: Long
        get() = app.getSharedPreferences("audial", Context.MODE_PRIVATE).getLong("estrada_descanso", 0L)
        set(v) { app.getSharedPreferences("audial", Context.MODE_PRIVATE).edit().putLong("estrada_descanso", v).apply() }
    private val resting: Boolean get() = restingSince != 0L && System.currentTimeMillis() - restingSince < REST_MS

    /** A pessoa escolheu outra fila: volta a adiantar. */
    fun userPickedQueue() {
        if (!::app.isInitialized || restingSince == 0L) return
        restingSince = 0L
        kick()
    }

    // ---- o que o player usa ----

    fun fileFor(id: String): File? = if (::dir.isInitialized) File(dir, "$id.audio").takeIf { it.exists() } else null

    fun has(id: String): Boolean = fileFor(id) != null

    /** A letra adiantada, para tocar sem rede. */
    fun lyricsOf(id: String): Lyrics? {
        if (!::dir.isInitialized) return null
        val f = File(dir, "$id.lrc").takeIf { it.exists() } ?: return null
        return runCatching {
            val lines = f.readLines()
            val source = lines.getOrNull(0)?.takeIf { it.isNotEmpty() }
            if (lines.getOrNull(1) == "synced") {
                val timed = lines.drop(2).mapNotNull { l -> l.indexOf('\t').takeIf { it > 0 }?.let { LyricLine(l.substring(0, it).toLong(), l.substring(it + 1)) } }
                Lyrics(timed.joinToString("\n") { it.text }, source, timed)
            } else Lyrics(lines.drop(2).joinToString("\n"), source)
        }.getOrNull()
    }

    /** A fila mudou (ou passou para a próxima): [upcoming] começa na que toca. Chame na thread principal. */
    fun queueChanged(upcoming: List<Track>) {
        window = upcoming.take(100)
        playingId = upcoming.firstOrNull()?.id
        updateStatus()
        kick()
    }

    // ---- fila salva: com o modo ligado, a fila sobrevive ao app morto ----

    @Serializable
    data class SavedQueue(val tracks: List<Track>, val suggested: List<Boolean>, val index: Int, val positionMs: Long)

    fun saveQueue(q: SavedQueue) {
        if (!::dir.isInitialized || !enabled) return
        val text = json.encodeToString(SavedQueue.serializer(), q)
        scope.launch { runCatching { File(dir, "fila.json").writeText(text) } }
    }

    fun savedQueue(): SavedQueue? {
        if (!::dir.isInitialized || !enabled) return null
        val f = File(dir, "fila.json").takeIf { it.exists() && System.currentTimeMillis() - it.lastModified() < EXPIRE_MS } ?: return null
        return runCatching { json.decodeFromString(SavedQueue.serializer(), f.readText()) }.getOrNull()?.takeIf { it.tracks.isNotEmpty() }
    }

    // ---- ajustes ----

    fun settingsChanged() {
        if (enabled) restingSince = 0L // ligou de novo: adianta já
        if (!enabled) {
            work?.cancel()
            clearAll(null)
            refused.clear()
        }
        updateStatus()
        kick()
    }

    // ---- baixar ----

    /** O mesmo em qualquer rede: se mudasse sem sinal, [prune] apagaria o que foi adiantado para a viagem. */
    private fun limit(): Int = Settings.roadCount

    /** Gasto aproximado, em MB: ~4 por música, ou ~1,6 na economia de dados. */
    fun estimatedMb(count: Int, light: Boolean): Int = if (light) count * 16 / 10 else count * 4

    private fun target(): List<Track> = window.filterNot { it.id.startsWith("local:") }.take(limit())

    private fun kick() {
        if (!::dir.isInitialized || work?.isActive == true) return
        work = scope.launch { runCatching { loop() }.onFailure { Log.write("Estrada: Parei: ${it.javaClass.simpleName}: ${it.message}") } }
    }

    private suspend fun loop() {
        while (kotlinx.coroutines.currentCoroutineContext().isActive) {
            if (!enabled) return
            prune()
            if (!_online.value || (!unmetered && !Settings.roadMobile)) return
            if (System.currentTimeMillis() < blockedUntil || resting) return
            val want = target()
            val now = System.currentTimeMillis()
            val next = want.firstOrNull { t -> !has(t.id) && refused[t.id]?.let { now - it < SKIP_FOR_MS } != true } ?: return
            if (dir.usableSpace < KEEP_FREE + 10L * 1024 * 1024) { Log.write("Estrada: Pouco espaço livre: não adianto mais"); return }
            val ready = want.count { has(it.id) }
            // o sinal voltou e talvez a viagem tenha acabado: garante só as [QUICK] seguintes, para não gastar o plano
            // com o que vai ser apagado daqui a pouco
            if (wentOffline && ready >= QUICK) return
            try {
                download(next)
                Log.write("Estrada: Adiantada ${ready + 1}/${want.size}: ${next.title}")
            } catch (e: Exception) {
                if (e is kotlinx.coroutines.CancellationException) throw e
                val causes = generateSequence<Throwable>(e) { it.cause }.toList()
                val blocked = causes.any { it is StreamResolver.Blocked || it is org.schabi.newpipe.extractor.exceptions.SignInConfirmNotBotException }
                if (!blocked) {
                    if (e is StreamResolver.Unplayable) { refused[next.id] = System.currentTimeMillis(); continue }
                    Log.write("Estrada: Falhou ${next.title}: ${e.javaClass.simpleName}: ${e.message}")
                    if (!_online.value) return // rede caiu no meio: a volta da rede chama de novo
                    // link recusado (403) ou vencido: uma vez com link novo; na segunda, pula esta por um tempo
                    StreamResolver.forget(next.id)
                    if (failures.merge(next.id, 1, Int::plus)!! >= 2) { refused[next.id] = System.currentTimeMillis(); failures.remove(next.id) }
                    delay(QUICK_GAP_MS)
                    continue
                }
                blockedUntil = System.currentTimeMillis() + BLOCKED_PAUSE_MS
                Log.write("Estrada: O YouTube está recusando: paro e tento daqui a 2 h")
                return
            }
            updateStatus()
            delay(if (ready + 1 < QUICK) QUICK_GAP_MS else SLOW_GAP_MS)
        }
    }

    private fun download(t: Track) {
        val url = StreamResolver.resolve(t.id)
        val part = File(dir, "${t.id}.part")
        var pos = 0L
        var total = -1L
        try {
            FileOutputStream(part).use { out ->
                while (total < 0 || pos < total) {
                    val req = Request.Builder().url(url).header("Range", "bytes=$pos-${pos + CHUNK - 1}").build()
                    Http.youtube.newCall(req).execute().use { r ->
                        if (r.code != 200 && r.code != 206) throw IOException("HTTP ${r.code}")
                        val n = r.body.byteStream().copyTo(out)
                        total = if (r.code == 206) r.header("Content-Range")?.substringAfterLast('/')?.toLongOrNull() ?: (pos + n) else n
                        pos += n
                        if (n == 0L) total = pos
                    }
                }
            }
            if (!window.any { it.id == t.id }) { part.delete(); return } // saiu da fila enquanto baixava
            part.renameTo(File(dir, "${t.id}.audio"))
        } finally {
            part.delete()
        }
        t.artworkUrl?.let { art ->
            val loader = SingletonImageLoader.get(app)
            listOf(120, 226, 544, 1200).forEach { px ->
                runCatching { kotlinx.coroutines.runBlocking { loader.execute(ImageRequest.Builder(app).data(br.com.audial.ui.sizedArtwork(art, px)).build()) } }
            }
        }
        runCatching {
            val l = kotlinx.coroutines.runBlocking { LrcLib.lyrics(t) } ?: return@runCatching
            val body = if (l.isSynced) "synced\n" + l.lines.joinToString("\n") { "${it.atMs}\t${it.text}" } else "plain\n" + l.text
            File(dir, "${t.id}.lrc").writeText((l.source ?: "") + "\n" + body)
        }
    }

    // ---- apagar ----

    private fun files(): List<File> = if (::dir.isInitialized) dir.listFiles()?.filter { it.name.endsWith(".audio") }.orEmpty() else emptyList()

    /** Apaga o que não está mais entre as próximas (a que toca nunca). Com a fila vazia (app reabrindo), espera. */
    private fun prune() {
        expire()
        if (window.isEmpty()) return
        val keep = target().map { it.id }.toSet() + listOfNotNull(playingId)
        dir.listFiles()?.forEach { f ->
            val id = f.name.substringBeforeLast('.')
            if ((f.name.endsWith(".audio") || f.name.endsWith(".lrc")) && id !in keep) f.delete()
        }
    }

    private fun expire() {
        val old = System.currentTimeMillis() - EXPIRE_MS
        dir.listFiles()?.forEach { if (it.lastModified() < old) it.delete() }
    }

    private fun clearAll(keep: String?) {
        if (!::dir.isInitialized) return
        dir.listFiles()?.forEach { f ->
            val id = f.name.substringBeforeLast('.')
            // desligar apaga a fila salva também; a chegada da viagem guarda a fila e a música que toca
            val drop = if (f.name == "fila.json") keep == null && !enabled else keep == null || id != keep
            if (drop) f.delete()
        }
        updateStatus()
    }

    private fun updateStatus() {
        if (!::app.isInitialized) return
        if (!enabled || _online.value) { _status.value = null; return }
        val ready = window.filter { has(it.id) }
        _status.value = if (ready.isEmpty()) app.getString(R.string.road_offline_none)
        else {
            val min = (ready.sumOf { it.durationSec ?: 210 } / 60).coerceAtLeast(1)
            app.getString(R.string.road_offline_left, min)
        }
    }
}
