using System;

namespace YtMusic.App.Platform.Audio.Dsp;

/// <summary>
/// "Voz colada": the singer right inside the listener's head, in both ears at once, like closed headphones with the
/// mic an inch from the mouth; the band opens around and a step back, and the bass hits around the head.
///
/// The centre of the stereo image (mid channel) is split exactly into three parts that add back up to it:
///   - the bass (below 150 Hz), kept at full weight with a punch on the kick (~70 Hz), the same in both ears: on
///     headphones that is what hits on both sides of the head. (An all-pass "wrap" with a different phase per ear was
///     tried and dropped: summed back with the rest it doubled the bass in places and leaned it to one side.)
///   - the voice band (150 Hz–7 kHz): dry, identical in both ears (what the brain places inside the head), with a
///     little more body (180 Hz), less boxiness (a cut around 400 Hz) and more breath and lips (3.5 kHz), a bit louder;
///   - the rest of the band: a step back and wider, with no room at all (the "closed headphones" feeling).
/// The intensity (0–1) decides how glued the voice is, how far back the band sits and how hard the bass hits.
/// On speakers the same balance is used, gentler.
/// </summary>
internal sealed class VoiceSide
{
	private readonly double _rate;
	private readonly bool _speakers;

	// the splits
	// The bass split is a Linkwitz-Riley crossover (two Butterworth stages each side, 24 dB/octave), like a speaker's:
	// the two halves add up to the original with only a phase turn. The old split (bass = mid − high-pass) leaked:
	// the bass half still carried 87 % of 250 Hz and half of 400 Hz, so the kick's start-boost and the bass controls
	// worked on the boxy knock too ("plok" instead of "tum" on keyboard kicks).
	private readonly Biquad _hp, _lp, _bassLp;
	private BiquadState _hpS, _lpS, _sideHpS, _hp2S, _sideHp2S, _bLpS, _bLp2S, _sideLpS, _sideLp2S;

	// the voice's colour and the kick, from the intensity
	private Biquad _proximity = Biquad.Identity, _mud = Biquad.Identity, _presence = Biquad.Identity, _punch = Biquad.Identity, _body = Biquad.Identity, _pressure = Biquad.Identity;
	private BiquadState _proxS, _mudS, _presS, _punchS, _bodyS, _sideBodyS, _bassBodyS, _sideProxS, _pressureS;
	private float _configuredK = -1;

	private float _voiceGain, _bandGain, _width, _lift, _bassGain, _airGain;

	// the air above 7 kHz (cymbals, breath, sparkle) never steps back with the band: it comes up a little instead
	private readonly Biquad _air;
	private BiquadState _sideAirS;

	// dynamics, so the boosts never reach the limiter as big peaks (squeezing a strong bass hard is what distorts):
	// a slow compressor on the bass alone, then a smooth peak control on the whole result
	private readonly float _bassAtk, _bassRel, _peakAtk, _peakRel;
	private float _bassEnv;
	// about -3 dBFS at 2:1 on speakers: only the bass's biggest peaks are held, so the whole-mix peak control rarely
	// acts, and the bass keeps its body. On headphones lighter (-1.4 dBFS at 1.5:1, 12/12/2026): the kick kept less
	// than its own shape there, and headphones take the bass's peaks without strain
	private readonly float _bassThreshold, _bassRatio;
	// -1 dBFS on speakers: the limiter after it only has to touch, never squeeze. On headphones -0.5 dBFS: the kick
	// gets that much more room before anything holds it back, and the limiter still only touches
	private readonly float PeakCeiling;

	// the peak control looks 3 ms ahead: the sound is delayed that much and the gain starts coming down before a peak
	// arrives, so it is turned down smoothly instead of the wave being bent (what a hard, late squeeze sounds like)
	// Where a peak comes from the boosted bass, the bass alone is held back (never the voice and the band: turning the
	// whole mix down on every kick made the voice pump like a ducker, 7 dB up and down at each beat on loud masters).
	// The whole-mix control only catches what is left, which is rare.
	private readonly int _look;
	private readonly float[] _dl, _dr, _dbl, _dbr;
	private int _dPos, _hold, _bHold;
	private float _gTarget = 1, _gCur = 1, _bTarget = 1, _bCur = 1;
	private readonly float _bassPeakRel;
	private const float BassFloor = 0.35f; // the bass is held back at most ~9 dB; past that the whole mix comes down

