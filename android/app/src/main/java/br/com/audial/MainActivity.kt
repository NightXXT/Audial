package br.com.audial

import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.launch
import android.Manifest
import android.app.SearchManager
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import android.graphics.Color
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.core.splashscreen.SplashScreen.Companion.installSplashScreen
import br.com.audial.data.YouTubeLink
import br.com.audial.playback.PlayerConnection
import br.com.audial.ui.AudialRoot
import br.com.audial.ui.AudialTheme
import br.com.audial.ui.Nav

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        installSplashScreen()
        super.onCreate(savedInstanceState)
        // o app é sempre escuro: ícones claros nas barras do sistema
        enableEdgeToEdge(SystemBarStyle.dark(Color.TRANSPARENT), SystemBarStyle.dark(Color.TRANSPARENT))
        // Android 13+: a notificação da música precisa dessa permissão
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
        }
        setContent { AudialTheme { AudialRoot() } }
        if (savedInstanceState == null) handle(intent)
        // depuração: "adb shell am start ... --es audial.fingir_versao 0.0.1" testa a atualização num build de teste
        // depuração: "--es audial.pc 10.0.2.2:47960:Nome" põe um PC na lista (o emulador não acha pela rede)
        if (BuildConfig.DEBUG) intent?.getStringExtra("audial.pc")?.split(':')?.takeIf { it.size == 3 }?.let { (h, p, n) ->
            p.toIntOrNull()?.let { br.com.audial.playback.PcRemote.addManual(br.com.audial.playback.PcRemote.Pc(n, h, it)) }
        }
        if (BuildConfig.DEBUG) intent?.getStringExtra("audial.fingir_versao")?.let { br.com.audial.update.Updater.pretendVersion = it }
        lifecycleScope.launch { br.com.audial.update.Updater.autoCheck(applicationContext) }
        // a confirmação de instalação do Android abre daqui (a tela que está na frente)
        lifecycleScope.launch {
            br.com.audial.update.Updater.confirm.collect { confirm ->
                if (confirm != null) {
                    br.com.audial.update.Updater.confirm.value = null
                    runCatching { startActivity(confirm) }.onFailure { br.com.audial.Log.write("Atualização: não abriu a confirmação (${it.javaClass.simpleName})") }
                }
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handle(intent)
    }

    /** Link do YouTube compartilhado com o app, ou "tocar … no Audial" do Assistente: vira uma busca. */
    private fun handle(intent: Intent?) {
        // depuração: "--ei audial.saiu 5" finge que saiu do Wi-Fi há 5 min e que ele acabou de voltar (chegou em casa)
        if (BuildConfig.DEBUG && intent?.hasExtra("audial.saiu") == true) {
            br.com.audial.playback.Handoff.pretendLeft(intent.getIntExtra("audial.saiu", 5))
            br.com.audial.playback.Handoff.pretendArrived()
        }
        // tocou em "Continuar aqui": a fila que veio do PC toca agora que o app está na tela
        if (intent?.getBooleanExtra(br.com.audial.playback.Handoff.EXTRA_HERE, false) == true) {
            intent.removeExtra(br.com.audial.playback.Handoff.EXTRA_HERE)
            br.com.audial.playback.Handoff.continueHere()
            return
        }
        when (intent?.action) {
            Intent.ACTION_SEND -> {
                val text = intent.getStringExtra(Intent.EXTRA_TEXT) ?: return
                val link = YouTubeLink.find(text)
                Nav.welcome = false
                Nav.searchFor(link?.let { text.split(Regex("\\s+")).first { w -> YouTubeLink.parse(w) != null } } ?: text.trim())
            }
            "android.media.action.MEDIA_PLAY_FROM_SEARCH" -> {
                intent.getStringExtra(SearchManager.QUERY)?.takeIf { it.isNotBlank() }?.let { Nav.searchFor(it) }
            }
        }
    }

    override fun onResume() {
        super.onResume()
        br.com.audial.update.Updater.onResume(this)
    }

    override fun onStart() {
        super.onStart()
        // conectar ao serviço é o que o põe em primeiro plano com a notificação quando a música toca
        PlayerConnection.connect(this)
        // estava controlando o PC: pergunta se quer voltar para ele (se ele estiver ligado na rede)
        br.com.audial.playback.PcRemote.offerReconnect()
    }

    override fun onStop() {
        PlayerConnection.disconnect()
        super.onStop()
    }
}
