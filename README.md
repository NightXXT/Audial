<p align="center">
  <img src="docs/banner.svg" alt="Audial" width="100%" />
</p>

<p align="center">
  <a href="https://github.com/NightXXT/Audial/releases/latest"><img src="https://img.shields.io/github/v/release/NightXXT/Audial?style=flat-square&color=F43F5E&label=Windows" alt="Versão mais recente para Windows" /></a>
  <a href="https://audial.com.br/android"><img src="https://img.shields.io/badge/Android-beta-22C55E?style=flat-square" alt="Android em beta" /></a>
  <img src="https://img.shields.io/badge/pre%C3%A7o-gr%C3%A1tis-22C55E?style=flat-square" alt="Grátis" />
  <a href="https://audial.com.br/status"><img src="https://img.shields.io/badge/status-ver%20agora-8B5CF6?style=flat-square" alt="Ver o status do Audial" /></a>
</p>

<p align="center">
  <b>Um player de música de verdade para Windows e Android, com o catálogo do YouTube Music.</b><br />
  Som tratado com carinho, sem anúncio do app e sem precisar de conta.
</p>

<p align="center">
  <a href="https://github.com/NightXXT/Audial/releases/latest/download/AudialSetup.exe"><img src="https://img.shields.io/badge/Baixar-Windows%2010%20e%2011-F43F5E?style=for-the-badge" alt="Baixar para Windows 10 e 11" /></a>
  <a href="https://audial.com.br/android"><img src="https://img.shields.io/badge/Baixar-Android%2010%2B%20(beta)-22C55E?style=for-the-badge" alt="Baixar para Android 10 ou mais novo, em beta" /></a>
</p>

<p align="center">
  <a href="https://audial.com.br/">Site</a> ·
  <a href="https://audial.com.br/novidades">Novidades</a> ·
  <a href="https://audial.com.br/status">Status</a> ·
  <a href="https://discord.gg/v6RtzaeP7">Discord</a> ·
  <a href="https://audial.com.br/en/">English</a>
</p>

<p align="center">
  <img src="docs/screenshots/inicio.png" alt="Tela inicial do Audial no Windows" width="90%" />
</p>

> As imagens usam o modo demonstração, com dados fictícios. O Audial é um projeto independente e não é afiliado ao YouTube ou ao Google.

## O que ele tem de diferente

- **O som.** Som espacial com cinco modos (do Palco amplo à Voz colada, que põe a voz pertinho e o grave forte), equalizador de 10 bandas, correção para o modelo do seu fone, um teste de audição que ajusta cada ouvido e volume igual entre as músicas.
- **Automix.** Uma música entra na outra no ritmo, como um DJ. A batida de cada faixa é analisada no próprio PC.
- **Celular e PC juntos.** O Audial do Android controla o do PC no Wi-Fi de casa. Saiu com o celular? Um toque na notificação continua a música de onde parou.
- **Ouvir junto.** Crie uma sala, mande o código e todo mundo ouve a mesma música ao mesmo tempo, cada um no seu PC.
- **Nativo de verdade.** WinUI 3 no Windows, com vidro e o efeito Mica; Kotlin e Jetpack Compose no Android. Não é uma página dentro de uma janela.
- **Sem conta.** Abriu, buscou, tocou. Playlists, curtidas e histórico ficam no seu aparelho.

## Telas

| | |
| --- | --- |
| ![Tocando agora](docs/screenshots/tocando.png) | ![Equalizador](docs/screenshots/equalizador.png) |
| **Tocando agora**, com a fila e a letra ao lado | **Som e efeitos**, com o equalizador |
| ![Ouvir junto](docs/screenshots/ouvir-junto.png) | ![Busca](docs/screenshots/busca.png) |
| **Ouvir junto**, numa sala criptografada | **Busca** em músicas, playlists e artistas |
| ![Playlist](docs/screenshots/playlist.png) | ![Em alta](docs/screenshots/em-alta.png) |
| **Playlist**, com a capa e as faixas | **Em alta** no mundo e no Brasil |

## No Windows

