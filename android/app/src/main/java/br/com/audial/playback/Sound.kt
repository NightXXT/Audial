package br.com.audial.playback

import android.content.Context
import androidx.media3.common.C
import androidx.media3.common.audio.AudioProcessor
import androidx.media3.common.audio.BaseAudioProcessor
import androidx.media3.exoplayer.DefaultRenderersFactory
import androidx.media3.exoplayer.audio.AudioSink
import androidx.media3.exoplayer.audio.DefaultAudioSink
import br.com.audial.dsp.Equalizer
import br.com.audial.dsp.Limiter
import br.com.audial.dsp.SpatialMode
import br.com.audial.dsp.Spatializer
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.roundToInt

/** Os ajustes de som: equalizador de 10 bandas e som espacial, os mesmos do Windows. */
data class SoundSettings(
    val equalizerEnabled: Boolean = false,
    val preset: String = "flat",
    val bands: List<Double> = List(10) { 0.0 },
    val spatial: String = "off",
    val intensity: Double = 60.0,
)

data class EqPreset(val id: String, val name: String, val gains: List<Double>)

object Sound {
    val bandLabels = listOf("31", "62", "125", "250", "500", "1k", "2k", "4k", "8k", "16k")

    private fun p(id: String, name: String, vararg g: Double) = EqPreset(id, name, if (g.isEmpty()) List(10) { 0.0 } else g.toList())

    val presets = listOf(
        p("flat", "Plano"),
        p("bass", "Grave forte", 6.0, 5.5, 4.5, 2.5, 0.5, 0.0, 0.0, 0.0, 0.0, 0.0),
        p("treble", "Mais agudos", 0.0, 0.0, 0.0, 0.0, 0.0, 0.5, 2.0, 3.5, 5.0, 6.0),
        p("vocal", "Vocal", -2.0, -2.0, -1.0, 1.0, 3.0, 4.0, 3.5, 2.0, 0.5, 0.0),
        p("speech", "Fala e podcast", -6.0, -4.5, -2.0, 0.5, 2.0, 3.0, 3.0, 2.0, 0.0, -2.0),
        p("night", "Volume baixo", 5.0, 4.0, 2.5, 1.0, 0.0, 0.0, 0.5, 1.5, 2.5, 3.0),
        p("acoustic", "Acústico", 2.5, 2.0, 1.5, 0.5, 1.0, 1.0, 2.0, 2.5, 2.0, 1.0),
        p("oldies", "Anos 60 e 70", -2.0, -1.0, 1.0, 2.5, 3.0, 2.5, 1.0, -0.5, -1.5, -2.5),
        p("blues", "Blues", 2.0, 2.5, 1.5, 1.0, -0.5, 0.0, 1.0, 1.5, 1.0, 0.0),
        p("classical", "Clássico", 3.0, 2.0, 1.0, 0.5, 0.0, 0.0, -1.0, -0.5, 1.5, 2.5),
        p("country", "Country", 1.0, 1.0, 0.5, 0.0, 0.5, 1.5, 2.5, 2.0, 2.0, 1.5),
        p("dance", "Dança", 5.5, 4.5, 1.5, 0.0, -0.5, 1.0, 2.0, 2.5, 2.5, 2.0),
        p("electronic", "Eletrônica", 5.0, 4.5, 2.5, 0.0, -1.5, 0.0, 1.0, 2.5, 3.5, 4.0),
        p("funk", "Funk", 7.0, 6.0, 3.0, 0.0, -1.0, 0.0, 1.5, 1.5, 2.0, 2.0),
        p("grunge", "Grunge", 3.0, 2.5, 1.0, 1.0, -1.0, -1.5, 1.5, 3.0, 2.0, 0.5),
        p("jazz", "Jazz", 2.5, 2.0, 1.0, 1.5, -1.0, -1.0, 0.0, 1.0, 2.0, 2.5),
        p("metal", "Metal", 4.0, 3.5, 1.5, -1.0, -2.5, 0.0, 2.0, 3.5, 3.0, 2.5),
        p("newage", "New Age", 2.0, 1.5, 0.5, 0.0, 0.0, 0.5, 1.0, 2.0, 3.0, 3.5),
        p("opera", "Ópera", -1.0, -0.5, 0.0, 1.0, 2.5, 3.0, 2.5, 1.5, 0.5, 0.0),
        p("pop", "Pop", -1.0, 1.0, 2.5, 3.0, 2.0, 0.0, -0.5, -0.5, 1.0, 1.5),
        p("rap", "Rap e hip-hop", 6.0, 5.0, 3.0, 1.0, -1.0, -0.5, 1.0, 0.0, 1.5, 2.5),
        p("reggae", "Reggae", 4.0, 4.0, 2.0, 0.0, -2.0, -1.0, 0.5, 1.5, 2.0, 1.0),
        p("rock", "Rock", 4.5, 3.5, 2.0, 0.0, -1.5, -1.0, 1.0, 2.5, 3.5, 4.0),
        p("sertanejo", "Sertanejo", 1.5, 1.5, 1.0, 0.5, 0.5, 1.5, 2.5, 2.5, 1.5, 1.0),
        p("swing", "Swing", 1.0, 0.5, 0.0, 1.0, 2.0, 2.0, 1.0, 0.5, 0.0, -0.5),
        p("custom", "Personalizado"),
    )

