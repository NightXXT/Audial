package br.com.audial.playback

import android.content.Context
import android.content.SharedPreferences
import android.os.Build
import android.util.Base64
import androidx.media3.common.Player
import br.com.audial.Log
import br.com.audial.data.Track
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put
import java.io.BufferedReader
import java.io.BufferedWriter
import java.io.IOException
import java.io.InputStreamReader
import java.io.OutputStreamWriter
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.net.SocketTimeoutException
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

/**
 * Controle do Audial do PC pela rede de casa (o lado do celular do PhoneRemote do Windows).
 *
 * Acha os PCs mandando "AUDIAL?" em broadcast (UDP 47961); pareia uma vez com o código de 6 números que o PC mostra
 * em Dispositivos e guarda o segredo que ele devolve. Nas próximas vezes o segredo não passa pela rede: o PC manda
 * um desafio e o celular responde com HMAC-SHA256. Conectado, o estado do PC vira o [ui] (a mesma forma da tela do
 * player), e os comandos vão como uma linha de JSON por vez (TCP 47960).
 */
object PcRemote {
    private const val DISCOVERY_PORT = 47961

    data class Pc(val name: String, val host: String, val port: Int)

    private data class Paired(val id: String, val secret: String)

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private lateinit var prefs: SharedPreferences

    private val _found = MutableStateFlow<List<Pc>>(emptyList())
    val found: StateFlow<List<Pc>> = _found

    private val _searching = MutableStateFlow(false)
    val searching: StateFlow<Boolean> = _searching

    /** O PC que está sendo controlado agora (null: o som é do celular). */
    private val _active = MutableStateFlow<Pc?>(null)
    val active: StateFlow<Pc?> = _active

    private val _ui = MutableStateFlow(PlayerUi())
    val ui: StateFlow<PlayerUi> = _ui

    /** Índice de cada linha da fila mostrada na fila de verdade do PC (a lista começa na atual). */
    @Volatile
    private var queueIndexes: List<Int> = emptyList()

    private var socket: Socket? = null
    private var writer: BufferedWriter? = null
    private var reader: Job? = null

    val isActive: Boolean get() = _active.value != null

    fun init(context: Context) {
        prefs = context.getSharedPreferences("pc_remoto", Context.MODE_PRIVATE)
    }

    fun isPaired(pc: Pc): Boolean = paired(pc.name) != null

    private fun paired(name: String): Paired? {
        val raw = prefs.getString("pc:$name", null) ?: return null
        val (id, secret) = raw.split('|').takeIf { it.size == 2 } ?: return null
        return Paired(id, secret)
    }

    fun forget(pc: Pc) {
        prefs.edit().remove("pc:${pc.name}").apply()
        if (_active.value?.name == pc.name) disconnect()
    }

    /** Só para teste (build de depuração): o emulador não recebe o broadcast da rede de casa. */
    fun addManual(pc: Pc) { _found.value = (_found.value.filter { it.name != pc.name } + pc) }

    /** Procura PCs com o Audial ligado na mesma rede (1,5 s). */
    fun discover() {
        if (_searching.value) return
        _searching.value = true
        scope.launch {
            val list = mutableMapOf<String, Pc>()
            runCatching {
                DatagramSocket().use { udp ->
                    udp.broadcast = true
                    udp.soTimeout = 400
                    val ask = "AUDIAL?".toByteArray()
                    val until = System.currentTimeMillis() + 1_500
                    var sent = 0L
                    val buffer = ByteArray(1024)
                    while (System.currentTimeMillis() < until) {
                        if (System.currentTimeMillis() - sent > 500) {
                            udp.send(DatagramPacket(ask, ask.size, InetAddress.getByName("255.255.255.255"), DISCOVERY_PORT))
                            sent = System.currentTimeMillis()
                        }
                        val packet = DatagramPacket(buffer, buffer.size)
                        try {
                            udp.receive(packet)
                        } catch (_: SocketTimeoutException) {
                            continue
                        }
                        val json = runCatching { Json.parseToJsonElement(String(packet.data, 0, packet.length)).jsonObject }.getOrNull() ?: continue
                        if (json["t"]?.jsonPrimitive?.content != "audial") continue
                        val name = json["name"]?.jsonPrimitive?.content?.take(60) ?: continue
                        val port = json["port"]?.jsonPrimitive?.intOrNull ?: continue
                        list[name] = Pc(name, packet.address.hostAddress ?: continue, port)
                    }
                }
            }.onFailure { Log.write("PC: não deu para procurar na rede (${it.javaClass.simpleName})") }
            _found.value = (list.values + _found.value.filter { it.name !in list }).sortedBy { it.name }
            _searching.value = false
        }
    }