- **Música:** letras sincronizadas, versões explícitas com o selo E, número de plays, "Mix desta música", Descobertas da semana e Mixes do dia
- **A fila não acaba:** o "Pedrada atrás da outra" segue com os sucessos do mesmo estilo, sem repetir
- **Suas músicas também:** MP3, FLAC e outros arquivos do PC tocam junto com o catálogo
- **Traga suas playlists** do Spotify (pelo arquivo exportado) ou do YouTube Music (pelo Google Takeout), sem login
- **Pra jogar:** mini player por cima de tudo e a rádio do caminhão no ETS2 e no ATS
- **Pra live:** overlay do que está tocando (TikTok LIVE Studio e OBS) e pedidos de música pelo chat
- **No dia a dia:** status no Discord, a música abaixa quando alguém fala na chamada, controle pelo app do YouTube Music, atalhos (`Ctrl+K`, `Ctrl+Q`, `Ctrl+M`) e teclas de mídia
- **Atualiza sozinho**, e só com instalador assinado. Em português e em inglês

## No Android (beta)

- Busca, Início, playlists, curtidas e letras sincronizadas, sem conta
- O mesmo equalizador e o mesmo som espacial do Windows
- Toca com a tela apagada, com os controles na notificação e na tela de bloqueio
- Controla o Audial do PC: tocar, pausar, volume, fila e letra
- Precisa de Android 10 ou mais novo. Como o app não está na Play Store, o [passo a passo](https://audial.com.br/android) mostra como instalar em cada marca

O código fica no ramo [`android-kotlin`](https://github.com/NightXXT/Audial/tree/android-kotlin/android).

## Privacidade e segurança

O Audial não tem servidor próprio, banco de dados, anúncio, telemetria nem ferramenta de análise. No Windows, tudo o que ele guarda fica no seu PC, em `%LOCALAPPDATA%\YtMusicDesktop`, e desinstalar o app e apagar essa pasta remove tudo.

**Com quem ele conversa** no Windows, e só quando você usa o recurso:

| Serviço | Pra quê | O que vai |
| --- | --- | --- |
| YouTube Music | busca, capas, recomendações e o áudio | o que você busca e toca |
| GitHub | ver se tem versão nova e baixar | nada seu |
| LRCLIB | letras sincronizadas | título, artista e duração |
| AutoEq (GitHub) | correção para o seu fone | o modelo escolhido |
| Discord (opcional) | status "ouvindo" | música, artista e capa, para o Discord aberto no seu PC |
| Audial no celular (opcional) | controlar o PC pelo Android | os comandos e o que está tocando, só dentro da sua rede |
| YouTube (código de TV) | controle pelo celular | o pareamento, quando você vincula |
| ntfy.sh e STUN | iniciar uma sala do Ouvir junto | convite cifrado; depois os PCs conversam direto |
| ntfy.sh (opcional) | overlay para lives | a música atual, num canal aleatório que só quem tem o link vê |

- **Login com Google é opcional** e só lê (`youtube.readonly`): playlists e curtidas. O token fica cifrado pelo próprio Windows (DPAPI), só no seu PC.
- **Músicas do PC nunca saem do PC.** No Discord e no overlay elas aparecem só como "Música do PC". Nem a letra delas é buscada na internet.
- **Atualizações assinadas.** O app só instala um `AudialSetup.exe` com a assinatura digital do projeto, e cada versão traz o SHA-256 do instalador nas [notas da release](https://github.com/NightXXT/Audial/releases).
- **Verificado no VirusTotal.** O instalador da 1.0.27 passou sem nenhum alerta: [ver a análise](https://www.virustotal.com/gui/file/ee519b6232507a88df1a7118b9551e01942b2d4995641a2fd3eebc0e0078e874).
- **Código público.** Dá pra conferir tudo isso neste repositório.

O texto completo, com os seus direitos pela LGPD, está na [política de privacidade](https://audial.com.br/privacidade).

## Como é feito

Este é o app do Windows, em C# e .NET 10:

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

O Audial usa integrações não oficiais do YouTube Music e pode parar de funcionar se elas mudarem. A página de [status](https://audial.com.br/status) mostra se tem alguma coisa fora do ar. Ele não confirma benefícios de assinaturas, e o uso deve respeitar os termos do YouTube. As licenças de terceiros estão em [THIRD-PARTY](THIRD-PARTY).