	// Room for the kick: when the kicks keep hitting the ceiling, the whole song is turned down slowly (0.4 s down,
	// 10 s back up), never on each beat, so the kick fits whole and keeps its attack instead of being shaved by the
	// bass control above. A loud master plays a little quieter; the kick hits like it should. At most 10 dB.
	private float _room = 1;
	private readonly float _roomAtk, _roomRel;
	private const float RoomFloor = 0.32f; // up to ~10 dB: on a crushed master (piseiro, funk) the bass must not pay for the headroom

	// The bass's own slow level: when, even with that room, the kicks still need the bass held back, the bass comes
	// down slowly (0.2 s down, 4 s back up) instead of on each hit. Held back on each hit, the start of every kick was
	// cut and only its click and its tail were left ("plok" instead of "tum" on loud keyboard kicks, piseiro, funk).
	// Slowly, each kick keeps its whole shape; the fast control above is only a last resort.
	private float _bSlow = 1;
	private readonly float _bSlowAtk, _bSlowRel;
	// how far the bass's slow level may go: on headphones only ~1.4 dB (it was ~8), so a busy bass line keeps its
	// weight instead of sinking under the song: the room above turns the whole song down instead, and the bass
	// stays louder than the voice by as much as the boosts say
	private readonly float BassSlowFloor;

	// below 20 Hz nobody hears anything, it only shakes the speaker's cone: cut there, so 30 Hz stays whole
	private readonly Biquad _subsonic;
	private BiquadState _subS;

	// the punch: a transient shaper on the bass. A fast and a slow envelope of the bass; where the fast one is above
	// the slow one, a kick is starting, and only that start is brought up. The hit gets harder, the bass stays dry
	// right after it (what a car-audio competition system is tuned for), without more constant level on the ear.
	private readonly float _tFastAtk, _tFastRel, _tSlowAtk, _tSlowRel, _tSmooth;
	private float _tFast, _tSlow, _tGain = 1, _transient;

	public VoiceSide(double rate, bool speakers)
	{
		_rate = rate;
		_speakers = speakers;
		_hp = Biquad.HighPass(rate, 150);
		_bassLp = Biquad.LowPass(rate, 150);
		_lp = Biquad.LowPass(rate, 7000);
		_air = Biquad.HighPass(rate, 7000);
		PeakCeiling = speakers ? 0.89f : 0.944f;
		BassSlowFloor = speakers ? 0.6f : 0.85f;
		_bassThreshold = speakers ? 0.78f : 0.85f;
		_bassRatio = speakers ? 1.7f : 1.5f;
		_bassAtk = (float)Math.Exp(-1 / (0.006 * rate)); // 6 ms: the first hit of the kick goes through, the rest is held
		_look = Math.Max(16, (int)(0.003 * rate));
		_dl = new float[_look];
		_dr = new float[_look];
		_dbl = new float[_look];
		_dbr = new float[_look];
		_bassPeakRel = (float)Math.Exp(-1 / (0.090 * rate));
		_roomAtk = (float)Math.Exp(-1 / (0.4 * rate));
		_bSlowAtk = (float)Math.Exp(-1 / (0.2 * rate));
		_bSlowRel = (float)Math.Exp(-1 / (4.0 * rate));
		_roomRel = (float)Math.Exp(-1 / (10.0 * rate)); // the bass comes back quickly: it follows the kick, not a beat late
		_subsonic = Biquad.HighPass(rate, speakers ? 28 : 20);
		_tFastAtk = (float)Math.Exp(-1 / (0.002 * rate));
		_tFastRel = (float)Math.Exp(-1 / (0.030 * rate));
		_tSlowAtk = (float)Math.Exp(-1 / (0.040 * rate));
		_tSlowRel = (float)Math.Exp(-1 / (0.200 * rate));
		_tSmooth = (float)Math.Exp(-1 / (0.001 * rate));
		_bassRel = (float)Math.Exp(-1 / (0.200 * rate));
		_peakAtk = (float)Math.Exp(-3.0 / (0.003 * rate)); // reaches the needed gain within the look-ahead
		_peakRel = (float)Math.Exp(-1 / (0.150 * rate));
		Configure(0.5f);
	}

