package br.com.audial.dsp

import kotlin.math.abs
import kotlin.math.max

/**
 * Uma sala estéreo no estilo Freeverb (oito combs amortecidos e quatro all-passes por lado), com pré-atraso curto
 * para a voz ficar na frente da sala. Porte de Reverb.cs.
 */
class Reverb(rate: Double, preDelayMs: Double = 12.0) {
    private companion object {
        val COMB_TUNING = intArrayOf(1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617)
        val ALLPASS_TUNING = intArrayOf(556, 441, 341, 225)
        const val STEREO_SPREAD = 23
        const val FIXED_GAIN = 0.015f
    }

    private val scale = rate / 44100.0
    private val combL = Array(COMB_TUNING.size) { Comb((COMB_TUNING[it] * scale).toInt()) }
    private val combR = Array(COMB_TUNING.size) { Comb(((COMB_TUNING[it] + STEREO_SPREAD) * scale).toInt()) }
    private val allL = Array(ALLPASS_TUNING.size) { Allpass((ALLPASS_TUNING[it] * scale).toInt()) }
    private val allR = Array(ALLPASS_TUNING.size) { Allpass(((ALLPASS_TUNING[it] + STEREO_SPREAD) * scale).toInt()) }
    private val preDelay = FloatArray(max(1, (rate * preDelayMs / 1000).toInt()) * 2)
    private var prePos = 0
    private var wet1 = 0f
    private var wet2 = 0f

    init { configure(0.5, 0.5, 1.0, 0.3) }

    fun configure(roomSize: Double, damp: Double, width: Double, wet: Double) {
        val feedback = (roomSize * 0.28 + 0.7).toFloat()
        val damp1 = (damp * 0.4).toFloat()
        combL.forEach { it.set(feedback, damp1) }
        combR.forEach { it.set(feedback, damp1) }
        val w = wet * 3
        wet1 = (w * (width / 2 + 0.5)).toFloat()
        wet2 = (w * ((1 - width) / 2)).toFloat()
    }

    /** Soma as reflexões da entrada em out[0] (esquerda) e out[1] (direita). */
    fun process(inL: Float, inR: Float, out: FloatArray) {
        val delayedL = preDelay[prePos]
        val delayedR = preDelay[prePos + 1]
        preDelay[prePos] = inL
        preDelay[prePos + 1] = inR
        prePos += 2
        if (prePos >= preDelay.size) prePos = 0
        val input = (delayedL + delayedR) * FIXED_GAIN
        var l = 0f
        var r = 0f
        for (i in combL.indices) {
            l += combL[i].process(input)
            r += combR[i].process(input)
        }
        for (i in allL.indices) {
            l = allL[i].process(l)
            r = allR[i].process(r)
        }
        out[0] += l * wet1 + r * wet2
        out[1] += r * wet1 + l * wet2
    }

    fun clear() {
        combL.forEach { it.clear() }
        combR.forEach { it.clear() }
        allL.forEach { it.clear() }
        allR.forEach { it.clear() }
        preDelay.fill(0f)
    }

    private class Comb(size: Int) {
        private val buffer = FloatArray(max(1, size))
        private var pos = 0
        private var store = 0f
        private var feedback = 0f
        private var damp1 = 0f
        private var damp2 = 0f

        fun set(feedback: Float, damp1: Float) {
            this.feedback = feedback
            this.damp1 = damp1
            damp2 = 1 - damp1
        }

        fun process(input: Float): Float {
            val output = buffer[pos]
            store = output * damp2 + store * damp1
            if (abs(store) < 1e-15f) store = 0f
            buffer[pos] = input + store * feedback
            if (++pos >= buffer.size) pos = 0
            return output
        }

        fun clear() { buffer.fill(0f); store = 0f }
    }

    private class Allpass(size: Int) {
        private val buffer = FloatArray(max(1, size))
        private var pos = 0

        fun process(input: Float): Float {
            val buffered = buffer[pos]
            buffer[pos] = input + buffered * 0.5f
            if (++pos >= buffer.size) pos = 0
            return buffered - input
        }

        fun clear() = buffer.fill(0f)
    }
}
