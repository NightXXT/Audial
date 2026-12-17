<p align="center">
  <img src="docs/banner.svg" alt="Audial" width="100%" />
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square" alt="Windows 10 e 11" />
  <img src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square" alt=".NET 10" />
  <img src="https://img.shields.io/badge/WinUI-3-F43F5E?style=flat-square" alt="WinUI 3" />
  <a href="https://github.com/NightXXT/Audial/releases/latest"><img src="https://img.shields.io/github/v/release/NightXXT/Audial?style=flat-square&color=F43F5E&label=vers%C3%A3o" alt="Versão mais recente" /></a>
  <img src="https://img.shields.io/badge/pre%C3%A7o-gr%C3%A1tis-22C55E?style=flat-square" alt="Grátis" />
</p>

<p align="center">
  <b>Um player de música feito de verdade para o Windows, com o catálogo do YouTube Music.</b><br />
  Sem Electron, sem aba de navegador disfarçada e sem precisar de conta.
</p>

<p align="center">
  <img src="docs/screenshots/inicio.png" alt="Tela inicial do Audial" width="90%" />
</p>

> As imagens usam o modo demonstração, com dados fictícios. O Audial é um projeto independente e não é afiliado ao YouTube ou ao Google.

<p align="center">
  <a href="https://github.com/NightXXT/Audial/releases/latest/download/AudialSetup.exe"><img src="https://img.shields.io/badge/Baixar%20gr%C3%A1tis-Windows%2010%20e%2011-F43F5E?style=for-the-badge" alt="Baixar grátis para Windows 10 e 11" /></a>
</p>

