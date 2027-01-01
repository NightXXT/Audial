package br.com.audial.update

import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInfo
import android.content.pm.PackageInstaller
import android.content.pm.PackageManager
import android.net.ConnectivityManager
import android.net.Uri
import android.os.Build
import br.com.audial.BuildConfig
import br.com.audial.Log
import br.com.audial.data.get
import br.com.audial.data.items
import br.com.audial.data.str
import br.com.audial.net.Http
import br.com.audial.playback.Settings
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import okhttp3.Request
import java.io.File
import java.io.IOException
import java.security.MessageDigest

/**
 * Atualização do Audial para Android pelos lançamentos do GitHub (a pré-release fixa "android" do repositório).
 *
 * Um APK só é instalado quando: o endereço é deste repositório, o SHA-256 bate com o que o GitHub publica para o
 * arquivo, ele é do mesmo app (br.com.audial), tem versão maior que a instalada e foi assinado com a mesma chave
 * do app que está rodando. O Android ainda confere a assinatura de novo na instalação e pede a confirmação da pessoa.
 */
object Updater {
    private const val RELEASE = "https://api.github.com/repos/NightXXT/Audial/releases/tags/android"
    private const val DOWNLOAD_PREFIX = "https://github.com/NightXXT/Audial/releases/download/"
    private const val ASSET = "Audial.apk"
    private const val CHECK_EVERY_MS = 6 * 60 * 60 * 1000L
    private const val MAX_BYTES = 200L * 1024 * 1024

    data class Update(val version: String, val notes: String, val url: String, val sha256: String, val size: Long)

    sealed interface State {
        data object Idle : State
        data object Checking : State
        data object UpToDate : State
        data class Downloading(val update: Update, val progress: Float) : State
        data class Ready(val update: Update, val file: File) : State
        data class Failed(val message: String) : State
    }

    private val _state = MutableStateFlow<State>(State.Idle)
    val state: StateFlow<State> = _state

    /** Só para testar o fluxo num build de depuração ("finge" ser uma versão antiga). */
    @Volatile
    var pretendVersion: String? = null

    private val currentVersion: String get() = pretendVersion ?: BuildConfig.VERSION_NAME

    /**
     * Na abertura do app: se a atualização automática está ligada e já passaram 6 h desde a última olhada, procura;
     * achando, baixa (com economia de dados ligada, só no Wi-Fi) e deixa pronta para instalar.
     */
    suspend fun autoCheck(context: Context) {
        cleanOld(context)
        if (restoreReady(context)) return
        if (!Settings.autoUpdate) return
        val now = System.currentTimeMillis()
        if (now - Settings.lastUpdateCheck < CHECK_EVERY_MS && pretendVersion == null) return
        Settings.lastUpdateCheck = now
        val update = runCatching { check() }.onFailure { Log.write("Atualização: não deu para procurar (${it.message})") }.getOrNull() ?: return
        if (Settings.dataSaver && isMetered(context)) {
            _state.value = State.Failed("Versão ${update.version} disponível: baixe no Wi-Fi ou em Configurações")
            return
        }
        download(context, update)
    }

    /**
     * Uma versão já baixada e conferida volta a ficar pronta quando o app reabre (liberar "instalar apps" pode
     * reiniciar o app; sem isto o aviso sumia até a próxima procura, 6 h depois).
     */
    private suspend fun restoreReady(context: Context): Boolean = withContext(Dispatchers.IO) {
        if (_state.value is State.Ready) return@withContext true
        val apk = File(context.cacheDir, "atualizacao").listFiles()
            ?.mapNotNull { f -> Regex("Audial-(\\d+\\.\\d+\\.\\d+)\\.apk").matchEntire(f.name)?.let { it.groupValues[1] to f } }
            ?.filter { compare(it.first, currentVersion) > 0 }
            ?.maxByOrNull { it.first.split('.').fold(0L) { acc, p -> acc * 1000 + (p.toLongOrNull() ?: 0) } }
            ?: return@withContext false
        runCatching { verifyApk(context, apk.second) }.onFailure { apk.second.delete(); return@withContext false }
        _state.value = State.Ready(Update(apk.first, "", "", "", apk.second.length()), apk.second)
        Log.write("Atualização: ${apk.first} já baixada, pronta para instalar")
        true
    }

    /** O app pediu para liberar "instalar apps": ao voltar, a instalação segue sozinha. */
    @Volatile
    var resumeAfterPermission = false

    /** A tela de confirmação do Android, para a Activity abrir (abrir de um receiver pode ser bloqueado). */
    val confirm = MutableStateFlow<Intent?>(null)

    /** Chamado no onResume da tela: se a pessoa acabou de liberar a instalação, instala. */
    fun onResume(context: Context) {
        if (resumeAfterPermission && context.packageManager.canRequestPackageInstalls()) {
            resumeAfterPermission = false
            Log.write("Atualização: permissão liberada, instalando")
            install(context)
        }
    }

