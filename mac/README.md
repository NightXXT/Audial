# Audial para Mac

App nativo em SwiftUI, com o Liquid Glass do macOS 26 (barra lateral, barra de ferramentas, menus e inspetor de
vidro do próprio sistema). Não usa nada do código C#.

- Precisa do macOS 26 e do Xcode 26 ou mais novo.
- `sh build-app.sh` compila e monta `build/Audial.app`. Para ver o log, rode `swift run`.
- Toca o AAC (~128 kbps) do YouTube Music: o Opus vem num WebM, que o macOS não abre.
- O que já tem: início, busca com sugestões, álbum, playlist, artista, fila, rádio no fim da fila, equalizador de
  10 bandas (as predefinições do Windows), Músicas do Mac, mini player, ícone na barra de menus, teclas de mídia e
  Central de Controle.
- Ainda não: conta, som espacial, Automix, volume igual, ouvir junto e dispositivos.
