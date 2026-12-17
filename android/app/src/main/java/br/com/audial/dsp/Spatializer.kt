package br.com.audial.dsp

import java.util.concurrent.atomic.AtomicReference
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.log10
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.sin

enum class SpatialMode(val id: String) {
    Off("off"), Wide("wide"), Room("room"), Headphones("headphones"),
    VoiceHeadphones("voice-headphones"), VoiceSpeakers("voice-speakers");

    companion object {
        fun of(id: String?) = entries.firstOrNull { it.id == id } ?: Off
    }
}

/**
 * O estágio "Som espacial". Trocar de modo faz um crossfade de 50 ms entre o som antigo e o novo, e a intensidade
 * desliza: nada estala. [set] de qualquer thread. Porte de Spatializer.cs.
 */
class Spatializer(rate: Double) {
    private val sideHighPass = Biquad.highPass(rate, 160.0)
    private val sideHp = BiquadState()
    private val room = Reverb(rate, 14.0)
    private val ambience = Reverb(rate, 8.0)
    private val crossfeed = Crossfeed(rate)
    private val reflections = Reflections(rate)
    private val voiceHeadphones = VoiceSide(rate, speakers = false)
    private val voiceSpeakers = VoiceSide(rate, speakers = true)
    private var mode = SpatialMode.Off
    private var next = SpatialMode.Off
    private var fade = 1f
    private val fadeStep = (1 / (0.05 * rate)).toFloat()
    private var intensity = 0f
    private var intensityTarget = 0f
    private val pending = AtomicReference<Pair<SpatialMode, Float>?>(null)
    private var scratch = FloatArray(4096)
    private val wideRoom = Headroom(rate)
    private val roomRoom = Headroom(rate)
    private val io = FloatArray(2)
    private val io2 = FloatArray(2)

    /** @param intensity 0–1 */
    fun set(mode: SpatialMode, intensity: Double) {
        pending.set(mode to (if (intensity.isFinite()) intensity else 0.0).coerceIn(0.0, 1.0).toFloat())
    }

    fun process(buffer: FloatArray, offset: Int, frames: Int) {
        pending.getAndSet(null)?.let { (newMode, newIntensity) ->
            intensityTarget = newIntensity
            if (newMode != next) {
                if (fade < 1 && newMode == mode) {
                    // volta ao modo que estava saindo: o crossfade vira de onde está
                    val t = mode; mode = next; next = t
                    fade = 1 - fade
                } else {
                    if (fade < 1) {
                        val dropped = if (fade < 0.5f) next else mode
                        mode = if (fade < 0.5f) mode else next
                        if (dropped != newMode) prepare(dropped)
                    } else {
                        mode = next
                    }
                    next = newMode
                    fade = if (mode == next) 1f else 0f
                    if (next != mode) prepare(next)
                }
            }
        }
        if (mode == SpatialMode.Off && next == SpatialMode.Off) {
            intensity = intensityTarget
            return
        }
        val samples = frames * 2
        if (scratch.size < samples) scratch = FloatArray(samples)
        if (fade >= 1) {
            configure(mode)
            run(mode, buffer, offset, buffer, offset, frames)
            return
        }
        System.arraycopy(buffer, offset, scratch, 0, samples)
        configure(mode)
        run(mode, scratch, 0, scratch, 0, frames)
        configure(next)
        run(next, buffer, offset, buffer, offset, frames)
        for (i in 0 until frames) {
            val x = min(1f, fade)
            val a = cos(x * PI / 2).toFloat()
            val b = sin(x * PI / 2).toFloat()
            val j = offset + i * 2
            buffer[j] = scratch[i * 2] * a + buffer[j] * b
            buffer[j + 1] = scratch[i * 2 + 1] * a + buffer[j + 1] * b
            fade += fadeStep
        }
        if (fade >= 1) {
            fade = 1f
            val old = mode
            mode = next
            if (old != mode) prepare(old)
        }
    }

    private fun prepare(m: SpatialMode) {
        when (m) {
            SpatialMode.Room -> { room.clear(); roomRoom.clear() }
            SpatialMode.Headphones -> { crossfeed.clear(); reflections.clear(); ambience.clear() }
            SpatialMode.Wide -> { sideHp.reset(); wideRoom.clear() }
            SpatialMode.VoiceHeadphones -> voiceHeadphones.clear()
            SpatialMode.VoiceSpeakers -> voiceSpeakers.clear()
            SpatialMode.Off -> Unit
        }
    }