    /**
     * Conecta ao [pc]. Sem pareamento, [code] é o código de 6 números da tela do PC. Retorna null quando deu certo,
     * ou o motivo para mostrar.
     */
    suspend fun connect(pc: Pc, code: String?): String? = withContext(Dispatchers.IO) {
        disconnect()
        val s = Socket()
        try {
            s.connect(InetSocketAddress(pc.host, pc.port), 4_000)
            s.soTimeout = 15_000
            s.tcpNoDelay = true
            val input = BufferedReader(InputStreamReader(s.getInputStream(), Charsets.UTF_8))
            val out = BufferedWriter(OutputStreamWriter(s.getOutputStream(), Charsets.UTF_8))
            val hi = Json.parseToJsonElement(input.readLine() ?: throw IOException("o PC não respondeu")).jsonObject
            if (hi["t"]?.jsonPrimitive?.content != "hi") { s.close(); return@withContext "Isso não é um Audial" }
            val nonce = Base64.decode(hi["nonce"]!!.jsonPrimitive.content, Base64.DEFAULT)
            val saved = paired(pc.name)
            if (code == null && saved == null) { s.close(); return@withContext "Este celular ainda não está pareado com esse PC" }
            val hello = if (code != null) {
                buildJsonObject {
                    put("t", "pair"); put("code", code.orEmpty()); put("name", Build.MODEL ?: "Celular")
                }
            } else {
                saved!!
                val mac = Mac.getInstance("HmacSHA256").apply { init(SecretKeySpec(Base64.decode(saved.secret, Base64.DEFAULT), "HmacSHA256")) }
                buildJsonObject {
                    put("t", "auth"); put("id", saved.id); put("proof", Base64.encodeToString(mac.doFinal(nonce), Base64.NO_WRAP))
                }
            }
            out.write(hello.toString()); out.write("\n"); out.flush()
            val answer = Json.parseToJsonElement(input.readLine() ?: throw IOException("o PC fechou a conexão")).jsonObject
            when (answer["t"]?.jsonPrimitive?.content) {
                "paired" -> prefs.edit().putString("pc:${pc.name}", answer["id"]!!.jsonPrimitive.content + "|" + answer["secret"]!!.jsonPrimitive.content).apply()
                "ok" -> Unit
                else -> {
                    s.close()
                    return@withContext when (answer["why"]?.jsonPrimitive?.content) {
                        "code" -> "Código errado. Confira o código em Dispositivos, no PC."
                        "unknown" -> { prefs.edit().remove("pc:${pc.name}").remove("ultimo").apply(); "O PC não reconhece mais este celular: pareie de novo." }
                        else -> "O PC recusou a conexão"
                    }
                }
            }
            s.soTimeout = 0
            socket = s
            writer = out
            lastHeard = System.currentTimeMillis()
            _active.value = pc
            // lembra: ao reabrir o app (ou se a conexão cair) ele volta sozinho para este PC; "casa" fica mesmo
            // quando a pessoa sai (é o PC para o qual o celular oferece voltar ao chegar em casa)
            val where = "${pc.name}|${pc.host}|${pc.port}"
            prefs.edit().putString("ultimo", where).putString("casa", where).apply()
            Log.write("PC: conectado a ${pc.name}")
            ConnectionFlash.ok()
            reader = scope.launch { readLoop(s, input) }
            // o PC manda o estado inteiro a cada 5 s: 15 s de silêncio é Wi-Fi que sumiu sem avisar. E o celular manda
            // "ping" a cada 5 s: com "Pausar quando o celular sair de casa" ligado, o silêncio dele faz o PC pausar
            scope.launch {
                var pinged = 0L
                while (socket === s) {
                    kotlinx.coroutines.delay(1_000)
                    if (System.currentTimeMillis() - pinged >= 5_000) {
                        pinged = System.currentTimeMillis()
                        runCatching { synchronized(out) { out.write("{\"t\":\"ping\"}\n"); out.flush() } }
                    }
                    if (socket === s && System.currentTimeMillis() - lastHeard > 15_000) {
                        Log.write("PC: sem resposta há 15 s")
                        runCatching { s.close() }
                    }
                }
            }
            null
        } catch (e: Exception) {
            Log.write("PC: ${e.javaClass.simpleName} ${e.message}")
            runCatching { s.close() }
            "Não deu para conectar ao PC. Confira se os dois estão no mesmo Wi-Fi e se o controle está ligado no PC."
        }
    }

