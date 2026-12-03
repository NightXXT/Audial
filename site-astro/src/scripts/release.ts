// A última versão do Audial, lida na API pública do GitHub (uma consulta por página, sem login e sem cookie):
// - com o instalador publicado, preenche a versão, o tamanho e o código SHA-256 dele na página;
// - sem nenhuma versão publicada ainda, os botões de baixar levam às releases em vez de dar erro 404.
// Se a API não responder, a página fica como está (o link direto e o texto escrito no HTML).
const RELEASES = "https://github.com/NightXXT/Audial/releases";

type Asset = { name: string; size: number; digest?: string };

const fill = (sel: string, text: string) => document.querySelectorAll(sel).forEach((el) => { el.textContent = text; });

let pedido: Promise<Asset | null | undefined> | undefined;

/** Resolve com o instalador, null quando não há versão publicada, undefined quando a API falha. */
export function release(): Promise<Asset | null | undefined> {
  pedido ??= fetch("https://api.github.com/repos/NightXXT/Audial/releases/latest", { headers: { Accept: "application/vnd.github+json" } })
    .then((r) => (r.status === 404 ? null : r.ok ? r.json() : Promise.reject(r.status)))
    .then((rel) => {
      const asset: Asset | undefined = rel && Array.isArray(rel.assets) ? rel.assets.find((a: Asset) => a.name === "AudialSetup.exe") : undefined;
      if (!asset) {
        document.documentElement.classList.add("sem-release");
        document.querySelectorAll<HTMLAnchorElement>("a[data-baixar], #dlLink").forEach((a) => { a.href = RELEASES; });
        return null;
      }
      fill("[data-rel-version]", String(rel.tag_name || "").replace(/^v/i, ""));
      fill("[data-rel-size]", Math.round(asset.size / 1048576) + " MB");
      const sha = /^sha256:([0-9a-f]{64})$/i.exec(asset.digest || "");
      if (sha) {
        fill("[data-rel-sha]", sha[1].toUpperCase());
        document.querySelectorAll<HTMLElement>("[data-rel-sha-box]").forEach((el) => { el.hidden = false; });
      }
      return asset;
    })
    .catch(() => undefined);
  return pedido;
}
