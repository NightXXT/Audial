// Todos os textos da página inicial, em português e inglês. Os blocos (Hero.astro, Recursos.astro...) só montam
// o HTML; mudar uma frase é aqui. Trechos com <kbd>, <code> ou <a> são HTML de propósito.
import { DOWNLOAD_URL, GITHUB_URL, DISCORD_URL } from "../../i18n";

const pt = {
  title: "Audial · Player de música feito para o Windows",
  description: "Player de música nativo para Windows, com interface Fluent, mini player, ouvir junto com amigos e status no Discord. Grátis. Projeto independente.",
  ogTitle: "Audial · Player de música feito para o Windows",
  ogDescription: "Interface Fluent, mini player, ouvir junto e status no Discord. Sem Electron.",
  ids: { conteudo: "conteudo", recursos: "recursos", ouvirJunto: "ouvir-junto", tudo: "tudo", duvidas: "duvidas", baixar: "baixar" },
  topo: { secoes: "Seções", recursos: "Recursos", ouvirJunto: "Ouvir junto", novidades: "Novidades", duvidas: "Dúvidas", apoiar: "Apoiar", baixar: "Baixar", novo: "Novo" },
  hero: {
    badge: "Já disponível · Grátis para Windows 10 e 11",
    titulo: ["Suas", "músicas", "num", "app"],
    tituloDestaque: ["de", "verdade."],
    lead: "O Audial é um player de YouTube Music feito para o Windows: abre rápido, tem a cara do Windows 11 e conversa com o resto do PC.",
    baixar: "Baixar grátis",
    video: "Ver o vídeo",
    fine: "Sem conta e sem rastreamento · Código no GitHub",
    img: "/img/tocando.webp?v=3",
    imgAlt: "Tela Tocando agora do Audial, com a capa do álbum e a fila",
  },
  frase: "Nada de aba de navegador disfarçada.",
  fraseResto: "O Audial é um app nativo do Windows, com efeito Mica, teclas de mídia, os controles do Windows e o status no Discord funcionando do jeito que você espera.",
  publicos: {
    rotulo: "Para quem é",
    itens: [
      ["fone", "Pra ouvir", "Busca que já sai tocando, letras no ritmo, equalizador de 10 bandas e um som acertado pro seu fone.", "Ver os recursos", "#recursos"],
      ["caminhao", "Pra jogar e pra live", "Mini player por cima do jogo, overlay pro OBS e o TikTok LIVE Studio, pedidos pelo chat e o rádio do caminhão.", "Ver o mini player", "#aba-mini"],
      ["chat", "Pra ouvir junto", "Uma sala e um código: a mesma música, no mesmo segundo, cada um no seu PC.", "Ver o Ouvir junto", "#ouvir-junto"],
    ],
  },
  parceiros: {
    h2: "Funciona junto com o que você já usa",
    itens: ["Windows 10 e 11", "Discord", "OBS", "TikTok LIVE Studio", "Euro Truck Simulator 2", "American Truck Simulator", "Razer Chroma", "SteelSeries", "OpenRGB", "Teams e Zoom"],
  },
  recursos: { kicker: "Recursos", abas: ["Busca", "Mini player", "Ouvir junto", "Som"] },
  beneficios: {
    kicker: "Por que o Audial",
    h2: "Sem conta. Sem convite. Sem rastreamento. E é grátis.",
    cards: [
      ["Seu PC, seus dados", [
        "O login com o Google é opcional e só leitura",
        "O login fica cifrado pelo próprio Windows, no seu PC",
        "Sem servidor nem banco de dados do Audial",
        "No Ouvir junto, os PCs se ligam direto um ao outro",
      ]],
      ["Feito para o Windows", [
        "App nativo (WinUI 3), sem Electron",
        "Efeito Mica e a cara do Windows 11",
        "Teclas de mídia e os controles do Windows",
        "Status no Discord do jeito que você espera",
      ]],
      ["Grátis de verdade", [
        "Sem plano pago: todo mundo recebe o mesmo Audial",
        "Apoiar é opcional e não libera nada a mais",
        "Atualiza sozinho, só com a assinatura do projeto",
        "Código no GitHub",
      ]],
    ],
    link: "Ler a política de privacidade",
  },
  extrasAbas: ["Pro som", "Pra jogar e pra live", "No dia a dia"],
  destaques: { kicker: "Novidades", h2: "Em destaque", todas: "Ver todas as novidades", href: "/novidades", versao: "Versão" },
  atalhos: {
    kicker: "Ajuda",
    itens: [
      ["Baixar o Audial", "Grátis para Windows 10 e 11", "/baixar"],
      ["Entrar no Discord", "Suporte e comunidade", "DISCORD"],
      ["O que há de novo", "As mudanças de cada versão", "/novidades"],
      ["Apoiar o projeto", "Pix ou Ko-fi, se você quiser", "/apoiar"],
      ["Seus dados", "A política de privacidade", "/privacidade"],
    ],
  },
  busca: {
    h2: "Busque e já sai tocando.",
    p: "Qualquer música, álbum ou artista do YouTube Music, com o melhor resultado em destaque. Um clique e começa.",
    digitado: "lo-fi pra estudar",
    resultados: ["Música · Mellow Tape", "Playlist · 48 músicas", "Álbum · Aether Collective", "Artista"],
  },
  mini: {
    h2: "Vai jogar? A música fica por cima.",
    p: "O mini player é uma janelinha que fica sobre o jogo ou o navegador. O volume muda na rodinha do mouse, sem sair do que você está fazendo.",
    atalho: "Abre com <kbd>Ctrl</kbd> + <kbd>M</kbd>",
    volta: "VOLTA 2/3", posicao: "1º",
  },
  sala: {
    h2: "Ouça junto, no mesmo segundo.",
    p: "Crie uma sala e mande o código. Todo mundo ouve a mesma música, no mesmo ponto, cada um no seu PC. Pausou um, pausou todos.",
    nota: "Os PCs se ligam direto um ao outro, sem conta e com convite criptografado.",
    codigo: "Código da sala",
    pessoas: [["V", "Você", "host"], ["B", "Bia", "ouvindo"], ["R", "Rafa", "ouvindo"]],
    relogio: "em todos os PCs",
    pausado: "Pausado",
  },
  som: {
    h2: "Um som acertado pro seu fone.",
    p: "Equalizador de 10 bandas, volume igual entre as músicas, som espacial e Automix, que emenda uma música na outra no compasso, como um DJ.",
    nota: "O streaming toca em Opus, até uns 160 kbps, e um selo no player mostra a qualidade do que está tocando.",
    eq: "Equalizador", chip: "Fone",
  },
  conversa: {
    h2: "E conversa com o resto do PC.",
    ouvindo: "Ouvindo Audial",
    cards: [
      ["Status no Discord", "A música, a capa e o tempo aparecem no seu perfil. Quem estiver numa sala com você ganha o botão “Juntar-se”."],
      ["Overlay para lives", "Um link para o OBS ou o TikTok LIVE Studio com a música atual, em fundo transparente."],
      ["Controle pelo celular", "Vincule o app do YouTube no celular com um código de TV e controle o que toca no PC."],
    ],
  },
  extras: {
    h2: "E vem muito mais junto.",
    grupos: [
      ["Pro som", [
        ["fone", "Som feito pro seu fone", "Escolha o modelo do seu fone e o Audial corrige o som dele. Um teste de audição ajusta o resto pro seu ouvido."],
        ["qualidade", "Qualidade à vista", "Um selo no player mostra o que está tocando: Opus a uns 160 kbps no streaming, ou o formato do arquivo, como FLAC 16 bits, nas músicas do PC."],
        ["letras", "Letras no ritmo", "Letras sincronizadas que acendem verso a verso, estilo karaokê."],
        ["pasta-musica", "Músicas do PC", "Seus arquivos mp3, flac, m4a, ogg e wav tocam junto com o resto, sem sair do computador."],
      ]],
      ["Pra jogar e pra live", [
        ["caminhao", "Rádio do caminhão", "No Euro Truck Simulator 2 e no American Truck Simulator, suas músicas tocam no rádio da cabine."],
        ["chat", "Pedidos pelo chat da live", "Quem assiste pede música com <code>!musica</code>, com filtro de palavras e limite por pessoa. O overlay mostra seguidores, inscritos e presentes."],
        ["teclado-luz", "Luz no teclado e no mouse", "Teclados, mouses e fitas de LED dançam nas cores da capa. Funciona com a Iluminação dinâmica do Windows, Razer Chroma, SteelSeries e OpenRGB."],
        ["microfone", "Abaixa quando alguém fala", "Numa chamada do Discord, Teams ou Zoom, a música baixa sozinha e volta quando o papo acaba."],
      ]],
      ["No dia a dia", [
        ["importar", "Traga suas playlists", "Importe as playlists que você exportou do Spotify. O arquivo é lido no PC e não vai pra lugar nenhum."],
        ["clipe", "Clipe vira áudio", "Quando o que toca é um clipe, o Audial troca sozinho pela versão em áudio da música."],
        ["estrela", "Mixes pra você", "Recomendações e mixes montados a partir do que você ouve, calculados no seu PC."],
        ["teclado", "Atalhos e teclas de mídia", "As teclas de mídia do teclado, os controles do Windows e atalhos como <kbd>Ctrl</kbd> + <kbd>K</kbd> pra buscar."],
      ]],
    ],
  },
  telas: {
    h2: "Cada tela no estilo do Windows 11.",
    pasta: "/img/", versao: 3,
    itens: [["inicio", "Tela Início do Audial"], ["busca", "Tela de busca do Audial"], ["artista", "Tela de artista do Audial"], ["playlist", "Tela de playlist do Audial"], ["fila", "Fila do Audial"]],
  },
  privacidade: {
    grande: "Sem conta.<br>Sem convite.<br>Sem rastreamento.<br><em>E é grátis.</em>",
    sub: "O login com o Google é opcional, só leitura, e fica cifrado pelo próprio Windows, no seu PC.",
    link: "Ler a política de privacidade", href: "/privacidade",
  },
  video: { h2: "O Audial em um minuto.", aria: "Assistir ao vídeo do Audial", botao: "Assistir · 0:57" },
  duvidas: {
    h2: "Antes de instalar.",
    itens: [
      ["O que é o Audial?", ["Um player de música para Windows 10 e 11, feito como app nativo do Windows (WinUI 3, sem Electron e sem aba de navegador por trás), que toca as músicas do YouTube Music. É um projeto independente, feito por uma pessoa só, e não tem ligação com o YouTube nem com o Google."]],
      ["Quanto custa?", ["Nada. O Audial é grátis, não tem anúncios e não tem plano pago. Dá para apoiar o projeto com Pix ou Ko-fi, mas isso é opcional e não libera nada a mais: todo mundo recebe o mesmo Audial."]],
      ["Como eu baixo?", [`Clique em <a href="${DOWNLOAD_URL}" data-baixar>Baixar grátis</a>, abra o <strong>AudialSetup.exe</strong> e siga o instalador. Não precisa de convite nem de conta. Depois disso, o Audial se atualiza sozinho.`]],
      ["Preciso criar uma conta?", ["Não. Não existe conta no Audial. Entrar com a sua conta Google é opcional e serve apenas para ver as suas playlists e curtidas, com permissão <strong>somente de leitura</strong>. O Audial não cria, edita nem apaga nada na sua conta, e você pode sair quando quiser."]],
      ["É seguro instalar?", [
        "O Audial só aceita atualização com a assinatura digital do projeto: se o instalador for alterado no caminho, o app recusa. O instalador ainda não tem certificado da Microsoft, então na primeira instalação o Windows pode mostrar “O Windows protegeu o computador”; é só clicar em “Mais informações” e depois em “Executar assim mesmo”. Baixe o Audial só pelos links oficiais, nunca de sites de terceiros.",
        `Pra conferir se o arquivo baixado é o oficial, abra o PowerShell na pasta do download e rode <code>(Get-FileHash .\\AudialSetup.exe).Hash</code>. O resultado tem que ser igual ao código SHA-256 que aparece na <a href="${GITHUB_URL}/releases/latest" target="_blank" rel="noopener">página da versão no GitHub</a><span data-rel-sha-box hidden>, que hoje é <code class="sha" data-rel-sha></code></span>.`,
      ]],
      ["O que o Audial sabe sobre mim?", ["O mínimo. Não tem anúncio, rastreamento nem ferramenta de análise. O login fica cifrado pelo próprio Windows, só no seu PC. O Audial não tem servidor nem banco de dados: o que ele guarda fica no seu PC. No Ouvir junto, os computadores se conectam direto um ao outro. Os detalhes, inclusive os seus direitos pela LGPD, estão na <a href=\"/privacidade\">política de privacidade</a>."]],
      ["Tem versão para celular?", ["Ainda não. Por enquanto o Audial é só para Windows. Uma versão para Android está nos planos; para iPhone, não há previsão. Enquanto isso, dá para controlar o Audial do PC pelo celular."]],
      ["O código é aberto?", [`O código do projeto fica no <a href="${GITHUB_URL}" target="_blank" rel="noopener">GitHub</a>. Os instaladores oficiais ficam nas <a href="${GITHUB_URL}/releases" target="_blank" rel="noopener">releases do GitHub</a>; as mudanças mais recentes do código do aplicativo ainda não foram publicadas lá.`]],
      ["Como falo com o suporte?", [`Pelo <a href="${DISCORD_URL}" target="_blank" rel="noopener">servidor do Audial no Discord</a> ou abrindo uma <a href="${GITHUB_URL}/issues" target="_blank" rel="noopener">issue no GitHub</a>. Para pedidos sobre os seus dados, mande uma mensagem direta para o criador no Discord, e não uma issue, que é pública.`]],
    ],
  },
  final: {
    h2: "Baixe o Audial.",
    baixar: "Baixar grátis", discord: "Entrar no Discord", apoiar: "Apoiar o projeto", apoiarHref: "/apoiar",
    versao: "Versão", novidades: "O que há de novo", novidadesHref: "/novidades",
    fine: "Windows 10 (versão 2004 ou mais nova) e Windows 11, 64 bits. Na primeira instalação, o Windows pode mostrar “O Windows protegeu o computador”: clique em “Mais informações” e depois em “Executar assim mesmo”.",
  },
  janela: {
    fechar: "Fechar", kicker: "Download iniciado",
    h3: "Quase lá! Abra o",
    lead: "Como o Audial é novo, o Windows pode mostrar um aviso azul na primeira vez. É normal: o instalador é o oficial.",
    passos: [
      ["Abra o arquivo baixado", "Ele aparece nos downloads do navegador."],
      ["Clique em “Mais informações”", "Se aparecer “O Windows protegeu o computador”."],
      ["Clique em “Executar assim mesmo”", "E siga o instalador. Depois disso, o Audial se atualiza sozinho."],
    ],
    smartTitulo: "O Windows protegeu o computador",
    smartTexto: "O Microsoft Defender SmartScreen impediu que um aplicativo não reconhecido fosse iniciado…",
    smartMais: "Mais informações", smartExecutar: "Executar assim mesmo", smartNao: "Não executar",
    fine: "O download não começou?", aqui: "Clique aqui", fineResto: "Baixe o Audial só por este site ou pelo GitHub oficial.",
  },
};

