// A última versão do Audial, lida na API pública do GitHub (uma consulta por visita, sem login e sem cookie):
// - com o instalador publicado, preenche a versão, o tamanho e o código SHA-256 dele na página;
// - sem nenhuma versão publicada ainda, os botões de baixar levam às releases em vez de dar erro 404.
// Se a API não responder, a página fica como está (o link direto e o texto escrito no HTML).
window.audialRelease = (() => {
  const releases = "https://github.com/NightXXT/Audial/releases";
  const fill = (sel, text) => document.querySelectorAll(sel).forEach(el => { el.textContent = text; });
  const ready = new Promise(r => document.readyState === "loading" ? document.addEventListener("DOMContentLoaded", r) : r());
  return fetch("https://api.github.com/repos/NightXXT/Audial/releases/latest", { headers: { Accept: "application/vnd.github+json" } })
    .then(r => (r.status === 404 ? null : r.ok ? r.json() : Promise.reject(r.status)))
    .then(async rel => {
      await ready;
      const asset = rel && Array.isArray(rel.assets) ? rel.assets.find(a => a.name === "AudialSetup.exe") : null;
      if (!asset) {
        document.documentElement.classList.add("sem-release");
        document.querySelectorAll("a[data-baixar], #dlLink").forEach(a => { a.href = releases; });
        return null;
      }
      fill("[data-rel-version]", String(rel.tag_name || "").replace(/^v/i, ""));
      fill("[data-rel-size]", Math.round(asset.size / 1048576) + " MB");
      const sha = /^sha256:([0-9a-f]{64})$/i.exec(asset.digest || "");
      if (sha) {
        fill("[data-rel-sha]", sha[1].toUpperCase());
        document.querySelectorAll("[data-rel-sha-box]").forEach(el => { el.hidden = false; });
      }
      return asset;
    })
    .catch(() => undefined);
})();
