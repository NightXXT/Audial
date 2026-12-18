# Audial para Android (Kotlin)

App nativo em Kotlin + Jetpack Compose (Material 3 Expressive), no lugar do beta em Uno/C# (`src/YtMusic.Mobile`,
branch `celular`). Mesmo `applicationId` (`br.com.audial`) e mesma chave: quem tem o beta recebe como atualização.
Android 10 (API 29) ou mais novo.

## Abrir
Android Studio → **Open** → esta pasta (`android/`). Rodar a configuração **app** no emulador ou no celular.
O build de depuração instala como `br.com.audial.debug` (convive com o Audial instalado).

## Peças
- `data/YouTubeMusic.kt` — catálogo público do YouTube Music (WEB_REMIX, sem conta): busca, sugestões, Início,
  playlists/álbuns, rádio, letra; porte do `YouTubeMusicLibraryProvider`.
- `data/LrcLib.kt` — letra sincronizada (LRCLIB); `data/YouTubeLink.kt` — links colados ou compartilhados.
- `playback/StreamResolver.kt` — link do áudio pelo NewPipeExtractor (Opus 160 kbps, AAC de reserva; economia de
  dados = Opus mais leve). Quando o YouTube recusa tudo ("not available"/403), tenta de novo com cliente HTTP e
  identidade novos (mesma correção do db47c77 no C#).
- `playback/PlaybackService.kt` — Media3/ExoPlayer com a fila, MediaSession (notificação, tela de bloqueio, fone),
  "continuar tocando" (rádio quando a fila acaba) e troca de clipe pela versão de áudio da música.
- `playback/Sound.kt` + `dsp/` — equalizador de 10 bandas, som espacial (Palco amplo, Sala, 3D, Voz colada) e
  limitador, porte fiel do DSP do Windows, dentro do ExoPlayer.
- `playback/Library.kt` — curtidas, histórico e playlists do aparelho (JSON na pasta do app).
- `ui/` — Início, Buscar, Biblioteca, Playlist/Álbum, Tocando agora (letra e fila), menus, Configurações, Som e
  efeitos, boas-vindas.

## Lançamento
    powershell -ExecutionPolicy Bypass -File publicar-android.ps1
Pede a senha da chave (`Documents\Audial-backups\assinatura\audial-android.keystore`), gera `lancamento\Audial.apk`
e confere a assinatura. Não publica nada. A chave e a senha nunca entram no git.

## Atualização automática
O app procura a cada 6 h a pré-release fixa `android` do GitHub (`NightXXT/Audial`). Para uma versão nova chegar:
- suba `versionName` e `versionCode` em `app/build.gradle.kts`;
- o nome do lançamento traz a versão (`Audial para Android 0.3.1 (beta)`);
- o arquivo se chama exatamente `Audial.apk` (o que `publicar-android.ps1` gera).

O app só instala se o SHA-256 bater com o publicado pelo GitHub, se for `br.com.audial` com `versionCode` maior e
se a chave de assinatura for a mesma do app instalado. A instalação pede a confirmação da pessoa.
Teste num build de depuração: `adb shell am start -n br.com.audial.debug/br.com.audial.MainActivity --es audial.fingir_versao 0.0.1`.
