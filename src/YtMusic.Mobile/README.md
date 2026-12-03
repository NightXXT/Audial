# Audial para celular (Android)

Projeto Uno Platform (`net10.0-android`), fora do `YtMusicDesktop.sln`. Usa sem mudanças `YtMusic.Core`, `YtMusic.Services`
e `YtMusic.Presentation`, e o `StreamResolver.cs` do app Windows entra por link.

## O que já tem (v0.1)
- Busca de músicas (YouTube Music sem conta, igual ao Windows) e toque ao clicar.
- Player do Android: `Platforms/Android/ExoPlayerBackend.Android.cs` (ExoPlayer/Media3) implementa o `IPlayer` do Audial.
- `PlaybackService` (MediaSessionService): som com a tela desligada, notificação com capa e tocar/pausar/próxima/anterior,
  tela de bloqueio e fone Bluetooth. Próxima/anterior vão para o `PlaybackCoordinator` (a fila é do Audial).
- Mini player embaixo (capa, título, progresso, tocar/pausar, próxima).
- Botão "Log" no topo: últimas linhas do diagnóstico (para testar sem cabo), e aviso de erro acima do mini player.
- Margem das barras do sistema (o Android 15+ desenha o app por baixo delas): `Platform/SystemBars.cs`.

## Falta para a v1
- Testar num celular de verdade (até agora só compilou).
- Abas (Início, Buscar, Biblioteca), tela Tocando agora com letra (LrcLib), fila.
- Ícone e splash do Audial (estão os do modelo do Uno em `Assets/`).
- APK de Release assinado com a chave do Audial e checagem de versão no GitHub Releases.

## Ferramentas (uma vez por máquina)
- SDK .NET 10 (nesta máquina: `%LOCALAPPDATA%\Microsoft\dotnet10\dotnet.exe`) com `dotnet workload install android`.
- JDK 17 (nesta máquina: `%LOCALAPPDATA%\Audial-mobile-tools\jdk-17.0.21.1+2`).
- Android SDK em `%LOCALAPPDATA%\Android\Sdk`, instalado com:
  `dotnet build -t:InstallAndroidDependencies -f net10.0-android -p:AndroidSdkDirectory=<sdk> -p:JavaSdkDirectory=<jdk> -p:AcceptAndroidSDKLicenses=True`

O csproj acha essas pastas sozinho quando `ANDROID_HOME`/`JAVA_HOME` não estão definidos.

## Compilar
Daqui de dentro (o `global.json` desta pasta fixa o Uno.Sdk 7.0.22):

    dotnet build -f net10.0-android

O APK de teste sai em `bin\Debug\net10.0-android\br.com.audial-Signed.apk` (assinado com a chave de debug, ~160 MB com arm64 e x64).
O código vai dentro do APK (`EmbedAssembliesIntoApk`), então dá para copiar o arquivo para o celular e instalar à mão.
Para instalar num celular com depuração USB: `adb install -r bin\Debug\net10.0-android\br.com.audial-Signed.apk`
(`adb` fica em `%LOCALAPPDATA%\Android\Sdk\platform-tools`).

Log do app: `adb logcat -s Audial`.