type Textos = typeof pt;

const en: Textos = {
  title: "Audial · A music player made for Windows",
  description: "A native music player for Windows, with a Fluent interface, mini player, listen together with friends and Discord status. Free. Independent project.",
  ogTitle: "Audial · A music player made for Windows",
  ogDescription: "Fluent interface, mini player, listen together and Discord status. No Electron.",
  ids: { conteudo: "content", recursos: "features", ouvirJunto: "listen-together", tudo: "everything", duvidas: "faq", baixar: "download" },
  topo: { secoes: "Sections", recursos: "Features", ouvirJunto: "Listen together", novidades: "What's new", duvidas: "FAQ", apoiar: "Support", baixar: "Download", novo: "New" },
  hero: {
    badge: "Out now · Free for Windows 10 and 11",
    titulo: ["Your", "music", "in", "a"],
    tituloDestaque: ["real", "app."],
    lead: "Audial is a YouTube Music player made for Windows: it opens fast, looks like Windows 11 and talks to the rest of your PC.",
    baixar: "Download for free",
    video: "Watch the video",
    fine: "No account and no tracking · Code on GitHub",
    img: "/img/en/tocando.webp?v=1",
    imgAlt: "Audial's Now playing screen, with the album cover and the queue",
  },
  frase: "No browser tab in disguise.",
  fraseResto: "Audial is a native Windows app, with the Mica effect, media keys, the Windows media controls and Discord status working the way you expect.",
  publicos: {
    rotulo: "Who it's for",
    itens: [
      ["fone", "For listening", "Search that starts playing right away, lyrics on the beat, a 10-band equalizer and sound tuned to your headphones.", "See the features", "#features"],
      ["caminhao", "For gaming and streaming", "A mini player over your game, an overlay for OBS and TikTok LIVE Studio, song requests from chat and the truck radio.", "See the mini player", "#aba-mini"],
      ["chat", "For listening together", "One room, one code: the same song, on the same second, each on their own PC.", "See Listen together", "#listen-together"],
    ],
  },
  parceiros: {
    h2: "Works with what you already use",
    itens: ["Windows 10 and 11", "Discord", "OBS", "TikTok LIVE Studio", "Euro Truck Simulator 2", "American Truck Simulator", "Razer Chroma", "SteelSeries", "OpenRGB", "Teams and Zoom"],
  },
  recursos: { kicker: "Features", abas: ["Search", "Mini player", "Listen together", "Sound"] },
  beneficios: {
    kicker: "Why Audial",
    h2: "No account. No invite. No tracking. And it's free.",
    cards: [
      ["Your PC, your data", [
        "Signing in with Google is optional and read-only",
        "Your sign-in is encrypted by Windows itself, on your PC",
        "No Audial server or database",
        "In Listen together, the PCs connect directly to each other",
      ]],
      ["Made for Windows", [
        "A native app (WinUI 3), no Electron",
        "The Mica effect and the look of Windows 11",
        "Media keys and the Windows media controls",
        "Discord status working the way you expect",
      ]],
      ["Actually free", [
        "No paid plan: everyone gets the same Audial",
        "Supporting is optional and doesn't unlock anything extra",
        "Updates itself, only with the project's signature",
        "Code on GitHub",
      ]],
    ],
    link: "Read the privacy policy",
  },
  extrasAbas: ["For the sound", "For gaming and streaming", "Every day"],
  destaques: { kicker: "What's new", h2: "Highlights", todas: "See everything that's new", href: "/en/changelog", versao: "Version" },
  atalhos: {
    kicker: "Help",
    itens: [
      ["Download Audial", "Free for Windows 10 and 11", "/en/download"],
      ["Join the Discord", "Support and community", "DISCORD"],
      ["What's new", "The changes in each version", "/en/changelog"],
      ["Support the project", "Pix or Ko-fi, if you want", "/en/support"],
      ["Your data", "The privacy policy", "/en/privacy"],
    ],
  },
  busca: {
    h2: "Search and it starts playing.",
    p: "Any song, album or artist on YouTube Music, with the top result up front. One click and it plays.",
    digitado: "lo-fi to study to",
    resultados: ["Song · Mellow Tape", "Playlist · 48 songs", "Album · Aether Collective", "Artist"],
  },
  mini: {
    h2: "Gaming? The music stays on top.",
    p: "The mini player is a small window that sits over your game or browser. Change the volume with the mouse wheel, without leaving what you're doing.",
    atalho: "Opens with <kbd>Ctrl</kbd> + <kbd>M</kbd>",
    volta: "LAP 2/3", posicao: "1st",
  },
  sala: {
    h2: "Listen together, on the same second.",
    p: "Create a room and send the code. Everyone hears the same song, at the same spot, each on their own PC. One pauses, everyone pauses.",
    nota: "The PCs connect directly to each other, with no account and an encrypted invite.",
    codigo: "Room code",
    pessoas: [["Y", "You", "host"], ["B", "Bia", "listening"], ["R", "Rafa", "listening"]],
    relogio: "on every PC",
    pausado: "Paused",
  },
  som: {
    h2: "Sound tuned to your headphones.",
    p: "10-band equalizer, the same volume across songs, spatial sound and Automix, which blends one song into the next on the beat, like a DJ.",
    nota: "Streaming plays in Opus, up to about 160 kbps, and a badge on the player shows the quality of what's playing.",
    eq: "Equalizer", chip: "Headphones",
  },
  conversa: {
    h2: "And it talks to the rest of your PC.",
    ouvindo: "Listening to Audial",
    cards: [
      ["Discord status", "The song, the cover and the time show up on your profile. Anyone in a room with you gets the “Join” button."],
      ["Overlay for live streams", "A link for OBS or TikTok LIVE Studio with the current song, on a transparent background."],
      ["Control from your phone", "Link the YouTube app on your phone with a TV code and control what plays on the PC."],
    ],
  },
  extras: {
    h2: "And a lot more comes with it.",
    grupos: [
      ["For the sound", [
        ["fone", "Sound made for your headphones", "Pick your headphone model and Audial corrects its sound. A hearing test tunes the rest to your ears."],
        ["qualidade", "Quality in plain sight", "A badge on the player shows what's playing: Opus at about 160 kbps for streaming, or the file format, like 16-bit FLAC, for your PC music."],
        ["letras", "Lyrics on the beat", "Synced lyrics that light up line by line, karaoke style."],
        ["pasta-musica", "Music on your PC", "Your mp3, flac, m4a, ogg and wav files play alongside everything else, without leaving the computer."],
      ]],
      ["For gaming and streaming", [
        ["caminhao", "Truck radio", "In Euro Truck Simulator 2 and American Truck Simulator, your music plays on the cab radio."],
        ["chat", "Song requests from chat", "Viewers request songs with <code>!sr</code>, with a word filter and a limit per person. The overlay shows followers, subscribers and gifts."],
        ["teclado-luz", "Lights on your keyboard and mouse", "Keyboards, mice and LED strips dance in the cover's colors. Works with Windows Dynamic Lighting, Razer Chroma, SteelSeries and OpenRGB."],
        ["microfone", "Goes quiet when someone talks", "On a Discord, Teams or Zoom call, the music lowers by itself and comes back when the talking stops."],
      ]],
      ["Every day", [
        ["importar", "Bring your playlists", "Import the playlists you exported from Spotify. The file is read on your PC and goes nowhere."],
        ["clipe", "Music videos become audio", "When what's playing is a music video, Audial swaps it for the song's audio version by itself."],
        ["estrela", "Mixes for you", "Recommendations and mixes built from what you listen to, worked out on your PC."],
        ["teclado", "Shortcuts and media keys", "Your keyboard's media keys, the Windows media controls and shortcuts like <kbd>Ctrl</kbd> + <kbd>K</kbd> to search."],
      ]],
    ],
  },
  telas: {
    h2: "Every screen in the Windows 11 style.",
    pasta: "/img/en/", versao: 1,
    itens: [["inicio", "Audial's Home screen"], ["busca", "Audial's search screen"], ["artista", "Audial's artist screen"], ["playlist", "Audial's playlist screen"], ["fila", "Audial's queue"]],
  },
  privacidade: {
    grande: "No account.<br>No invite.<br>No tracking.<br><em>And it's free.</em>",
    sub: "Signing in with Google is optional, read-only, and encrypted by Windows itself, on your PC.",
    link: "Read the privacy policy", href: "/en/privacy",
  },
  video: { h2: "Audial in one minute.", aria: "Watch the Audial video (in Portuguese)", botao: "Watch · 0:57" },
  duvidas: {
    h2: "Before you install.",
    itens: [
      ["What is Audial?", ["A music player for Windows 10 and 11, built as a native Windows app (WinUI 3, no Electron and no browser tab behind it), that plays music from YouTube Music. It's an independent project, made by one person in Brazil, and has no connection to YouTube or Google."]],
      ["How much does it cost?", ["Nothing. Audial is free, has no ads and no paid plan. You can support the project, but that's optional and doesn't unlock anything extra: everyone gets the same Audial."]],
      ["How do I download it?", [`Click <a href="${DOWNLOAD_URL}" data-baixar>Download for free</a>, open <strong>AudialSetup.exe</strong> and follow the installer. No invite or account needed. After that, Audial updates itself.`]],
      ["Do I need to create an account?", ["No. There are no Audial accounts. Signing in with your Google account is optional and only lets you see your playlists and liked songs, with <strong>read-only</strong> permission. Audial doesn't create, edit or delete anything in your account, and you can sign out whenever you want."]],
      ["Is it safe to install?", [
        "Audial only accepts updates carrying the project's digital signature: if the installer is changed along the way, the app refuses it. The installer doesn't have a Microsoft certificate yet, so on the first install Windows may show “Windows protected your PC”; just click “More info” and then “Run anyway”. Only download Audial from the official links, never from third-party sites.",
        `To check that the downloaded file is the official one, open PowerShell in the download folder and run <code>(Get-FileHash .\\AudialSetup.exe).Hash</code>. The result must match the SHA-256 code shown on the <a href="${GITHUB_URL}/releases/latest" target="_blank" rel="noopener">release page on GitHub</a><span data-rel-sha-box hidden>, which today is <code class="sha" data-rel-sha></code></span>.`,
      ]],
      ["What does Audial know about me?", ["As little as possible. There are no ads, no tracking and no analytics. Your sign-in is encrypted by Windows itself, only on your PC. Audial has no server or database: whatever it saves stays on your PC. In Listen together, the computers connect directly to each other. The details, including your rights, are in the <a href=\"/en/privacy\">privacy policy</a>."]],
      ["Is there a phone version?", ["Not yet. For now Audial is Windows only. An Android version is in the plans; there's no timeline for iPhone. In the meantime, you can control Audial on your PC from your phone."]],
      ["Is the code open?", [`The project's code is on <a href="${GITHUB_URL}" target="_blank" rel="noopener">GitHub</a>. The official installers are in the <a href="${GITHUB_URL}/releases" target="_blank" rel="noopener">GitHub releases</a>; the latest changes to the app's code haven't been published there yet.`]],
      ["How do I reach support?", [`Through the <a href="${DISCORD_URL}" target="_blank" rel="noopener">Audial server on Discord</a> or by opening an <a href="${GITHUB_URL}/issues" target="_blank" rel="noopener">issue on GitHub</a>. For requests about your data, send a direct message to the creator on Discord, not an issue, which is public.`]],
    ],
  },
  final: {
    h2: "Download Audial.",
    baixar: "Download for free", discord: "Join the Discord", apoiar: "Support the project", apoiarHref: "/en/support",
    versao: "Version", novidades: "What's new", novidadesHref: "/en/changelog",
    fine: "Windows 10 (version 2004 or newer) and Windows 11, 64-bit. On the first install, Windows may show “Windows protected your PC”: click “More info” and then “Run anyway”.",
  },
  janela: {
    fechar: "Close", kicker: "Download started",
    h3: "Almost there! Open",
    lead: "Since Audial is new, Windows may show a blue warning the first time. That's normal: the installer is the official one.",
    passos: [
      ["Open the downloaded file", "It shows up in your browser's downloads."],
      ["Click “More info”", "If “Windows protected your PC” shows up."],
      ["Click “Run anyway”", "And follow the installer. After that, Audial updates itself."],
    ],
    smartTitulo: "Windows protected your PC",
    smartTexto: "Microsoft Defender SmartScreen prevented an unrecognized app from starting…",
    smartMais: "More info", smartExecutar: "Run anyway", smartNao: "Don't run",
    fine: "Download didn't start?", aqui: "Click here", fineResto: "Only download Audial from this site or the official GitHub.",
  },
};

export const TEXTOS = { pt, en };
export type { Textos };
