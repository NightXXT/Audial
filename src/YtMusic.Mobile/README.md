# Audial para celular (Android)

Projeto Uno Platform (`net10.0-android`), fora do `YtMusicDesktop.sln`. Usa sem mudanças `YtMusic.Core`, `YtMusic.Services`
e `YtMusic.Presentation`, e o `StreamResolver.cs` do app Windows entra por link.

## O que já tem
- Telas do Stitch (celular, em `Desktop\Pastas\Audial\stitch\celular`), montadas em código C# (`Views/`, peças em `Controls/Ui.cs`):
  Boas-vindas (primeira abertura), Início, Buscar, Biblioteca, Tocando agora (com Letra e Fila no lugar da capa),
  Playlist/Álbum, menu "⋮" da música (folha que sobe) e Configurações (com o log do app).
- Abas embaixo, mini player acima delas; o Voltar do Android fecha a tela de cima (`MainPage.cs`).
- Curtidas (`Platform/Likes.cs`), playlists do aparelho (`LocalPlaylistStore`), histórico e Mix do dia (rádio da última música).
- Player do Android: `Platforms/Android/ExoPlayerBackend.Android.cs` (ExoPlayer/Media3) implementa o `IPlayer` do Audial.
- `PlaybackService` (MediaSessionService): som com a tela desligada, notificação, tela de bloqueio e fone Bluetooth.
- Margem das barras do sistema (o Android 15+ desenha o app por baixo delas): `Platform/SystemBars.cs`.

## Prévia no Windows (para ver as telas sem instalar no celular)
    dotnet build -p:AudialPreview=true
    set DOTNET_ROOT=%LOCALAPPDATA%\Microsoft\dotnet10
    dotnet bin\Debug
et10.0-desktop\Audial.dll --shots <pasta>

Abre uma janela do tamanho de um celular, sem som (`Platform/SilentPlayer.cs`), passa por todas as telas,
salva as fotos (`Platforms/Desktop/Shots.cs`) e fecha. Sem `--shots`, a janela fica aberta para usar.

## Falta para a v1
- Ouvir junto no celular; Configurações de som e economia de dados.
- Checagem de versão nova no GitHub Releases (o app não vem da Play Store).

## Ferramentas (uma vez por máquina)
- SDK .NET 10 (nesta máquina: `%LOCALAPPDATA%\Microsoft\dotnet10\dotnet.exe`) com `dotnet workload install android`.
- JDK 17 (nesta máquina: `%LOCALAPPDATA%\Audial-mobile-tools\jdk-17.0.21.1+2`).
- Android SDK em `%LOCALAPPDATA%\Android\Sdk`, instalado com:
  `dotnet build -t:InstallAndroidDependencies -f net10.0-android -p:AndroidSdkDirectory=<sdk> -p:JavaSdkDirectory=<jdk> -p:AcceptAndroidSDKLicenses=True`

O csproj acha essas pastas sozinho quando `ANDROID_HOME`/`JAVA_HOME` não estão definidos.

## Compilar
Daqui de dentro (o `global.json` desta pasta fixa o Uno.Sdk 7.0.22):

    dotnet build -f net10.0-android

O APK de teste sai em `bin\Debug\net10.0-android\br.com.audial-Signed.apk` (assinado com a chave de debug, ~230 MB com arm64, arm de 32 bits e x64; o de Release fica bem menor).
O código vai dentro do APK (`EmbedAssembliesIntoApk`), então dá para copiar o arquivo para o celular e instalar à mão.
Para instalar num celular com depuração USB: `adb install -r bin\Debug\net10.0-android\br.com.audial-Signed.apk`
(`adb` fica em `%LOCALAPPDATA%\Android\Sdk\platform-tools`).

Log do app: `adb logcat -s Audial`.

## APK de lançamento
    powershell -ExecutionPolicy Bypass -File publicar-android.ps1

Pergunta a senha da chave e gera, em `lancamento\`, um APK por processador: `Audial-arm64.apk` (celulares de hoje)
e `Audial-arm.apk` (os antigos de 32 bits). Na primeira vez, se a chave não existir, o script oferece criar com o keytool.

A chave fica em `Documentos\Audial-backupsssinaturaudial-android.keystore` (alias `audial`) e a senha só com você:
o csproj lê a senha da variável `AUDIAL_KEY_PASS`, que o script preenche durante o build e apaga depois.
Sem a chave ou sem a senha, o Release para com erro, para nunca sair um APK com a chave de teste.
**Guarde uma cópia da chave e a senha:** o Android só instala uma atualização por cima se vier assinada com a mesma chave.

## Bateria
`Platform/Power.cs`: com a tela apagada ou o app no fundo, o player para de avisar a posição, a onda da barra para
e nada se redesenha (a música segue tocando). Com "Remover animações" ligado no Android, as animações vão direto
para o fim e a onda fica parada.
