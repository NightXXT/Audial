package br.com.audial.playback

import android.content.Context
import android.content.Intent
import android.media.AudioAttributes
import android.media.AudioDeviceCallback
import android.media.AudioDeviceInfo
import android.media.AudioManager
import android.os.Build
import android.os.Handler
import android.os.Looper
import br.com.audial.Log
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

/**
 * Onde o som está saindo agora: fone ou caixa Bluetooth (inclusive o som do carro), fone com fio, USB, HDMI ou o
 * alto-falante do celular. O nome é o que o próprio aparelho anuncia ("JBL Tune 510BT", "MEU CARRO").
 */
object OutputDevices {
    enum class Kind { Phone, Bluetooth, Car, Wired, Usb, Hdmi, Other }

    data class Output(val name: String, val kind: Kind)

    private val _current = MutableStateFlow(Output("Este celular", Kind.Phone))
    val current: StateFlow<Output> = _current

    private lateinit var audio: AudioManager

    fun init(context: Context) {
        audio = context.getSystemService(Context.AUDIO_SERVICE) as AudioManager
        refresh()
        // conectou ou desconectou fone, caixa, carro: atualiza na hora
        audio.registerAudioDeviceCallback(object : AudioDeviceCallback() {
            override fun onAudioDevicesAdded(added: Array<out AudioDeviceInfo>) = refresh()
            override fun onAudioDevicesRemoved(removed: Array<out AudioDeviceInfo>) = refresh()
        }, Handler(Looper.getMainLooper()))
    }

    fun refresh() {
        val before = _current.value
        val now = mediaDevice()?.let(::describe) ?: Output("Este celular", Kind.Phone)
        _current.value = now
        if (now != before) Log.write("Som: saindo em ${describeNow()}")
        // conectou um fone, uma caixa ou o carro: o vidro pisca verde
        if (now != before && now.kind != Kind.Phone) ConnectionFlash.ok()
    }

    /** O aparelho que o Android usa para música agora (Android 13+ diz exatamente; antes, o de maior prioridade). */
    private fun mediaDevice(): AudioDeviceInfo? {
        if (Build.VERSION.SDK_INT >= 33) {
            val attrs = AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build()
            audio.getAudioDevicesForAttributes(attrs).firstOrNull()?.let { return it }
        }
        val outputs = audio.getDevices(AudioManager.GET_DEVICES_OUTPUTS)
        val order = listOf(
            AudioDeviceInfo.TYPE_BLUETOOTH_A2DP, AudioDeviceInfo.TYPE_BLE_HEADSET, AudioDeviceInfo.TYPE_BLE_SPEAKER,
            AudioDeviceInfo.TYPE_USB_HEADSET, AudioDeviceInfo.TYPE_WIRED_HEADPHONES, AudioDeviceInfo.TYPE_WIRED_HEADSET,
            AudioDeviceInfo.TYPE_USB_DEVICE, AudioDeviceInfo.TYPE_HDMI, AudioDeviceInfo.TYPE_BUILTIN_SPEAKER,
        )
        return order.firstNotNullOfOrNull { t -> outputs.firstOrNull { it.type == t } }
    }

    private fun describe(d: AudioDeviceInfo): Output {
        val product = d.productName?.toString()?.trim().orEmpty()
        val model = Build.MODEL.orEmpty()
        return when (d.type) {
            AudioDeviceInfo.TYPE_BUILTIN_SPEAKER, AudioDeviceInfo.TYPE_BUILTIN_EARPIECE -> Output("Este celular", Kind.Phone)
            AudioDeviceInfo.TYPE_BLUETOOTH_A2DP, AudioDeviceInfo.TYPE_BLE_HEADSET, AudioDeviceInfo.TYPE_BLE_SPEAKER,
            AudioDeviceInfo.TYPE_BLE_BROADCAST, AudioDeviceInfo.TYPE_BLUETOOTH_SCO -> {
                val name = product.takeIf { it.isNotBlank() && it != model } ?: "Bluetooth"
                Output(name, if (looksLikeCar(name)) Kind.Car else Kind.Bluetooth)
            }
            AudioDeviceInfo.TYPE_WIRED_HEADPHONES, AudioDeviceInfo.TYPE_WIRED_HEADSET -> Output("Fone com fio", Kind.Wired)
            AudioDeviceInfo.TYPE_USB_HEADSET, AudioDeviceInfo.TYPE_USB_DEVICE, AudioDeviceInfo.TYPE_USB_ACCESSORY ->
                Output(product.takeIf { it.isNotBlank() && it != model } ?: "Fone USB", Kind.Usb)
            AudioDeviceInfo.TYPE_HDMI, AudioDeviceInfo.TYPE_HDMI_ARC, AudioDeviceInfo.TYPE_HDMI_EARC -> Output(product.ifBlank { "TV (HDMI)" }, Kind.Hdmi)
            else -> Output(product.ifBlank { "Saída de áudio" }, Kind.Other)
        }
    }

