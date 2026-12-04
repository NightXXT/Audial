// Corta narracao/completa.mp3 (a locução inteira, ElevenLabs) em um arquivo por parágrafo e acha o
// tempo de CADA PALAVRA nela. Sem reconhecimento de fala: a voz Maria do Windows fala o mesmo texto
// (narracao/ref, gerada por narracao/ref.ps1) e informa o tempo exato de cada palavra; as duas vozes
// são comparadas quadro a quadro (MFCC) e alinhadas por DTW, e os tempos da Maria viram tempos da locução.
//   node tools/alinhar.js     -> narracao/01.wav … NN.wav + narracao/palavras.json
const fs = require('fs'), path = require('path'), { spawnSync } = require('child_process');
const root = path.join(__dirname, '..');
const SR = 16000, HOP = 160, WIN = 400, NFFT = 512, NMEL = 26, NCEP = 13;

function decode(file) {
  const r = spawnSync('ffmpeg', ['-v', 'error', '-i', file, '-ac', '1', '-ar', String(SR), '-f', 'f32le', '-'], { maxBuffer: 2 ** 30 });
  if (r.status !== 0) throw new Error('não deu para ler ' + file);
  return new Float32Array(r.stdout.buffer.slice(r.stdout.byteOffset, r.stdout.byteOffset + r.stdout.length));
}
// ---------- MFCC ----------
const hann = Float32Array.from({ length: WIN }, (_, i) => 0.5 - 0.5 * Math.cos((2 * Math.PI * i) / (WIN - 1)));
const mel = (f) => 2595 * Math.log10(1 + f / 700), imel = (m) => 700 * (10 ** (m / 2595) - 1);
const bins = Array.from({ length: NMEL + 2 }, (_, i) => Math.floor(((NFFT + 1) * imel(mel(80) + (i * (mel(7600) - mel(80))) / (NMEL + 1))) / SR));
function fft(re, im) {
  const n = re.length;
  for (let i = 1, j = 0; i < n; i++) { let b = n >> 1; for (; j & b; b >>= 1) j ^= b; j ^= b; if (i < j) { [re[i], re[j]] = [re[j], re[i]]; [im[i], im[j]] = [im[j], im[i]]; } }
  for (let len = 2; len <= n; len <<= 1) { const a = (-2 * Math.PI) / len, wr = Math.cos(a), wi = Math.sin(a); for (let i = 0; i < n; i += len) { let cr = 1, ci = 0; for (let k = 0; k < len / 2; k++) { const ur = re[i + k], ui = im[i + k], vr = re[i + k + len / 2] * cr - im[i + k + len / 2] * ci, vi = re[i + k + len / 2] * ci + im[i + k + len / 2] * cr; re[i + k] = ur + vr; im[i + k] = ui + vi; re[i + k + len / 2] = ur - vr; im[i + k + len / 2] = ui - vi; const t = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = t; } } }
}
function mfcc(x) {
  const n = Math.max(0, Math.floor((x.length - WIN) / HOP) + 1), out = [], en = [];
  const re = new Float64Array(NFFT), im = new Float64Array(NFFT);
  for (let f = 0; f < n; f++) {
    re.fill(0); im.fill(0); let e = 0;
    for (let i = 0; i < WIN; i++) { const v = x[f * HOP + i] - 0.97 * (x[f * HOP + i - 1] || 0); re[i] = v * hann[i]; e += x[f * HOP + i] ** 2; }
    fft(re, im);
    const pw = new Float64Array(NFFT / 2 + 1); for (let k = 0; k <= NFFT / 2; k++) pw[k] = re[k] ** 2 + im[k] ** 2;
    const lm = new Float64Array(NMEL);
    for (let m = 1; m <= NMEL; m++) { let s = 0; for (let k = bins[m - 1]; k < bins[m + 1]; k++) { const w = k < bins[m] ? (k - bins[m - 1]) / Math.max(1, bins[m] - bins[m - 1]) : (bins[m + 1] - k) / Math.max(1, bins[m + 1] - bins[m]); s += w * pw[k]; } lm[m - 1] = Math.log(s + 1e-10); }
    const c = new Float32Array(NCEP); for (let q = 0; q < NCEP; q++) { let s = 0; for (let m = 0; m < NMEL; m++) s += lm[m] * Math.cos((Math.PI * q * (m + 0.5)) / NMEL); c[q] = s; }
    out.push(c); en.push(10 * Math.log10(e / WIN + 1e-12));
  }
  // normaliza cada coeficiente (média 0, desvio 1) só sobre os quadros com voz, para comparar vozes diferentes
  const top = [...en].sort((a, b) => b - a)[Math.floor(en.length * 0.1)] || 0;
  const voiced = en.map((e) => e > top - 35);
  for (let q = 0; q < NCEP; q++) { let s = 0, s2 = 0, k = 0; out.forEach((c, i) => { if (voiced[i]) { s += c[q]; s2 += c[q] ** 2; k++; } }); const mu = s / k, sd = Math.sqrt(s2 / k - mu * mu) || 1; out.forEach((c) => { c[q] = (c[q] - mu) / sd; }); }
  return { c: out, voiced };
}