	public void Configure(float k)
	{
		// the bass and the punch come in early: nearly all of it by ~60 %, so from the middle of the slider on it already hits
		float kb = Math.Min(1f, k / 0.6f);
		_voiceGain = 1 + (_speakers ? 0.45f : 0.6f) * k; // up to about +4 dB
		_bandGain = 1 - (_speakers ? 0.08f : 0.12f) * k; // the band only a small step back: its mids must stay
		_airGain = 1 + (_speakers ? 0.27f : 0.38f) * k; // and the highs a little brighter: crisp, in balance with the bass
		_width = 1 + (_speakers ? 0.3f : 0.55f) * k; // and around
		_lift = 1 - 0.12f * k; // room above the music for the kick to hit (the punch is the contrast, not more level) // about as loud as the original: the ear is spared, the balance does the work
		_bassGain = 1 + (_speakers ? 0.75f : 0.8f) * kb; // +4 dB (headphones +5 dB): the clean crossover has no bump of its own, so the lift is all here // the bass present, never lighter than the original
		_transient = (_speakers ? 1.7f : 1.5f) * kb; // how much harder the kick's start hits; on headphones it was 3, and those
		// starts were what kept the bass held back, so the room went to the bass itself instead (12/12/2026)
		if (Math.Abs(k - _configuredK) > 0.005f)
		{
			_configuredK = k;
			_proximity = Biquad.Peaking(_rate, 250, 1.0, (_speakers ? 0.8 : 2.3) * kb); // on speakers barely: 250 Hz is the boxy "plok" a small speaker already has plenty of // +1.5 dB at 250 Hz: the bass's body, above the wet part (100–170 Hz) that stays cut
			_mud = Biquad.Peaking(_rate, 320, 1.0, -2.5 * k); // without the boxy build-up
			_body = Biquad.Peaking(_rate, 170, 0.7, (_speakers ? -2.5 : -6) * kb); // on speakers less: the kick's "thump" a small speaker can play lives here // the low mids that smear over the kick ("wet") come out, so each hit is dry and shakes the ear
			_presence = Biquad.Peaking(_rate, 3500, 0.9, 0.3 * k); // the breath and the lips, without edge
			// the dry kick's body (30–90 Hz); the hit comes from the transient shaper. On headphones at 60 Hz, +12 dB
			// (12/12/2026, chosen by ear): the kick 1.2–3.7 dB louder against the voice on real tracks, peaks at -0.2 dBFS
			_punch = Biquad.Peaking(_rate, 60, 1.0, (_speakers ? 10 : 12) * kb);
			// the pressure on the ear (headphones only: speakers barely play it): the deep sub under the kick, held as long
			// as the note lasts, what makes closed headphones press on the ear. The punch above only lifted 20–45 Hz by 0–3 dB
			// on real tracks (measured 10/12/2026); this adds about 1.5 dB there after the peak control, for 0.2-0.7 dB less voice.
			// Since 12/12/2026 lower and stronger, 30 Hz +12 dB: with the lighter holds the sub comes up 1.5–2.7 dB
			_pressure = Biquad.Peaking(_rate, 30, 0.8, (_speakers ? 0 : 12) * kb);
		}
	}

	public void Clear()
	{
		_hpS.Reset(); _lpS.Reset(); _sideHpS.Reset(); _sideAirS.Reset();
		_hp2S.Reset(); _sideHp2S.Reset(); _bLpS.Reset(); _bLp2S.Reset(); _sideLpS.Reset(); _sideLp2S.Reset();
		_proxS.Reset(); _mudS.Reset(); _presS.Reset(); _punchS.Reset(); _bodyS.Reset(); _sideBodyS.Reset(); _bassBodyS.Reset(); _sideProxS.Reset(); _pressureS.Reset();
		_bassEnv = 0;
		_subS.Reset();
		_tFast = _tSlow = 0; _tGain = 1;
		Array.Clear(_dl); Array.Clear(_dr); Array.Clear(_dbl); Array.Clear(_dbr);
		_dPos = 0; _hold = 0; _bHold = 0; _gTarget = _gCur = 1; _bTarget = _bCur = 1; _room = 1; _bSlow = 1;
	}

