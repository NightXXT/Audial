package br.com.audial.playback

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.SharedPreferences
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import br.com.audial.Log
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/**
 * A música continua sozinha entre o PC e o celular:
 * - o celular controlava o PC e o PC parou (fechou o Audial, desligou) ou o celular saiu do Wi-Fi de casa: a fila do
 *   PC vem para o celular no mesmo segundo. Com fone, caixa ou carro conectado ela já toca; no alto-falante, uma
 *   notificação pergunta (ninguém quer música saindo do bolso);
 * - ficou esperando e entrou no carro (ou ligou o fone): começa a tocar sozinha;
 * - o celular tocava fora e chegou em casa com o PC ligado: a notificação oferece "Continuar no PC".
 *
 * Tudo isso só acontece com o app vivo (o Android pode fechar um app parado há muito tempo).
 */
object Handoff {
    private const val CHANNEL = "continuar"
    private const val NOTE_HERE = 7101
    private const val NOTE_PC = 7102
    private const val WHY_CLOSED = "O PC parou de tocar"
    const val EXTRA_HERE = "audial.continuar_aqui"
    private const val ACTION_PC = "br.com.audial.CONTINUAR_NO_PC"

    /** Por quanto tempo a fila que veio do PC espera o carro ou o fone. */
    private const val WAIT_MS = 3 * 60 * 60 * 1000L

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private lateinit var app: Context
    private lateinit var prefs: SharedPreferences
    private lateinit var net: ConnectivityManager

    /** Quando a fila do PC foi posta no celular sem tocar (0: nada esperando). */
    @Volatile private var waitingSince = 0L

    fun init(context: Context) {
        app = context.applicationContext
        prefs = app.getSharedPreferences("continuar", Context.MODE_PRIVATE)
        net = app.getSystemService(ConnectivityManager::class.java)
        app.getSystemService(NotificationManager::class.java).createNotificationChannel(
            NotificationChannel(CHANNEL, "Continuar entre o PC e o celular", NotificationManager.IMPORTANCE_HIGH).apply {
                description = "Avisa quando a música pode passar do PC para o celular ou do celular para o PC"
            },
        )
        runCatching {
            net.registerNetworkCallback(
                NetworkRequest.Builder().addTransportType(NetworkCapabilities.TRANSPORT_WIFI).build(),
                object : ConnectivityManager.NetworkCallback() {
                    override fun onAvailable(network: Network) { scope.launch { delay(4_000); arrived() } }
                    override fun onLost(network: Network) {
                        if (onWifi()) return
                        prefs.edit().putLong("saiu", System.currentTimeMillis()).apply()
                        PcRemote.networkLost()
                    }
                },
            )
        }.onFailure { Log.write("Continuar: sem aviso de Wi-Fi (${it.javaClass.simpleName})") }
        // conectou o carro ou o fone com a fila do PC esperando: toca
        scope.launch {
            OutputDevices.current.collect { out ->
                val since = waitingSince
                if (since == 0L || out.kind == OutputDevices.Kind.Phone || out.kind == OutputDevices.Kind.Hdmi) return@collect
                waitingSince = 0
                if (System.currentTimeMillis() - since > WAIT_MS || !enabled()) { PlayerConnection.keepAlive = false; return@collect }
                Log.write("Continuar: ${out.name} conectou, tocando a fila do PC")
                cancel(NOTE_HERE)
                PlayerConnection.resumeHere(app)
                if (!startedPlaying()) {
                    // o Android não deixa app em segundo plano pegar o som: pergunta (o botão do carro também toca)
                    waitingSince = System.currentTimeMillis()
                    PlayerConnection.keepAlive = true
                    val title = PlayerConnection.state.value.track?.title
                    notify(NOTE_HERE, "${out.name} conectou", "Toque para continuar${title?.let { " “$it”" }.orEmpty()} de onde parou")
                }
            }
        }
    }

    fun enabled() = Settings.handoff

    private fun onWifi(): Boolean =
        runCatching { net.getNetworkCapabilities(net.activeNetwork)?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true }.getOrDefault(false)

    // ---- o PC sumiu ----

    /** Chamado pelo [PcRemote] quando a conexão com o PC acaba sem a pessoa pedir. */
    fun pcGone(was: PlayerUi, wasPlaying: Boolean, closedByPc: Boolean) {
        val at = System.currentTimeMillis()
        scope.launch {
            when {
                // o PC estava parado: não há música para continuar, só tenta voltar
                !wasPlaying || !enabled() -> PcRemote.reconnect()
                closedByPc -> takeOver(was, at, WHY_CLOSED)
                !onWifi() -> takeOver(was, at, "Você saiu de casa")
                // caiu com o Wi-Fi ainda aí: pode ser só um soluço da rede. Tenta voltar; se o PC não responder, assume
                else -> PcRemote.reconnect { scope.launch { takeOver(was, at, "O PC parou de responder") } }
            }
        }
    }

