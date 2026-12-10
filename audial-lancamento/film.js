// O FILME: motion graphics festivo no estilo Material 3 Expressive — cores vivas por cena, as formas
// do Material 3 (cookie, flor, trevo, sol) pulando no ritmo, entradas com mola, confete, e o degradê
// rosa do Audial. Tudo é função de t. Músicas, artistas, letras e conversas nas telas são inventados.
(function () {
  const U = globalThis.U, UI = globalThis.UI, S = globalThis.SCORE, Studio = globalThis.Studio;
  const { clamp, lerp, ease } = U;
  const G = globalThis.G;
  if (!ease.inOutExpo) ease.inOutExpo = (x) => (x <= 0 ? 0 : x >= 1 ? 1 : x < 0.5 ? Math.pow(2, 20 * x - 10) / 2 : (2 - Math.pow(2, -20 * x + 10)) / 2);
  const { ev, BEAT, BAR, drop } = S;
  const W = 1920, H = 1080;
  const FONT = 'Inter';
  const PINK = ['#E11D48', '#F43F5E', '#EC4899'];
  const a = (id) => ev[id].at;

  // ---------- tempo e movimento ----------
  const prog = (t, t0, d) => clamp((t - t0) / d);
  const spring = (t, t0, { f = 1.6, z = 5.5 } = {}) => { if (t < t0) return 0; const u = t - t0; z = Math.max(z, 8.5); f = Math.min(f, 1.25); return 1 - Math.exp(-z * u) * Math.cos(2 * Math.PI * f * u); };
  const fade = (t, t0, d = 0.25) => ease.outCubic(prog(t, t0, d));
  const out = (t, t1, d = 0.25) => 1 - ease.inCubic(prog(t, t1 - d, d));
  const beatU = (t) => S.beatU(t);
  const beatPulse = (t) => Math.exp(-6 * beatU(t));
  const hop = (t, amp = 1) => 0.35 * amp * Math.abs(Math.sin(Math.PI * beatU(t))); // pulinho discreto em cada batida
  const grooving = (t) => !(t >= ev.pera.cut && t < drop); // no "pera aí" tudo para

  // ---------- cores ----------
  const hex2rgb = (h) => [1, 3, 5].map((i) => parseInt(h.slice(i, i + 2), 16));
  const rgb2hsl = ([r, g, b]) => { r /= 255; g /= 255; b /= 255; const mx = Math.max(r, g, b), mn = Math.min(r, g, b); let h = 0, s = 0; const l = (mx + mn) / 2; if (mx !== mn) { const d = mx - mn; s = l > 0.5 ? d / (2 - mx - mn) : d / (mx + mn); h = mx === r ? (g - b) / d + (g < b ? 6 : 0) : mx === g ? (b - r) / d + 2 : (r - g) / d + 4; h *= 60; } return [h, s, l]; };
  const hsl = (h, s, l, al = 1) => `hsla(${(((h % 360) + 360) % 360).toFixed(1)},${(s * 100).toFixed(1)}%,${(l * 100).toFixed(1)}%,${al})`;
  const SEEDS = S.PALETAS.map((x) => rgb2hsl(hex2rgb(x)));
  const mixHue = (x, y, k) => { let d = y - x; if (d > 180) d -= 360; if (d < -180) d += 360; return (x + d * k + 360) % 360; };
  const palette = ([h, s]) => ({
    h, s,
    primary: hsl(h, Math.min(0.95, s), 0.72), onPrimary: hsl(h, 0.7, 0.14), container: hsl(h, 0.45, 0.26), onContainer: hsl(h, 0.8, 0.88),
    surface: hsl(h, 0.22, 0.085), surface2: hsl(h, 0.2, 0.13), surface3: hsl(h, 0.18, 0.18), text: hsl(h, 0.25, 0.94), muted: hsl(h, 0.12, 0.68), line: hsl(h, 0.15, 0.28),
  });
  const PAL0 = palette(SEEDS[0]);
  // o tom de cada cena (cores vivas, uma por cena)
  const HUE = { ei: 330, estilos: 268, mix: 345, paradas: 150, sala: 250, entrar: 232, live: 8, temas: 300, pera: 330, android: 330, cores: 330, bloqueio: 222, velhinho: 170, gratis: 340, idiomas: 195, audial: 335, baixa: 335 };
  // na cena das cores, o tom segue o papel de parede escolhido
  function coresSeed(t) {
    const w = S.WALL, back = ev.cores.at.cada - 0.25;
    if (t < w[0] - 0.05) return SEEDS[0];
    if (t < back) { const i = w.filter((x) => t >= x - 0.05).length; const A0 = SEEDS[Math.max(0, i - 1)], B0 = SEEDS[i]; const k = ease.inOutCubic(prog(t, w[i - 1] - 0.05, 0.35)); return [mixHue(A0[0], B0[0], k), lerp(A0[1], B0[1], k)]; }
    return SEEDS[3];
  }

  // ---------- desenho básico ----------
  const rr = (ctx, x, y, w, h, r) => { r = Math.max(0, Math.min(r, w / 2, h / 2)); ctx.beginPath(); ctx.roundRect(x, y, w, h, r); };
  const fillRR = (ctx, x, y, w, h, r, fill) => { rr(ctx, x, y, w, h, r); ctx.fillStyle = fill; ctx.fill(); };
  const pinkGrad = (ctx, x0, y0, x1, y1) => { const g = ctx.createLinearGradient(x0, y0, x1, y1); g.addColorStop(0, PINK[0]); g.addColorStop(0.55, PINK[1]); g.addColorStop(1, PINK[2]); return g; };
  const T = (ctx, str, x, y, o = {}) => UI.text(ctx, str, x, y, { font: FONT, weight: 700, color: '#FFFFFF', ...o });
  const measure = (ctx, str, size, weight = 700, font = FONT) => UI.measure(ctx, str, size, weight, 0, font);
  const withScale = (ctx, cx, cy, k, fn, rot = 0) => { if (k <= 0.001) return; ctx.save(); ctx.translate(cx, cy); ctx.rotate(rot); ctx.scale(k, k); fn(); ctx.restore(); };

  // as formas do Material 3 Expressive: raio que ondula em volta do centro
  const SHAPES = { cookie: [9, 0.09], flower: [6, 0.2], clover: [4, 0.26], sunny: [12, 0.07], burst: [10, 0.16], pill: [2, 0.18] };
  // kind2 + mk: a forma se transforma na outra (o "shape morph" do Material 3 Expressive)
  function m3path(ctx, kind, cx, cy, r, rot, kind2 = null, mk = 0) {
    const [n, amp] = SHAPES[kind], [n2, amp2] = SHAPES[kind2 || kind];
    ctx.beginPath();
    for (let i = 0; i <= 120; i++) { const th = (i / 120) * Math.PI * 2; const ra = 1 + amp * Math.cos(n * (th + rot)), rb = 1 + amp2 * Math.cos(n2 * (th + rot)); const rad = r * (ra + (rb - ra) * mk); const x = cx + rad * Math.cos(th), y = cy + rad * Math.sin(th); i ? ctx.lineTo(x, y) : ctx.moveTo(x, y); }
    ctx.closePath();
  }
  function m3shape(ctx, kind, cx, cy, r, rot, fill, kind2 = null, mk = 0) { m3path(ctx, kind, cx, cy, r, rot, kind2, mk); ctx.fillStyle = fill; ctx.fill(); }
  const MORPH = ['cookie', 'flower', 'clover', 'sunny', 'burst'];
  const beatIdx = (t) => { const VB = S.VB; let lo = 0, hi = VB.length - 1, i = 0; while (lo <= hi) { const md = (lo + hi) >> 1; if (VB[md] <= t) { i = md; lo = md + 1; } else hi = md - 1; } return i; };
  function glow(ctx, x, y, r, color) { if (r <= 1) return; const g = ctx.createRadialGradient(x, y, 0, x, y, r); g.addColorStop(0, `rgba(${color},0.55)`); g.addColorStop(1, `rgba(${color},0)`); ctx.fillStyle = g; ctx.fillRect(x - r, y - r, 2 * r, 2 * r); }
  // raios de luz que explodem num impacto
  function rays(ctx, t, t0, x, y, color = '255,230,160', n = 22) {
    const age = t - t0; if (age < 0 || age > 1.3) return;
    const al = (1 - age / 1.3) ** 2, r1 = 1600 * ease.outCubic(Math.min(1, age * 2.2));
    ctx.save(); ctx.globalCompositeOperation = 'lighter'; ctx.translate(x, y); ctx.rotate(age * 0.35);
    for (let i = 0; i < n; i++) { const a0 = (i / n) * Math.PI * 2 + U.hash(i, 5) * 0.2, wdt = 0.03 + U.hash(i, 6) * 0.04; const g = ctx.createLinearGradient(0, 0, Math.cos(a0) * r1, Math.sin(a0) * r1); g.addColorStop(0, `rgba(${color},${0.5 * al})`); g.addColorStop(1, `rgba(${color},0)`); ctx.beginPath(); ctx.moveTo(Math.cos(a0 - wdt) * 60, Math.sin(a0 - wdt) * 60); ctx.lineTo(Math.cos(a0) * r1, Math.sin(a0) * r1); ctx.lineTo(Math.cos(a0 + wdt) * 60, Math.sin(a0 + wdt) * 60); ctx.closePath(); ctx.fillStyle = g; ctx.fill(); }
    const g2 = ctx.createRadialGradient(0, 0, 0, 0, 0, 420); g2.addColorStop(0, `rgba(255,255,255,${0.55 * al})`); g2.addColorStop(1, 'rgba(255,255,255,0)'); ctx.fillStyle = g2; ctx.fillRect(-420, -420, 840, 840);
    ctx.restore();
  }

  // texto que pula palavra por palavra
  function kinetic(ctx, str, x, y, t, t0, { size = 72, weight = 800, color = '#FFFFFF', align = 'center', stagger = 0.05, alpha = 1, grad = null, font = FONT, rot = 0 } = {}) {
    if (t < t0 || alpha <= 0) return;
    const words = str.split(' '); const sp = size * 0.27;
    const ws = words.map((w) => measure(ctx, w, size, weight, font));
    const total = ws.reduce((p, q) => p + q, 0) + sp * (words.length - 1);
    let cx = align === 'center' ? x - total / 2 : align === 'right' ? x - total : x;
    ctx.save(); ctx.translate(x, y); ctx.rotate(rot); ctx.translate(-x, -y);
    words.forEach((w, i) => {
      const k = spring(t, t0 + i * stagger, { f: 1.25, z: 7 });
      const al = clamp((t - t0 - i * stagger) / 0.1) * alpha;
      if (al > 0) {
        ctx.save(); ctx.globalAlpha = al;
        ctx.beginPath(); ctx.rect(cx - size * 0.4, y - size * 1.2, ws[i] + size * 0.8, size * 1.6); ctx.clip();
        ctx.translate(cx, y + (1 - k) * size * 1.2); ctx.rotate((1 - k) * 0.12);
        ctx.shadowColor = 'rgba(0,0,0,0.38)'; ctx.shadowBlur = size * 0.3; ctx.shadowOffsetY = size * 0.07;
        const bl = (1 - clamp(k)) * 14 * (G.scale || 1); if (bl > 0.3) ctx.filter = `blur(${bl.toFixed(1)}px)`;
        if (grad) { ctx.font = `${weight} ${size}px ${font}`; ctx.fillStyle = typeof grad === 'string' ? grad : pinkGrad(ctx, 0, -size, ws[i], 0); ctx.textBaseline = 'alphabetic'; ctx.fillText(w, 0, 0); }
        else T(ctx, w, 0, 0, { size, weight, color, font });
        ctx.restore();
      }
      cx += ws[i] + sp;
    });
    ctx.restore();
  }
  // um "carimbo": entra grande e assenta, com uma leve rotação
  function stamp(ctx, str, x, y, t, t0, { size = 120, rot = -0.04, fill = '#FFFFFF', bg = null, padX = 50, padY = 26, font = FONT, weight = 800, alpha = 1 } = {}) {
    if (t < t0 || alpha <= 0) return;
    const e = ease.outExpo(prog(t, t0, 0.45)), k = 1.45 - 0.45 * e;
    const w = measure(ctx, str, size, weight, font);
    ctx.save(); ctx.globalAlpha = alpha * clamp((t - t0) / 0.08); ctx.translate(x, y); ctx.rotate(rot * e); ctx.scale(k, k);
    const bl0 = (1 - e) * 18 * (G.scale || 1); if (bl0 > 0.3) ctx.filter = `blur(${bl0.toFixed(1)}px)`;
    const bw = w + 2 * padX, bh = size + 2 * padY;
    if (bg) { ctx.save(); ctx.shadowColor = 'rgba(0,0,0,0.4)'; ctx.shadowBlur = 40; ctx.shadowOffsetY = 14; fillRR(ctx, -bw / 2, -bh / 2, bw, bh, bh / 2, bg === 'pink' ? pinkGrad(ctx, -w / 2, 0, w / 2, 0) : bg); ctx.restore(); }
    else { ctx.shadowColor = 'rgba(0,0,0,0.4)'; ctx.shadowBlur = size * 0.3; ctx.shadowOffsetY = size * 0.07; }
    T(ctx, str, 0, size * 0.36, { size, weight, color: fill, align: 'center', font });
    ctx.shadowColor = 'transparent';
    const sh = prog(t, t0 + 0.22, 0.55);
    if (bg && sh > 0 && sh < 1) {
      ctx.save(); rr(ctx, -bw / 2, -bh / 2, bw, bh, bh / 2); ctx.clip();
      const sx = lerp(-bw / 2 - 200, bw / 2 + 200, ease.inOutCubic(sh));
      const g = ctx.createLinearGradient(sx - 90, 0, sx + 90, 0); g.addColorStop(0, 'rgba(255,255,255,0)'); g.addColorStop(0.5, 'rgba(255,255,255,0.55)'); g.addColorStop(1, 'rgba(255,255,255,0)');
      ctx.transform(1, 0, -0.35, 1, 0, 0); ctx.fillStyle = g; ctx.fillRect(sx - 90, -bh / 2, 180, bh); ctx.restore();
    }
    ctx.restore();
  }

  // o logo do Audial (coordenadas do icon_foreground.svg)
  function logo(ctx, cx, cy, size, { box = 1, stroke = 1, play = 1, alpha = 1, rot = 0 } = {}) {
    if (alpha <= 0 || box <= 0) return;
    ctx.save(); ctx.globalAlpha = alpha; ctx.translate(cx, cy); ctx.rotate(rot);
    ctx.save(); ctx.scale(box, box); fillRR(ctx, -size / 2, -size / 2, size, size, size * 0.27, pinkGrad(ctx, -size / 2, size / 2, size / 2, -size / 2)); ctx.restore();
    ctx.scale((size / 512) * Math.min(1, box), (size / 512) * Math.min(1, box)); ctx.translate(-256, -256);
    ctx.translate(256, 262); ctx.scale(1.3, 1.3); ctx.translate(-256, -247);
    if (stroke > 0) { ctx.beginPath(); ctx.moveTo(118, 385); ctx.lineTo(256, 112); ctx.lineTo(394, 385); ctx.setLineDash([612 * stroke, 700]); ctx.lineWidth = 58; ctx.lineCap = 'round'; ctx.lineJoin = 'round'; ctx.strokeStyle = '#FFFFFF'; ctx.stroke(); ctx.setLineDash([]); }
    if (play > 0) { ctx.save(); ctx.translate(265, 349); ctx.scale(play, play); ctx.translate(-265, -349); ctx.beginPath(); ctx.moveTo(226, 300); ctx.lineTo(312, 343); ctx.quadraticCurveTo(322, 349, 312, 355); ctx.lineTo(226, 398); ctx.quadraticCurveTo(218, 402, 218, 393); ctx.lineTo(218, 305); ctx.quadraticCurveTo(218, 296, 226, 300); ctx.closePath(); ctx.fillStyle = '#FFFFFF'; ctx.fill(); ctx.restore(); }
    ctx.restore();
  }
  const logoIn = (t, t0) => ({ box: spring(t, t0, { f: 1.5, z: 5 }), stroke: ease.inOutCubic(prog(t, t0 + 0.05, 0.35)), play: spring(t, t0 + 0.28, { f: 2, z: 6 }) });

  // a barra de progresso ondulada do Material 3
  function wavy(ctx, x, y, w, p, t, { color = PINK[1], track = 'rgba(255,255,255,0.18)', amp = 6, wl = 34, lw = 6, thumb = true, speed = 2 } = {}) {
    const px = x + w * clamp(p);
    ctx.save(); ctx.lineCap = 'round'; ctx.lineWidth = lw;
    if (px > x + 1) { ctx.beginPath(); for (let xx = x; xx <= px; xx += 2) { const yy = y + amp * Math.sin(((xx - x) / wl) * 2 * Math.PI - t * speed * 2 * Math.PI) * clamp((px - xx) / 20 + 0.2); xx === x ? ctx.moveTo(xx, yy) : ctx.lineTo(xx, yy); } ctx.strokeStyle = color; ctx.stroke(); }
    if (px < x + w - lw * 2) { ctx.beginPath(); ctx.moveTo(px + lw * 2, y); ctx.lineTo(x + w, y); ctx.strokeStyle = track; ctx.stroke(); }
    if (thumb) fillRR(ctx, px - lw * 0.6, y - lw * 2.6, lw * 1.2, lw * 5.2, lw, color);
    ctx.restore();
  }
  // capa abstrata, sempre a mesma para a mesma semente
  function cover(ctx, x, y, s, seed, r = s * 0.12) {
    const h1 = U.hash(seed, 1) * 360, h2 = (h1 + 40 + U.hash(seed, 2) * 80) % 360;
    ctx.save(); rr(ctx, x, y, s, s, r); ctx.clip();
    const g = ctx.createLinearGradient(x, y, x + s, y + s); g.addColorStop(0, hsl(h1, 0.8, 0.58)); g.addColorStop(1, hsl(h2, 0.75, 0.32)); ctx.fillStyle = g; ctx.fillRect(x, y, s, s);
    const kind = Math.floor(U.hash(seed, 3) * 3);
    ctx.fillStyle = hsl(h2, 0.9, 0.82, 0.55);
    if (kind === 0) { ctx.beginPath(); ctx.arc(x + s * 0.65, y + s * 0.38, s * 0.26, 0, 7); ctx.fill(); }
    else if (kind === 1) { for (let i = 0; i < 3; i++) { ctx.fillStyle = hsl(h1 + i * 20, 0.9, 0.85, 0.35); ctx.fillRect(x, y + s * (0.45 + i * 0.16), s, s * 0.08); } }
    else { ctx.beginPath(); ctx.moveTo(x, y + s); ctx.lineTo(x + s * 0.55, y + s * 0.3); ctx.lineTo(x + s, y + s); ctx.fill(); }
    ctx.restore();
  }
  const bars = (ctx, x, y, w, h, c) => fillRR(ctx, x, y, w, h, h / 2, c);
  const circle = (ctx, x, y, r, fill) => { ctx.beginPath(); ctx.arc(x, y, r, 0, 7); ctx.fillStyle = fill; ctx.fill(); };
  const icon = {
    pause(ctx, cx, cy, s, c) { fillRR(ctx, cx - s * 0.38, cy - s * 0.45, s * 0.26, s * 0.9, s * 0.08, c); fillRR(ctx, cx + s * 0.12, cy - s * 0.45, s * 0.26, s * 0.9, s * 0.08, c); },
    play(ctx, cx, cy, s, c) { ctx.beginPath(); ctx.moveTo(cx - s * 0.32, cy - s * 0.45); ctx.lineTo(cx + s * 0.48, cy); ctx.lineTo(cx - s * 0.32, cy + s * 0.45); ctx.closePath(); ctx.fillStyle = c; ctx.fill(); },
    skip(ctx, cx, cy, s, c, dir = 1) { ctx.save(); ctx.translate(cx, cy); ctx.scale(dir, 1); ctx.beginPath(); ctx.moveTo(-s * 0.4, -s * 0.38); ctx.lineTo(s * 0.2, 0); ctx.lineTo(-s * 0.4, s * 0.38); ctx.closePath(); ctx.fillStyle = c; ctx.fill(); ctx.fillRect(s * 0.24, -s * 0.38, s * 0.14, s * 0.76); ctx.restore(); },
    heart(ctx, cx, cy, s, c) { ctx.save(); ctx.translate(cx, cy); ctx.scale(s / 32, s / 32); ctx.beginPath(); ctx.moveTo(0, 12); ctx.bezierCurveTo(-26, -4, -14, -24, 0, -10); ctx.bezierCurveTo(14, -24, 26, -4, 0, 12); ctx.closePath(); ctx.fillStyle = c; ctx.fill(); ctx.restore(); },
    check(ctx, cx, cy, s, c) { ctx.save(); ctx.strokeStyle = c; ctx.lineWidth = s * 0.16; ctx.lineCap = 'round'; ctx.lineJoin = 'round'; ctx.beginPath(); ctx.moveTo(cx - s * 0.3, cy); ctx.lineTo(cx - s * 0.08, cy + s * 0.24); ctx.lineTo(cx + s * 0.34, cy - s * 0.22); ctx.stroke(); ctx.restore(); },
    lock(ctx, cx, cy, s, c) { ctx.save(); ctx.strokeStyle = c; ctx.lineWidth = s * 0.12; ctx.beginPath(); ctx.arc(cx, cy - s * 0.12, s * 0.22, Math.PI, 0); ctx.stroke(); fillRR(ctx, cx - s * 0.34, cy - s * 0.12, s * 0.68, s * 0.5, s * 0.1, c); ctx.restore(); },
    monitor(ctx, cx, cy, s, c) { ctx.save(); ctx.strokeStyle = c; ctx.lineWidth = s * 0.1; rr(ctx, cx - s * 0.5, cy - s * 0.4, s, s * 0.62, s * 0.08); ctx.stroke(); ctx.beginPath(); ctx.moveTo(cx - s * 0.2, cy + s * 0.42); ctx.lineTo(cx + s * 0.2, cy + s * 0.42); ctx.stroke(); ctx.restore(); },
    phone(ctx, cx, cy, s, c) { ctx.save(); ctx.strokeStyle = c; ctx.lineWidth = s * 0.1; rr(ctx, cx - s * 0.28, cy - s * 0.48, s * 0.56, s * 0.96, s * 0.12); ctx.stroke(); ctx.restore(); },
    note(ctx, cx, cy, s, c) { ctx.save(); ctx.fillStyle = c; ctx.beginPath(); ctx.ellipse(cx - s * 0.18, cy + s * 0.3, s * 0.22, s * 0.16, -0.4, 0, 7); ctx.fill(); ctx.fillRect(cx - s * 0.02, cy - s * 0.45, s * 0.09, s * 0.76); ctx.beginPath(); ctx.moveTo(cx + s * 0.07, cy - s * 0.45); ctx.quadraticCurveTo(cx + s * 0.45, cy - s * 0.3, cx + s * 0.3, cy - s * 0.02); ctx.quadraticCurveTo(cx + s * 0.3, cy - s * 0.25, cx + s * 0.07, cy - s * 0.25); ctx.fill(); ctx.restore(); },
    cursor(ctx, x, y, s, press = 0) { ctx.save(); ctx.translate(x, y); ctx.scale(s * (1 - 0.15 * press), s * (1 - 0.15 * press)); ctx.beginPath(); ctx.moveTo(0, 0); ctx.lineTo(0, 34); ctx.lineTo(9, 26); ctx.lineTo(16, 40); ctx.lineTo(22, 37); ctx.lineTo(15, 23); ctx.lineTo(26, 23); ctx.closePath(); ctx.fillStyle = '#fff'; ctx.fill(); ctx.strokeStyle = '#111'; ctx.lineWidth = 2.5; ctx.stroke(); ctx.restore(); },
  };
  const ripple = (ctx, x, y, t, t0, col = 'rgba(255,255,255,') => { const p = prog(t, t0, 0.5); if (p <= 0 || p >= 1) return; ctx.beginPath(); ctx.arc(x, y, 20 + 70 * ease.outCubic(p), 0, 7); ctx.fillStyle = col + 0.35 * (1 - p) + ')'; ctx.fill(); };

  // confete que explode de um ponto (física simples, determinística)
  const CONF = ['#F43F5E', '#EC4899', '#FDE047', '#38BDF8', '#A78BFA', '#34D399', '#FB923C', '#FFFFFF'];
  function burstConfetti(ctx, t, t0, x, y, { n = 90, seed = 1, power = 900, spread = Math.PI * 2, dir = -Math.PI / 2 } = {}) {
    if (LIMPO) return; // versão limpa: sem confete
    const age = t - t0; if (age < 0 || age > 3.5) return;
    ctx.save();
    for (let i = 0; i < n; i++) {
      const ang = dir + (U.hash(seed, i, 1) - 0.5) * spread, v = power * (0.4 + 0.6 * U.hash(seed, i, 2));
      const drag = 1.6, vx = Math.cos(ang) * v, vy = Math.sin(ang) * v;
      const e = (1 - Math.exp(-drag * age)) / drag;
      const px = x + vx * e + Math.sin(age * 3 + i) * 20, py = y + vy * e + 380 * age * age * 0.5;
      const rot = age * (4 + U.hash(seed, i, 3) * 8) + i;
      ctx.save(); ctx.translate(px, py); ctx.rotate(rot); ctx.scale(1, Math.cos(age * (5 + U.hash(seed, i, 4) * 5)));
      ctx.globalAlpha = clamp(3.5 - age); ctx.fillStyle = CONF[i % CONF.length];
      if (i % 3 === 0) { ctx.beginPath(); ctx.arc(0, 0, 7, 0, 7); ctx.fill(); } else ctx.fillRect(-9, -5, 18, 10);
      ctx.restore();
    }
    ctx.restore();
  }

  const LIMPO = true;
  // ---------- fundo: cor viva da cena, bolhas de luz e formas M3 que pulam no ritmo ----------
  const DECO = [[0.07, 0.16, 'flower', 70], [0.93, 0.13, 'cookie', 80], [0.05, 0.86, 'clover', 64], [0.95, 0.88, 'sunny', 72], [0.5, 0.06, 'pill', 34], [0.78, 0.5, 'burst', 40], [0.22, 0.52, 'cookie', 36]];
  function background(ctx, t, hue, { glow = 1, deco = 1, sat = 0.75, t0 = 0, calm = false } = {}) {
    ctx.fillStyle = hsl(hue, sat * 0.7, 0.1); ctx.fillRect(0, 0, W, H);
    const blobs = [[0.2, 0.25, 700, 0], [0.82, 0.75, 760, 1], [0.6, 0.1, 520, 2]];
    for (const [bx, by, r, i] of blobs) {
      const x = W * bx + U.noise1(t * 0.18, 10 + i) * 180, y = H * by + U.noise1(t * 0.15, 20 + i) * 130;
      const g = ctx.createRadialGradient(x, y, 0, x, y, r);
      g.addColorStop(0, hsl(hue + [0, 35, -30][i], sat + 0.15, 0.5, 0.42 * glow)); g.addColorStop(1, hsl(hue, sat, 0.3, 0));
      ctx.fillStyle = g; ctx.fillRect(0, 0, W, H);
    }
    if (LIMPO) return; // versão limpa: só a cor e a luz
    if (deco > 0) DECO.forEach(([fx, fy, kind, r], i) => {
      const k = spring(t, t0 + 0.05 + i * 0.04, { f: 1.3, z: 5 }) * deco;
      if (k <= 0) return;
      const bob = calm ? 0 : hop(t + i * 0.13, 14);
      const rr0 = r * k * (1 + (calm ? 0 : 0.08 * beatPulse(t)));
      let kA = kind, kB = null, mk = 0;
      if (!calm && kind !== 'pill') { const q = Math.floor(beatIdx(t) / 4); kA = MORPH[(i + q + 4) % 5]; kB = MORPH[(i + q) % 5]; mk = ease.inOutCubic(clamp((t - (S.VB[q * 4] ?? 0)) / 0.45)); }
      m3shape(ctx, kA, W * fx, H * fy - bob, rr0, t * (i % 2 ? 0.25 : -0.2) + i, hsl(hue + (i % 3) * 40 - 40, 0.85, 0.62, 0.55), kB, mk);
    });
    // partículas de luz subindo devagar
    ctx.save(); ctx.globalCompositeOperation = 'lighter';
    for (let i = 0; i < 34; i++) {
      const sp = 14 + U.hash(i, 21) * 40, x = ((U.hash(i, 22) * W + Math.sin(t * 0.3 + i) * 40) % W + W) % W, y = (((U.hash(i, 23) * (H + 200) - t * sp) % (H + 200)) + H + 200) % (H + 200) - 100;
      const r = 4 + U.hash(i, 24) ** 2 * 26, a0 = (0.05 + 0.13 * U.hash(i, 25)) * glow;
      const g = ctx.createRadialGradient(x, y, 0, x, y, r); g.addColorStop(0, hsl(hue + U.hash(i, 26) * 60 - 30, 0.9, 0.78, a0)); g.addColorStop(1, hsl(hue, 0.9, 0.78, 0));
      ctx.fillStyle = g; ctx.fillRect(x - r, y - r, 2 * r, 2 * r);
    }
    ctx.restore();
  }

  // ---------- telas ----------
  const SONGS = [{ t: 'Noite de Verão', a: 'Luna Alves', seed: 11 }, { t: 'Céu Aberto', a: 'Banda Farol', seed: 12 }, { t: 'Maré Alta', a: 'Duo Brisa', seed: 13 }, { t: 'Verão em Março', a: 'Tavinho Reis', seed: 14 }, { t: 'Luz da Cidade', a: 'Marina Sol', seed: 15 }, { t: 'Rua Sete', a: 'Os Lunares', seed: 16 }, { t: 'Domingo Azul', a: 'Clara Neves', seed: 17 }, { t: 'Pôr do Sol', a: 'Banda Farol', seed: 18 }];
  const L10N = { pt: { now: 'Tocando agora', hi: 'Boa noite', made: 'Feito pra você', hot: 'Em alta' }, en: { now: 'Now playing', hi: 'Good evening', made: 'Made for you', hot: 'Trending' } };
  // o Audial no PC, em 1400×860
  function desktopUI(ctx, t, pal = PAL0, lang = 'pt') {
    const w = 1400, h = 860, L = L10N[lang];
    fillRR(ctx, 0, 0, w, h, 28, pal.surface);
    ctx.save(); rr(ctx, 0, 0, w, h, 28); ctx.clip();
    ctx.fillStyle = pal.surface2; ctx.fillRect(0, 0, 250, h);
    logo(ctx, 52, 48, 40, {}); T(ctx, 'Audial', 84, 60, { size: 26, weight: 800, color: pal.text });
    for (let i = 0; i < 4; i++) { if (i === 0) fillRR(ctx, 18, 120, 214, 50, 25, pal.container); fillRR(ctx, 40, 136 + i * 62, 18, 18, 6, i === 0 ? pal.primary : pal.muted); bars(ctx, 76, 138 + i * 62, [90, 70, 110, 60][i], 14, i === 0 ? pal.onContainer : pal.line); }
    const mx = 290;
    fillRR(ctx, mx, 30, w - mx - 40, 64, 32, pal.surface3);
    T(ctx, L.hi, mx, 170, { size: 40, weight: 800, color: pal.text });
    for (let i = 0; i < 6; i++) { const x = mx + (i % 3) * 350, y = 210 + Math.floor(i / 3) * 120; fillRR(ctx, x, y, 330, 96, 18, pal.surface2); cover(ctx, x, y, 96, 40 + i, 18); bars(ctx, x + 116, y + 36, 150, 14, pal.line); bars(ctx, x + 116, y + 60, 90, 12, pal.surface3); }
    T(ctx, L.made, mx, 470, { size: 30, weight: 800, color: pal.text });
    for (let i = 0; i < 5; i++) cover(ctx, mx + i * 214, 495, 194, 50 + i, 22);
    const py = h - 100; ctx.fillStyle = pal.surface2; ctx.fillRect(0, py, w, 100);
    cover(ctx, 24, py + 16, 68, 11); T(ctx, 'Noite de Verão', 110, py + 46, { size: 22, color: pal.text }); T(ctx, 'Luna Alves', 110, py + 74, { size: 18, weight: 400, color: pal.muted });
    circle(ctx, w / 2, py + 40, 26, pal.primary); icon.pause(ctx, w / 2, py + 40, 22, pal.onPrimary);
    icon.skip(ctx, w / 2 - 80, py + 40, 22, pal.text, -1); icon.skip(ctx, w / 2 + 80, py + 40, 22, pal.text, 1);
    wavy(ctx, w / 2 - 300, py + 82, 600, 0.3 + t * 0.003, t, { color: pal.primary, track: pal.line, amp: 4, wl: 26, lw: 4 });
    ctx.restore();
  }
  // o Audial no Android, em 412×892
  function phoneUI(ctx, t, pal, { lock = 0, lang = 'pt', lockT = 0 } = {}) {
    const w = 412, h = 892;
    ctx.fillStyle = pal.surface; ctx.fillRect(0, 0, w, h);
    T(ctx, '22:47', 28, 34, { size: 16, color: pal.text });
    for (let i = 0; i < 3; i++) fillRR(ctx, w - 80 + i * 18, 22, 12, 12, 3, pal.text);
    T(ctx, L10N[lang].now, w / 2, 96, { size: 17, weight: 700, color: pal.muted, align: 'center' });
    const pz = 1 + 0.03 * beatPulse(t);
    ctx.save(); ctx.translate(w / 2, 300); ctx.scale(pz, pz); cover(ctx, -170, -170, 340, 11, 44); ctx.restore();
    T(ctx, 'Noite de Verão', 36, 540, { size: 30, weight: 800, color: pal.text }); T(ctx, 'Luna Alves', 36, 576, { size: 20, weight: 400, color: pal.muted });
    icon.heart(ctx, w - 52, 552, 40, pal.primary);
    wavy(ctx, 36, 630, w - 72, 0.3 + t * 0.004, t, { color: pal.primary, track: pal.line, amp: 5, wl: 28, lw: 6 });
    T(ctx, '1:12', 36, 672, { size: 15, weight: 400, color: pal.muted }); T(ctx, '3:41', w - 36, 672, { size: 15, weight: 400, color: pal.muted, align: 'right' });
    fillRR(ctx, w / 2 - 66, 712, 132, 96, 34, pal.primary); icon.pause(ctx, w / 2, 760, 38, pal.onPrimary);
    fillRR(ctx, 40, 724, 96, 72, 36, pal.container); icon.skip(ctx, 88, 760, 30, pal.onContainer, -1);
    fillRR(ctx, w - 136, 724, 96, 72, 36, pal.container); icon.skip(ctx, w - 88, 760, 30, pal.onContainer, 1);
    fillRR(ctx, w / 2 - 60, h - 22, 120, 6, 3, pal.muted);
    if (lock > 0) {
      ctx.save(); ctx.globalAlpha = lock;
      const g = ctx.createLinearGradient(0, 0, w, h); g.addColorStop(0, hsl(pal.h, 0.55, 0.24)); g.addColorStop(1, hsl(pal.h + 30, 0.45, 0.07)); ctx.fillStyle = g; ctx.fillRect(0, 0, w, h);
      circle(ctx, w * 0.8, h * 0.25, 160, hsl(pal.h, 0.6, 0.45, 0.25));
      icon.lock(ctx, w / 2, 70, 30, pal.text);
      T(ctx, '22', w / 2, 230, { size: 130, weight: 400, color: pal.onContainer, align: 'center' }); T(ctx, '47', w / 2, 360, { size: 130, weight: 400, color: pal.onContainer, align: 'center' });
      const ck = spring(t, lockT + 0.2, { f: 1.4, z: 6 });
      ctx.translate(0, (1 - ck) * 80); ctx.globalAlpha = lock * clamp(ck * 1.5);
      fillRR(ctx, 20, 470, w - 40, 210, 32, hsl(pal.h, 0.35, 0.17, 0.94));
      cover(ctx, 40, 492, 76, 11, 16); T(ctx, 'Noite de Verão', 132, 522, { size: 20, color: pal.text }); T(ctx, 'Luna Alves · Audial', 132, 550, { size: 15, weight: 400, color: pal.muted });
      logo(ctx, w - 60, 512, 30, {});
      wavy(ctx, 44, 600, w - 88, 0.4 + t * 0.004, t, { color: pal.primary, track: pal.line, amp: 4, wl: 24, lw: 5 });
      fillRR(ctx, w / 2 - 40, 626, 80, 44, 22, pal.primary); icon.pause(ctx, w / 2, 648, 20, pal.onPrimary);
      icon.skip(ctx, w / 2 - 90, 648, 20, pal.text, -1); icon.skip(ctx, w / 2 + 90, 648, 20, pal.text, 1);
      ctx.restore();
    }
  }
  function phone(ctx, cx, cy, hh, screen, { rot = 0, alpha = 1, old = false } = {}) {
    if (alpha <= 0 || hh <= 1) return;
    const sc = hh / 940, w = (old ? 520 : 448) * sc, bez = old ? 1.18 : 1;
    const tt = globalThis.G.t || 0;
    ctx.save(); ctx.globalAlpha = alpha; ctx.translate(cx, cy + Math.sin(tt * 1.3 + cx * 0.013) * 7 * sc); ctx.rotate(rot + Math.sin(tt * 0.9 + cx * 0.01) * 0.014);
    ctx.shadowColor = 'rgba(0,0,0,0.45)'; ctx.shadowBlur = 60 * sc; ctx.shadowOffsetY = 24 * sc;
    fillRR(ctx, -w / 2, -hh / 2 * bez, w, hh * bez, (old ? 40 : 62) * sc, old ? '#3A3A42' : '#141218'); ctx.shadowColor = 'transparent';
    rr(ctx, -w / 2 + 2 * sc, -hh / 2 * bez + 2 * sc, w - 4 * sc, hh * bez - 4 * sc, (old ? 38 : 60) * sc); ctx.strokeStyle = 'rgba(255,255,255,0.14)'; ctx.lineWidth = 3 * sc; ctx.stroke();
    const ss = old ? 0.82 : 1;
    ctx.save(); rr(ctx, -206 * sc * ss, -446 * sc * ss, 412 * sc * ss, 892 * sc * ss, (old ? 6 : 46) * sc); ctx.clip(); ctx.translate(-206 * sc * ss, -446 * sc * ss); ctx.scale(sc * ss, sc * ss); screen(ctx); glass(ctx, 412, 892, tt, cx); ctx.restore();
    if (old) { fillRR(ctx, -60 * sc, hh / 2 * bez - 70 * sc, 120 * sc, 34 * sc, 17 * sc, '#2A2A30'); fillRR(ctx, -50 * sc, -hh / 2 * bez + 36 * sc, 100 * sc, 12 * sc, 6 * sc, '#2A2A30'); }
    else circle(ctx, 0, -446 * sc + 26 * sc, 9 * sc, '#05050A');
    ctx.restore();
  }
  function monitor(ctx, cx, cy, ww, screen, { alpha = 1 } = {}) {
    if (alpha <= 0) return;
    const sc = ww / 1460, hh = 920 * sc;
    ctx.save(); ctx.globalAlpha = alpha; ctx.translate(cx, cy);
    fillRR(ctx, -70 * sc, hh / 2 - 10 * sc, 140 * sc, 150 * sc, 8 * sc, '#2A2530'); fillRR(ctx, -230 * sc, hh / 2 + 130 * sc, 460 * sc, 30 * sc, 15 * sc, '#2A2530');
    ctx.shadowColor = 'rgba(0,0,0,0.45)'; ctx.shadowBlur = 60 * sc; ctx.shadowOffsetY = 24 * sc;
    fillRR(ctx, -ww / 2, -hh / 2, ww, hh, 30 * sc, '#141218'); ctx.shadowColor = 'transparent';
    ctx.save(); ctx.translate(-700 * sc, -430 * sc); ctx.scale(sc, sc); screen(ctx); glass(ctx, 1400, 860, globalThis.G.t || 0, cx); ctx.restore();
    ctx.restore();
  }
  // o reflexo do vidro: um brilho fixo no canto e uma faixa de luz que atravessa de tempos em tempos
  function glass(ctx, w, h, tt, seed) {
    ctx.save();
    const g0 = ctx.createLinearGradient(0, 0, w * 0.6, h * 0.5); g0.addColorStop(0, 'rgba(255,255,255,0.08)'); g0.addColorStop(1, 'rgba(255,255,255,0)'); ctx.fillStyle = g0; ctx.fillRect(0, 0, w, h);
    const ph = ((tt * 0.2 + seed * 0.0007) % 1 + 1) % 1, bx = lerp(-w * 0.8, w * 1.8, ph);
    ctx.transform(1, 0, -0.5, 1, 0, 0);
    const g = ctx.createLinearGradient(bx - w * 0.18, 0, bx + w * 0.18, 0); g.addColorStop(0, 'rgba(255,255,255,0)'); g.addColorStop(0.5, 'rgba(255,255,255,0.1)'); g.addColorStop(1, 'rgba(255,255,255,0)');
    ctx.fillStyle = g; ctx.fillRect(bx - w * 0.18, 0, w * 0.36, h); ctx.restore();
  }
  // um cartão flutuante com sombra
  const card = (ctx, x, y, w, h, r, fill) => { ctx.save(); ctx.shadowColor = 'rgba(0,0,0,0.35)'; ctx.shadowBlur = 40; ctx.shadowOffsetY = 16; fillRR(ctx, x, y, w, h, r, fill); ctx.restore(); };
  const songRow = (ctx, x, y, w, s, pal = PAL0, hi = false) => { fillRR(ctx, x, y, w, 96, 24, hi ? pal.container : pal.surface2); cover(ctx, x + 12, y + 12, 72, s.seed, 16); T(ctx, s.t, x + 104, y + 44, { size: 26, color: pal.text }); T(ctx, s.a, x + 104, y + 76, { size: 20, weight: 400, color: pal.muted }); };
  const avatar = (ctx, x, y, r, hue, k = 1) => { if (k <= 0) return; withScale(ctx, x, y, k, () => { circle(ctx, 0, 0, r, hsl(hue, 0.7, 0.62)); circle(ctx, 0, -r * 0.18, r * 0.36, hsl(hue, 0.6, 0.88)); ctx.save(); ctx.beginPath(); ctx.arc(0, 0, r, 0, 7); ctx.clip(); circle(ctx, 0, r * 0.82, r * 0.62, hsl(hue, 0.6, 0.88)); ctx.restore(); }); };

  // ======================= as cenas =======================
  const SC = {};
  SC.ei = (ctx, t, p) => {
    background(ctx, t, HUE.ei, { t0: 0 });
    const A = a('ei'), up = ease.inOutCubic(prog(t, A.seu - 0.2, 0.4)), gone = A.audial - 0.15;
    const eiK = spring(t, A.ei - 0.04, { f: 2, z: 5 });
    withScale(ctx, W / 2, lerp(560, 230, up), lerp(1, 0.55, up) * eiK * out(t, gone, 0.2), () => T(ctx, 'Ei!', 0, 95, { size: 280, weight: 800, align: 'center' }), Math.sin(t * 9) * 0.05 * Math.exp(-3 * (t - A.ei)));
    const qa = out(t, gone, 0.2);
    kinetic(ctx, 'Seu app de música', W / 2, 560, t, A.seu - 0.04, { size: 100, alpha: qa });
    kinetic(ctx, 'sabe do que você gosta?', W / 2, 690, t, A.seu + 0.45, { size: 100, alpha: qa, grad: '#FDE047' });
    // "?" pulando dos lados
    if (!LIMPO) for (let i = 0; i < 2; i++) { const k = spring(t, A.gosta + i * 0.1, { f: 2, z: 6 }) * qa; withScale(ctx, i ? 1650 : 270, 620 - hop(t + i * 0.25, 30), k, () => T(ctx, '?', 0, 60, { size: 200, weight: 800, align: 'center', color: i ? '#A78BFA' : '#38BDF8' }), i ? 0.2 : -0.2); }
    if (t >= A.audial - 0.1) {
      const k = spring(t, A.audial - 0.1, { f: 1.4, z: 5 });
      glow(ctx, W / 2, 430, 420 * k, '244,63,94');
      logo(ctx, W / 2, 430 - hop(t, 10), 300, logoIn(t, A.audial - 0.1));
      stamp(ctx, 'O Audial sabe!', W / 2, 800, t, A.sabe - 0.25, { size: 110, rot: -0.03 });
      burstConfetti(ctx, t, A.audial - 0.05, W / 2, 430, { n: 80, seed: 3, power: 1100 });
    }
  };
  const ESTILOS = ['Pop', 'Funk', 'Sertanejo', 'Rock', 'Rap', 'Eletrônica', 'MPB', 'Pagode', 'K-pop', 'Lo-fi', 'Indie', 'Reggae'];
  const ESCOLHIDOS = [0, 1, 5, 8, 3];
  SC.estilos = (ctx, t, p) => {
    background(ctx, t, HUE.estilos, { t0: p.cut });
    const A = a('estilos'), sw = ease.inOutCubic(prog(t, A.pronto - 0.15, 0.45));
    kinetic(ctx, 'Escolhe seus estilos…', W / 2, 190, t, p.voz, { size: 92, alpha: out(t, A.pronto, 0.2) });
    // as pílulas dos estilos
    const cols = 4, cw = 330, chh = 110, gx = 30, gy = 34;
    const x0 = W / 2 - (cols * cw + (cols - 1) * gx) / 2, y0 = 300;
    ESTILOS.forEach((s, i) => {
      const k = spring(t, A.estilos - 0.3 + i * 0.06, { f: 1.6, z: 6 }) * (1 - sw);
      const sel = ESCOLHIDOS.indexOf(i), selT = A.estilos + 0.45 + sel * 0.22, on = sel >= 0 && t >= selT;
      const x = x0 + (i % cols) * (cw + gx), y = y0 + Math.floor(i / cols) * (chh + gy) - (sw * 200) - (on ? hop(t + i * 0.1, 8) : 0);
      withScale(ctx, x + cw / 2, y + chh / 2, k * (on ? 1 + 0.12 * Math.exp(-8 * (t - selT)) : 1), () => {
        const hue = (i * 31 + 250) % 360;
        fillRR(ctx, -cw / 2, -chh / 2, cw, chh, chh / 2, on ? hsl(hue, 0.85, 0.62) : 'rgba(255,255,255,0.1)');
        if (!on) { rr(ctx, -cw / 2, -chh / 2, cw, chh, chh / 2); ctx.strokeStyle = 'rgba(255,255,255,0.35)'; ctx.lineWidth = 3; ctx.stroke(); }
        if (on) { circle(ctx, -cw / 2 + 52, 0, 26, '#fff'); icon.check(ctx, -cw / 2 + 52, 0, 30, hsl(hue, 0.8, 0.35)); }
        T(ctx, s, on ? 20 : 0, 16, { size: 44, weight: 800, align: 'center', color: on ? hsl(hue, 0.9, 0.14) : '#fff' });
      });
    });
    // "e pronto!": a tela inicial monta sozinha
    if (sw > 0) {
      stamp(ctx, 'E pronto!', W / 2, 200, t, A.pronto - 0.05, { size: 120, bg: '#FDE047', fill: '#3B0764', rot: -0.04 });
      const mixes = [['Mix Pop', 61], ['Mix Funk', 62], ['Descobertas', 63], ['Mix K-pop', 64]];
      kinetic(ctx, 'Feito pra você', W / 2, 410, t, A.pronto + 0.15, { size: 52, weight: 800, color: '#E9D5FF' });
      mixes.forEach(([n, s], i) => {
        const k = spring(t, A.pronto + 0.2 + i * 0.12, { f: 1.4, z: 6 }); const cs = 300, x = W / 2 - 2 * cs - 45 + i * (cs + 30), y = 450 - hop(t + i * 0.12, 10);
        withScale(ctx, x + cs / 2, y + cs / 2, k, () => { card(ctx, -cs / 2, -cs / 2, cs, cs, 40, '#000'); cover(ctx, -cs / 2, -cs / 2, cs, s, 40); T(ctx, n, -cs / 2 + 4, cs / 2 + 54, { size: 36, weight: 800 }); });
      });
    }
  };
  SC.mix = (ctx, t, p) => {
    const A = a('mix'), bum = A.bum;
    const sh = t >= bum ? 18 * Math.exp(-(t - bum) * 7) : 0;
    ctx.save(); ctx.translate(U.noise1(t * 40, 1) * sh, U.noise1(t * 40, 2) * sh);
    background(ctx, t, HUE.mix, { t0: p.cut });
    const left = ease.inOutCubic(prog(t, bum - 0.1, 0.5));
    // a música curtida
    const k0 = spring(t, p.cut, { f: 1.3, z: 6 });
    const cx = lerp(560, 420, left), cy = 470;
    withScale(ctx, cx, cy, k0, () => {
      card(ctx, -230, -300, 460, 600, 48, PAL0.surface2); cover(ctx, -190, -260, 380, 11, 36);
      T(ctx, 'Noite de Verão', -190, 180, { size: 40, weight: 800 }); T(ctx, 'Luna Alves', -190, 226, { size: 28, weight: 400, color: PAL0.muted });
      const hk = spring(t, A.curtiu + 0.4, { f: 2, z: 6 }); icon.heart(ctx, 150, 196, 56 * (0.6 + 0.4 * hk), PINK[1]);
    });
    // o menu com "Mix desta música"
    const mk = spring(t, A.toca - 0.05, { f: 1.4, z: 7 }) * out(t, bum, 0.15);
    if (mk > 0) withScale(ctx, 1060, 470, mk, () => {
      card(ctx, -260, -170, 520, 340, 36, PAL0.surface3);
      ['Tocar a seguir', 'Adicionar à playlist', 'Mix desta música'].forEach((s, i) => {
        const hi = i === 2 && t >= A.mix - 0.3;
        if (hi) fillRR(ctx, -240, -150 + i * 104, 480, 92, 30, pinkGrad(ctx, -240, 0, 240, 0));
        T(ctx, s, -200, -92 + i * 104, { size: 34, weight: hi ? 800 : 700, color: '#fff' });
      });
      const cxp = lerp(200, 80, ease.inOutCubic(prog(t, A.toca + 0.2, 0.5))), cyp = lerp(-40, 80, ease.inOutCubic(prog(t, A.toca + 0.2, 0.5)));
      ripple(ctx, cxp, cyp, t, A.mix);
      icon.cursor(ctx, cxp, cyp, 1.5, Math.exp(-10 * Math.max(0, t - A.mix)) * (t >= A.mix ? 1 : 0));
    });
    if (mk > 0) kinetic(ctx, 'Mix desta música', W / 2, 960, t, A.mix - 0.05, { size: 80, alpha: out(t, bum, 0.15), grad: true });
    // BUM! e a fila inteira
    if (t >= bum) {
      rays(ctx, t, bum, 1250, 470, '255,236,150', 22);
      stamp(ctx, 'BUM!', 1250, 470, t, bum, { size: 200, rot: 0.06, bg: '#FDE047', fill: '#7F1D1D', alpha: out(t, bum + 0.8, 0.3) });
      burstConfetti(ctx, t, bum, 1250, 470, { n: 70, seed: 9, power: 1300 });
      for (let i = 0; i < 7; i++) {
        const k = spring(t, A.fila - 0.1 + i * 0.07, { f: 1.4, z: 6 }); if (k <= 0) continue;
        ctx.save(); ctx.globalAlpha = clamp(k * 2); ctx.translate((1 - k) * 600, 0);
        songRow(ctx, 860, 150 + i * 108 - hop(t + i * 0.1, 5), 760, SONGS[(i + 1) % SONGS.length]);
        ctx.restore();
      }
      kinetic(ctx, 'Uma fila inteira no mesmo clima!', W / 2, 1010, t, A.fila, { size: 56, weight: 800, color: '#FFE4E6' });
    }
    ctx.restore();
  };
  SC.paradas = (ctx, t, p) => {
    background(ctx, t, HUE.paradas, { t0: p.cut });
    const A = a('paradas');
    T(ctx, 'Em alta', W / 2, 190, { size: 92, weight: 800, align: 'center', alpha: fade(t, p.cut, 0.3) });
    const cards = [['Parada', 'do Brasil', A.brasil, ['#16A34A', '#FACC15']], ['Parada', 'do mundo', A.mundo, ['#2563EB', '#A855F7']], ['Playlists', 'oficiais', A.oficiais, ['#E11D48', '#FB923C']]];
    cards.forEach(([l1, l2, t0, [c1, c2]], i) => {
      const k = spring(t, t0 - 0.15, { f: 1.5, z: 5.5 }); const cw = 470, chh = 560, x = W / 2 + (i - 1) * (cw + 50), y = 590 - hop(t + i * 0.17, 12);
      withScale(ctx, x, y, k, () => {
        ctx.save(); ctx.shadowColor = 'rgba(0,0,0,0.35)'; ctx.shadowBlur = 40; ctx.shadowOffsetY = 16;
        const g = ctx.createLinearGradient(-cw / 2, -chh / 2, cw / 2, chh / 2); g.addColorStop(0, c1); g.addColorStop(1, c2); fillRR(ctx, -cw / 2, -chh / 2, cw, chh, 48, g); ctx.restore();
        T(ctx, l1, -cw / 2 + 40, -chh / 2 + 100, { size: 52, weight: 800 }); T(ctx, l2, -cw / 2 + 40, -chh / 2 + 160, { size: 52, weight: 800 });
        for (let j = 0; j < 4; j++) { const yy = -40 + j * 80; T(ctx, String(j + 1), -cw / 2 + 50, yy + 22, { size: 40, weight: 800, color: 'rgba(255,255,255,0.9)' }); cover(ctx, -cw / 2 + 100, yy - 30, 60, 70 + i * 10 + j, 12); bars(ctx, -cw / 2 + 180, yy - 14, 200 - j * 20, 14, 'rgba(255,255,255,0.85)'); bars(ctx, -cw / 2 + 180, yy + 10, 120, 12, 'rgba(255,255,255,0.45)'); }
      });
    });
    if (t >= A.tudo - 0.1) { stamp(ctx, 'Tá tudo lá!', W / 2, 960, t, A.tudo - 0.1, { size: 90, bg: '#FDE047', fill: '#14532D', rot: -0.03 }); burstConfetti(ctx, t, A.tudo - 0.05, W / 2, 960, { n: 60, seed: 4, power: 900 }); }
  };
  SC.sala = (ctx, t, p) => {
    const A = a('sala'), room = ease.inOutCubic(prog(t, A.sala - 0.2, 0.5));
    background(ctx, t, lerp(220, HUE.sala, room), { t0: p.cut, sat: lerp(0.25, 0.75, room), calm: room < 0.5 });
    // sozinho: um avatar só, cinza, com "zzz"
    const lone = 1 - clamp(room * 2.2);
    if (lone > 0) {
      ctx.save(); ctx.globalAlpha = lone;
      avatar(ctx, W / 2, 540, 130, 220, spring(t, p.cut, { f: 1.2, z: 6 }));
      if (t >= A.chato) for (let i = 0; i < 3; i++) { const u = ((t - A.chato) * 0.8 + i * 0.33) % 1; T(ctx, 'z', W / 2 + 140 + u * 80 + i * 10, 420 - u * 140, { size: 40 + i * 14, weight: 800, color: `rgba(255,255,255,${(1 - u) * 0.8})` }); }
      kinetic(ctx, 'Ouvir sozinho?', W / 2, 860, t, A.sozinho - 0.05, { size: 90 });
      kinetic(ctx, 'Que chato…', W / 2, 960, t, A.chato - 0.05, { size: 60, color: '#C7D2FE' });
      ctx.restore();
    }
    if (room > 0) {
      // a sala do Ouvir junto, à esquerda
      const k = spring(t, A.sala - 0.15, { f: 1.4, z: 6 });
      withScale(ctx, 560, 520, k, () => {
        card(ctx, -360, -320, 720, 640, 48, PAL0.surface2);
        T(ctx, 'Ouvir junto', -310, -230, { size: 54, weight: 800 });
        T(ctx, 'Sala aberta · código K7Q2', -310, -180, { size: 28, weight: 400, color: PAL0.muted });
        cover(ctx, -310, -130, 200, 11, 28); T(ctx, 'Noite de Verão', -80, -60, { size: 34, weight: 800 }); T(ctx, 'Luna Alves', -80, -20, { size: 26, weight: 400, color: PAL0.muted });
        wavy(ctx, -310, 120, 620, 0.35 + t * 0.003, t, { color: PAL0.primary, track: PAL0.line });
        avatar(ctx, -250, 230, 46, 330, 1);
        for (let i = 0; i < 3; i++) { rr(ctx, -170 + i * 110 - 46, 184, 92, 92, 46); ctx.setLineDash([10, 10]); ctx.strokeStyle = 'rgba(255,255,255,0.35)'; ctx.lineWidth = 4; ctx.stroke(); ctx.setLineDash([]); }
      });
      // a conversa do Discord, à direita
      const dk = spring(t, A.galera - 0.2, { f: 1.3, z: 6 });
      if (dk > 0) {
        ctx.save(); ctx.translate((1 - dk) * 700, 0);
        card(ctx, 1010, 200, 760, 640, 40, '#2B2D31');
        fillRR(ctx, 1010, 200, 760, 90, 0, '#232428'); ctx.save(); rr(ctx, 1010, 200, 760, 640, 40); ctx.restore();
        T(ctx, '# galera', 1060, 258, { size: 36, weight: 800, color: '#F2F3F5' });
        [['Bia', 30, 'bora ouvir alguma coisa?'], ['Leo', 190, 'manda aí!']].forEach(([n, h, m0], i) => { avatar(ctx, 1080, 360 + i * 120, 34, h, 1); T(ctx, n, 1134, 350 + i * 120, { size: 28, weight: 800, color: '#F2F3F5' }); T(ctx, m0, 1134, 388 + i * 120, { size: 28, weight: 400, color: '#DBDEE1' }); });
        const ik = spring(t, A.discord - 0.1, { f: 1.4, z: 6 });
        withScale(ctx, 1390, 680, ik, () => { fillRR(ctx, -340, -100, 680, 200, 24, '#1E1F22'); logo(ctx, -260, -10, 90, {}); T(ctx, 'Convite: ouvir junto no Audial', -195, -30, { size: 28, weight: 800, color: '#F2F3F5' }); T(ctx, 'Noite de Verão · Luna Alves', -195, 10, { size: 24, weight: 400, color: '#B5BAC1' }); fillRR(ctx, -195, 36, 150, 48, 10, '#248046'); T(ctx, 'Entrar', -120, 69, { size: 24, weight: 800, align: 'center' }); });
        ctx.restore();
        T(ctx, 'Discord', 1390, 900, { size: 48, weight: 800, align: 'center', alpha: fade(t, A.discord - 0.1) });
      }
      kinetic(ctx, 'Abre uma sala e chama a galera!', W / 2, 1000, t, Math.max(A.sala, A.sala - 0.2 + 0.25), { size: 56, color: '#E0E7FF', alpha: 1 });
    }
  };
  SC.entrar = (ctx, t, p) => {
    background(ctx, t, HUE.entrar, { t0: p.cut });
    const A = a('entrar'), sw = ease.inOutCubic(prog(t, A.pronto - 0.1, 0.4));
    // o convite com o botão Entrar
    const k = spring(t, p.cut, { f: 1.3, z: 6 }) * (1 - sw);
    withScale(ctx, W / 2, 470, k * 1.6, () => {
      card(ctx, -340, -110, 680, 220, 28, '#1E1F22'); logo(ctx, -260, -10, 100, {});
      T(ctx, 'Convite: ouvir junto no Audial', -190, -36, { size: 28, weight: 800, color: '#F2F3F5' }); T(ctx, 'Noite de Verão · Luna Alves', -190, 4, { size: 24, weight: 400, color: '#B5BAC1' });
      const press = t >= A.entrar ? Math.exp(-10 * (t - A.entrar)) : 0;
      withScale(ctx, -115, 58, 1 - 0.1 * press, () => fillRR(ctx, -75, -24, 150, 48, 10, t >= A.entrar ? '#2EA043' : '#248046'));
      T(ctx, 'Entrar', -115, 67, { size: 24, weight: 800, align: 'center' });
      const mv = ease.inOutCubic(prog(t, A.clica - 0.2, 0.55));
      const cx = lerp(250, -100, mv), cy = lerp(140, 64, mv);
      ripple(ctx, -115, 58, t, A.entrar);
      icon.cursor(ctx, cx, cy, 1, press);
    });
    kinetic(ctx, 'O amigo clica em Entrar…', W / 2, 900, t, p.voz, { size: 72, alpha: out(t, A.pronto, 0.2) });
    // e pronto: todo mundo na mesma música
    if (sw > 0) {
      const cx = W / 2, cy = 470;
      const ck = spring(t, A.pronto - 0.05, { f: 1.4, z: 5.5 });
      withScale(ctx, cx, cy - hop(t, 10), ck, () => { card(ctx, -150, -150, 300, 300, 40, '#000'); cover(ctx, -150, -150, 300, 11, 40); });
      const ring = [[-420, -60, 330], [420, -60, 40], [-300, 230, 150], [300, 230, 270]];
      ring.forEach(([dx, dy, hue], i) => {
        const kk = spring(t, A.pronto + 0.1 + i * 0.1, { f: 1.6, z: 6 }); const y = cy + dy - hop(t, 26);
        avatar(ctx, cx + dx, y, 74, hue, kk);
        if (t >= A.segundo - 0.1) { const sk = spring(t, A.segundo - 0.1 + i * 0.04, { f: 1.6, z: 6 }); withScale(ctx, cx + dx, y + 112, sk, () => { fillRR(ctx, -62, -26, 124, 52, 26, '#fff'); T(ctx, '1:23', 0, 13, { size: 30, weight: 800, align: 'center', color: '#1E3A8A' }); }); }
        else for (let j = 0; j < 3; j++) circle(ctx, cx + dx - 26 + j * 26, y + 104 - 14 * beatPulse(t - j * 0.08) * kk, 8 * kk, 'rgba(255,255,255,0.9)');
      });
      stamp(ctx, 'Todo mundo junto!', W / 2, 900, t, A.junto - 0.05, { size: 88, bg: 'pink', rot: -0.03 });
      kinetic(ctx, 'no mesmo segundo.', W / 2, 1010, t, A.segundo - 0.05, { size: 46, weight: 700, color: '#DBEAFE' });
    }
  };
  SC.live = (ctx, t, p) => {
    background(ctx, t, HUE.live, { t0: p.cut });
    const A = a('live');
    // a transmissão: um jogo de mentira com chat
    const k = spring(t, p.cut, { f: 1.2, z: 6 });
    const sx = 250, sy = 230, sw = 1420, shh = 680;
    withScale(ctx, W / 2, sy + shh / 2, 0.85 + 0.15 * k, () => {
      ctx.translate(-W / 2, -(sy + shh / 2));
      card(ctx, sx, sy, sw, shh, 32, '#0B1020');
      ctx.save(); rr(ctx, sx, sy, sw - 340, shh, 32); ctx.clip();
      const g = ctx.createLinearGradient(0, sy, 0, sy + shh); g.addColorStop(0, '#60A5FA'); g.addColorStop(1, '#C4B5FD'); ctx.fillStyle = g; ctx.fillRect(sx, sy, sw - 340, shh);
      for (let i = 0; i < 3; i++) { ctx.beginPath(); ctx.moveTo(sx, sy + shh); for (let x = 0; x <= sw - 340; x += 20) ctx.lineTo(sx + x, sy + shh * (0.62 + i * 0.12) + Math.sin(x / (160 - i * 30) + i + t * 0.3) * 30); ctx.lineTo(sx + sw - 340, sy + shh); ctx.closePath(); ctx.fillStyle = ['#6D28D9', '#4C1D95', '#2E1065'][i]; ctx.fill(); }
      circle(ctx, sx + 820, sy + 150, 60, '#FDE68A');
      fillRR(ctx, sx + 30, sy + 30, 150, 50, 12, '#DC2626'); T(ctx, 'AO VIVO', sx + 105, sy + 64, { size: 24, weight: 800, align: 'center' });
      fillRR(ctx, sx + 192, sy + 30, 110, 50, 12, 'rgba(0,0,0,0.45)'); T(ctx, '👁 1,2 mil'.replace('👁 ', ''), sx + 247, sy + 64, { size: 22, weight: 700, align: 'center' });
      // o overlay do Audial entra no canto
      const ok = spring(t, A.bota - 0.05, { f: 1.4, z: 6 });
      if (ok > 0) { ctx.save(); ctx.translate((1 - ok) * -600, 0); fillRR(ctx, sx + 30, sy + shh - 170, 520, 140, 30, 'rgba(15,10,20,0.82)'); cover(ctx, sx + 50, sy + shh - 150, 100, 11, 18); T(ctx, 'Noite de Verão', sx + 170, sy + shh - 100, { size: 30, weight: 800 }); T(ctx, 'Luna Alves', sx + 170, sy + shh - 64, { size: 22, weight: 400, color: '#E5E7EB' }); wavy(ctx, sx + 170, sy + shh - 46, 340, 0.4 + t * 0.003, t, { lw: 4, amp: 3, wl: 20 }); logo(ctx, sx + 515, sy + shh - 140, 34, {}); ctx.restore(); }
      ctx.restore();
      // o chat
      const msgs = [['ana', 'que música é essa??'], ['rafa', 'som demais'], ['jp', 'GG'], ['lu', 'manda o nome!'], ['mi', '🔥'.length ? 'top' : 'top'], ['caio', 'salvei na playlist']];
      msgs.forEach(([n, m0], i) => { const tt = p.cut + 0.3 + i * 0.4; if (t < tt) return; const y = sy + 60 + i * 90 - Math.max(0, (t - p.cut - 2.2)) * 0; T(ctx, n, sx + sw - 310, y, { size: 22, weight: 800, color: ['#F472B6', '#60A5FA', '#FBBF24', '#34D399', '#A78BFA', '#FB923C'][i], alpha: fade(t, tt, 0.15) }); T(ctx, m0, sx + sw - 310, y + 32, { size: 24, weight: 400, color: '#E5E7EB', alpha: fade(t, tt, 0.15) }); });
    });
    kinetic(ctx, 'Faz live?', W / 2, 160, t, A.live - 0.15, { size: 96, alpha: out(t, A.bota, 0.2) });
    if (t >= A.bota - 0.1) stamp(ctx, 'Bota o Audial na tela!', W / 2, 140, t, A.bota - 0.05, { size: 80, bg: 'pink', rot: -0.02 });
  };
  // um galho com espinhos e rosas que desabrocham
  function rose(ctx, x, y, r, k, hue = 350) {
    if (k <= 0) return;
    for (let i = 5; i >= 0; i--) { const rad = r * (0.25 + i * 0.15) * clamp(k * 1.4 - i * 0.08); if (rad <= 0) continue; ctx.beginPath(); for (let j = 0; j < 5; j++) { const th = j * 1.2566 + i * 0.6; ctx.ellipse(x + Math.cos(th) * rad * 0.35, y + Math.sin(th) * rad * 0.35, rad * 0.62, rad * 0.5, th, 0, 7); } ctx.fillStyle = hsl(hue, 0.82, 0.32 + i * 0.05); ctx.fill(); }
  }
  SC.temas = (ctx, t, p) => {
    const A = a('temas'), space = ease.inOutCubic(prog(t, A.buraco - 0.25, 0.45)), trio = ease.inOutCubic(prog(t, A.lindo - 0.2, 0.45));
    background(ctx, t, lerp(HUE.temas + 40, 270, space), { t0: p.cut, glow: 1 - 0.5 * space });
    const cw = 1240, ch = 700, cx = W / 2, cy = 520;
    const sc = lerp(1, 0.36, trio), dx = lerp(0, -600, trio);
    // tema Rosas
    if (space < 1) withScale(ctx, cx + dx, cy, sc * spring(t, p.cut, { f: 1.2, z: 6 }), () => {
      ctx.save(); ctx.globalAlpha = trio > 0 ? trio : 1 - space;
      card(ctx, -cw / 2, -ch / 2, cw, ch, 40, '#1A0A10'); ctx.save(); rr(ctx, -cw / 2, -ch / 2, cw, ch, 40); ctx.clip();
      ctx.strokeStyle = '#3F2A1D'; ctx.lineWidth = 10; ctx.lineCap = 'round';
      [[-cw / 2, -ch / 2 + 60, 1], [cw / 2, ch / 2 - 60, -1]].forEach(([bx, by, d]) => { ctx.beginPath(); ctx.moveTo(bx, by); ctx.bezierCurveTo(bx + d * 300, by + d * -40, bx + d * 420, by + d * 160, bx + d * 620, by + d * 90); ctx.stroke(); for (let i = 1; i < 6; i++) { const u = i / 6, xx = bx + d * 620 * u, yy = by + d * (Math.sin(u * 3) * 70); ctx.beginPath(); ctx.moveTo(xx, yy); ctx.lineTo(xx + d * 14, yy - 22); ctx.stroke(); } });
      const ROSES = [[-480, -230], [-250, -170], [-30, -260], [380, 200], [180, 250], [500, 110]];
      ROSES.forEach(([x, y], i) => rose(ctx, x, y, 70, spring(t, A.rosas + 0.15 + i * 0.3, { f: 1.2, z: 5 })));
      T(ctx, 'Noite de Verão', 0, 60, { size: 110, weight: 700, align: 'center', font: 'Caveat', color: '#FFE4E6' });
      T(ctx, 'Luna Alves', 0, 130, { size: 44, weight: 700, align: 'center', font: 'Caveat', color: '#FDA4AF' });
      ctx.restore(); ctx.restore();
    });
    // tema Espaço: a capa cai no buraco negro
    if (space > 0) withScale(ctx, cx + (trio ? 0 : 0), cy, sc * (trio ? 1 : 1), () => {
      ctx.save(); ctx.globalAlpha = trio > 0 ? 1 : space;
      card(ctx, -cw / 2, -ch / 2, cw, ch, 40, '#05030B'); ctx.save(); rr(ctx, -cw / 2, -ch / 2, cw, ch, 40); ctx.clip();
      for (let i = 0; i < 80; i++) circle(ctx, (U.hash(i, 1) - 0.5) * cw, (U.hash(i, 2) - 0.5) * ch, 1 + U.hash(i, 3) * 2.5, `rgba(255,255,255,${0.4 + 0.6 * U.hash(i, 4)})`);
      for (let i = 0; i < 5; i++) { ctx.save(); ctx.rotate(t * (0.8 - i * 0.1)); ctx.beginPath(); ctx.ellipse(0, 0, 330 - i * 40, 110 - i * 12, 0, 0, 7); ctx.strokeStyle = hsl(25 + i * 10, 0.95, 0.6, 0.5 - i * 0.07); ctx.lineWidth = 16 - i * 2; ctx.stroke(); ctx.restore(); }
      circle(ctx, 0, 0, 96, '#000'); ctx.beginPath(); ctx.arc(0, 0, 100, 0, 7); ctx.strokeStyle = 'rgba(253,186,116,0.9)'; ctx.lineWidth = 5; ctx.stroke();
      const sw = ease.inCubic(prog(t, A.engolindo - 0.1, 1.1));
      if (sw < 1) { const ang = sw * 7, rad = 420 * (1 - sw); ctx.save(); ctx.translate(Math.cos(ang) * rad, Math.sin(ang) * rad * 0.5); ctx.rotate(ang * 2); const s = 180 * (1 - sw * 0.9); cover(ctx, -s / 2, -s / 2, s, 12, s * 0.12); ctx.restore(); }
      ctx.restore(); ctx.restore();
    });
    if (trio > 0) {
      // tema Vidro, à direita
      withScale(ctx, cx + 600, cy, sc * trio, () => { ctx.save(); rr(ctx, -cw / 2, -ch / 2, cw, ch, 40); ctx.clip(); ctx.filter = 'blur(40px)'; cover(ctx, -cw / 2 - 100, -ch / 2 - 100, cw + 200, 11, 0); ctx.filter = 'none'; fillRR(ctx, -cw / 2 + 120, -ch / 2 + 150, cw - 240, ch - 300, 50, 'rgba(10,10,16,0.55)'); cover(ctx, -cw / 2 + 170, -ch / 2 + 200, 300, 11, 30); T(ctx, 'Noite de Verão', -40, -40, { size: 64, weight: 800 }); T(ctx, 'Luna Alves', -40, 30, { size: 40, weight: 400, color: '#D1D5DB' }); ctx.restore(); });
      ['Rosas', 'Espaço', 'Vidro'].forEach((n, i) => T(ctx, n, cx + (i - 1) * 600, cy + 200, { size: 44, weight: 800, align: 'center', alpha: fade(t, A.lindo + i * 0.1) }));
      stamp(ctx, 'Fica lindo demais!', W / 2, 920, t, A.lindo + 0.2, { size: 96, bg: 'pink', rot: -0.03 });
      if (!LIMPO) for (let i = 0; i < 14; i++) { const st = A.lindo + U.hash(i, 7) * 1.2, u = prog(t, st, 0.6); if (u > 0 && u < 1) m3shape(ctx, 'sunny', 200 + U.hash(i, 8) * 1520, 200 + U.hash(i, 9) * 600, 22 * Math.sin(u * Math.PI), t, '#FDE047'); }
    } else {
      const lbl = t < A.buraco - 0.2 ? 'Rosas desabrochando' : 'Um buraco negro!';
      const l0 = t < A.buraco - 0.2 ? A.rosas : A.buraco - 0.1;
      kinetic(ctx, lbl, W / 2, 990, t, l0, { size: 72, color: '#FFF1F2' });
    }
  };
  SC.pera = (ctx, t, p) => {
    const A = a('pera');
    const zoom = 1 + 0.08 * ease.inOutCubic(prog(t, p.cut, drop - p.cut));
    ctx.save(); ctx.translate(W / 2, H / 2); ctx.scale(zoom, zoom); ctx.translate(-W / 2, -H / 2);
    background(ctx, t, 260, { t0: p.cut, sat: 0.3, glow: 0.5, calm: true, deco: 0.5 });
    monitor(ctx, 820, 470, 900, (c) => desktopUI(c, t));
    stamp(ctx, 'Mas pera aí…', 820, 960, t, A.pera - 0.05, { size: 84, rot: 0.02 });
    if (t >= A.celular - 0.1) {
      const k = spring(t, A.celular - 0.1, { f: 1.8, z: 6 });
      withScale(ctx, 1540, 470, k, () => { rr(ctx, -150, -290, 300, 580, 50); ctx.setLineDash([22, 16]); ctx.strokeStyle = 'rgba(255,255,255,0.7)'; ctx.lineWidth = 8; ctx.stroke(); ctx.setLineDash([]); T(ctx, '?', 0, 90, { size: 300, weight: 800, align: 'center', color: '#FDE047' }); }, Math.sin(t * 10) * 0.06);
    }
    ctx.restore();
  };
  SC.android = (ctx, t, p) => {
    background(ctx, t, HUE.android, { t0: p.cut, glow: 1.3 });
    rays(ctx, t, drop, 1380, 540, '255,200,230', 26);
    const A = a('android');
    const fl = 1 - prog(t, drop, 0.3); if (fl > 0) { ctx.fillStyle = `rgba(255,240,245,${0.6 * fl})`; ctx.fillRect(0, 0, W, H); }
    if (!LIMPO) for (let i = 0; i < 4; i++) { const rp = prog(t, drop + i * 0.1, 1); if (rp > 0 && rp < 1) m3shape(ctx, ['cookie', 'flower', 'sunny', 'clover'][i], 1380, 540, 200 + 900 * ease.outCubic(rp), t * 0.3 + i, hsl(330 + i * 25, 0.9, 0.65, 0.35 * (1 - rp))); }
    const k = spring(t, drop, { f: 1.5, z: 6.5 });
    phone(ctx, 1380, 540 + (1 - k) * 800 - hop(t, 12) * clamp(t - drop - 0.6), 860, (c) => phoneUI(c, t, PAL0), { rot: (1 - k) * 0.4 });
    burstConfetti(ctx, t, drop, 1380, 600, { n: 140, seed: 11, power: 1500 });
    burstConfetti(ctx, t, drop + 0.15, 300, 1000, { n: 60, seed: 12, power: 1300, spread: 1.2, dir: -1.2 });
    kinetic(ctx, 'O Audial chegou no', 120, 430, t, A.chegou - 0.25, { size: 84, align: 'left' });
    stamp(ctx, 'Android!', 470, 600, t, A.android - 0.1, { size: 190, rot: -0.05, fill: '#FFFFFF' });
  };
  SC.cores = (ctx, t, p) => {
    const A = a('cores'), seed = coresSeed(t), pal = palette(seed), four = ease.inOutCubic(prog(t, A.cada - 0.25, 0.45));
    background(ctx, t, seed[0], { t0: p.cut });
    if (four < 1) {
      ctx.save(); ctx.globalAlpha = 1 - four;
      phone(ctx, 1380, 540, 860, (c) => phoneUI(c, t, pal));
      const tw = A.cores - 0.15;
      const sel = S.WALL.filter((x) => t >= x - 0.05).length;
      for (let i = 0; i < 3; i++) {
        const kk = spring(t, tw + i * 0.08, { f: 1.4, z: 6 }); const x = 140 + i * 230, y = 470, ww = 190, hh = 350;
        withScale(ctx, x + ww / 2, y + hh / 2 - (sel === i + 1 ? hop(t, 12) : 0), kk, () => {
          const [h0] = SEEDS[i + 1]; const g = ctx.createLinearGradient(-ww / 2, -hh / 2, ww / 2, hh / 2); g.addColorStop(0, hsl(h0, 0.8, 0.58)); g.addColorStop(1, hsl(h0 + 35, 0.65, 0.2));
          fillRR(ctx, -ww / 2, -hh / 2, ww, hh, 30, g);
          ctx.save(); rr(ctx, -ww / 2, -hh / 2, ww, hh, 30); ctx.clip(); m3shape(ctx, ['flower', 'cookie', 'clover'][i], ww * 0.15, -hh * 0.1, ww * 0.42, t * 0.3, hsl(h0 + 20, 0.9, 0.82, 0.35)); ctx.restore();
          if (sel === i + 1) { const sk = spring(t, S.WALL[i], { f: 2, z: 7 }); rr(ctx, -ww / 2 - 12, -hh / 2 - 12, ww + 24, hh + 24, 40); ctx.strokeStyle = '#fff'; ctx.lineWidth = 7 * sk; ctx.stroke(); circle(ctx, ww / 2 - 26, -hh / 2 + 26, 22 * sk, '#fff'); icon.check(ctx, ww / 2 - 26, -hh / 2 + 26, 26 * sk, hsl(h0, 0.8, 0.3)); }
        });
      }
      kinetic(ctx, 'As cores do seu', 140, 250, t, A.cores - 0.1, { size: 84, align: 'left' });
      kinetic(ctx, 'papel de parede!', 140, 355, t, A.papel - 0.1, { size: 84, align: 'left', grad: pal.primary });
      ctx.restore();
    }
    if (four > 0) {
      const hues = [SEEDS[0], SEEDS[1], SEEDS[2], SEEDS[3], [270, 0.8]];
      for (let i = 0; i < 5; i++) { const k = spring(t, A.cada - 0.2 + i * 0.1, { f: 1.5, z: 5.5 }); phone(ctx, 260 + i * 350, 500 - hop(t + i * 0.12, 22), 640 * k, (c) => phoneUI(c, t, palette(hues[i])), { rot: (i - 2) * 0.04 }); }
      stamp(ctx, 'Cada celular, um Audial diferente!', W / 2, 960, t, A.cada + 0.2, { size: 72, bg: 'pink', rot: -0.02 });
    }
  };
  SC.bloqueio = (ctx, t, p) => {
    background(ctx, t, HUE.bloqueio, { t0: p.cut });
    const A = a('bloqueio'), pal = palette([222, 0.8]);
    const lk = ease.inOutCubic(prog(t, A.bloqueou + 0.15, 0.35));
    const wig = t >= A.nem ? Math.sin((t - A.nem) * 18) * 0.06 * Math.exp(-2.5 * (t - A.nem)) : 0;
    phone(ctx, 1320, 540, 880, (c) => phoneUI(c, t, pal, { lock: lk, lockT: A.bloqueou + 0.15 }), { rot: wig });
    // notas saindo do celular
    if (t >= A.nem - 0.1) for (let i = 0; i < 9; i++) { const st = A.nem - 0.1 + i * 0.22, u = (t - st) / 1.6; if (u < 0 || u > 1) continue; icon.note(ctx, 1320 + Math.sin(i * 2.1) * 260 * u + (i % 2 ? 140 : -140) * u, 400 - 330 * u, 70, hsl(200 + i * 25, 0.9, 0.75, 1 - u)); }
    kinetic(ctx, 'Bloqueou a tela?', 140, 360, t, A.bloqueou - 0.05, { size: 92, align: 'left' });
    if (t >= A.nem - 0.15) stamp(ctx, 'A música nem liga!', 560, 540, t, A.nem - 0.1, { size: 80, bg: '#FDE047', fill: '#1E3A8A', rot: -0.04 });
    kinetic(ctx, 'Continua tocando!', 140, 760, t, A.continua - 0.05, { size: 92, align: 'left', grad: '#93C5FD' });
  };
  SC.velhinho = (ctx, t, p) => {
    background(ctx, t, HUE.velhinho, { t0: p.cut });
    const A = a('velhinho'), bat = ease.inOutCubic(prog(t, A.bateria - 0.2, 0.4));
    const k = spring(t, p.cut, { f: 1.3, z: 6 });
    const pal = palette([170, 0.75]);
    const px = lerp(1300, 1200, bat);
    phone(ctx, px, 540 - hop(t, 14), 640 * k, (c) => phoneUI(c, t, pal), { old: true, rot: Math.sin(t * 4) * 0.03 });
    // velocidade: riscos ao lado
    if (t >= A.levinho) for (let i = 0; i < 5; i++) { const u = ((t - A.levinho) * 2.2 + i * 0.2) % 1; ctx.fillStyle = `rgba(255,255,255,${0.5 * (1 - u)})`; fillRR(ctx, px + 260 + u * 260, 380 + i * 70, 140 * (1 - u), 12, 6, `rgba(255,255,255,${0.5 * (1 - u)})`); }
    kinetic(ctx, 'Roda até naquele', 120, 300, t, A.roda - 0.05, { size: 80, align: 'left', alpha: out(t, A.bateria, 0.2) });
    kinetic(ctx, 'celular velhinho!', 120, 400, t, A.velhinho - 0.1, { size: 80, align: 'left', grad: '#FDE047', alpha: out(t, A.bateria, 0.2) });
    [['Levinho', A.levinho], ['Rapidinho', A.rapidinho]].forEach(([s, t0], i) => { if (t >= t0 - 0.1) stamp(ctx, s, 330 + i * 120, 590 + i * 140, t, t0 - 0.05, { size: 70, bg: i ? '#38BDF8' : '#34D399', fill: '#042F2E', rot: i ? 0.04 : -0.04, alpha: out(t, A.bateria, 0.2) }); });
    if (bat > 0) {
      // a bateria cheia, feliz
      withScale(ctx, 1560, 520, spring(t, A.bateria - 0.15, { f: 1.5, z: 6 }), () => {
        fillRR(ctx, -110, -200, 220, 400, 40, '#ECFDF5'); fillRR(ctx, -40, -230, 80, 40, 12, '#ECFDF5');
        const lvl = clamp((t - A.bateria) / 0.8); fillRR(ctx, -90, 180 - 360 * (0.2 + 0.8 * lvl), 180, 360 * (0.2 + 0.8 * lvl), 26, '#22C55E');
        circle(ctx, -36, -10, 12, '#064E3B'); circle(ctx, 36, -10, 12, '#064E3B');
        ctx.beginPath(); ctx.arc(0, 20, 40, 0.15 * Math.PI, 0.85 * Math.PI); ctx.strokeStyle = '#064E3B'; ctx.lineWidth = 10; ctx.lineCap = 'round'; ctx.stroke();
      }, Math.sin(t * 6) * 0.05);
      if (!LIMPO) for (let i = 0; i < 4; i++) { const u = ((t - A.bateria) * 0.9 + i * 0.25) % 1; if (t > A.bateria) icon.heart(ctx, 1560 + Math.sin(i * 2) * 140, 300 - u * 220, 50 * (1 - u * 0.5), `rgba(244,63,94,${1 - u})`); }
      kinetic(ctx, 'e a bateria agradece!', 120, 540, t, A.bateria - 0.05, { size: 80, align: 'left' });
    }
  };
  SC.gratis = (ctx, t, p) => {
    background(ctx, t, HUE.gratis, { t0: p.cut, glow: 1.2 });
    rays(ctx, t, a('gratis').graca - 0.15, W / 2, 330, '255,240,170', 20);
    const A = a('gratis');
    stamp(ctx, 'De graça!', W / 2, 330, t, A.graca - 0.15, { size: 200, rot: -0.04, bg: '#FDE047', fill: '#9F1239', padX: 70, padY: 30 });
    if (t >= A.graca) burstConfetti(ctx, t, A.graca - 0.1, W / 2, 330, { n: 90, seed: 21, power: 1300 });
    [['Sem conta', A.conta], ['Sem anúncio', A.anuncio], ['Sem rastreamento', A.rastreamento]].forEach(([s, t0], i) => {
      const x = W / 2 + (i - 1) * 580, y = 720 - (t >= t0 ? hop(t + i * 0.15, 10) : 0);
      if (t < t0 - 0.12) return;
      const k = spring(t, t0 - 0.12, { f: 1.7, z: 6 });
      withScale(ctx, x, y, k, () => {
        const w = measure(ctx, s, 50, 800) + 150;
        fillRR(ctx, -w / 2, -64, w, 128, 64, '#FFFFFF');
        circle(ctx, -w / 2 + 64, 0, 36, PINK[1]); icon.check(ctx, -w / 2 + 64, 0, 40, '#fff');
        T(ctx, s, -w / 2 + 116, 18, { size: 50, weight: 800, color: '#881337' });
      }, [-0.04, 0.03, -0.02][i]);
    });
  };
  SC.idiomas = (ctx, t, p) => {
    background(ctx, t, HUE.idiomas, { t0: p.cut });
    const A = a('idiomas'), en = t >= A.ingles - 0.05 ? 'en' : 'pt';
    const k = spring(t, p.cut, { f: 1.2, z: 6 });
    monitor(ctx, 700 - (1 - k) * 600, 470, 960, (c) => desktopUI(c, t, PAL0, en), { alpha: clamp(k * 2) });
    phone(ctx, 1460 + (1 - k) * 600, 470 - hop(t, 10), 660, (c) => phoneUI(c, t, PAL0, { lang: en }), { alpha: clamp(k * 2) });
    kinetic(ctx, 'No PC e no celular…', W / 2, 160, t, A.pc - 0.05, { size: 80 });
    // a plaquinha do idioma vira
    if (t >= A.portugues - 0.15) {
      const flip = t >= A.ingles - 0.05 ? Math.cos(Math.PI * clamp((t - A.ingles + 0.05) / 0.25)) : 1;
      const k2 = spring(t, A.portugues - 0.15, { f: 1.6, z: 6 });
      const lbl = Math.abs(flip) === flip || t < A.ingles + 0.07 ? (t < A.ingles + 0.07 ? 'Português' : 'English') : 'English';
      withScale(ctx, W / 2, 970, k2, () => { ctx.scale(1, Math.max(0.05, Math.abs(flip))); const w = measure(ctx, lbl, 64, 800) + 110; fillRR(ctx, -w / 2, -56, w, 112, 56, t < A.ingles + 0.07 ? '#FDE047' : '#38BDF8'); T(ctx, lbl, 0, 23, { size: 64, weight: 800, align: 'center', color: '#0C4A6E' }); });
    }
  };
  SC.audial = (ctx, t, p) => {
    background(ctx, t, HUE.audial, { t0: p.cut, glow: 1.4 });
    rays(ctx, t, p.cut, W / 2, 360, '255,230,150', 28);
    const A = a('audial');
    const rk = spring(t, p.cut, { f: 1.2, z: 4 });
    glow(ctx, W / 2, 360, 520 * rk, '244,63,94');
    logo(ctx, W / 2, 360 - hop(t, 14), 290, logoIn(t, p.cut));
    burstConfetti(ctx, t, p.cut + 0.05, W / 2, 360, { n: 150, seed: 31, power: 1600 });
    stamp(ctx, 'Audial!', W / 2, 770, t, A.audial + 0.05, { size: 150, rot: -0.03 });
    kinetic(ctx, 'A sua música, do seu jeito!', W / 2, 960, t, A.sua - 0.05, { size: 76, grad: '#FDE047' });
  };
  SC.baixa = (ctx, t, p) => {
    background(ctx, t, HUE.baixa, { t0: p.cut });
    const A = a('baixa');
    logo(ctx, W / 2, 280 - hop(t, 10), 220, logoIn(t, p.cut));
    kinetic(ctx, 'Baixa grátis em', W / 2, 530, t, A.baixa - 0.05, { size: 72, color: '#FFE4E6' });
    const ku = spring(t, A.url - 0.1, { f: 1.4, z: 5.5 });
    if (ku > 0) withScale(ctx, W / 2, 680, ku * (1 + 0.03 * beatPulse(t)), () => { const url = 'audial.com.br', uw = measure(ctx, url, 110, 800) + 140; ctx.save(); ctx.shadowColor = 'rgba(225,29,72,0.6)'; ctx.shadowBlur = 60; fillRR(ctx, -uw / 2, -86, uw, 172, 86, '#FFFFFF'); ctx.restore(); ctx.font = `800 110px ${FONT}`; ctx.textAlign = 'center'; ctx.fillStyle = pinkGrad(ctx, -uw / 2, 0, uw / 2, 0); ctx.fillText(url, 0, 38); });
    [['Windows', 'monitor'], ['Android', 'phone']].forEach(([n, ic], i) => {
      const k = spring(t, A.url + 0.3 + i * 0.15, { f: 1.5, z: 6 });
      withScale(ctx, W / 2 + (i ? 210 : -210), 880, k, () => { const tw = measure(ctx, n, 46, 800), pw = tw + 150; fillRR(ctx, -pw / 2, -50, pw, 100, 50, 'rgba(255,255,255,0.16)'); icon[ic](ctx, -pw / 2 + 58, 0, 46, '#FFE4E6'); T(ctx, n, -pw / 2 + 102, 17, { size: 46, weight: 800 }); });
    });
    if (t >= A.url) burstConfetti(ctx, t, A.url, W / 2, 680, { n: 100, seed: 41, power: 1400 });
  };

  // ---------- montagem: cada corte abre a cena nova num círculo que cresce do centro ----------
  const sceneIdx = (t) => { let i = 0; for (const p of S.P) if (t >= (p.i === 0 ? 0 : p.cut)) i = p.i; return i; };
  // a câmera: empurra devagar durante a cena, flutua um pouco e pulsa de leve na batida
  function camera(ctx, t, p, fn) {
    const end = S.S[p.id][1], u = clamp((t - p.cut) / Math.max(1, end - p.cut));
    const z = 1.02 + 0.035 * ease.inOutQuad(u) + (grooving(t) ? 0.006 * beatPulse(t) : 0);
    const dx = Math.sin(t * 0.35 + p.i) * 10, dy = Math.cos(t * 0.27 + p.i) * 7;
    ctx.save(); ctx.translate(W / 2 + dx, H / 2 + dy); ctx.scale(z, z); ctx.translate(-W / 2, -H / 2); fn(); ctx.restore();
  }
  // ---------- transições: cada corte tem a sua, e o meio dela cai na batida do corte ----------
  // tipo: [antes do corte, depois do corte]
  const TIPOS = { whip: [0.18, 0.24], whipV: [0.18, 0.24], zoom: [0.22, 0.3], spin: [0.2, 0.3], push: [0.16, 0.28], slices: [0, 0.5], shape: [0, 0.5], flash: [0, 0.5] };
  const TR = { estilos: 'zoom', mix: 'whip', paradas: 'slices', sala: 'spin', entrar: 'push', live: 'whipV', temas: 'zoom', android: 'flash', cores: 'shape', bloqueio: 'whip', velhinho: 'spin', gratis: 'slices', idiomas: 'whipV', audial: 'flash', baixa: 'push' };
  function transicao(t) {
    for (let i = 1; i < S.P.length; i++) {
      const p = S.P[i], kind = TR[p.id]; if (!kind) continue;
      const [pre, post] = TIPOS[kind], a0 = p.cut - pre, b0 = p.cut + post;
      if (t >= a0 && t < b0) return { q: S.P[i - 1], p, i, kind, u: (t - a0) / (b0 - a0), mid: pre / (pre + post) };
    }
    return null;
  }
  // camadas fora da tela, do tamanho do quadro
  const LAY = {};
  function layer(name, ctx) { const cv = ctx.canvas; let c = LAY[name]; if (!c || c.width !== cv.width || c.height !== cv.height) { c = document.createElement('canvas'); c.width = cv.width; c.height = cv.height; LAY[name] = c; } const x = c.getContext('2d'); x.setTransform(1, 0, 0, 1, 0, 0); x.clearRect(0, 0, c.width, c.height); x.setTransform(ctx.getTransform()); return c; }
  function cena(ctx, name, p, t) { const c = layer(name, ctx), x = c.getContext('2d'); camera(x, t, p, () => SC[p.id](x, t, p)); return c; }
  // desenha uma camada transformada (em coordenadas do filme), com motion blur na direção do movimento
  function put(ctx, cv, { x = 0, y = 0, s = 1, r = 0, a = 1, streak = 0, dir = [1, 0], blur = 0, clip = null } = {}) {
    if (a <= 0.001) return;
    const k = ctx.canvas.width / W, n = streak > 3 ? Math.min(40, Math.ceil(streak / 11)) : 1; // amostras do motion blur
    ctx.save(); ctx.setTransform(1, 0, 0, 1, 0, 0);
    if (clip) { ctx.beginPath(); clip(ctx, k); ctx.clip(); }
    if (blur > 0.3) ctx.filter = `blur(${(blur * k).toFixed(1)}px)`;
    for (let j = 0; j < n; j++) {
      const o = n > 1 ? (j / (n - 1) - 0.5) * streak : 0;
      ctx.save(); ctx.globalAlpha = a * (n > 1 ? 1 / (j + 1) : 1);
      ctx.translate((W / 2 + x + dir[0] * o) * k, (H / 2 + y + dir[1] * o) * k); ctx.rotate(r); ctx.scale(s, s); ctx.translate((-W / 2) * k, (-H / 2) * k);
      ctx.drawImage(cv, 0, 0); ctx.restore();
    }
    ctx.restore();
  }
  function compor(ctx, t, { q, p, i, kind, u, mid }) {
    const tq = Math.min(t, p.cut - 1 / 120), tp = Math.max(t, p.cut);
    const A = kind === 'flash' ? null : cena(ctx, 'A', q, tq), B = cena(ctx, 'B', p, tp);
    const e = ease.inOutCubic(u), v = Math.sin(Math.PI * u); // v: velocidade (máxima no meio, que é o corte)
    const accent = hsl(HUE[p.id] + 20, 0.9, 0.62);
    if (kind === 'whip' || kind === 'whipV') {
      const hz = kind === 'whip', d = hz ? W : H, dir = hz ? [1, 0] : [0, 1];
      const ee = u < mid ? 0.5 * ease.inExpo(u / mid) : 0.5 + 0.5 * ease.outExpo((u - mid) / (1 - mid));
      const off = -ee * d * 1.0;
      put(ctx, A, { x: hz ? off : 0, y: hz ? 0 : off, streak: 520 * v, dir });
      put(ctx, B, { x: hz ? off + d : 0, y: hz ? 0 : off + d, streak: 520 * v, dir });
    } else if (kind === 'zoom') {
      const z1 = u < mid ? 1 + 1.6 * ease.inExpo(u / mid) : 3;
      if (u < mid + 0.15) put(ctx, A, { s: z1, blur: 22 * ease.inCubic(clamp(u / mid)), a: 1 - clamp((u - mid + 0.1) / 0.25) });
      if (u >= mid - 0.12) { const w2 = clamp((u - mid + 0.12) / (1 - mid + 0.12)); put(ctx, B, { s: 0.55 + 0.45 * ease.outExpo(w2), blur: 22 * (1 - ease.outCubic(w2)), a: clamp(w2 * 3) }); }
    } else if (kind === 'spin') {
      if (u < mid + 0.1) put(ctx, A, { s: 1 + 0.9 * ease.inExpo(clamp(u / mid)), r: 0.5 * ease.inExpo(clamp(u / mid)), blur: 18 * clamp(u / mid), a: 1 - clamp((u - mid + 0.05) / 0.15) });
      if (u >= mid - 0.05) { const w2 = clamp((u - mid + 0.05) / (1 - mid + 0.05)); put(ctx, B, { s: 1.6 - 0.6 * ease.outExpo(w2), r: -0.5 * (1 - ease.outExpo(w2)), blur: 18 * (1 - ease.outCubic(w2)), a: clamp(w2 * 4) }); }
    } else if (kind === 'push') {
      const ee = ease.inOutExpo ? ease.inOutExpo(u) : e;
      put(ctx, A, { y: -ee * H * 0.35, s: 1 - 0.12 * ee, a: 1, streak: 260 * v, dir: [0, 1] });
      ctx.save(); ctx.fillStyle = `rgba(0,0,0,${0.45 * ee})`; ctx.setTransform(1, 0, 0, 1, 0, 0); ctx.fillRect(0, 0, ctx.canvas.width, ctx.canvas.height); ctx.restore();
      put(ctx, B, { y: (1 - ee) * H, streak: 260 * v, dir: [0, 1], clip: (c, k) => c.roundRect(0, (1 - ee) * H * k, W * k, H * k, (1 - ee) * 80 * k) });
    } else if (kind === 'slices') {
      put(ctx, A, {});
      const n = 7, bw = W / n;
      for (let j = 0; j < n; j++) {
        const w2 = ease.inOutExpo ? ease.inOutExpo(clamp((u - j * 0.055) / 0.62)) : ease.inOutCubic(clamp((u - j * 0.055) / 0.62));
        if (w2 <= 0) continue;
        const top = -H + w2 * H;
        ctx.save(); ctx.setTransform(1, 0, 0, 1, 0, 0); const k = ctx.canvas.width / W;
        ctx.fillStyle = accent; ctx.fillRect(j * bw * k, (top + H - 14) * k, bw * k + 1, 14 * k * (1 - w2) + 1); ctx.restore();
        put(ctx, B, { y: top * 0.35, clip: (c, k) => c.rect(j * bw * k, 0, bw * k + 1, (top + H) * k) });
      }
    } else if (kind === 'shape') {
      const [ox, oy] = ORIG[p.id] || [W / 2, H / 2], rot = (t - p.cut) * 1.6 + i;
      const u1 = clamp(u / 0.85), u2 = clamp((u - 0.12) / 0.85);
      put(ctx, A, { s: 1 + 0.15 * e, blur: 8 * e });
      ctx.save(); m3shape(ctx, MORPH[i % 5], ox, oy, 2700 * ease.inOutCubic(u1), rot, accent); ctx.restore();
      put(ctx, B, { s: 1.15 - 0.15 * ease.outCubic(u2), clip: (c, k) => { c.save(); c.scale(k, k); m3path(c, MORPH[(i + 2) % 5], ox, oy, 2700 * ease.inOutCubic(u2), -rot); c.restore(); } });
    } else if (kind === 'flash') {
      put(ctx, B, { s: 1.12 - 0.12 * ease.outExpo(u), blur: 10 * (1 - ease.outCubic(clamp(u * 2.5))) });
      const f = 1 - clamp(u * 2.2); if (f > 0) { ctx.save(); ctx.setTransform(1, 0, 0, 1, 0, 0); ctx.fillStyle = `rgba(255,245,250,${0.85 * f})`; ctx.fillRect(0, 0, ctx.canvas.width, ctx.canvas.height); ctx.restore(); }
    }
  }
  const ORIG = { mix: [560, 470], android: [1380, 540], pera: [820, 470], gratis: [960, 330], audial: [960, 400] };
  UI.setTheme({ font: FONT });
  Studio.film({
    fadeOut: 1.2,
    post: { paper: 0, grain: 0, vignette: 0.22, bloom: 0.22 },
    draw(ctx, t) {
      const tr = transicao(t);
      if (!tr) { const p = S.P[sceneIdx(t)]; camera(ctx, t, p, () => SC[p.id](ctx, t, p)); return; }
      compor(ctx, t, tr);
    },
  });
})();
