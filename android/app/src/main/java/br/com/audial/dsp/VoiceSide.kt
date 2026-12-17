package br.com.audial.dsp

import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sign

/**
 * "Voz colada": a voz dentro da cabeça, igual nos dois ouvidos; a banda em volta e um passo atrás; o grave batendo em
 * volta da cabeça. O centro é dividido em grave (< 150 Hz), banda da voz (150 Hz–7 kHz) e o resto, que somam de volta
 * ao original. A intensidade (0–1) decide o quanto. Nas caixas, o mesmo equilíbrio mais suave.
 * Porte fiel de VoiceSide.cs (os comentários de cada ajuste estão lá).
 */
class VoiceSide(private val rate: Double, private val speakers: Boolean) {
    private val hp = Biquad.highPass(rate, 150.0)
    private val bassLp = Biquad.lowPass(rate, 150.0)
    private val lp = Biquad.lowPass(rate, 7000.0)
    private val air = Biquad.highPass(rate, 7000.0)
    private val subsonic = Biquad.highPass(rate, 20.0)

    private val hpS = BiquadState(); private val lpS = BiquadState(); private val sideHpS = BiquadState()
    private val hp2S = BiquadState(); private val sideHp2S = BiquadState(); private val bLpS = BiquadState()
    private val bLp2S = BiquadState(); private val sideLpS = BiquadState(); private val sideLp2S = BiquadState()
    private val proxS = BiquadState(); private val mudS = BiquadState(); private val presS = BiquadState()
    private val punchS = BiquadState(); private val bodyS = BiquadState(); private val sideBodyS = BiquadState()
    private val bassBodyS = BiquadState(); private val sideProxS = BiquadState(); private val pressureS = BiquadState()
    private val sideAirS = BiquadState(); private val subS = BiquadState()
    private val states = arrayOf(hpS, lpS, sideHpS, hp2S, sideHp2S, bLpS, bLp2S, sideLpS, sideLp2S, proxS, mudS, presS,
        punchS, bodyS, sideBodyS, bassBodyS, sideProxS, pressureS, sideAirS, subS)

    private var proximity = Biquad.Identity
    private var mud = Biquad.Identity
    private var presence = Biquad.Identity
    private var punch = Biquad.Identity
    private var body = Biquad.Identity
    private var pressure = Biquad.Identity
    private var configuredK = -1f
    private var voiceGain = 0f
    private var bandGain = 0f
    private var width = 0f
    private var lift = 0f
    private var bassGain = 0f
    private var airGain = 0f
    private var transient = 0f

    private val bassAtk = exp(-1 / (0.006 * rate)).toFloat()
    private val bassRel = exp(-1 / (0.200 * rate)).toFloat()
    private val peakAtk = exp(-3.0 / (0.003 * rate)).toFloat()
    private val peakRel = exp(-1 / (0.150 * rate)).toFloat()
    private var bassEnv = 0f

    private val look = max(16, (0.003 * rate).toInt())
    private val dl = FloatArray(look)
    private val dr = FloatArray(look)
    private val dbl = FloatArray(look)
    private val dbr = FloatArray(look)
    private var dPos = 0
    private var hold = 0
    private var bHold = 0
    private var gTarget = 1f
    private var gCur = 1f
    private var bTarget = 1f
    private var bCur = 1f
    private val bassPeakRel = exp(-1 / (0.090 * rate)).toFloat()

    private var room = 1f
    private val roomAtk = exp(-1 / (0.4 * rate)).toFloat()
    private val roomRel = exp(-1 / (10.0 * rate)).toFloat()

    private var bSlow = 1f
    private val bSlowAtk = exp(-1 / (0.2 * rate)).toFloat()
    private val bSlowRel = exp(-1 / (4.0 * rate)).toFloat()