    /** Procurar agora (botão das Configurações). */
    suspend fun checkNow(context: Context) {
        Settings.lastUpdateCheck = System.currentTimeMillis()
        val update = try {
            check()
        } catch (e: Exception) {
            _state.value = State.Failed("Não deu para procurar: confira a internet")
            Log.write("Atualização: ${e.javaClass.simpleName} ${e.message}")
            return
        } ?: return
        download(context, update)
    }

    /** A versão nova, ou null quando a instalada já é a mais recente. */
    private suspend fun check(): Update? = withContext(Dispatchers.IO) {
        _state.value = State.Checking
        val request = Request.Builder().url(RELEASE)
            .header("Accept", "application/vnd.github+json")
            .header("User-Agent", "Audial")
            .build()
        val root: JsonElement = Http.client.newCall(request).execute().use { response ->
            if (response.code == 404) { _state.value = State.UpToDate; return@withContext null }
            if (!response.isSuccessful) throw IOException("GitHub respondeu ${response.code}")
            Json.parseToJsonElement(response.body.string())
        }
        // "Audial para Android 0.3.1 (beta)": a versão vem do nome do lançamento
        val version = Regex("(\\d+)\\.(\\d+)\\.(\\d+)").find(root["name"].str.orEmpty())?.value
        val asset = root["assets"].items.firstOrNull { it["name"].str == ASSET }
        if (version == null || asset == null || compare(version, currentVersion) <= 0) {
            Log.write("Atualização: nada novo (lançamento ${version ?: "?"}, ${if (asset == null) "sem $ASSET" else "com $ASSET"}; instalada $currentVersion)")
            _state.value = State.UpToDate
            return@withContext null
        }
        val url = asset["browser_download_url"].str
        val digest = asset["digest"].str?.removePrefix("sha256:")
        val size = (asset["size"] as? kotlinx.serialization.json.JsonPrimitive)?.content?.toLongOrNull() ?: 0L
        if (url == null || !url.startsWith(DOWNLOAD_PREFIX) || digest == null || digest.length != 64 || size > MAX_BYTES) {
            throw IOException("Lançamento sem endereço ou SHA-256 válido")
        }
        Log.write("Atualização: versão $version disponível (instalada $currentVersion)")
        Update(version, root["body"].str.orEmpty(), url, digest.lowercase(), size)
    }

    private suspend fun download(context: Context, update: Update) = withContext(Dispatchers.IO) {
        val folder = File(context.cacheDir, "atualizacao").apply { mkdirs() }
        val file = File(folder, "Audial-${update.version}.apk")
        try {
            if (!(file.exists() && sha256(file) == update.sha256)) {
                _state.value = State.Downloading(update, 0f)
                val part = File(folder, file.name + ".parte")
                Http.client.newCall(Request.Builder().url(update.url).header("User-Agent", "Audial").build()).execute().use { response ->
                    if (!response.isSuccessful) throw IOException("Download respondeu ${response.code}")
                    val body = response.body
                    val total = body.contentLength().takeIf { it > 0 } ?: update.size
                    var done = 0L
                    body.byteStream().use { input ->
                        part.outputStream().use { output ->
                            val buffer = ByteArray(64 * 1024)
                            while (true) {
                                val n = input.read(buffer)
                                if (n < 0) break
                                done += n
                                if (done > MAX_BYTES) throw IOException("Arquivo grande demais")
                                output.write(buffer, 0, n)
                                if (total > 0) _state.value = State.Downloading(update, (done.toFloat() / total).coerceIn(0f, 1f))
                            }
                        }
                    }
                }
                if (sha256(part) != update.sha256) {
                    part.delete()
                    throw IOException("O arquivo baixado não bate com o SHA-256 publicado")
                }
                part.renameTo(file)
            }
            verifyApk(context, file)
            _state.value = State.Ready(update, file)
            Log.write("Atualização: ${update.version} baixada e conferida")
        } catch (e: Exception) {
            file.delete()
            val network = e is java.net.UnknownHostException || e is java.net.SocketException || e is java.io.InterruptedIOException || e is javax.net.ssl.SSLException || e is java.io.EOFException
            _state.value = State.Failed(if (network) "A internet caiu no meio do download. Tente de novo." else "A atualização não passou na conferência")
            Log.write("Atualização ${if (network) "interrompida" else "recusada"}: ${e.javaClass.simpleName} ${e.message}")
        }
    }

