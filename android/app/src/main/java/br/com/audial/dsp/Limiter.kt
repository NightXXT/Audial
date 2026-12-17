package br.com.audial.dsp

import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.max
import kotlin.math.min
import kotlin.math.tanh

/**
 * Limitador de pico com antecipação (5 ms), canais ligados, em 0 dBFS. Só age quando o equalizador ou o som
 * espacial passam um pico de 0 dBFS. Porte de Limiter.cs.
 */
class Limiter(rate: Double) {
    private val look = max(16, (rate * 0.005).toInt())
    private val delay = FloatArray(look * 2)
    private var pos = 0
    private val minValue = FloatArray(look + 1)
    private val minIndex = LongArray(look + 1)
    private var minHead = 0
    private var minCount = 0
    private var n = 0L
    private val hold = (rate * 0.04).toInt()
    private var holdLeft = 0
    private var envelope = 1.0
    private val release = 1 - exp(-1 / (0.25 * rate))
    private val box = DoubleArray(look) { 1.0 }
    private var boxPos = 0
    private var boxSum = look.toDouble()
    private var gain = 1f

    @Volatile
    var softKnee = false

    private companion object {
        const val THRESHOLD = 1f
        const val KNEE_START = 0.841f
        const val CEILING = 0.966f
    }

    fun process(buffer: FloatArray, offset: Int, frames: Int) {
        val ring = minValue.size
        for (i in 0 until frames) {
            val j = offset + i * 2
            var l = buffer[j]
            var r = buffer[j + 1]
            if (!l.isFinite()) l = 0f
            if (!r.isFinite()) r = 0f
            val peak = max(abs(l), abs(r))
            val needed = if (softKnee) {
                val span = CEILING - KNEE_START
                if (peak > KNEE_START) (KNEE_START + span * tanh((peak - KNEE_START) / span)) / peak else 1f
            } else {
                if (peak > THRESHOLD) THRESHOLD / peak else 1f
            }
            while (minCount > 0 && minValue[(minHead + minCount - 1) % ring] >= needed) minCount--
            val tail = (minHead + minCount) % ring
            minValue[tail] = needed
            minIndex[tail] = n
            minCount++
            while (minIndex[minHead] <= n - look) {
                minHead = (minHead + 1) % ring
                minCount--
            }
            val held = minValue[minHead].toDouble()
            if (held < envelope) {
                envelope = held
                holdLeft = hold
            } else if (holdLeft > 0) {
                holdLeft--
            } else {
                envelope += (held - envelope) * release
            }
            boxSum += envelope - box[boxPos]
            box[boxPos] = envelope
            if (++boxPos >= look) {
                boxPos = 0
                boxSum = 0.0
                for (k in 0 until look) boxSum += box[k]
            }
            gain = min(1.0, boxSum / look).toFloat()
            n++
            val d = pos * 2
            var outL = delay[d] * gain
            var outR = delay[d + 1] * gain
            delay[d] = l
            delay[d + 1] = r
            if (++pos >= look - 1) pos = 0
            if (abs(outL) > 1f || abs(outR) > 1f) {
                outL = outL.coerceIn(-1f, 1f)
                outR = outR.coerceIn(-1f, 1f)
            }
            buffer[j] = outL
            buffer[j + 1] = outR
        }
    }
}