    /** A pessoa escolheu "Este celular": esquece o último PC (não reconecta mais sozinho). */
    fun leave() {
        prefs.edit().remove("ultimo").apply()
        disconnect()
    }

    private var reconnecting: Job? = null

    /**
     * Volta para o último PC escolhido (ao abrir o app ou quando a conexão cai): tenta o endereço de antes e, se o
     * PC mudou de IP, procura pelo nome na rede. Algumas tentativas, sem atrapalhar se a pessoa já escolheu outro.
     */
    fun reconnect(onGiveUp: (() -> Unit)? = null) {
        if (_active.value != null || reconnecting?.isActive == true) return
        val last = pcFrom(prefs.getString("ultimo", null)) ?: return
        if (paired(last.name) == null) return
        reconnecting = scope.launch {
            for (attempt in 1..4) {
                // não pareado (ou o PC esqueceu este celular): não insiste, espera a pessoa parear de novo
                if (_active.value != null || prefs.getString("ultimo", null) == null || paired(last.name) == null) return@launch
                if (connect(last, null) == null) { Log.write("PC: reconectado a ${last.name}"); return@launch }
                // o IP pode ter mudado: procura pelo nome
                discover()
                kotlinx.coroutines.delay(2_000)
                found.value.firstOrNull { it.name == last.name && it.host != last.host }?.let { moved ->
                    if (connect(moved, null) == null) { Log.write("PC: reconectado a ${moved.name} (${moved.host})"); return@launch }
                }
                kotlinx.coroutines.delay(attempt * 3_000L)
            }
            Log.write("PC: não deu para voltar a ${last.name}")
            ConnectionFlash.fail()
            onGiveUp?.invoke()
        }
    }

    /** O último PC, ligado e na mesma rede, esperando a pessoa dizer se quer conectar (null: nada a perguntar). */
    val offer = MutableStateFlow<Pc?>(null)

    private var offering: Job? = null

    /**
     * Ao abrir o app: em vez de voltar sozinho para o último PC (conectava toda hora, sem a pessoa querer), confere se
     * ele está ligado na rede e pergunta ([offer]). Uma conexão que cai no meio do uso ainda volta sozinha ([reconnect]).
     */
    fun offerReconnect() {
        if (_active.value != null || reconnecting?.isActive == true || offering?.isActive == true || offer.value != null) return
        val last = pcFrom(prefs.getString("ultimo", null)) ?: return
        if (paired(last.name) == null) return
        offering = scope.launch {
            val pc = probe(last) ?: return@launch
            if (_active.value == null && prefs.getString("ultimo", null) != null) {
                offer.value = pc
                ConnectionFlash.ask()
            }
        }
    }

    /** A resposta da pergunta: conecta, ou deixa de perguntar até a pessoa escolher o PC de novo em "Tocar em". */
    suspend fun answerOffer(connect: Boolean): String? {
        val pc = offer.value ?: return null
        offer.value = null
        if (!connect) { forgetLast(); return null }
        return connect(pc, null)?.also { ConnectionFlash.fail() }
    }

    private fun pcFrom(raw: String?): Pc? {
        val parts = raw?.split('|')?.takeIf { it.size == 3 } ?: return null
        return Pc(parts[0], parts[1], parts[2].toIntOrNull() ?: return null)
    }

    /** O PC de casa (o último usado, pareado), mesmo depois que o celular passou a tocar sozinho. */
    fun homePc(): Pc? = pcFrom(prefs.getString("casa", null))?.takeIf { paired(it.name) != null }

