// Idiomas do site: português na raiz, inglês em /en. Cada página diz o seu endereço no outro idioma
// (os nomes não batem: /novidades ↔ /en/changelog), e daí saem o hreflang, o botão PT/EN e o link do rodapé.
export type Lang = "pt" | "en";

export const SITE = "https://audial.com.br";
export const DOWNLOAD_URL = "https://github.com/NightXXT/Audial/releases/latest/download/AudialSetup.exe";
export const GITHUB_URL = "https://github.com/NightXXT/Audial";
export const DISCORD_URL = "https://discord.gg/v6RtzaeP7";

/** Pares de endereços pt ↔ en. Uma página fora daqui só existe num idioma. */
export const PARES: Record<string, string> = {
  "/": "/en/",
  "/novidades": "/en/changelog",
  "/apoiar": "/en/support",
  "/baixar": "/en/download",
  "/privacidade": "/en/privacy",
  "/termos": "/en/terms",
  "/status": "/en/status",
};

export function alternativo(path: string): string | undefined {
  if (PARES[path]) return PARES[path];
  return Object.keys(PARES).find((pt) => PARES[pt] === path);
}

export const HTML_LANG: Record<Lang, string> = { pt: "pt-BR", en: "en" };
export const OG_LOCALE: Record<Lang, string> = { pt: "pt_BR", en: "en_US" };

/** Textos que se repetem no topo e no rodapé de todas as páginas. */
export const UI = {
  pt: {
    home: "/",
    pular: "Pular para o conteúdo",
    voltar: "Voltar ao site",
    conhecer: "Conhecer o Audial",
    verOutro: "View in English",
    outroCurto: "EN",
    outroNome: "English",
    rodape: "Rodapé",
    links: [
      ["/novidades", "Novidades"],
      ["/apoiar", "Apoiar"],
      ["/status", "Status"],
      ["/privacidade", "Privacidade"],
      ["/termos", "Termos"],
    ],
    aviso: "O Audial é um projeto independente e não é afiliado ao YouTube ou ao Google.",
  },
  en: {
    home: "/en/",
    pular: "Skip to content",
    voltar: "Back to the site",
    conhecer: "Discover Audial",
    verOutro: "Ver em português",
    outroCurto: "PT",
    outroNome: "Português",
    rodape: "Footer",
    links: [
      ["/en/changelog", "What's new"],
      ["/en/support", "Support"],
      ["/en/status", "Status"],
      ["/en/privacy", "Privacy"],
      ["/en/terms", "Terms"],
    ],
    aviso: "Audial is an independent project and is not affiliated with YouTube or Google.",
  },
} as const;

const MESES = ["janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"];
const MONTHS = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

/** "1º de dezembro de 2026" / "December 1, 2026" (datas do conteúdo são dias, em UTC). */
export function dataPorExtenso(d: Date, lang: Lang): string {
  const dia = d.getUTCDate(), mes = d.getUTCMonth(), ano = d.getUTCFullYear();
  return lang === "pt" ? `${dia === 1 ? "1º" : dia} de ${MESES[mes]} de ${ano}` : `${MONTHS[mes]} ${dia}, ${ano}`;
}
