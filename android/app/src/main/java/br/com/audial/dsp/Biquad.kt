package br.com.audial.dsp

import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.abs
import kotlin.math.log10
import kotlin.math.pow
import kotlin.math.sin
import kotlin.math.sqrt

/** Coeficientes de um filtro de segunda ordem (RBJ "Audio EQ Cookbook"), normalizados com a0 = 1. Porte de Biquad.cs. */
class Biquad private constructor(b0: Double, b1: Double, b2: Double, a0: Double, a1: Double, a2: Double) {
    val b0 = b0 / a0
    val b1 = b1 / a0
    val b2 = b2 / a0
    val a1 = a1 / a0
    val a2 = a2 / a0

    /** Resposta em dB numa frequência. */
    fun responseDb(rate: Double, freq: Double): Double {
        val w = 2 * PI * freq / rate
        val cos1 = cos(w); val sin1 = sin(w); val cos2 = cos(2 * w); val sin2 = sin(2 * w)
        val nr = b0 + b1 * cos1 + b2 * cos2; val ni = -(b1 * sin1 + b2 * sin2)
        val dr = 1 + a1 * cos1 + a2 * cos2; val di = -(a1 * sin1 + a2 * sin2)
        return 10 * log10((nr * nr + ni * ni) / (dr * dr + di * di))
    }

    companion object {
        val Identity = Biquad(1.0, 0.0, 0.0, 1.0, 0.0, 0.0)

        fun peaking(rate: Double, freq: Double, q: Double, gainDb: Double): Biquad {
            val a = 10.0.pow(gainDb / 40)
            val w = 2 * PI * freq / rate
            val alpha = sin(w) / (2 * q)
            val c = cos(w)
            return Biquad(1 + alpha * a, -2 * c, 1 - alpha * a, 1 + alpha / a, -2 * c, 1 - alpha / a)
        }

        fun lowShelf(rate: Double, freq: Double, gainDb: Double, slope: Double = 1.0): Biquad {
            val a = 10.0.pow(gainDb / 40)
            val w = 2 * PI * freq / rate
            val c = cos(w)
            val alpha = sin(w) / 2 * sqrt((a + 1 / a) * (1 / slope - 1) + 2)
            val s = 2 * sqrt(a) * alpha
            return Biquad(
                a * ((a + 1) - (a - 1) * c + s), 2 * a * ((a - 1) - (a + 1) * c), a * ((a + 1) - (a - 1) * c - s),
                (a + 1) + (a - 1) * c + s, -2 * ((a - 1) + (a + 1) * c), (a + 1) + (a - 1) * c - s,
            )
        }

        fun highShelf(rate: Double, freq: Double, gainDb: Double, slope: Double = 1.0): Biquad {
            val a = 10.0.pow(gainDb / 40)
            val w = 2 * PI * freq / rate
            val c = cos(w)
            val alpha = sin(w) / 2 * sqrt((a + 1 / a) * (1 / slope - 1) + 2)
            val s = 2 * sqrt(a) * alpha
            return Biquad(
                a * ((a + 1) + (a - 1) * c + s), -2 * a * ((a - 1) + (a + 1) * c), a * ((a + 1) + (a - 1) * c - s),
                (a + 1) - (a - 1) * c + s, 2 * ((a - 1) - (a + 1) * c), (a + 1) - (a - 1) * c - s,
            )
        }

        fun lowPass(rate: Double, freq: Double, q: Double = 0.7071): Biquad {
            val w = 2 * PI * freq / rate
            val alpha = sin(w) / (2 * q)
            val c = cos(w)
            return Biquad((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + alpha, -2 * c, 1 - alpha)
        }

        fun highPass(rate: Double, freq: Double, q: Double = 0.7071): Biquad {
            val w = 2 * PI * freq / rate
            val alpha = sin(w) / (2 * q)
            val c = cos(w)
            return Biquad((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + alpha, -2 * c, 1 - alpha)
        }
    }
}

/** Estado de um biquad num canal (forma direta II transposta). */
class BiquadState {
    private var z1 = 0.0
    private var z2 = 0.0

    fun process(c: Biquad, input: Float): Float {
        val x = input.toDouble()
        val y = c.b0 * x + z1
        z1 = c.b1 * x - c.a1 * y + z2
        z2 = c.b2 * x - c.a2 * y
        return y.toFloat()
    }

    fun reset() { z1 = 0.0; z2 = 0.0 }

    /** Zera denormais e valores fugidos (depois de um NaN a cadeia toda ficaria muda). */
    fun sanitize() {
        if (!z1.isFinite() || abs(z1) < 1e-20) z1 = 0.0
        if (!z2.isFinite() || abs(z2) < 1e-20) z2 = 0.0
    }
}