    /** Não volta sozinho para o PC ao reabrir o app (o celular assumiu a música). */
    fun forgetLast() { prefs.edit().remove("ultimo").apply() }

    /**
     * O PC está ligado e com o controle aberto? Só abre a conexão e lê o "oi" (não entra), procurando pelo nome se o
     * IP mudou. Retorna o PC com o endereço de agora.
     */
    suspend fun probe(pc: Pc): Pc? = withContext(Dispatchers.IO) {
        fun answers(p: Pc) = runCatching {
            Socket().use { s ->
                s.connect(InetSocketAddress(p.host, p.port), 2_500)
                s.soTimeout = 2_500
                val hi = BufferedReader(InputStreamReader(s.getInputStream(), Charsets.UTF_8)).readLine() ?: return@use false
                Json.parseToJsonElement(hi).jsonObject["t"]?.jsonPrimitive?.content == "hi"
            }
        }.getOrDefault(false)
        if (answers(pc)) return@withContext pc
        discover()
        kotlinx.coroutines.delay(2_000)
        found.value.firstOrNull { it.name == pc.name && it.host != pc.host }?.takeIf(::answers)
    }

    /** O Wi-Fi caiu: não espera o silêncio, fecha já (o [Handoff] decide se o celular continua a música). */
    fun networkLost() {
        if (_active.value != null) runCatching { socket?.close() }
    }

    /** Hora da última linha que o PC mandou e da última vez que ele disse que estava tocando. */
    @Volatile private var lastHeard = 0L
    @Volatile private var lastStateAt = 0L
    @Volatile private var lastPlayingAt = 0L

    /** O que o PC tocava quando a conexão caiu, com a posição andada até agora. */
    private fun snapshot(): PlayerUi {
        val ui = _ui.value
        val walked = if (ui.isPlaying) System.currentTimeMillis() - lastStateAt else 0
        return ui.copy(positionMs = (ui.positionMs + walked).coerceAtMost(ui.durationMs.takeIf { it > 0 } ?: Long.MAX_VALUE))
    }

    fun disconnect() {
        reader?.cancel()
        reader = null
        runCatching { socket?.close() }
        socket = null
        writer = null
        _active.value = null
    }

    private fun readLoop(s: Socket, input: BufferedReader) {
        // fim limpo (o PC fechou o Audial, desligou o controle ou desligou) ou a rede que caiu
        var closedByPc = false
        try {
            while (true) {
                val line = input.readLine()
                if (line == null) { closedByPc = true; break }
                lastHeard = System.currentTimeMillis()
                val json = runCatching { Json.parseToJsonElement(line).jsonObject }.getOrNull() ?: continue
                if (json["t"]?.jsonPrimitive?.content == "state") apply(json)
            }
        } catch (_: Exception) {
        }
        if (socket === s) {
            Log.write(if (closedByPc) "PC: o PC fechou a conexão" else "PC: conexão caiu")
            ConnectionFlash.fail()
            val was = snapshot()
            val wasPlaying = System.currentTimeMillis() - lastPlayingAt < 10_000
            disconnect()
            // caiu sem a pessoa pedir: o Handoff tenta voltar ou passa a música para o celular
            Handoff.pcGone(was, wasPlaying, closedByPc)
        }
    }

    private fun trackOf(e: JsonElement?): Track? {
        val o = e as? JsonObject ?: return null
        val id = o["id"]?.jsonPrimitive?.content ?: return null
        return Track(
            id = id,
            title = o["title"]?.jsonPrimitive?.content.orEmpty(),
            artist = o["artist"]?.jsonPrimitive?.content.orEmpty(),
            album = (o["album"] as? JsonPrimitive)?.takeIf { it.isString }?.content,
            durationSec = o["duration"]?.jsonPrimitive?.doubleOrNull?.toInt(),
            // sem capa do PC: a miniatura do vídeo (as músicas locais do PC não têm uma)
            artworkUrl = (o["art"] as? JsonPrimitive)?.takeIf { it.isString }?.content
                ?: id.takeUnless { it.startsWith("local:") }?.let { "https://i.ytimg.com/vi/$it/hqdefault.jpg" },
        )
    }