    private val tFastAtk = exp(-1 / (0.002 * rate)).toFloat()
    private val tFastRel = exp(-1 / (0.030 * rate)).toFloat()
    private val tSlowAtk = exp(-1 / (0.040 * rate)).toFloat()
    private val tSlowRel = exp(-1 / (0.200 * rate)).toFloat()
    private val tSmooth = exp(-1 / (0.001 * rate)).toFloat()
    private var tFast = 0f
    private var tSlow = 0f
    private var tGain = 1f

    private companion object {
        const val BASS_THRESHOLD = 0.7f
        const val BASS_RATIO = 2f
        const val PEAK_CEILING = 0.89f
        const val BASS_FLOOR = 0.35f
        const val ROOM_FLOOR = 0.32f
        const val BASS_SLOW_FLOOR = 0.4f

        fun bassRoom(rest: Float, bass: Float): Float {
            val sum = rest + bass
            if (abs(sum) <= PEAK_CEILING || abs(bass) < 1e-6f) return 1f
            val g = (sign(sum) * PEAK_CEILING - rest) / bass
            return g.coerceIn(0f, 1f)
        }
    }

    init { configure(0.5f) }

    fun configure(k: Float) {
        val kb = min(1f, k / 0.6f)
        voiceGain = 1 + (if (speakers) 0.45f else 0.6f) * k
        bandGain = 1 - (if (speakers) 0.08f else 0.12f) * k
        airGain = 1 + (if (speakers) 0.27f else 0.38f) * k
        width = 1 + (if (speakers) 0.3f else 0.55f) * k
        lift = 1 - 0.12f * k
        bassGain = 1 + 0.6f * kb
        transient = (if (speakers) 2.0f else 3.0f) * kb
        if (abs(k - configuredK) > 0.005f) {
            configuredK = k
            proximity = Biquad.peaking(rate, 250.0, 1.0, (if (speakers) 0.8 else 2.3) * kb)
            mud = Biquad.peaking(rate, 320.0, 1.0, -2.5 * k)
            body = Biquad.peaking(rate, 170.0, 0.7, (if (speakers) -2.5 else -6.0) * kb)
            presence = Biquad.peaking(rate, 3500.0, 0.9, 0.3 * k)
            punch = Biquad.peaking(rate, 55.0, 1.0, (if (speakers) 6.0 else 8.0) * kb)
            pressure = Biquad.peaking(rate, 35.0, 0.8, (if (speakers) 0.0 else 6.5) * kb)
        }
    }

    fun clear() {
        states.forEach { it.reset() }
        bassEnv = 0f
        tFast = 0f; tSlow = 0f; tGain = 1f
        dl.fill(0f); dr.fill(0f); dbl.fill(0f); dbr.fill(0f)
        dPos = 0; hold = 0; bHold = 0; gTarget = 1f; gCur = 1f; bTarget = 1f; bCur = 1f; room = 1f; bSlow = 1f
    }

