// Site do Audial: HTML estático publicado no GitHub Pages (audial.com.br) por tools/publicar-site.sh.
import { defineConfig } from "astro/config";
import sitemap from "@astrojs/sitemap";
import { readdir, readFile, writeFile } from "node:fs/promises";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { SITE, alternativo } from "./src/i18n.ts";

// Páginas que existem mas não entram no sitemap (são links do app, das lives ou redirecionamentos).
// /android: beta só para quem tiver o link (tem noindex); sai daqui quando for lançada de vez.
const foraDoSitemap = ["/baixar", "/en/download", "/juntar", "/como-pedir", "/contagem", "/overlay", "/android"];

// Links para fora do site abrem numa aba nova, como no resto do site. Os do Markdown (novidades, privacidade,
// termos) não têm como dizer isso, então o build acrescenta target/rel depois de gerar o HTML.
const linksExternos = {
  name: "audial-links-externos",
  hooks: {
    "astro:build:done": async ({ dir }) => {
      const raiz = fileURLToPath(dir);
      for (const arq of await readdir(raiz, { recursive: true })) {
        if (!arq.endsWith(".html")) continue;
        const caminho = join(raiz, arq);
        const html = await readFile(caminho, "utf8");
        // menos os APKs: no Android, um download aberto numa aba nova vira uma aba em branco que fecha e o arquivo não
        // aparece (aconteceu no Moto E6 Play); na mesma aba o download começa normal e a página continua ali
        const novo = html.replace(/<a href="(https?:\/\/[^"]+)">/g, (tag, href) =>
          /\.apk$/i.test(href) ? tag : `<a href="${href}" target="_blank" rel="noopener">`);
        if (novo !== html) await writeFile(caminho, novo);
      }
    },
  },
};

export default defineConfig({
  site: SITE,
  // Os mesmos endereços de hoje: /novidades → novidades.html, /en/ → en/index.html (o GitHub Pages serve os dois).
  trailingSlash: "ignore",
  build: { format: "preserve", inlineStylesheets: "auto" },
  compressHTML: true,
  // o texto fica exatamente como foi escrito (sem trocar aspas e apóstrofos retos por curvos)
  markdown: { smartypants: false },
  integrations: [
    linksExternos,
    sitemap({
      filter: (page) => !foraDoSitemap.some((p) => new URL(page).pathname.replace(/\.html$/, "") === p),
      // o mesmo endereço do canonical (/en/ com barra) e o par pt ↔ en de cada página, como no hreflang
      serialize: (item) => {
        const path = new URL(item.url).pathname.replace(/^\/en$/, "/en/");
        item.url = new URL(path, SITE).href;
        const outro = alternativo(path);
        if (outro) {
          const [pt, en] = path.startsWith("/en") ? [outro, path] : [path, outro];
          item.links = [{ lang: "pt-BR", url: new URL(pt, SITE).href }, { lang: "en", url: new URL(en, SITE).href }];
        }
        return item;
      },
    }),
  ],
});
