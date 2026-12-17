package br.com.audial.dsp

import java.util.concurrent.atomic.AtomicReference
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.sign

/**
 * Equalizador gráfico de 10 bandas, uma oitava cada (31 Hz – 16 kHz). Os ganhos deslizam até o valor novo (nada
 * estala); com tudo em 0 dB o estágio é pulado. [setGains] de qualquer thread; [process] na thread do áudio.
 * Porte de Equalizer.cs.
 */
class Equalizer(private val rate: Double) {
    companion object {
        val Frequencies = doubleArrayOf(31.0, 62.0, 125.0, 250.0, 500.0, 1000.0, 2000.0, 4000.0, 8000.0, 16000.0)
        const val MAX_GAIN_DB = 12.0
        private const val Q = 1.41
        private const val CHUNK = 64
        private const val GLIDE_PER_CHUNK = 0.3

        /** O que as 10 bandas fazem juntas em cada frequência, em dB (para a curva na tela). */
        fun curveDb(gains: DoubleArray, frequencies: DoubleArray): DoubleArray {
            val r = 48000.0
            val result = DoubleArray(frequencies.size)
            for (b in 0 until min(10, gains.size)) {
                if (gains[b] == 0.0 || !gains[b].isFinite()) continue
                val peak = Biquad.peaking(r, Frequencies[b], Q, gains[b].coerceIn(-MAX_GAIN_DB, MAX_GAIN_DB))
                for (k in frequencies.indices) result[k] += peak.responseDb(r, frequencies[k])
            }
            return result
        }
    }

    private val target = DoubleArray(10)
    private val current = DoubleArray(10)
    private val coefficients = Array(10) { Biquad.Identity }
    private val left = Array(10) { BiquadState() }
    private val right = Array(10) { BiquadState() }
    private var headroomTarget = 0.0
    private var headroom = 0.0
    private val pending = AtomicReference<DoubleArray?>(null)
    private var active = false

    /** Ganhos novos em dB (null ou tudo zero desliga). */
    fun setGains(gainsDb: DoubleArray?) {
        val copy = DoubleArray(11)
        if (gainsDb != null) {
            for (i in 0 until min(10, gainsDb.size)) {
                copy[i] = if (gainsDb[i].isFinite()) gainsDb[i].coerceIn(-MAX_GAIN_DB, MAX_GAIN_DB) else 0.0
            }
        }
        // parte do reforço volta antes (os 3 primeiros dB não, metade do resto): o limitador segura os picos
        copy[10] = -max(0.0, peakResponseDb(copy) - 3) * 0.5
        pending.set(copy)
    }

    private fun peakResponseDb(gains: DoubleArray): Double {
        var peak = 0.0
        for (k in 0..120) {
            val f = 20 * 1000.0.pow(k / 120.0)
            var sum = 0.0
            for (b in 0 until 10) {
                if (gains[b] != 0.0) sum += Biquad.peaking(rate, Frequencies[b], Q, gains[b]).responseDb(rate, f)
            }
            peak = max(peak, sum)
        }
        return peak
    }

    fun process(buffer: FloatArray, offset: Int, frames: Int) {
        pending.getAndSet(null)?.let {
            System.arraycopy(it, 0, target, 0, 10)
            headroomTarget = it[10]
            active = true
        }
        if (!active) return
        var done = 0
        while (done < frames) {
            val n = min(CHUNK, frames - done)
            glide()
            val pre = 10.0.pow(headroom / 20).toFloat()
            val end = offset + (done + n) * 2
            var i = offset + done * 2
            while (i < end) {
                var l = buffer[i] * pre
                var r = buffer[i + 1] * pre
                for (b in 0 until 10) {
                    if (current[b] != 0.0) {
                        l = left[b].process(coefficients[b], l)
                        r = right[b].process(coefficients[b], r)
                    }
                }
                buffer[i] = l
                buffer[i + 1] = r
                i += 2
            }
            done += n
        }
        if (isFlat()) {
            for (b in 0 until 10) { left[b].reset(); right[b].reset() }
            active = false
        } else {
            for (b in 0 until 10) { left[b].sanitize(); right[b].sanitize() }
        }
    }

    private fun glide() {
        for (b in 0 until 10) {
            val diff = target[b] - current[b]
            if (diff == 0.0) continue
            val wasOff = current[b] == 0.0
            current[b] = if (abs(diff) <= GLIDE_PER_CHUNK) target[b] else current[b] + sign(diff) * GLIDE_PER_CHUNK
            if (wasOff) { left[b].reset(); right[b].reset() }
            coefficients[b] = if (current[b] == 0.0) Biquad.Identity else Biquad.peaking(rate, Frequencies[b], Q, current[b])
        }
        val h = headroomTarget - headroom
        headroom = if (abs(h) <= GLIDE_PER_CHUNK) headroomTarget else headroom + sign(h) * GLIDE_PER_CHUNK
    }

    private fun isFlat(): Boolean {
        if (headroom != 0.0 || headroomTarget != 0.0) return false
        for (b in 0 until 10) if (current[b] != 0.0 || target[b] != 0.0) return false
        return true
    }
}
