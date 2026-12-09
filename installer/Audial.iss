; Instalador do Audial. Publique o app antes de gerar (compila antecipado e monta o cache do LibVLC):
; .tools\dotnet10\dotnet.exe publish src\YtMusic.App\YtMusic.App.csproj -c Release -p:Platform=x64
; .tools\innosetup\ISCC.exe installer\Audial.iss
; Depois, assine (o app instalado só aceita atualização com assinatura válida):
; .tools\dotnet10\dotnet.exe run --project tools\AudialSign -c Release -- sign dist\AudialSetup.exe "%USERPROFILE%\Documents\Audial-backups\assinatura\audial-atualizacao.pem"
; Na release do GitHub vão os dois arquivos: AudialSetup.exe e AudialSetup.exe.sig.

#define AppName "Audial"
#define AppVersion "1.0.15"
#define AppExe "YtMusicDesktop.exe"
#define BuildDir "..\src\YtMusic.App\bin\x64\Release\net10.0-windows10.0.19041.0\win-x64\publish"

[Setup]
AppId={{6F1D3A52-8C47-4E0B-9B7E-2D5A41C7E913}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
; quem publica, em todos os campos: o Windows mostra isso no arquivo e a reputação do SmartScreen junta pelos mesmos dados
AppPublisher=Audial
AppPublisherURL=https://audial.com.br
AppSupportURL=https://audial.com.br
AppUpdatesURL=https://audial.com.br/baixar
AppCopyright=Audial · projeto independente, sem afiliação com o YouTube ou o Google
VersionInfoCompany=Audial
VersionInfoProductName=Audial
VersionInfoDescription=Instalador do Audial
VersionInfoVersion={#AppVersion}
VersionInfoProductVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\dist
OutputBaseFilename=AudialSetup
; Dicionário de 256 MB: o app inteiro cabe num bloco só e o setup fica ~4 MB menor que com lzma2/max.
; Instalar pede ~256 MB de memória a mais enquanto descompacta.
Compression=lzma2/ultra64
LZMADictionarySize=262144
LZMANumFastBytes=273
LZMAUseSeparateProcess=yes
SolidCompression=yes
; O cache do LibVLC (plugins.dat) confere a data de cada plugin: as datas precisam chegar intactas.
TimeStampsInUTC=yes
TimeStampRounding=0
WizardStyle=modern
SetupIconFile=..\src\YtMusic.App\Assets\AppIcon.ico
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExe}

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; Desde o Windows App SDK 1.8 o índice de recursos se chama YtMusicDesktop.pri; o resources.pri das versões 9.0.x não pode sobrar.
Type: files; Name: "{app}\resources.pri"
; Código sem uso que as versões anteriores levavam: as dependências do receptor (já embutidas no main.mjs) e o controle web do VLC.
Type: filesandordirs; Name: "{app}\receiver\node_modules"
Type: files; Name: "{app}\receiver\package-lock.json"
Type: filesandordirs; Name: "{app}\libvlc\win-x64\lua\http"
; O LibVLC vai inteiro de novo: a 9.2 deixou de levar os plugins de vídeo, legenda, disco e transmissão (ver o .csproj),
; e o plugins.dat que vai junto só vale para exatamente esses arquivos.
Type: filesandordirs; Name: "{app}\libvlc"

[Files]
Source: "{#BuildDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Registry]
; Links audial://sala/AUD-XXXXX-XXXXX (a página audial.com.br/juntar, o botão "Juntar-se" do Discord) abrem o app na sala.
Root: HKCU; Subkey: "Software\Classes\audial"; ValueType: string; ValueName: ""; ValueData: "URL:Audial"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\audial"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\audial\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"
Root: HKCU; Subkey: "Software\Classes\audial\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" --link ""%1"""

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent
; A atualização automática instala em silêncio e pede para abrir o app no final.
Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Flags: nowait; Check: ShouldRestartApp

[Code]
function ShouldRestartApp: Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/RESTARTAPP') = 0 then
      Result := True;
end;