    fun process(src: FloatArray, srcOffset: Int, dst: FloatArray, dstOffset: Int, frames: Int) {
        val makeup = lift / (1 + 0.08f * (width - 1))
        for (i in 0 until frames) {
            val si = srcOffset + i * 2
            val di = dstOffset + i * 2
            val l = src[si]
            val r = src[si + 1]
            val mid = (l + r) * 0.5f
            val side = (l - r) * 0.5f
            val upper = hp2S.process(hp, hpS.process(hp, mid))
            var bass = bLp2S.process(bassLp, bLpS.process(bassLp, mid))
            var voice = lpS.process(lp, upper)
            val rest = upper - voice
            val bassSide = sideLp2S.process(bassLp, sideLpS.process(bassLp, side))
            val sideHigh = sideHp2S.process(hp, sideHpS.process(hp, side))
            voice = presS.process(presence, bodyS.process(body, mudS.process(mud, proxS.process(proximity, voice)))) * voiceGain
            bass = punchS.process(punch, pressureS.process(pressure, bassBodyS.process(body, subS.process(subsonic, bass)))) * bassGain
            val tb = abs(bass)
            tFast = if (tb > tFast) tb + (tFast - tb) * tFastAtk else tb + (tFast - tb) * tFastRel
            tSlow = if (tb > tSlow) tb + (tSlow - tb) * tSlowAtk else tb + (tSlow - tb) * tSlowRel
            val hit = if (tFast > tSlow) min(1f, 2f * (tFast - tSlow) / (tSlow + 0.005f)) else 0f
            val tg = 1 + transient * bSlow * hit
            tGain = tg + (tGain - tg) * tSmooth
            bass *= tGain
            val ab = abs(bass)
            bassEnv = if (ab > bassEnv) ab + (bassEnv - ab) * bassAtk else ab + (bassEnv - ab) * bassRel
            val envRoom = bassEnv * room
            if (envRoom > BASS_THRESHOLD) bass *= (BASS_THRESHOLD + (envRoom - BASS_THRESHOLD) / BASS_RATIO) / envRoom
            val bassL = bass + bassSide
            val bassR = bass - bassSide
            var sideUp = sideHigh
            val sideAir = sideAirS.process(air, sideUp)
            sideUp = sideProxS.process(proximity, sideBodyS.process(body, sideUp))
            val bandMid = rest * airGain
            val bandSide = (sideAir * airGain + (sideUp - sideAir) * bandGain) * width
            var restL = (bandMid + bandSide + voice) * makeup
            var restR = (bandMid - bandSide + voice) * makeup
            var bL = bassL * makeup
            var bR = bassR * makeup
            val whole = max(abs(restL + bL), abs(restR + bR)) * room
            val roomNeed = if (whole > PEAK_CEILING) max(ROOM_FLOOR, room * PEAK_CEILING / whole) else 1f
            room = if (roomNeed < room) roomNeed + (room - roomNeed) * roomAtk else 1 + (room - 1) * roomRel
            restL *= room; restR *= room; bL *= room * bSlow; bR *= room * bSlow
            val needB = max(BASS_FLOOR, min(bassRoom(restL, bL), bassRoom(restR, bR)))
            if (needB <= bTarget) {
                bTarget = needB
                bHold = look
            } else if (bHold > 0) {
                bHold--
            } else {
                bTarget = 1 + (bTarget - 1) * bassPeakRel
            }
            bSlow = if (needB < 0.99f) {
                val floor = max(BASS_SLOW_FLOOR, bSlow * needB)
                floor + (bSlow - floor) * bSlowAtk
            } else {
                1 + (bSlow - 1) * bSlowRel
            }
            bCur = if (bTarget < bCur) bTarget + (bCur - bTarget) * peakAtk else bTarget
            val outL = restL + bL * needB
            val outR = restR + bR * needB
            val ap = max(abs(outL), abs(outR))
            val need = if (ap > PEAK_CEILING) PEAK_CEILING / ap else 1f
            if (need <= gTarget) {
                gTarget = need
                hold = look
            } else if (hold > 0) {
                hold--
            } else {
                gTarget = 1 + (gTarget - 1) * peakRel
            }
            gCur = if (gTarget < gCur) gTarget + (gCur - gTarget) * peakAtk else gTarget
            val dlv = dl[dPos] + dbl[dPos] * bCur
            val drv = dr[dPos] + dbr[dPos] * bCur
            dl[dPos] = restL
            dr[dPos] = restR
            dbl[dPos] = bL
            dbr[dPos] = bR
            if (++dPos >= look) dPos = 0
            dst[di] = dlv * gCur
            dst[di + 1] = drv * gCur
        }
        states.forEach { it.sanitize() }
        if (!bassEnv.isFinite() || !gCur.isFinite() || !gTarget.isFinite() || !tGain.isFinite() || !bCur.isFinite() ||
            !bTarget.isFinite() || !room.isFinite() || !bSlow.isFinite()
        ) {
            bassEnv = 0f; gTarget = 1f; gCur = 1f; bTarget = 1f; bCur = 1f; room = 1f; bSlow = 1f; tFast = 0f; tSlow = 0f; tGain = 1f
        }
    }
}
