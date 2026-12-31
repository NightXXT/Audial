// Fogos de artifício em <canvas>, sem biblioteca: foguetes, cinco tipos de estouro e uma frase desenhada em faíscas.
// Só o desenho; quando aparecem e por quanto tempo é com o AnoNovo.astro.
interface Faisca {
  x: number; y: number; vx: number; vy: number;
  vida: number; idade: number;
  cor: string; tam: number;
  peso: number; ar: number;      // gravidade e atrito do ar
  rastro: number;                // força da cauda (0 a 1; 0 não deixa)
  ax: number; ay: number;        // onde estava no quadro anterior
  pisca: boolean;
  alvo?: { x: number; y: number; x0: number; y0: number; solta: number }; // faísca da frase: vai até a letra e depois cai
}
interface Foguete { x: number; y: number; vy: number; vx: number; topo: number; cor: string; tipo: Tipo; forca: number; frase?: string[] }
type Tipo = "bola" | "crisantemo" | "salgueiro" | "anel" | "dupla";

const CORES = ["#F43F5E", "#FB7185", "#F751A1", "#A78BFA", "#8B5CF6", "#FFC857", "#5EEAD4", "#7DD3FC"];
const OURO = "#FFC857";
const TIPOS: Tipo[] = ["bola", "crisantemo", "salgueiro", "anel", "dupla"];
const sorte = (a: number, b: number) => a + Math.random() * (b - a);
const um = <T,>(lista: readonly T[]) => lista[Math.floor(Math.random() * lista.length)];

export class Fogos {
  private faiscas: Faisca[] = [];
  private foguetes: Foguete[] = [];
  private claroes: { x: number; y: number; r: number; cor: string; idade: number }[] = [];
  private brilhos = new Map<string, HTMLCanvasElement>();
  private espera = 0;
  /** As caudas ficam numa camada à parte, que vai se apagando: assim elas fazem curva e somem macias. */
  private cauda = document.createElement("canvas");
  private cc = this.cauda.getContext("2d")!;
  private apagar = 0;
  w = 0; h = 0;
  /** Segundos entre um foguete e outro; 0 para de soltar. */
  intervalo = 0;
  /** Onde os foguetes estouram, em fração da altura (o topo é 0). */
  faixa: [number, number] = [0.12, 0.45];

  constructor(private ctx: CanvasRenderingContext2D, private leve: boolean) {}

  tamanho(w: number, h: number, escala: number) {
    this.w = w; this.h = h;
    this.cauda.width = w * escala; this.cauda.height = h * escala;
    this.cc.setTransform(escala, 0, 0, escala, 0, 0);
    this.cc.lineCap = "round";
  }
  get vazio() { return !this.faiscas.length && !this.foguetes.length && !this.claroes.length; }

  soltar(x = sorte(0.1, 0.9), topo = sorte(...this.faixa), tipo: Tipo = um(TIPOS), forca = sorte(0.8, 1.2), frase?: string[]) {
    const y = topo * this.h, sobe = this.h - y;
    // sobe freando: chega ao topo quase parado, em pouco mais de um segundo
    this.foguetes.push({ x: x * this.w, y: this.h + 10, vx: sorte(-14, 14), vy: -sobe * 1.75, topo: y, cor: tipo === "salgueiro" ? OURO : um(CORES), tipo, forca, frase });
  }

  /** Um foguete que, ao estourar, escreve a frase no céu (uma linha por item). */
  escrever(linhas: string[], topo = 0.4) { this.soltar(0.5, topo, "bola", 1, linhas); }

  passo(dt: number) {
    this.apagar += dt;
    if (this.intervalo > 0 && (this.espera -= dt) <= 0) {
      this.soltar();
      this.espera = this.intervalo * sorte(0.5, 1.5);
    }
    this.foguetes = this.foguetes.filter((f) => {
      f.y += f.vy * dt; f.x += f.vx * dt;
      f.vy *= Math.exp(-1.55 * dt);
      // a cauda de fagulhas douradas do foguete
      if (Math.random() < dt * 70) this.nova({ x: f.x, y: f.y, vx: sorte(-12, 12), vy: sorte(10, 50), vida: sorte(0.25, 0.6), cor: "#FFD9A0", tam: 1.1, peso: 40, ar: 1, rastro: 0 });
      if (f.y > f.topo && f.vy < -this.h * 0.12) return true;
      if (f.frase) this.frase(f); else this.estourar(f);
      return false;
    });
    for (const p of this.faiscas) {
      p.idade += dt;
      p.ax = p.x; p.ay = p.y;
      const a = p.alvo;
      if (a && p.idade < a.solta) {
        const k = 1 - Math.pow(1 - Math.min(1, p.idade / 0.95), 4); // abre rápido e assenta na letra
        p.x = a.x0 + (a.x - a.x0) * k; p.y = a.y0 + (a.y - a.y0) * k;
        continue;
      }
      const freio = Math.exp(-p.ar * dt);
      p.vx *= freio; p.vy = p.vy * freio + p.peso * dt;
      p.x += p.vx * dt; p.y += p.vy * dt;
    }
    this.faiscas = this.faiscas.filter((p) => p.idade < p.vida && p.y < this.h + 40);
    for (const c of this.claroes) c.idade += dt;
    this.claroes = this.claroes.filter((c) => c.idade < 0.5);
  }

