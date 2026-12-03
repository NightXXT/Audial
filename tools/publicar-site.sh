#!/usr/bin/env bash
# Publica o site do Audial (audial.com.br) no GitHub Pages pela branch gh-pages.
# O site é o projeto Astro em site-astro/: este script gera o build (site-astro/dist/) e publica só ele.
# O overlay das lives (overlay.html), como-pedir.html e contagem.html vão como estão, de site-astro/public/.
# Uso: bash tools/publicar-site.sh
set -euo pipefail
raiz="$(cd "$(dirname "$0")/.." && pwd)"
projeto="$raiz/site-astro"

# 1. build do site
( cd "$projeto"
  [ -d node_modules ] || npm ci --no-audit --no-fund
  npm run build --silent )
dist="$projeto/dist"
[ -f "$dist/index.html" ] && [ -f "$dist/overlay.html" ] || { echo "Build sem index.html ou overlay.html; nada publicado." >&2; exit 1; }
# páginas que nunca vão ao ar
for proibida in visualizador.html pedidos.html painel.html server.js vercel.json; do
  [ ! -e "$dist/$proibida" ] || { echo "dist/$proibida não pode ser publicado." >&2; exit 1; }
done

# 2. a branch gh-pages numa pasta temporária
tmp="$(mktemp -d)"
trap 'git -C "$raiz" worktree remove --force "$tmp" 2>/dev/null || true' EXIT
git -C "$raiz" fetch -q origin gh-pages 2>/dev/null || true
if git -C "$raiz" rev-parse -q --verify origin/gh-pages >/dev/null; then
  git -C "$raiz" worktree add -q -B gh-pages "$tmp" origin/gh-pages
else
  git -C "$raiz" worktree add -q --detach "$tmp"
  git -C "$tmp" checkout -q --orphan gh-pages
fi

# 3. troca o conteúdo pelo build
find "$tmp" -mindepth 1 -maxdepth 1 ! -name .git -exec rm -rf {} +
( cd "$dist" && tar -cf - . ) | tar -xf - -C "$tmp"
echo "audial.com.br" > "$tmp/CNAME"
touch "$tmp/.nojekyll"

# 4. commit e push
git -C "$tmp" add -A
if git -C "$tmp" diff --cached --quiet; then echo "Nada mudou no site."; exit 0; fi
git -C "$tmp" -c user.name=NightXXT -c user.email=51969031+NightXXT@users.noreply.github.com \
  commit -q -m "Site: $(git -C "$raiz" log -1 --format=%h -- site-astro)"
git -C "$tmp" push -q origin gh-pages
echo "Publicado na gh-pages."
