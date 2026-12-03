# Site do Audial (audial.com.br)

Site estático em [Astro](https://astro.build), publicado no GitHub Pages pela branch `gh-pages`.
Substitui a pasta `site/` antiga, com os mesmos endereços, textos e visual.

```
npm install            # uma vez
npm run dev            # http://localhost:4321, recarrega sozinho
npm run build          # gera dist/
bash ../tools/publicar-site.sh   # build + publica dist/ na gh-pages (pede OK antes!)
```

## Onde fica cada coisa

| O quê | Onde |
| --- | --- |
| Cores, fontes, raios e espaços (os mesmos do app) | `src/styles/tokens.css` |
| Página inicial, um bloco por arquivo | `src/components/inicio/*.astro` |
| Textos da página inicial (pt e en) | `src/components/inicio/textos.ts` |
| Notas de cada versão | `src/content/novidades/pt/*.md` e `src/content/novidades/en/*.md` |
| Privacidade e termos | `src/content/legal/<idioma>/*.md` |
| Topo, rodapé, SEO | `src/layouts/Base.astro`, `src/layouts/Pagina.astro`, `src/components/Rodape.astro` |
| Pares de endereço pt ↔ en, textos do topo/rodapé | `src/i18n.ts` |
| Ícones (um `.svg` por ícone) | `src/icons/` |
| Arquivos servidos como estão | `public/` |

## Nova versão do Audial

Crie `src/content/novidades/pt/1.0.7.md` e `src/content/novidades/en/1.0.7.md`:

```md
---
versao: "1.0.7"
titulo: "Título curto"
data: 2026-12-10
ordem: 8        # uma a mais que a versão anterior
---

- **O que mudou.** Explicação.
```

## Regras

- `public/overlay.html`, `public/como-pedir.html` e `public/contagem.html` são carregados pelas lives (OBS/TikTok):
  ficam byte a byte iguais aos de `site/`, fora do Astro, nos mesmos endereços.
- Nunca vão ao ar: `visualizador.html`, `pedidos.html`, `painel.html`, a API e os arquivos do servidor.
  O `publicar-site.sh` recusa publicar se algum aparecer em `dist/`.
- Sem rastreador, sem fonte de fora (a Inter vem junto, de `@fontsource/inter`) e sem framework de JavaScript:
  cada script é pequeno, fica no componente que precisa dele e só vai para as páginas que usam esse componente.
- Rodapé sempre com "não é afiliado ao YouTube ou ao Google"; nada de logos do YouTube/Google.