    private fun configure(m: SpatialMode) {
        intensity += (intensityTarget - intensity) * 0.35f
        if (abs(intensityTarget - intensity) < 0.002f) intensity = intensityTarget
        val k = intensity.toDouble()
        when (m) {
            SpatialMode.Room -> room.configure(0.42 + 0.18 * k, 0.55, 0.9, 0.05 + 0.11 * k)
            SpatialMode.Headphones -> {
                crossfeed.configure(9.5 - 6.5 * k)
                ambience.configure(0.3, 0.6, 1.0, 0.015 + 0.035 * k)
            }
            SpatialMode.VoiceHeadphones -> voiceHeadphones.configure(intensity)
            SpatialMode.VoiceSpeakers -> voiceSpeakers.configure(intensity)
            else -> Unit
        }
    }

    private fun run(m: SpatialMode, src: FloatArray, srcOffset: Int, dst: FloatArray, dstOffset: Int, frames: Int) {
        val k = intensity
        when (m) {
            SpatialMode.Wide -> {
                val width = 1 + 1.1f * k
                val lowSide = 1 - 0.6f * k
                val makeup = 1 - 0.12f * k
                for (i in 0 until frames) {
                    val s = srcOffset + i * 2
                    val d = dstOffset + i * 2
                    val mid = (src[s] + src[s + 1]) * 0.5f
                    val side = (src[s] - src[s + 1]) * 0.5f
                    val high = sideHp.process(sideHighPass, side)
                    val sideOut = (side - high) * lowSide + high * width
                    val outL = (mid + sideOut) * makeup
                    val outR = (mid - sideOut) * makeup
                    val g = wideRoom.next(outL, outR)
                    dst[d] = outL * g
                    dst[d + 1] = outR * g
                }
                sideHp.sanitize()
            }
            SpatialMode.Room -> for (i in 0 until frames) {
                val s = srcOffset + i * 2
                val d = dstOffset + i * 2
                val l = src[s]
                val r = src[s + 1]
                io[0] = l * (1 - 0.15f * k)
                io[1] = r * (1 - 0.15f * k)
                room.process(l, r, io)
                val g = roomRoom.next(io[0], io[1])
                dst[d] = io[0] * g
                dst[d + 1] = io[1] * g
            }
            SpatialMode.Headphones -> {
                val refl = 0.25f + 0.45f * k
                val makeup = 1 / (1 + 0.25f * k)
                for (i in 0 until frames) {
                    val s = srcOffset + i * 2
                    val d = dstOffset + i * 2
                    val inL = src[s]
                    val inR = src[s + 1]
                    io[0] = inL; io[1] = inR
                    crossfeed.process(io)
                    io2[0] = 0f; io2[1] = 0f
                    reflections.process(inL, inR, io2)
                    io[0] += io2[0] * refl
                    io[1] += io2[1] * refl
                    ambience.process(inL, inR, io)
                    dst[d] = io[0] * makeup
                    dst[d + 1] = io[1] * makeup
                }
            }
            SpatialMode.VoiceHeadphones -> voiceHeadphones.process(src, srcOffset, dst, dstOffset, frames)
            SpatialMode.VoiceSpeakers -> voiceSpeakers.process(src, srcOffset, dst, dstOffset, frames)
            SpatialMode.Off -> if (src !== dst || srcOffset != dstOffset) System.arraycopy(src, srcOffset, dst, dstOffset, frames * 2)
        }
    }

    /** Nível lento para um modo que soma nível: segue os picos e segura em 0 dBFS (no máximo ~4 dB). */
    private class Headroom(rate: Double) {
        private val peakFall = exp(-1 / (3.0 * rate)).toFloat()
        private val glide = exp(-1 / (0.02 * rate)).toFloat()
        private var peak = 0f
        private var gain = 1f

        fun next(l: Float, r: Float): Float {
            val a = max(abs(l), abs(r))
            peak = if (a > peak) a else peak * peakFall
            val target = if (peak > 1f) max(0.63f, 1f / peak) else 1f
            gain = target + (gain - target) * glide
            if (!gain.isFinite() || !peak.isFinite()) { gain = 1f; peak = 0f }
            return gain
        }

        fun clear() { peak = 0f; gain = 1f }
    }