O Audial foi lançado em 1º de dezembro de 2026 e é grátis. Baixe o instalador acima ou pelo [site](https://audial.com.br/); depois disso ele se atualiza sozinho. O que mudou em cada versão está em [Novidades](https://audial.com.br/novidades).

## Por que o Audial é diferente

- **Nativo de verdade.** Interface em WinUI 3 com o visual do Windows 11: vidro, efeito Mica, player flutuante, menu que encolhe para só os ícones e os controles de mídia do sistema.
- **Som cuidado.** Streaming em Opus (até uns 160 kbps), equalizador, volume igual entre as músicas, som espacial e correção para o seu fone.
- **Automix.** Uma música entra na outra no ritmo, como um DJ, com a batida de cada faixa analisada no próprio PC.
- **Sem conta.** Busque qualquer música, álbum ou artista do catálogo do YouTube Music e já sai tocando. Playlists, curtidas e histórico ficam no seu PC.
- **Ouvir junto.** Crie uma sala, mande o código e todo mundo ouve a mesma música no mesmo segundo, cada um no seu PC.
- **Mini player por cima de tudo.** Ideal para jogar, com volume na rodinha do mouse.

## Telas

| | |
| --- | --- |
| ![Tocando agora](docs/screenshots/tocando.png) | ![Busca](docs/screenshots/busca.png) |
| **Tocando agora**, com fila ao lado | **Busca** em músicas, playlists e artistas |
| ![Artista](docs/screenshots/artista.png) | ![Playlist](docs/screenshots/playlist.png) |
| **Artista**, com músicas e discografia | **Playlist** com capa e lista de faixas |
| ![Em alta](docs/screenshots/em-alta.png) | ![Fila](docs/screenshots/fila.png) |
| **Em alta** no mundo e no Brasil, com a busca vazia | **Fila** de reprodução |
| ![Dispositivos](docs/screenshots/dispositivos.png) | |
| **Dispositivos** e pareamento | |

<p align="center">
  <img src="docs/screenshots/mini-player.png" alt="Mini Player" width="360" />
</p>

## Recursos

- **Pro som:** Opus, equalizador, volume igual, som espacial, correção de fone, selo de qualidade e letras sincronizadas
- **Músicas do PC:** MP3, FLAC e outros arquivos tocam junto com o catálogo, sem sair do PC
- **Traga suas playlists:** importação do Spotify a partir do arquivo exportado, sem login
- **Mixes pra você:** recomendações, Descobertas da semana e Mixes do dia feitos no próprio PC
- **Pra jogar e pra live:** mini player, rádio do caminhão (ETS2/ATS), status no Discord, overlay para lives (TikTok LIVE Studio e OBS) e pedidos de música pelo chat
- **No dia a dia:** controle pelo celular por código de TV, luz no teclado e no mouse, abaixar a música quando alguém fala, atalhos (`Ctrl+K`, `Ctrl+Q`, `Ctrl+M`) e teclas de mídia
- **Atualização automática** pelas Releases do GitHub, só com instalador assinado: a versão nova baixa sozinha e um aviso aparece no canto do menu

## Privacidade e segurança

O Audial não tem servidor próprio, banco de dados, anúncio, telemetria nem ferramenta de análise. Tudo o que ele guarda fica no seu PC, em `%LOCALAPPDATA%\YtMusicDesktop`, e desinstalar o app e apagar essa pasta remove tudo.

**Com quem ele conversa**, e só quando você usa o recurso:

| Serviço | Pra quê | O que vai |
| --- | --- | --- |
| YouTube Music | busca, capas, recomendações e o áudio | o que você busca e toca |
| GitHub | ver se tem versão nova e baixar | nada seu |
| LRCLIB | letras sincronizadas | título, artista e duração |
| AutoEq (GitHub) | correção para o seu fone | o modelo escolhido |
| Discord (opcional) | status "ouvindo" | música, artista e capa, para o Discord aberto no seu PC |
| YouTube (código de TV) | controle pelo celular | o pareamento, quando você vincula |
| ntfy.sh e STUN | iniciar uma sala do Ouvir junto | convite cifrado; depois os PCs conversam direto |
| ntfy.sh (opcional) | overlay para lives | a música atual, num canal aleatório que só quem tem o link vê |

- **Login com Google é opcional** e só lê (`youtube.readonly`): playlists e curtidas. O token fica cifrado pelo próprio Windows (DPAPI), só no seu PC.
- **Músicas do PC nunca saem do PC.** No máximo o título e o artista vão para o Discord, o overlay ou a busca de letra, se você usar esses recursos.
- **Atualizações assinadas.** O app só instala um `AudialSetup.exe` com a assinatura digital do projeto, e cada versão traz o SHA-256 do instalador nas [notas da release](https://github.com/NightXXT/Audial/releases).
- **Verificado no VirusTotal.** O instalador da 1.0.27 passou sem nenhum alerta: [ver a análise](https://www.virustotal.com/gui/file/ee519b6232507a88df1a7118b9551e01942b2d4995641a2fd3eebc0e0078e874).
- **Código aberto.** Dá pra conferir tudo isso no código deste repositório.

O texto completo, com os seus direitos pela LGPD, está na [política de privacidade](https://audial.com.br/privacidade).

## Como é feito

```mermaid
flowchart LR
    App["YtMusic.App<br/>WinUI 3 e XAML"] --> Presentation["YtMusic.Presentation<br/>ViewModels MVVM"]
    App --> Services["YtMusic.Services<br/>catálogo, biblioteca e importação"]
    Presentation --> Core["YtMusic.Core<br/>modelos e fila"]
    Services --> Core
    App --> VLC["LibVLC e motor próprio<br/>áudio, Automix e efeitos"]
    App --> Receiver["Receptor Node<br/>controle pelo celular"]
```

## A história

O código original do Audial se perdeu e só sobrou o programa compilado. O projeto foi reconstruído a partir do próprio binário e depois ganhou um visual novo, com ajuda do Claude Code. O processo completo está em [A história da reconstrução](docs/RECONSTRUCAO.md).

## Aviso

O Audial usa integrações não oficiais do YouTube Music e pode parar de funcionar se elas mudarem. Ele não confirma benefícios de assinaturas, e o uso deve respeitar os termos do YouTube. As licenças de terceiros estão em [THIRD-PARTY](THIRD-PARTY).