    /** Para o log: "JBL Go 3 (Bluetooth), volume 7/15". Volume 0 na caixa é o silêncio mais comum. */
    fun describeNow(): String = runCatching {
        val type = when (val t = mediaDevice()?.type) {
            null -> "sem saída"
            AudioDeviceInfo.TYPE_BLUETOOTH_A2DP -> "Bluetooth"
            AudioDeviceInfo.TYPE_BLE_HEADSET, AudioDeviceInfo.TYPE_BLE_SPEAKER, AudioDeviceInfo.TYPE_BLE_BROADCAST -> "Bluetooth LE"
            AudioDeviceInfo.TYPE_BLUETOOTH_SCO -> "Bluetooth só de chamada"
            AudioDeviceInfo.TYPE_BUILTIN_SPEAKER -> "alto-falante"
            else -> "tipo $t"
        }
        "${current.value.name} ($type), volume ${audio.getStreamVolume(AudioManager.STREAM_MUSIC)}/${audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC)}"
    }.getOrDefault(current.value.name)

    /** A saída não aceitou o som: o que dizer à pessoa (a música continua sozinha quando a saída volta). */
    fun problemText(): String {
        val out = current.value
        return when (out.kind) {
            Kind.Phone -> "O celular não abriu a saída de som. Feche os outros apps de som e toque em play."
            Kind.Bluetooth, Kind.Car -> "${out.name} não respondeu. Desligue e ligue o Bluetooth do celular: a música continua daqui."
            else -> "${out.name} não respondeu. Desconecte e conecte de novo: a música continua daqui."
        }
    }

    /**
     * O som do carro anuncia o nome da central ou da marca. Não tem como o Android dizer "é carro", então é pelo nome
     * (e pela categoria do Bluetooth, quando o app tem permissão para ler).
     */
    private val carNames = Regex(
        "(?i)\\b(car|carro|auto|sync|uconnect|mylink|multimidia|multim[ií]dia|central|android auto|carplay|pioneer|kenwood|" +
            "jvc|sony xav|alpine|positron|multilaser|h-?tech|volkswagen|vw|fiat|chevrolet|gm|ford|toyota|honda|hyundai|" +
            "renault|nissan|jeep|peugeot|citro[eë]n|kia|mitsubishi|byd|bmw|audi|mercedes|volvo|onix|hb20|polo|t-cross|compass|corolla|civic)\\b",
    )

    private fun looksLikeCar(name: String) = carNames.containsMatchIn(name)

    /**
     * Abre a escolha de saída do próprio Android (Android 14+ é a do sistema; antes, o painel de mídia ou as
     * configurações de Bluetooth). Retorna false se nada abriu.
     */
    fun openSystemPicker(context: Context): Boolean {
        if (Build.VERSION.SDK_INT >= 34) {
            if (runCatching { android.media.MediaRouter2.getInstance(context).showSystemOutputSwitcher() }.getOrDefault(false)) return true
        }
        val tries = listOf(
            Intent("android.settings.panel.action.MEDIA_OUTPUT").putExtra("com.android.settings.panel.extra.PACKAGE_NAME", context.packageName),
            Intent(android.provider.Settings.ACTION_BLUETOOTH_SETTINGS),
        )
        for (intent in tries) {
            if (runCatching { context.startActivity(intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }.isSuccess) return true
        }
        return false
    }
}
