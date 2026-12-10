// A TRILHA: a música (assets/musica.m4a, feita no Suno) por baixo da locução, começando no ponto que
// faz os drops dela caírem no "chegou no Android!" e no "Audial!" (score.js). Por cima, só efeitos sem
// nota (pops, cliques, whooshes, impactos), para não desafinar com a música.
//   node song.js            -> out/music.wav       (STEMS=1 grava as trilhas separadas, LUFS=-14 muda a loudness)
const path = require('path');
const { SR, Bus } = require('./engine/audio/dsp');
const I = require('./engine/audio/instruments');
const MIX = require('./engine/audio/mix');
const sc = require('./score');
const { P, ev, drop, WALL, DURATION, SONG_START } = sc;

const N = Math.ceil(DURATION * SR);
const fx = new Bus(N);
const a = (id) => ev[id].at;

// ---------- a música ----------
const music = MIX.loadAudio(path.join(__dirname, 'assets', 'musica.m4a'), { at: -SONG_START, length: DURATION });
{ const n = Math.round(0.4 * SR); for (let i = 0; i < n; i++) { const g = i / n; music.L[i] *= g; music.R[i] *= g; } }

// ---------- os efeitos das palavras ----------
P.forEach((p, i) => { if (i > 0 && p.id !== 'android' && p.id !== 'audial') fx.addMono(I.paperFwip(1 + (i % 4) * 0.15), p.cut - 0.06, 0.12); });
fx.addMono(I.boing(), a('ei').ei - 0.02, 0.2);
fx.addMono(I.pop(1600), a('ei').audial, 0.25);
for (let i = 0; i < 8; i++) fx.addMono(I.pop(1100 + i * 120), a('estilos').estilos + 0.1 + i * 0.12, 0.13, -0.4 + i * 0.1);
fx.addMono(I.pop(2000), a('estilos').pronto, 0.22);
fx.addMono(I.tvClick(), a('mix').mix, 0.25);
fx.addMono(I.subBoom(1.0, 90, 36), a('mix').bum, 0.5); fx.addMono(I.thud(90, 0.2), a('mix').bum, 0.45);
for (let i = 0; i < 7; i++) fx.addMono(I.pop(900 + i * 150), a('mix').fila - 0.1 + i * 0.07, 0.1, -0.4 + i * 0.12);
['brasil', 'mundo', 'oficiais'].forEach((k, i) => { fx.addMono(I.noiseSweep(0.25, 1200, 6000, { pink: true }), a('paradas')[k] - 0.25, 0.07); fx.addMono(I.pop(1300 + i * 250), a('paradas')[k] - 0.05, 0.2); });
fx.addMono(I.thud(120, 0.15), a('paradas').tudo - 0.1, 0.35);
fx.addMono(I.bwomp(), a('sala').chato, 0.16);
fx.addMono(I.pop(1500), a('sala').sala, 0.2); fx.addMono(I.pop(1700), a('sala').discord, 0.2);
fx.addMono(I.tvClick(), a('entrar').entrar, 0.32);
fx.addMono(I.pop(1900), a('entrar').pronto, 0.2);
fx.addMono(I.thud(110, 0.15), a('entrar').junto - 0.05, 0.3);
fx.addMono(I.paperFwip(1.2), a('live').bota - 0.05, 0.22);
fx.addMono(I.noiseSweep(1.0, 7000, 150, { pink: true, shape: (x) => 1 - x }), a('temas').engolindo, 0.12);
fx.addMono(I.subBoom(1.2, 70, 30), a('temas').engolindo + 0.7, 0.28);
fx.addMono(I.pop(2100), a('temas').lindo + 0.2, 0.2);
fx.addMono(I.scratch(0.35), ev.pera.cut - 0.05, 0.22);
// o drop do Android: impacto e fogos por cima do drop da música
fx.addMono(I.subBoom(1.4, 85, 32), drop, 0.45); fx.addMono(I.crash(7), drop, 0.18);
for (let i = 0; i < 5; i++) fx.addMono(I.fireworkBurst(30 + i, 0.8), drop + 0.15 + i * 0.22, 0.08, -0.6 + i * 0.3);
WALL.forEach((tt) => fx.addMono(I.noiseSweep(0.3, 1500, 7000, { pink: true }), tt - 0.3, 0.08));
for (let i = 0; i < 5; i++) fx.addMono(I.pop(1000 + i * 180), a('cores').cada + i * 0.1, 0.16, -0.45 + i * 0.22);
fx.addMono(I.tvClick(), a('bloqueio').bloqueou + 0.15, 0.3); fx.addMono(I.boing(), a('bloqueio').nem, 0.14);
fx.addMono(I.paperFwip(1.6), a('velhinho').levinho, 0.2); fx.addMono(I.noiseSweep(0.25, 2000, 9000, { pink: true }), a('velhinho').rapidinho, 0.12);
fx.addMono(I.pop(1800), a('velhinho').bateria + 0.2, 0.2);
['graca', 'conta', 'anuncio', 'rastreamento'].forEach((k) => fx.addMono(I.thud(110, 0.15), a('gratis')[k] - 0.1, 0.4));
['portugues', 'ingles'].forEach((k, i) => { fx.addMono(I.paperFwip(1.1 + i * 0.3), a('idiomas')[k], 0.22); fx.addMono(I.pop(1500 + i * 300), a('idiomas')[k] + 0.1, 0.16); });
fx.addMono(I.subBoom(1.0, 80, 36), ev.audial.cut, 0.35);
for (let i = 0; i < 4; i++) fx.addMono(I.fireworkBurst(50 + i, 0.9), ev.audial.cut + 0.2 + i * 0.3, 0.08, -0.5 + i * 0.33);
fx.addMono(I.pop(1800), a('baixa').url, 0.22);

// ---------- a locução ----------
const voice = new Bus(N);
for (const p of P) MIX.loadAudio(path.join(__dirname, p.arquivo), { at: p.voz - p.head, length: DURATION }).mixInto(voice, 1);

MIX.duck([music], voice, { depth: 0.6, release: 0.4 });

const stems = { music, fx, voice };
const GAIN = { music: 0.2, fx: 0.6, voice: 1.5 };
const mix = MIX.mixdown(stems, GAIN, { stemDir: process.env.STEMS ? path.join(__dirname, 'out') : null });
MIX.highpass(mix, 30);
MIX.fadeOut(mix, DURATION - 2.2, DURATION);
const res = MIX.master(mix, 0.8, undefined, { lufs: process.env.LUFS ? +process.env.LUFS : -14 });
MIX.writeWav(path.join(__dirname, 'out', 'music.wav'), mix);
console.log(`out/music.wav  ${DURATION.toFixed(1)}s  ${res.lufs.toFixed(1)} LUFS  música a partir de ${SONG_START.toFixed(2)}s`);