    private fun apply(s: JsonObject) {
        val old = _ui.value
        var queue = old.queue
        s["queue"]?.let { q ->
            val items = q.jsonArray.mapNotNull { it as? JsonObject }
            queue = items.mapNotNull { item -> trackOf(item)?.let { QueueEntry(it, item["suggested"]?.jsonPrimitive?.booleanOrNull == true) } }
            queueIndexes = items.mapNotNull { it["i"]?.jsonPrimitive?.intOrNull }
        }
        lastStateAt = System.currentTimeMillis()
        s["pauseOnLeave"]?.jsonPrimitive?.booleanOrNull?.let { pcPausesOnLeave = it }
        if (s["playing"]?.jsonPrimitive?.booleanOrNull == true) lastPlayingAt = lastStateAt
        _ui.value = PlayerUi(
            track = trackOf(s["track"]),
            isPlaying = s["playing"]?.jsonPrimitive?.booleanOrNull == true,
            isLoading = s["loading"]?.jsonPrimitive?.booleanOrNull == true,
            positionMs = ((s["position"]?.jsonPrimitive?.doubleOrNull ?: 0.0) * 1000).toLong(),
            durationMs = ((s["duration"]?.jsonPrimitive?.doubleOrNull ?: 0.0) * 1000).toLong(),
            shuffle = s["shuffle"]?.jsonPrimitive?.booleanOrNull == true,
            repeat = when (s["repeat"]?.jsonPrimitive?.content) { "one" -> Player.REPEAT_MODE_ONE; "all" -> Player.REPEAT_MODE_ALL; else -> Player.REPEAT_MODE_OFF },
            queue = queue,
            index = 0,
            source = s["source"]?.jsonPrimitive?.content?.takeIf { it.isNotBlank() }?.removePrefix("Tocando ")?.let { "no PC · $it" } ?: "no PC",
        )
        volume.value = s["volume"]?.jsonPrimitive?.doubleOrNull ?: volume.value
    }

    /** O PC pausa quando este celular sai de casa ("Pausar quando o celular sair de casa", no PC). */
    @Volatile
    var pcPausesOnLeave = false
        private set

    /** Volume do PC, 0–100. */
    val volume = MutableStateFlow(50.0)

    // ---- comandos ----

    private fun send(c: String, extra: (kotlinx.serialization.json.JsonObjectBuilder.() -> Unit)? = null) {
        val line = buildJsonObject { put("t", "cmd"); put("c", c); extra?.invoke(this) }.toString()
        scope.launch {
            val out = writer ?: return@launch
            runCatching { synchronized(out) { out.write(line); out.write("\n"); out.flush() } }
                // quem lê percebe a queda e passa a música para o celular, como quando o Wi-Fi some
                .onFailure { runCatching { socket?.close() } }
        }
    }

    private fun trackJson(t: Track) = buildJsonObject {
        put("id", t.id); put("title", t.title); put("artist", t.artist)
        t.album?.let { put("album", it) }
        t.durationSec?.let { put("duration", it) }
        t.artworkUrl?.let { put("art", it) }
    }

    fun togglePlay() = send("toggle")
    fun next() = send("next")
    fun previous() = send("previous")
    fun seekTo(ms: Long) { _ui.value = _ui.value.copy(positionMs = ms); send("seek") { put("v", ms / 1000.0) } }
    fun setVolume(v: Double) { volume.value = v; send("volume") { put("v", v) } }
    fun toggleShuffle() = send("shuffle")
    fun cycleRepeat() = send("repeat")
    fun skipTo(row: Int) { queueIndexes.getOrNull(row)?.let { i -> send("playIndex") { put("i", i) } } }
    fun removeAt(row: Int) { queueIndexes.getOrNull(row)?.let { i -> send("remove") { put("i", i) } } }
    fun play(tracks: List<Track>, index: Int) = send("play") {
        // o PC aceita 200: numa lista maior, vão as que cercam a escolhida (antes tocava sempre a de número 200)
        val from = if (tracks.size <= 200) 0 else (index - 20).coerceIn(0, tracks.size - 200)
        put("tracks", buildJsonArray { tracks.drop(from).take(200).forEach { add(trackJson(it)) } }); put("index", index - from)
    }
    fun enqueue(track: Track) = send("enqueue") { put("track", trackJson(track)) }
    fun playNext(track: Track) = send("playNext") { put("track", trackJson(track)) }
}
