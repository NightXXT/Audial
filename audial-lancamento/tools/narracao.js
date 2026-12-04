// Mede os arquivos da narração (01, 02, … um por linha de narracao/roteiro.txt) e escreve narracao.js com a duração e o começo de cada frase.
//   node tools/narracao.js            usa narracao/NN.mp3 (ElevenLabs); se faltar, narracao/provisoria/NN.wav
// As cenas e a trilha leem esse arquivo, então trocar a voz só pede rodar isto de novo.
const fs = require('fs'), path = require('path'), { execFileSync } = require('child_process');
const root = path.join(__dirname, '..');
const ff = process.env.FFMPEG_PATH || 'ffmpeg';
const out = [];
// tempos medidos de cada palavra (tools/alinhar.js), quando a locução veio de narracao/completa.mp3
const PAL = fs.existsSync(path.join(root, 'narracao', 'palavras.json')) ? JSON.parse(fs.readFileSync(path.join(root, 'narracao', 'palavras.json'), 'utf8')) : null;
const linhas = fs.readFileSync(path.join(root, 'narracao', 'roteiro.txt'), 'utf8').split(String.fromCharCode(10)).filter((l) => l.trim());
for (let i = 1; i <= linhas.length; i++) {
  const n = String(i).padStart(2, '0');
  const cands = [`narracao/${n}.mp3`, `narracao/${n}.wav`, `narracao/provisoria/${n}.wav`];
  const file = cands.find((f) => fs.existsSync(path.join(root, f)));
  if (!file) throw new Error(`falta a narração ${n}`);
  const err = require('child_process').spawnSync(ff, ['-hide_banner', '-nostats', '-i', path.join(root, file), '-af', 'silencedetect=noise=-38dB:d=0.16', '-f', 'null', '-'], { encoding: 'utf8' }).stderr;
  const dur = +/Duration: (\d+):(\d+):([\d.]+)/.exec(err).slice(1).reduce((a, x, k) => a + x * [3600, 60, 1][k], 0);
  const starts = [...err.matchAll(/silence_start: ([\d.e-]+)/g)].map((x) => +x[1]);
  const ends = [...err.matchAll(/silence_end: ([\d.e-]+)/g)].map((x) => +x[1]);
  // a fala: do fim do primeiro silêncio (se começar em 0) até o começo do último (se for até o fim)
  let head = 0, tail = dur;
  const sil = starts.map((s, k) => [s, ends[k] ?? dur]);
  if (sil.length && sil[0][0] <= 0.02) head = sil.shift()[1];
  if (sil.length && sil[sil.length - 1][1] >= dur - 0.02) tail = sil.pop()[0];
  // cada pausa no meio marca o começo de uma frase nova (o tempo é relativo ao começo da fala)
  const phrases = [0, ...sil.filter(([a, b]) => b - a >= 0.15).map(([, b]) => +(b - head).toFixed(3))];
  const words = PAL && file === `narracao/${n}.wav` && PAL[i - 1] ? PAL[i - 1].words.map((w) => ({ c: w.c, w: w.w, t: +Math.max(0, w.t - head).toFixed(3) })) : null;
  out.push({ file, head: +head.toFixed(3), speech: +(tail - head).toFixed(3), phrases, words });
  console.log(`${n}  ${file.padEnd(28)} fala ${(tail - head).toFixed(2)}s  frases em ${phrases.map((p) => p.toFixed(2)).join(' ')}`);
}
fs.writeFileSync(path.join(root, 'narracao.js'), `// gerado por tools/narracao.js — não editar à mão\n(function () { const N = ${JSON.stringify(out, null, 1)};\n  if (typeof module !== 'undefined') module.exports = N; else globalThis.NARRACAO = N; })();\n`);