    /** Crossfeed de Bauer (desenho do bs2b): cada ouvido ouve o outro canal mais grave, com o direto compensado. */
    private class Crossfeed(private val rate: Double) {
        private var a0Lo = 0.0; private var b1Lo = 0.0; private var a0Hi = 0.0; private var a1Hi = 0.0
        private var b1Hi = 0.0; private var gain = 0.0
        private var loL = 0.0; private var loR = 0.0; private var hiL = 0.0; private var hiR = 0.0
        private var asisL = 0.0; private var asisR = 0.0
        private var configured = Double.NaN

        init { configure(4.5) }

        fun configure(feedDb: Double) {
            if (feedDb == configured) return
            configured = feedDb
            val cut = 700.0
            val gbLo = feedDb * -5 / 6 - 3
            val gbHi = feedDb / 6 - 3
            val gLo = 10.0.pow(gbLo / 20)
            val gHi = 1 - 10.0.pow(gbHi / 20)
            val cutHi = cut * 2.0.pow((gbLo - 20 * log10(gHi)) / 12)
            var x = exp(-2 * PI * cut / rate)
            b1Lo = x
            a0Lo = gLo * (1 - x)
            x = exp(-2 * PI * cutHi / rate)
            b1Hi = x
            a0Hi = 1 - gHi * (1 - x)
            a1Hi = -x
            gain = 1 / (1 - gHi + gLo)
        }

        fun process(io: FloatArray) {
            val l = io[0].toDouble()
            val r = io[1].toDouble()
            loL = a0Lo * l + b1Lo * loL
            loR = a0Lo * r + b1Lo * loR
            hiL = a0Hi * l + a1Hi * asisL + b1Hi * hiL
            hiR = a0Hi * r + a1Hi * asisR + b1Hi * hiR
            asisL = l
            asisR = r
            io[0] = ((hiL + loR) * gain).toFloat()
            io[1] = ((hiR + loL) * gain).toFloat()
        }

        fun clear() { loL = 0.0; loR = 0.0; hiL = 0.0; hiR = 0.0; asisL = 0.0; asisR = 0.0 }
    }

    /** Algumas reflexões iniciais por ouvido (paredes perto), mais escuras que o som direto e sem grave. */
    private class Reflections(rate: Double) {
        private val leftMs = doubleArrayOf(6.1, 9.7, 14.3, 21.9, 29.5)
        private val leftSrc = intArrayOf(0, 1, 0, 1, 0)
        private val rightMs = doubleArrayOf(6.8, 10.9, 15.8, 23.6, 31.2)
        private val rightSrc = intArrayOf(1, 0, 1, 0, 1)
        private val gains = floatArrayOf(0.30f, 0.24f, 0.17f, 0.12f, 0.08f)
        private val history = FloatArray(((0.035 * rate).toInt() + 2) * 2)
        private var pos = 0
        private val leftTaps = IntArray(5) { (leftMs[it] / 1000 * rate).toInt() }
        private val rightTaps = IntArray(5) { (rightMs[it] / 1000 * rate).toInt() }
        private var lpL = 0f; private var lpR = 0f
        private var lowL = 0f; private var lowR = 0f
        private val lpCoef = exp(-2 * PI * 5000 / rate).toFloat()
        private val hpCoef = exp(-2 * PI * 220 / rate).toFloat()

        fun process(inL: Float, inR: Float, out: FloatArray) {
            val frames = history.size / 2
            history[pos * 2] = inL
            history[pos * 2 + 1] = inR
            var l = 0f
            var r = 0f
            for (i in 0 until 5) {
                var p = pos - leftTaps[i]
                if (p < 0) p += frames
                l += history[p * 2 + leftSrc[i]] * gains[i]
                p = pos - rightTaps[i]
                if (p < 0) p += frames
                r += history[p * 2 + rightSrc[i]] * gains[i]
            }
            if (++pos >= frames) pos = 0
            lpL = l + (lpL - l) * lpCoef
            lpR = r + (lpR - r) * lpCoef
            lowL = lpL + (lowL - lpL) * hpCoef
            lowR = lpR + (lowR - lpR) * hpCoef
            out[0] += lpL - lowL
            out[1] += lpR - lowR
        }

        fun clear() { history.fill(0f); lpL = 0f; lpR = 0f; lowL = 0f; lowR = 0f }
    }
}