    private suspend fun takeOver(was: PlayerUi, at: Long, why: String) {
        // músicas do PC (arquivos locais) não existem no celular
        val tracks = was.queue.map { it.track }.ifEmpty { listOfNotNull(was.track) }.filterNot { it.id.startsWith("local:") }
        if (tracks.isEmpty()) return
        PcRemote.forgetLast()
        val walked = System.currentTimeMillis() - at
        val start = if (tracks.first().id == was.track?.id) was.positionMs + walked else 0
        val out = OutputDevices.current.value
        val playNow = out.kind != OutputDevices.Kind.Phone && out.kind != OutputDevices.Kind.Hdmi
        Log.write("Continuar: $why; ${tracks.size} músicas para o celular em ${start / 1000} s (${if (playNow) "tocando em ${out.name}" else "esperando"})")
        PlayerConnection.loadHere(app, tracks, start, playNow, "continuando do PC")
        // saiu de casa e o PC pausa sozinho nesse caso (opção do PC): a notificação conta
        val pcPaused = why != WHY_CLOSED && PcRemote.pcPausesOnLeave
        val title = was.track?.title ?: tracks.first().title
        if (playNow && startedPlaying()) {
            notify(NOTE_HERE, why, "“$title” continua no celular${if (pcPaused) ". O PC foi pausado." else ""}")
            return
        }
        // no alto-falante, ou o Android não deixou tocar com o app em segundo plano: pergunta
        waitingSince = System.currentTimeMillis()
        PlayerConnection.keepAlive = true
        notify(NOTE_HERE, why, "${if (pcPaused) "O PC foi pausado. " else ""}Toque para continuar “$title” no celular, de onde parou")
    }

    /** Começou a tocar mesmo? (o Android ignora o pedido de som de app em segundo plano sem avisar) */
    private suspend fun startedPlaying(): Boolean {
        repeat(8) { delay(500); if (PlayerConnection.playingHere(app)) return true }
        Log.write("Continuar: o Android não deixou tocar em segundo plano")
        return false
    }

    /** A pessoa tocou na notificação "continuar no celular" (o app abre: com ele na tela o som é liberado). */
    fun continueHere() {
        waitingSince = 0
        cancel(NOTE_HERE)
        // um instante para a tela abrir: antes disso o Android ainda vê o app em segundo plano
        scope.launch { delay(400); PlayerConnection.resumeHere(app) }
    }

    // ---- chegou em casa ----

    private suspend fun arrived() {
        val left = prefs.getLong("saiu", 0)
        if (left == 0L) return
        prefs.edit().remove("saiu").apply()
        // menos de 1 min fora é só o Wi-Fi piscando, não uma chegada
        if (System.currentTimeMillis() - left < 60_000 || !enabled() || PcRemote.isActive) return
        val home = PcRemote.homePc() ?: return
        if (!PlayerConnection.playingHere(app)) return
        val pc = PcRemote.probe(home) ?: return
        val title = PlayerConnection.state.value.track?.title
        Log.write("Continuar: chegou em casa, ${pc.name} ligado")
        ConnectionFlash.ask()
        notify(
            NOTE_PC, "Chegou em casa",
            if (title != null) "Continuar “$title” no PC (${pc.name})?" else "Continuar a música no PC (${pc.name})?",
            "Continuar no PC",
            Intent(ACTION_PC).putExtra("name", pc.name).putExtra("host", pc.host).putExtra("port", pc.port),
        )
    }

    internal fun continueOnPc(pc: PcRemote.Pc) {
        cancel(NOTE_PC)
        scope.launch {
            PlayerConnection.ensure(app)
            PlayerConnection.moveToPc(pc, null)?.let { Log.write("Continuar: não passou para o PC ($it)") }
        }
    }

    // ---- notificação ----

    /** "Continuar aqui": abre o app (só com ele na tela o Android libera o som) e toca. */
    private fun notify(id: Int, title: String, text: String) = notify(
        id, title, text, "Continuar aqui",
        PendingIntent.getActivity(
            app, id,
            Intent(app, br.com.audial.MainActivity::class.java).putExtra(EXTRA_HERE, true)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        ),
    )

    private fun notify(id: Int, title: String, text: String, action: String, intent: Intent) = notify(
        id, title, text, action,
        PendingIntent.getBroadcast(app, id, intent.setClass(app, HandoffReceiver::class.java), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT),
    )

    private fun notify(id: Int, title: String, text: String, action: String, tap: PendingIntent) {
        val nm = NotificationManagerCompat.from(app)
        if (!nm.areNotificationsEnabled()) return
        val note = NotificationCompat.Builder(app, CHANNEL)
            .setSmallIcon(br.com.audial.R.drawable.ic_notification)
            .setContentTitle(title)
            .setContentText(text)
            .setStyle(NotificationCompat.BigTextStyle().bigText(text))
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setCategory(NotificationCompat.CATEGORY_RECOMMENDATION)
            .setContentIntent(tap)
            .addAction(0, action, tap)
            .setAutoCancel(true)
            .setTimeoutAfter(WAIT_MS)
            .build()
        runCatching { nm.notify(id, note) }
    }

    private fun cancel(id: Int) = NotificationManagerCompat.from(app).cancel(id)

    /** Só para teste (build de depuração): finge que o celular saiu do Wi-Fi há [minutes] minutos. */
    fun pretendLeft(minutes: Int) { prefs.edit().putLong("saiu", System.currentTimeMillis() - minutes * 60_000L).apply() }

    /** Só para teste (build de depuração): finge que o Wi-Fi acabou de voltar. */
    fun pretendArrived() { scope.launch { arrived() } }
}

/** Os toques nas notificações do [Handoff]. */
class HandoffReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        when (intent.action) {
            "br.com.audial.CONTINUAR_NO_PC" -> {
                val name = intent.getStringExtra("name") ?: return
                val host = intent.getStringExtra("host") ?: return
                Handoff.continueOnPc(PcRemote.Pc(name, host, intent.getIntExtra("port", 47960)))
            }
        }
    }
}