  desenhar() {
    const { ctx, cc } = this;
    // apaga em passos de pelo menos 1/30 s: com alfa muito baixo o canvas arredonda e deixaria sujeira na tela
    if (this.apagar >= 1 / 31) {
      cc.globalCompositeOperation = "destination-out";
      cc.globalAlpha = 1 - Math.exp(-this.apagar * 4.6);
      cc.fillRect(0, 0, this.w, this.h);
      this.apagar = 0;
    }
    cc.globalCompositeOperation = "lighter";
    ctx.clearRect(0, 0, this.w, this.h);
    ctx.globalCompositeOperation = "lighter";
    for (const c of this.claroes) {
      ctx.globalAlpha = Math.pow(1 - c.idade / 0.5, 2) * 0.5;
      ctx.drawImage(this.brilho(c.cor), c.x - c.r, c.y - c.r, c.r * 2, c.r * 2);
    }
    for (const p of this.faiscas) {
      const resto = 1 - p.idade / p.vida;
      let alfa = Math.min(1, resto * 1.7);
      if (p.pisca && resto < 0.55) alfa *= Math.random() < 0.5 ? 0.2 : 1;
      const solta = !p.alvo || p.idade >= p.alvo.solta;
      if (p.rastro > 0 && (solta || p.idade < 0.5)) {
        cc.globalAlpha = alfa * p.rastro * (solta ? 1 : 0.35);
        cc.strokeStyle = p.cor; cc.lineWidth = p.tam * (0.5 + 0.5 * resto);
        cc.beginPath(); cc.moveTo(p.ax, p.ay); cc.lineTo(p.x, p.y); cc.stroke();
      }
      ctx.globalAlpha = alfa;
      const r = p.tam * (solta ? 1.6 + 1.7 * resto : 3.2);
      ctx.drawImage(this.brilho(p.cor), p.x - r, p.y - r, r * 2, r * 2);
    }
    ctx.globalAlpha = 1;
    ctx.drawImage(this.cauda, 0, 0, this.w, this.h);
    for (const f of this.foguetes) ctx.drawImage(this.brilho("#FFE7C2"), f.x - 7, f.y - 7, 14, 14);
    ctx.globalCompositeOperation = "source-over";
  }

  private nova(p: Partial<Faisca> & { x: number; y: number; vx: number; vy: number; vida: number; cor: string }) {
    if (this.faiscas.length > (this.leve ? 1100 : 3200)) return;
    this.faiscas.push({ idade: 0, tam: 1.6, peso: 60, ar: 1.5, rastro: 0.6, pisca: false, ax: p.x, ay: p.y, ...p });
  }