	public void Process(float[] src, int srcOffset, float[] dst, int dstOffset, int frames)
	{
		float makeup = _lift / (1 + 0.08f * (_width - 1));
		for (int i = 0; i < frames; i++)
		{
			int si = srcOffset + i * 2, di = dstOffset + i * 2;
			float l = src[si], r = src[si + 1];
			float mid = (l + r) * 0.5f, side = (l - r) * 0.5f;
			// the splits: everything below adds back up to the original centre and side (the bass split with a phase turn only)
			float upper = _hp2S.Process(in _hp, _hpS.Process(in _hp, mid));
			float bass = _bLp2S.Process(in _bassLp, _bLpS.Process(in _bassLp, mid));
			float voice = _lpS.Process(in _lp, upper);
			float rest = upper - voice;
			float bassSide = _sideLp2S.Process(in _bassLp, _sideLpS.Process(in _bassLp, side));
			float sideHigh = _sideHp2S.Process(in _hp, _sideHpS.Process(in _hp, side));
			// the voice: closer, cleaner, a bit louder, the same in both ears
			voice = _presS.Process(in _presence, _bodyS.Process(in _body, _mudS.Process(in _mud, _proxS.Process(in _proximity, voice)))) * _voiceGain;
			// the bass: whole, with the kick's punch, the same in both ears
			// the bass's own upper part (100–150 Hz) is where it gets "wet": the same cut as the rest, so only the dry sub hits
			bass = _punchS.Process(in _punch, _pressureS.Process(in _pressure, _bassBodyS.Process(in _body, _subS.Process(in _subsonic, bass)))) * _bassGain;
			// the punch: bring up only the start of each kick
			float tb = Math.Abs(bass);
			_tFast = tb > _tFast ? tb + (_tFast - tb) * _tFastAtk : tb + (_tFast - tb) * _tFastRel;
			_tSlow = tb > _tSlow ? tb + (_tSlow - tb) * _tSlowAtk : tb + (_tSlow - tb) * _tSlowRel;
			float hit = _tFast > _tSlow ? Math.Min(1f, 2f * (_tFast - _tSlow) / (_tSlow + 0.005f)) : 0f;
			float tg = 1 + _transient * _bSlow * hit; // when the bass is already held back, a harder start only feeds the control
			_tGain = tg + (_tGain - tg) * _tSmooth;
			bass *= _tGain;
			// the bass compressor: the boosted bass keeps its weight, its peaks come down slowly and smoothly
			float ab = Math.Abs(bass);
			_bassEnv = ab > _bassEnv ? ab + (_bassEnv - ab) * _bassAtk : ab + (_bassEnv - ab) * _bassRel;
			// measured after the room: when the song is already turned down for the kick, the bass isn't squeezed a second time
			float envRoom = _bassEnv * _room;
			if (envRoom > _bassThreshold)
			{
				bass *= (_bassThreshold + (envRoom - _bassThreshold) / _bassRatio) / envRoom;
			}
			float bassL = bass + bassSide, bassR = bass - bassSide;
			// the band: a step back and wider
			// the centre above the voice band is the air; on the sides, the part above 7 kHz is too
			float sideUp = sideHigh, sideAir = _sideAirS.Process(in _air, sideUp);
			sideUp = _sideProxS.Process(in _proximity, _sideBodyS.Process(in _body, sideUp)); // the instruments on the sides get the same shape
			float bandMid = rest * _airGain, bandSide = (sideAir * _airGain + (sideUp - sideAir) * _bandGain) * _width;
			float restL = (bandMid + bandSide + voice) * makeup, restR = (bandMid - bandSide + voice) * makeup;
			float bL = bassL * makeup, bR = bassR * makeup;
			// the slow room for the kick, from what the whole sample would need
			float whole = Math.Max(Math.Abs(restL + bL), Math.Abs(restR + bR)) * _room;
			float roomNeed = whole > PeakCeiling ? Math.Max(RoomFloor, _room * PeakCeiling / whole) : 1f;
			_room = roomNeed < _room ? roomNeed + (_room - roomNeed) * _roomAtk : 1 + (_room - 1) * _roomRel;
			restL *= _room; restR *= _room; bL *= _room * _bSlow; bR *= _room * _bSlow;
			// first the bass: how far it must come down so that, with the rest as it is, the sample stays under the ceiling
			float needB = Math.Max(BassFloor, Math.Min(BassRoom(restL, bL), BassRoom(restR, bR)));
			if (needB <= _bTarget)
			{
				_bTarget = needB;
				_bHold = _look;
			}
			else if (_bHold > 0)
			{
				_bHold--;
			}
			else
			{
				_bTarget = 1 + (_bTarget - 1) * _bassPeakRel;
			}
			_bSlow = needB < 0.99f
				? Math.Max(BassSlowFloor, _bSlow * needB) + (_bSlow - Math.Max(BassSlowFloor, _bSlow * needB)) * _bSlowAtk
				: 1 + (_bSlow - 1) * _bSlowRel;
			_bCur = _bTarget < _bCur ? _bTarget + (_bCur - _bTarget) * _peakAtk : _bTarget;
			// then the whole mix, only for what the bass alone could not fix
			float outL = restL + bL * needB, outR = restR + bR * needB;
			// the peak control, looking 3 ms ahead: the gain this sample will need is known before it is played
			float ap = Math.Max(Math.Abs(outL), Math.Abs(outR));
			float need = ap > PeakCeiling ? PeakCeiling / ap : 1f;
			if (need <= _gTarget)
			{
				_gTarget = need;
				_hold = _look; // keep it down at least until this peak has gone out
			}
			else if (_hold > 0)
			{
				_hold--;
			}
			else
			{
				_gTarget = 1 + (_gTarget - 1) * _peakRel; // then let go slowly (150 ms)
			}
			_gCur = _gTarget < _gCur ? _gTarget + (_gCur - _gTarget) * _peakAtk : _gTarget;
			float dlv = _dl[_dPos] + _dbl[_dPos] * _bCur, drv = _dr[_dPos] + _dbr[_dPos] * _bCur;
			_dl[_dPos] = restL;
			_dr[_dPos] = restR;
			_dbl[_dPos] = bL;
			_dbr[_dPos] = bR;
			if (++_dPos >= _look) _dPos = 0;
			dst[di] = dlv * _gCur;
			dst[di + 1] = drv * _gCur;
		}
		_hpS.Sanitize(); _lpS.Sanitize(); _sideHpS.Sanitize(); _sideAirS.Sanitize();
		_hp2S.Sanitize(); _sideHp2S.Sanitize(); _bLpS.Sanitize(); _bLp2S.Sanitize(); _sideLpS.Sanitize(); _sideLp2S.Sanitize();
		_proxS.Sanitize(); _mudS.Sanitize(); _presS.Sanitize(); _punchS.Sanitize(); _bodyS.Sanitize(); _sideBodyS.Sanitize(); _bassBodyS.Sanitize(); _sideProxS.Sanitize(); _pressureS.Sanitize();
		_subS.Sanitize();
		if (!float.IsFinite(_bassEnv) || !float.IsFinite(_gCur) || !float.IsFinite(_gTarget) || !float.IsFinite(_tGain) || !float.IsFinite(_bCur) || !float.IsFinite(_bTarget) || !float.IsFinite(_room) || !float.IsFinite(_bSlow))
		{
			_bassEnv = 0; _gTarget = _gCur = 1; _bTarget = _bCur = 1; _room = 1; _bSlow = 1; _tFast = _tSlow = 0; _tGain = 1;
		}
	}

	/// <summary>The bass gain (0–1) that keeps rest + gain × bass under the ceiling (0 when the rest alone is over it).</summary>
	private float BassRoom(float rest, float bass)
	{
		float sum = rest + bass;
		if (Math.Abs(sum) <= PeakCeiling || Math.Abs(bass) < 1e-6f)
		{
			return 1f;
		}
		float g = (Math.Sign(sum) * PeakCeiling - rest) / bass;
		return Math.Clamp(g, 0f, 1f);
	}
}
