// AUDIAL — vídeo de lançamento (16:9), festivo. Dezessete parágrafos de narração, uma cena por parágrafo.
// Os tempos vêm de narracao.js (gerado por tools/narracao.js a partir dos MP3 da narração): cada cena
// corta numa batida, a voz entra logo depois, e cada momento da cena cai numa PALAVRA do texto
// (ancorada nas pausas reais da fala). Trocar a narração = rodar tools/narracao.js de novo.
(function () {
  const node = typeof require !== 'undefined';
  const U = node ? require('./engine/util') : globalThis.U;
  const MU = node ? require('./engine/music') : globalThis.MUSIC;
  const NARR = node ? require('./narracao') : globalThis.NARRACAO;
  const { m, makeClock } = MU;

  const FPS = 60;
  const FORMAT = '16:9';
  const STYLE = 'flat';
  const [W, H] = U.formatSize(FORMAT);
  const SAFE = U.safeArea(W, H);
  const BPM = 120;
  const A = makeClock({ bpm: BPM, offset: 0 });
  const { BEAT, BAR } = A;
  const snap = (t, step = BEAT) => Math.ceil(t / step - 1e-6) * step;

  // o roteiro sem as tags de voz; "marcas" = a palavra onde cada coisa acontece na tela
  const ROTEIRO = [
    { id: 'ei', texto: 'Ei! Seu app de música sabe do que você gosta? O Audial sabe!', marcas: { ei: 'Ei', seu: 'Seu', gosta: 'gosta', audial: 'Audial', sabe: 'sabe!' } },
    { id: 'estilos', texto: 'Escolhe seus estilos... e pronto! Ele monta tudo pra você.', marcas: { estilos: 'estilos', pronto: 'pronto', monta: 'monta' } },
    { id: 'mix', texto: 'Curtiu uma música? Toca no Mix desta música... e bum! Uma fila inteira no mesmo clima!', marcas: { curtiu: 'Curtiu', toca: 'Toca', mix: 'Mix', bum: 'bum', fila: 'fila' } },
    { id: 'paradas', texto: 'Parada do Brasil, parada do mundo, playlists oficiais... tá tudo lá!', marcas: { brasil: 'Brasil', mundo: 'mundo', oficiais: 'playlists', tudo: 'tudo' } },
    { id: 'sala', texto: 'E ouvir sozinho é chato, né? Abre uma sala e chama a galera pelo Discord!', marcas: { sozinho: 'sozinho', chato: 'chato', sala: 'Abre', galera: 'galera', discord: 'Discord' } },
    { id: 'entrar', texto: 'O amigo clica em Entrar... e pronto! Todo mundo junto, no mesmo segundo!', marcas: { clica: 'clica', entrar: 'Entrar', pronto: 'pronto', junto: 'Todo', segundo: 'mesmo segundo' } },
    { id: 'live', texto: 'Faz live? Então bota o Audial na tela!', marcas: { live: 'live', bota: 'bota', tela: 'tela' } },
    { id: 'temas', texto: 'Rosas desabrochando a cada música! Um buraco negro engolindo a faixa! Fica lindo demais!', marcas: { rosas: 'Rosas', buraco: 'buraco', engolindo: 'engolindo', lindo: 'Fica' } },
    { id: 'pera', texto: 'Mas pera aí... e o celular?', marcas: { pera: 'pera', celular: 'celular' } },
    { id: 'android', texto: 'O Audial chegou no Android!', marcas: { chegou: 'chegou', android: 'Android' } },
    { id: 'cores', texto: 'Ele pega as cores do seu papel de parede! Cada celular, um Audial diferente!', marcas: { cores: 'cores', papel: 'papel', cada: 'Cada', diferente: 'diferente' } },
    { id: 'bloqueio', texto: 'Bloqueou a tela? A música nem liga! Continua tocando!', marcas: { bloqueou: 'Bloqueou', nem: 'nem liga', continua: 'Continua' } },
    { id: 'velhinho', texto: 'E roda até naquele celular velhinho! Levinho, rapidinho... e a bateria agradece!', marcas: { roda: 'roda', velhinho: 'velhinho', levinho: 'Levinho', rapidinho: 'rapidinho', bateria: 'bateria' } },
    { id: 'gratis', texto: 'De graça! Sem conta! Sem anúncio! Sem rastreamento!', marcas: { graca: 'graça', conta: 'Sem conta', anuncio: 'Sem anúncio', rastreamento: 'Sem rastreamento' } },
    { id: 'idiomas', texto: 'No PC e no celular... em português ou em inglês!', marcas: { pc: 'PC', celular: 'celular', portugues: 'português', ingles: 'inglês' } },
    { id: 'audial', texto: 'Audial! A sua música, do seu jeito!', marcas: { audial: 'Audial', sua: 'A sua', jeito: 'jeito' } },
    { id: 'baixa', texto: 'Baixa grátis em audial ponto com ponto br!', marcas: { baixa: 'Baixa', url: 'audial' } },
  ];

  // onde cai cada palavra: as pausas da fala ancoram os fins de frase (. ! ? …); entre elas, pelo
  // número de letras. Se a voz pausou em menos lugares, cada pausa vai para o fim de frase mais perto.
  function wordTimes(r, n) {
    const tx = r.texto, len = tx.length;
    const bounds = []; const re = /(\.\.\.|[.!?…])\s+/g; let mm;
    while ((mm = re.exec(tx))) bounds.push(mm.index + mm[0].length);
    const lin = (c) => (c / len) * n.speech;
    const anchors = [[0, 0]];
    const used = new Set();
    for (const p of n.phrases.slice(1)) {
      let best = -1, bd = 1e9;
      bounds.forEach((b, i) => { const d = Math.abs(lin(b) - p); if (!used.has(i) && d < bd) { bd = d; best = i; } });
      if (best >= 0 && bd < n.speech * 0.25) { used.add(best); anchors.push([bounds[best], p]); }
    }
    anchors.push([len, n.speech]); anchors.sort((a, b) => a[0] - b[0]);
    const at = (c) => { for (let i = 1; i < anchors.length; i++) { const [c0, t0] = anchors[i - 1], [c1, t1] = anchors[i]; if (c <= c1) return t0 + ((c - c0) / Math.max(1, c1 - c0)) * (t1 - t0); } return n.speech; };
    // com os tempos medidos de cada palavra (tools/alinhar.js), usa-os direto
    const byWord = (c) => { if (!n.words || !n.words.length) return null; let w = n.words[0]; for (const x of n.words) if (x.c <= c) w = x; return w.t; };
    const out = {}; let from = 0;
    for (const [k, w] of Object.entries(r.marcas)) { let c = tx.indexOf(w, from); if (c < 0) c = tx.indexOf(w); if (c < 0) throw new Error(`marca "${w}" não está no texto de ${r.id}`); from = c + 1; const bw = byWord(c); out[k] = bw ?? at(c); }
    return out;
  }

  // ---------- a música (assets/musica.m4a, analisada em beats.js) ----------
  // Os cortes caem nas batidas reais dela. Dois momentos ficam presos nos drops da música:
  // "O Audial chegou no Android!" no drop da batida DROP_A e o cartão "Audial!" no da batida DROP_B.
  const SONG = node ? require('./beats.js') : globalThis.ANALYSIS;
  const SB = SONG.beats;
  const DROP_A = 131, DROP_B = 195; // índices das batidas (o bumbo volta com tudo)
  const GAP = 0.3; // respiro mínimo depois de cada parágrafo
  const LEAD = 0.1; // a voz entra logo depois do corte
  function montar(start, extra) {
    const VB = SB.map((x) => x - start);
    const snapB = (tt) => VB.find((x) => x >= tt - 1e-6) ?? tt;
    const P = []; let t = 1.0;
    ROTEIRO.forEach((r, i) => {
      const n = NARR[i];
      if (!n) throw new Error(`falta a narração ${i + 1}`);
      let cut = i === 0 ? snapB(t) : snapB(t + (extra[i] || 0));
      if (r.id === 'android') cut = SB[DROP_A] - start;
      if (r.id === 'audial' && extra.alvoB) cut = SB[DROP_B] - start;
      const voz = cut + LEAD, rel = wordTimes(r, n);
      const at = Object.fromEntries(Object.entries(rel).map(([k, v]) => [k, voz + v]));
      P.push({ ...r, i, cut, voz, fim: voz + n.speech, at, arquivo: n.file, head: n.head });
      t = voz + n.speech + GAP;
    });
    return { P, VB };
  }
  // 1) acha o começo da música para o drop A cair logo depois do "e o celular?"
  let start = SB[DROP_A] - 48, M;
  for (let it = 0; it < 8; it++) {
    M = montar(start, {});
    const iA = ROTEIRO.findIndex((r) => r.id === 'android');
    const need = M.P[iA - 1].fim + 0.35;
    const have = SB[DROP_A] - start;
    if (have >= need && have - need < 0.6) break;
    start = SB[DROP_A] - need - 0.1;
  }
  // 2) espalha a folga entre o Android e o "Audial!" para o cartão final cair no drop B
  {
    const iA = ROTEIRO.findIndex((r) => r.id === 'android'), iB = ROTEIRO.findIndex((r) => r.id === 'audial');
    const natural = M.P[iB].cut, alvo = SB[DROP_B] - start;
    if (alvo >= natural - 0.05 && alvo - natural < 4) {
      const ex = { alvoB: true }; const k = iB - iA;
      for (let i = iA + 1; i < iB; i++) ex[i] = (alvo - natural) / k; // cada respiro ganha um pedaço da folga
      M = montar(start, ex);
    }
  }
  const P = M.P, VB = M.VB;
  const SONG_START = start;
  const beatU = (tt) => { let i = 0, lo = 0, hi = VB.length - 1; while (lo <= hi) { const md = (lo + hi) >> 1; if (VB[md] <= tt) { i = md; lo = md + 1; } else hi = md - 1; } const d = (VB[i + 1] ?? VB[i] + BEAT) - VB[i]; return clamp01((tt - VB[i]) / d); };
  function clamp01(x) { return x < 0 ? 0 : x > 1 ? 1 : x; }
  const snapB = (tt) => VB.find((x) => x >= tt - 1e-6) ?? tt;
  const ev = Object.fromEntries(P.map((p) => [p.id, p]));
  const drop = ev.android.cut;
  const silencio = [drop - 0.3, drop];
  const DURATION = +(ev.baixa.fim + 3.2).toFixed(3);
  const S = {};
  P.forEach((p, i) => { S[p.id] = [i === 0 ? 0 : p.cut, i < P.length - 1 ? P[i + 1].cut : DURATION]; });

  // harmonia: Dó maior, alegre, C G Am F (um acorde por compasso)
  const CH = {
    C: { notes: ['E4', 'G4', 'C5'], bass: 'C2' }, G: { notes: ['D4', 'G4', 'B4'], bass: 'G1' },
    Am: { notes: ['E4', 'A4', 'C5'], bass: 'A1' }, F: { notes: ['F4', 'A4', 'C5'], bass: 'F1' },
  };
  const LOOP = ['C', 'G', 'Am', 'F'];
  const chordAt = (tt) => CH[LOOP[((Math.floor(tt / BAR + 1e-6) % 4) + 4) % 4]];
  const clockAt = () => A;

  // o papel de parede troca três vezes, nas batidas depois de "cores"
  const WALL = [0, 1, 2].map((k) => { const b0 = VB.indexOf(snapB(ev.cores.at.cores + 0.25)); return VB[b0 + 2 * k]; });
  const PALETAS = ['#F43F5E', '#3B82F6', '#22C55E', '#F59E0B'];

  const markers = { drop: { t: drop, sync: 'av' } };
  for (const id of ['estilos', 'mix', 'sala', 'live', 'cores', 'gratis', 'audial']) markers[id] = { t: ev[id].cut, sync: 'av' };
  P.forEach((p) => { markers['p' + String(p.i + 1).padStart(2, '0')] = p.voz; });

  const SCORE = { SONG_START, VB, beatU, snapB, FPS, FORMAT, STYLE, W, H, SAFE, DURATION, BPM, BEAT, BAR, A, clock: A, T: A.T, S, m, P, ev, drop, silencio, chordAt, clockAt, WALL, PALETAS, markers, NARR };
  if (node) module.exports = SCORE; else globalThis.SCORE = SCORE;
})();