  private estourar(f: Foguete) {
    const base = Math.min(this.w, this.h) * (this.leve ? 0.62 : 0.55) * f.forca;
    this.claroes.push({ x: f.x, y: f.y, r: base * 0.75, cor: f.cor, idade: 0 });
    const n = Math.round({ bola: 190, crisantemo: 210, salgueiro: 150, anel: 130, dupla: 230 }[f.tipo] * (this.leve ? 0.55 : 1));
    const giro = sorte(0, Math.PI), achata = sorte(0.3, 0.6), outra = um(CORES.filter((c) => c !== f.cor));
    for (let i = 0; i < n; i++) {
      // direção sorteada numa esfera e vista de frente: o estouro ganha volume, em vez de virar um círculo chapado
      const ang = Math.random() * Math.PI * 2, z = sorte(-1, 1), perto = Math.sqrt(1 - z * z);
      let v = base * 1.55 * sorte(0.86, 1.04), cor = f.cor;
      const p = { vida: sorte(1.2, 2), rastro: 0.6, peso: 75, ar: 1.7, tam: sorte(1.3, 2), pisca: Math.random() < 0.3 };
      if (f.tipo === "crisantemo") { Object.assign(p, { rastro: 0.95, vida: sorte(1.6, 2.5), pisca: true, tam: sorte(1.2, 1.8) }); if (Math.random() < 0.22) cor = "#FFFFFF"; }
      if (f.tipo === "salgueiro") { v *= sorte(0.45, 0.95); Object.assign(p, { rastro: 1, vida: sorte(2.4, 3.6), peso: 105, ar: 1.35, tam: sorte(1, 1.6), pisca: true }); if (Math.random() < 0.3) cor = "#FFE9B8"; }
      if (f.tipo === "dupla" && i % 5 < 2) { v *= 0.5; cor = outra; }
      let vx = Math.cos(ang) * perto * v, vy = Math.sin(ang) * perto * v;
      if (f.tipo === "anel") {
        if (i % 5 < 3) { // o anel, inclinado; o resto é o miolo
          const ex = Math.cos(ang) * v, ey = Math.sin(ang) * v * achata;
          vx = ex * Math.cos(giro) - ey * Math.sin(giro); vy = ex * Math.sin(giro) + ey * Math.cos(giro);
        } else { vx *= 0.42; vy *= 0.42; cor = outra; }
      }
      this.nova({ x: f.x, y: f.y, vx, vy, cor, ...p });
    }
  }

  private frase(f: Foguete) {
    const linhas = f.frase!, k = document.createElement("canvas"), c = k.getContext("2d")!;
    const larg = Math.min(this.w * 0.88, 1000);
    // a última linha (o ano) é a grande; as de cima vão menores
    const fonte = (px: number) => `800 ${px}px Inter, system-ui, sans-serif`;
    c.font = fonte(100);
    const grande = Math.min(this.h * 0.34, (larg / c.measureText(linhas[linhas.length - 1]).width) * 100);
    const alturas = linhas.map((_, i) => (i === linhas.length - 1 ? grande : grande * 0.42));
    k.width = Math.ceil(this.w); k.height = Math.ceil(alturas.reduce((a, b) => a + b * 1.08, 0));
    c.textAlign = "center"; c.textBaseline = "middle"; c.fillStyle = "#fff";
    let y = 0;
    linhas.forEach((l, i) => { c.font = fonte(alturas[i]); c.fillText(l, k.width / 2, y + alturas[i] * 0.55); y += alturas[i] * 1.08; });
    const px = c.getImageData(0, 0, k.width, k.height).data, pontos: [number, number][] = [];
    const teto = this.leve ? 950 : 1500;
    let passo = 3;
    for (; ; passo++) {
      pontos.length = 0;
      for (let py = 0; py < k.height; py += passo) for (let qx = 0; qx < k.width; qx += passo) if (px[(py * k.width + qx) * 4 + 3] > 128) pontos.push([qx, py]);
      if (pontos.length <= teto) break;
    }
    const topo = Math.max(this.h * 0.08, f.y - k.height / 2);
    this.claroes.push({ x: f.x, y: f.y, r: Math.min(this.w, this.h) * 0.8, cor: "#F751A1", idade: 0 });
    for (const [qx, py] of pontos) {
      const t = qx / k.width, cor = t < 0.42 ? "#FB7185" : t < 0.5 ? "#F751A1" : t < 0.58 ? "#C084FC" : "#A78BFA";
      const solta = sorte(3.1, 3.7);
      this.faiscas.push({
        x: f.x, y: f.y, vx: sorte(-26, 26), vy: sorte(-20, 20), idade: 0, vida: solta + sorte(0.7, 1.6),
        cor: Math.random() < 0.16 ? "#FFFFFF" : cor, tam: Math.min(2, passo * 0.36), peso: 90, ar: 0.9, rastro: 0.5, pisca: true, ax: f.x, ay: f.y,
        alvo: { x: qx, y: topo + py, x0: f.x, y0: f.y, solta },
      });
    }
  }

  /** O pontinho de luz de cada cor, desenhado uma vez só (muito mais leve que sombra ou degradê por faísca). */
  private brilho(cor: string) {
    let s = this.brilhos.get(cor);
    if (!s) {
      s = document.createElement("canvas"); s.width = s.height = 64;
      const c = s.getContext("2d")!, g = c.createRadialGradient(32, 32, 0, 32, 32, 32);
      g.addColorStop(0, "#fff"); g.addColorStop(0.18, cor); g.addColorStop(0.5, cor + "44"); g.addColorStop(1, cor + "00");
      c.fillStyle = g; c.fillRect(0, 0, 64, 64);
      this.brilhos.set(cor, s);
    }
    return s;
  }
}