    val spatialModes = listOf(
        "off" to "Desligado",
        "wide" to "Palco amplo",
        "room" to "Sala",
        "headphones" to "3D para fone de ouvido",
        "voice-headphones" to "Voz colada (fone)",
        "voice-speakers" to "Voz colada (caixas de som)",
    )

    private lateinit var file: File
    private val _current = MutableStateFlow(SoundSettings())
    val current: StateFlow<SoundSettings> = _current

    /** Sobe a cada mudança; o processador compara na thread do áudio. */
    @Volatile
    internal var version = 0

    fun init(context: Context) {
        file = File(context.filesDir, "som.txt")
        _current.value = load()
        version++
    }

    fun set(settings: SoundSettings) {
        val clean = settings.copy(
            bands = List(10) { i -> settings.bands.getOrNull(i)?.takeIf { it.isFinite() }?.coerceIn(-12.0, 12.0) ?: 0.0 },
            intensity = settings.intensity.coerceIn(0.0, 100.0),
        )
        _current.value = clean
        version++
        runCatching {
            file.writeText(
                listOf(
                    "eq=" + if (clean.equalizerEnabled) "1" else "0",
                    "preset=" + clean.preset,
                    "bands=" + clean.bands.joinToString(";") { "%.2f".format(java.util.Locale.ROOT, it) },
                    "spatial=" + clean.spatial,
                    "intensity=" + "%.2f".format(java.util.Locale.ROOT, clean.intensity),
                ).joinToString("\n"),
            )
        }
    }

    fun update(change: (SoundSettings) -> SoundSettings) = set(change(_current.value))

    private fun load(): SoundSettings = runCatching {
        if (!file.exists()) return SoundSettings()
        val map = file.readLines().mapNotNull { line ->
            val parts = line.split('=', limit = 2)
            if (parts.size == 2) parts[0].trim() to parts[1].trim() else null
        }.toMap()
        SoundSettings(
            equalizerEnabled = map["eq"] == "1",
            preset = map["preset"] ?: "flat",
            bands = (map["bands"] ?: "").split(';').mapNotNull { it.toDoubleOrNull() }.let { b -> List(10) { b.getOrElse(it) { 0.0 } } },
            spatial = map["spatial"] ?: "off",
            intensity = map["intensity"]?.toDoubleOrNull()?.coerceIn(0.0, 100.0) ?: 60.0,
        )
    }.getOrDefault(SoundSettings())

    /** Os renderizadores padrão do ExoPlayer, com o [SoundProcessor] na saída de áudio (sempre 16 bits). */
    fun renderersFactory(context: Context): DefaultRenderersFactory = object : DefaultRenderersFactory(context) {
        override fun buildAudioSink(context: Context, enableFloatOutput: Boolean, enableAudioTrackPlaybackParams: Boolean): AudioSink =
            DefaultAudioSink.Builder(context)
                .setAudioProcessors(arrayOf<AudioProcessor>(SoundProcessor()))
                .setEnableFloatOutput(false)
                .build()
    }
}

/** A cadeia do Windows, na mesma ordem: equalizador, som espacial e limitador (float estéreo intercalado). */
private class SoundChain(val rate: Int) {
    private val equalizer = Equalizer(rate.toDouble())
    private val spatializer = Spatializer(rate.toDouble())
    private val limiter = Limiter(rate.toDouble())
    private var seen = -1

    fun process(buffer: FloatArray, frames: Int) {
        val v = Sound.version
        if (v != seen) {
            seen = v
            val s = Sound.current.value
            equalizer.setGains(if (s.equalizerEnabled) s.bands.toDoubleArray() else null)
            spatializer.set(SpatialMode.of(s.spatial), s.intensity / 100)
        }
        equalizer.process(buffer, 0, frames)
        spatializer.process(buffer, 0, frames)
        limiter.process(buffer, 0, frames)
    }
}

/**
 * Cada bloco de PCM 16 bits estéreo do decodificador passa pela [SoundChain] antes da saída do Android. Outros
 * formatos passam direto. Roda na thread de áudio do ExoPlayer.
 */
private class SoundProcessor : BaseAudioProcessor() {
    private var chain: SoundChain? = null
    private var samples = FloatArray(8192)

    override fun onConfigure(inputAudioFormat: AudioProcessor.AudioFormat): AudioProcessor.AudioFormat {
        if (inputAudioFormat.encoding != C.ENCODING_PCM_16BIT || inputAudioFormat.channelCount != 2) {
            chain = null
            return AudioProcessor.AudioFormat.NOT_SET
        }
        if (chain?.rate != inputAudioFormat.sampleRate) chain = SoundChain(inputAudioFormat.sampleRate)
        return inputAudioFormat
    }

    override fun queueInput(inputBuffer: ByteBuffer) {
        val size = inputBuffer.remaining()
        if (size <= 0) return
        val count = size / 2
        if (samples.size < count) samples = FloatArray(count)
        val shorts = inputBuffer.order(ByteOrder.nativeOrder()).asShortBuffer()
        for (i in 0 until count) samples[i] = shorts.get(i) / 32768f
        inputBuffer.position(inputBuffer.limit())
        chain?.process(samples, count / 2)
        val output = replaceOutputBuffer(count * 2).order(ByteOrder.nativeOrder())
        for (i in 0 until count) {
            val v = samples[i] * 32768f
            output.putShort(if (v.isFinite()) v.roundToInt().coerceIn(-32768, 32767).toShort() else 0)
        }
        output.flip()
    }

    override fun onReset() {
        chain = null
    }
}