// ---------- referência: as 17 falas da Maria, coladas com 0,4 s de silêncio ----------
const linhas = fs.readFileSync(path.join(root, 'narracao', 'roteiro.txt'), 'utf8').split(String.fromCharCode(10)).map((l) => l.trim()).filter(Boolean);
const GAPREF = 0.4;
let refAudio = [], refWords = [], refPara = [], off = 0;
linhas.forEach((_, i) => {
  const n = String(i + 1).padStart(2, '0');
  const x = decode(path.join(root, 'narracao', 'ref', n + '.wav'));
  const words = fs.readFileSync(path.join(root, 'narracao', 'ref', n + '.tsv'), 'utf8').trim().split('\n').map((l) => { const [t, c, w] = l.split('\t'); return { t: +t / 1000, c: +c, w }; });
  // fim da fala: último trecho acima do ruído
  let end = x.length; while (end > 0 && Math.abs(x[end - 1]) < 0.01) end--;
  refPara.push({ a: off + words[0].t, b: off + end / SR });
  words.forEach((w) => refWords.push({ p: i, c: w.c, w: w.w, t: off + w.t }));
  refAudio.push(x, new Float32Array(Math.round(GAPREF * SR)));
  off += x.length / SR + GAPREF;
});
const refX = new Float32Array(refAudio.reduce((s, a) => s + a.length, 0)); { let o = 0; for (const a of refAudio) { refX.set(a, o); o += a.length; } }
const jesX = decode(path.join(root, 'narracao', 'completa.mp3'));
const R = mfcc(refX), J = mfcc(jesX);
const N = R.c.length, M = J.c.length;
console.log(`referência ${(N / 100).toFixed(1)} s · locução ${(M / 100).toFixed(1)} s`);

// ---------- DTW com faixa em volta da diagonal ----------
const BAND = 900; // ±9 s
const dist = (i, j) => { const a = R.c[i], b = J.c[j]; let s = 0; for (let q = 1; q < NCEP; q++) s += (a[q] - b[q]) ** 2; s = Math.sqrt(s); if (R.voiced[i] !== J.voiced[j]) s += 3; return s; };
const center = (i) => Math.round((i * (M - 1)) / (N - 1));
const lo = (i) => Math.max(0, center(i) - BAND), hi = (i) => Math.min(M - 1, center(i) + BAND);
const W = 2 * BAND + 1;
const back = new Uint8Array(N * W); // 0 diag, 1 de cima (i-1), 2 da esquerda (j-1)
let prev = new Float64Array(M).fill(Infinity), cur = new Float64Array(M).fill(Infinity);
for (let i = 0; i < N; i++) {
  cur.fill(Infinity);
  for (let j = lo(i); j <= hi(i); j++) {
    const d = dist(i, j);
    if (i === 0 && j === 0) { cur[j] = d; continue; }
    let best = Infinity, b = 0;
    if (i > 0 && j > 0 && prev[j - 1] + 2 * d < best) { best = prev[j - 1] + 2 * d; b = 0; }
    if (i > 0 && prev[j] + d < best) { best = prev[j] + d; b = 1; }
    if (j > 0 && cur[j - 1] + d < best) { best = cur[j - 1] + d; b = 2; }
    cur[j] = best; back[i * W + (j - lo(i))] = b;
  }
  [prev, cur] = [cur, prev];
}
const map = new Int32Array(N).fill(-1);
{ let i = N - 1, j = M - 1; while (i >= 0 && j >= 0) { if (map[i] < 0 || j < map[i]) map[i] = j; if (i === 0 && j === 0) break; const b = back[i * W + (j - lo(i))]; if (b === 0) { i--; j--; } else if (b === 1) i--; else j--; } }
const toJ = (t) => map[Math.min(N - 1, Math.max(0, Math.round(t * 100)))] / 100;

// ---------- parágrafos: começo na 1ª palavra, fim no fim da fala; acerta nas bordas de silêncio ----------
const jv = J.voiced;
const snapStart = (t) => { let f = Math.round(t * 100); for (let k = 0; k < 25 && f > 0 && jv[f - 1]; k++) f--; return f / 100; };
const snapEnd = (t) => { let f = Math.round(t * 100); for (let k = 0; k < 25 && f < M - 1 && jv[f]; k++) f++; return f / 100; };
const paras = refPara.map((p) => ({ a: snapStart(toJ(p.a)), b: snapEnd(toJ(p.b)) }));
// o fim de cada parágrafo vai até a última fala antes do próximo (nada da voz fica de fora)
for (let i = 0; i < paras.length; i++) {
  let f = i < paras.length - 1 ? Math.round(paras[i + 1].a * 100) - 1 : M - 1;
  while (f > 0 && !jv[f]) f--;
  paras[i].b = Math.max(paras[i].b, (f + 1) / 100);
}
for (let i = 1; i < paras.length; i++) if (paras[i].a < paras[i - 1].b) { const m = (paras[i].a + paras[i - 1].b) / 2; paras[i - 1].b = m; paras[i].a = m; }
const dur = jesX.length / SR;
const out = paras.map((p, i) => {
  const a = Math.max(0, p.a - 0.05), b = Math.min(dur, p.b + 0.1);
  const n = String(i + 1).padStart(2, '0');
  spawnSync('ffmpeg', ['-v', 'error', '-y', '-ss', String(a), '-to', String(b), '-i', path.join(root, 'narracao', 'completa.mp3'), '-af', 'afade=t=in:d=0.02,areverse,afade=t=in:d=0.04,areverse', path.join(root, 'narracao', n + '.wav')]);
  const words = refWords.filter((w) => w.p === i).map((w) => ({ c: w.c, w: w.w, t: +(Math.max(0, toJ(w.t) - a)).toFixed(3) }));
  console.log(n, a.toFixed(2), '→', b.toFixed(2), words.map((w) => `${w.w}@${w.t.toFixed(2)}`).join(' '));
  return { a: +a.toFixed(3), b: +b.toFixed(3), words };
});
fs.writeFileSync(path.join(root, 'narracao', 'palavras.json'), JSON.stringify(out, null, 1));