    /** Mesmo app, versão maior e a mesma chave de assinatura do app que está rodando. */
    private fun verifyApk(context: Context, file: File) {
        val pm = context.packageManager
        val flags = PackageManager.GET_SIGNING_CERTIFICATES
        val apk: PackageInfo = pm.getPackageArchiveInfo(file.path, flags) ?: throw IOException("APK ilegível")
        val mine: PackageInfo = pm.getPackageInfo(context.packageName, flags)
        if (apk.packageName != context.packageName) throw IOException("APK de outro app (${apk.packageName})")
        if (apk.longVersionCode <= mine.longVersionCode && pretendVersion == null) throw IOException("APK não é mais novo")
        val theirs = signers(apk)
        val ours = signers(mine)
        if (theirs.isEmpty() || theirs != ours) throw IOException("APK assinado com outra chave")
    }

    private fun signers(info: PackageInfo): Set<String> {
        val signing = info.signingInfo ?: return emptySet()
        val certs = if (signing.hasMultipleSigners()) signing.apkContentsSigners else signing.signingCertificateHistory
        return certs.orEmpty().map { hex(MessageDigest.getInstance("SHA-256").digest(it.toByteArray())) }.toSet()
    }

    /**
     * Instala o APK conferido. Na primeira vez o Android pede para liberar "instalar apps desconhecidos" para o
     * Audial; depois mostra a confirmação de atualização. Retorna false quando mandou para a tela de liberar.
     */
    fun install(context: Context): Boolean {
        val ready = _state.value as? State.Ready ?: return true
        val pm = context.packageManager
        if (!pm.canRequestPackageInstalls()) {
            resumeAfterPermission = true
            Log.write("Atualização: pedindo para liberar instalar apps")
            context.startActivity(
                Intent(android.provider.Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${context.packageName}"))
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK),
            )
            return false
        }
        val installer = pm.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply {
            setAppPackageName(context.packageName)
            if (Build.VERSION.SDK_INT >= 31) setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED)
        }
        val id = installer.createSession(params)
        installer.openSession(id).use { session ->
            ready.file.inputStream().use { input ->
                session.openWrite("Audial.apk", 0, ready.file.length()).use { out ->
                    input.copyTo(out)
                    session.fsync(out)
                }
            }
            val callback = PendingIntent.getBroadcast(
                context, id, Intent(context, InstallResult::class.java),
                PendingIntent.FLAG_UPDATE_CURRENT or (if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0),
            )
            session.commit(callback.intentSender)
        }
        Log.write("Atualização: instalando ${ready.update.version}")
        return true
    }

    fun dismiss() {
        if (_state.value !is State.Downloading) _state.value = State.Idle
    }

    internal fun failed(message: String) { _state.value = State.Failed(message) }

    private fun cleanOld(context: Context) {
        File(context.cacheDir, "atualizacao").listFiles()?.forEach { f ->
            val v = Regex("Audial-(\\d+\\.\\d+\\.\\d+)\\.apk").find(f.name)?.groupValues?.get(1)
            if (v == null || compare(v, BuildConfig.VERSION_NAME) <= 0) f.delete()
        }
    }

    private fun isMetered(context: Context): Boolean =
        (context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager).isActiveNetworkMetered

    fun compare(a: String, b: String): Int {
        val x = a.split('.').map { it.toIntOrNull() ?: 0 }
        val y = b.split('.').map { it.toIntOrNull() ?: 0 }
        for (i in 0 until maxOf(x.size, y.size)) {
            val d = x.getOrElse(i) { 0 } - y.getOrElse(i) { 0 }
            if (d != 0) return d
        }
        return 0
    }

    private fun sha256(file: File): String {
        val md = MessageDigest.getInstance("SHA-256")
        file.inputStream().use { input ->
            val buffer = ByteArray(64 * 1024)
            while (true) { val n = input.read(buffer); if (n < 0) break; md.update(buffer, 0, n) }
        }
        return hex(md.digest())
    }

    private fun hex(bytes: ByteArray) = bytes.joinToString("") { "%02x".format(it) }
}

/** Resposta do instalador do Android: pede a confirmação da pessoa ou avisa da falha. */
class InstallResult : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        when (val status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)) {
            PackageInstaller.STATUS_PENDING_USER_ACTION -> {
                @Suppress("DEPRECATION")
                val confirm = (if (Build.VERSION.SDK_INT >= 33) intent.getParcelableExtra(Intent.EXTRA_INTENT, Intent::class.java) else intent.getParcelableExtra(Intent.EXTRA_INTENT))
                Log.write("Atualização: o Android pediu confirmação")
                // quem abre é a tela do app (MainActivity), que está na frente; daqui o Android pode bloquear
                Updater.confirm.value = confirm
            }
            PackageInstaller.STATUS_SUCCESS -> Log.write("Atualização instalada")
            else -> {
                val message = intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE)
                Log.write("Atualização não instalada ($status): $message")
                if (status != PackageInstaller.STATUS_FAILURE_ABORTED) Updater.failed("A instalação não foi concluída")
            }
        }
    }
}
