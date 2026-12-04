# Gera os APKs de lançamento do Audial para Android, assinados com a chave do Audial.
#   powershell -ExecutionPolicy Bypass -File publicar-android.ps1
# Saída: a pasta "lancamento" aqui ao lado, com Audial-arm64.apk (celulares de hoje), Audial-arm.apk (32 bits)
# e log.txt (o que apareceu na tela). A senha da chave é perguntada aqui e só vive durante o build.

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# AUDIAL_KEYSTORE troca a chave (só para testar o script com uma chave descartável)
$keyStore = if ($env:AUDIAL_KEYSTORE) { $env:AUDIAL_KEYSTORE } else { Join-Path $env:USERPROFILE 'Documents\Audial-backups\assinatura\audial-android.keystore' }

# As ferramentas (JDK, Android SDK, .NET 10) podem estar no AppData normal ou no AppData do app Claude da Microsoft
# Store (o Windows guarda o que um app da loja instala em AppData\Local\Packages\<app>\LocalCache\Local, e um
# PowerShell comum não enxerga lá). Procura nos dois.
$localDirs = @($env:LOCALAPPDATA) + @(Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -Filter 'Claude_*' -ErrorAction SilentlyContinue | ForEach-Object { Join-Path $_.FullName 'LocalCache\Local' })
function Find-Local([string]$relative) {
	foreach ($dir in $localDirs) {
		$candidate = Join-Path $dir $relative
		if (Test-Path $candidate) { return $candidate }
	}
	return $null
}

$jdk = if ($env:JAVA_HOME) { $env:JAVA_HOME } else { Find-Local 'Audial-mobile-tools\jdk-17.0.21.1+2' }
$androidSdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { Find-Local 'Android\Sdk' }
$dotnetRoot = Find-Local 'Microsoft\dotnet10'
if (-not $jdk) { throw 'Não achei o JDK 17 (veja README.md, Ferramentas).' }
if (-not $androidSdk) { throw 'Não achei o Android SDK (veja README.md, Ferramentas).' }
$keytool = Join-Path $jdk 'bin\keytool.exe'
$java = Join-Path $jdk 'bin\java.exe'
# o apksigner do SDK: assina e confere cada APK aqui, sem depender só do build
$buildTools = Get-ChildItem (Join-Path $androidSdk 'build-tools') -Directory | Sort-Object { [version]($_.Name -replace '[^0-9.].*', '') } | Select-Object -Last 1
$apksigner = Join-Path $buildTools.FullName 'lib\apksigner.jar'

if (-not (Test-Path $keyStore)) {
	Write-Host "Ainda não existe a chave do Audial ($keyStore)." -ForegroundColor Yellow
	$answer = Read-Host 'Criar agora? (s/n)'
	if ($answer -ne 's') { exit 1 }
	New-Item -ItemType Directory -Force (Split-Path $keyStore) | Out-Null
	Write-Host 'O keytool vai pedir uma senha (crie uma forte e GUARDE: sem ela e sem este arquivo não dá para lançar atualização).'
	& $keytool -genkeypair -v -keystore $keyStore -alias audial -keyalg RSA -keysize 4096 -validity 10000 -dname 'CN=Audial, O=Audial, C=BR'
	if ($LASTEXITCODE -ne 0) { exit 1 }
	Write-Host 'Chave criada. Faça uma cópia dela num pendrive ou na nuvem.' -ForegroundColor Green
}

if (-not $env:AUDIAL_KEY_PASS) {
	$secure = Read-Host 'Senha da chave do Audial' -AsSecureString
	$env:AUDIAL_KEY_PASS = [System.Net.NetworkCredential]::new('', $secure).Password
}

$out = Join-Path $PSScriptRoot 'lancamento'
New-Item -ItemType Directory -Force $out | Out-Null
Remove-Item (Join-Path $out '*.apk') -ErrorAction SilentlyContinue
# o que aparece na tela vai também para lancamento\log.txt (a senha nunca aparece)
Start-Transcript -Path (Join-Path $out 'log.txt') -Force | Out-Null

try {
	# confere a senha antes dos minutos de build, e pega a impressão digital da chave (todo APK tem que sair com ela)
	$listing = & $keytool -list -v -keystore $keyStore -alias audial -storepass:env AUDIAL_KEY_PASS 2>&1
	if ($LASTEXITCODE -ne 0) { throw 'Senha errada (ou a chave não tem o alias "audial"). Nada foi gerado.' }
	$keyPrint = ("$($listing | Select-String 'SHA256:' | Select-Object -First 1)" -replace '.*SHA256:\s*', '' -replace ':', '').Trim().ToLower()
	Write-Host "Chave do Audial: SHA-256 $keyPrint"

	$dotnet = if ($dotnetRoot -and (Test-Path (Join-Path $dotnetRoot 'dotnet.exe'))) { $env:DOTNET_ROOT = $dotnetRoot; Join-Path $dotnetRoot 'dotnet.exe' } else { 'dotnet' }

	# um build por processador: cada APK leva só as bibliotecas do seu (metade do tamanho de um APK com os dois)
	$names = [ordered]@{ 'android-arm64' = 'Audial-arm64.apk'; 'android-arm' = 'Audial-arm.apk' }
	foreach ($rid in $names.Keys) {
		Write-Host "== Gerando $($names[$rid]) ($rid)" -ForegroundColor Cyan
		# -r não serve aqui: passaria o processador para as bibliotecas, que fixam win-x64
		$publish = Join-Path $PSScriptRoot 'bin\Release\net10.0-android\publish'
		Remove-Item $publish -Recurse -Force -ErrorAction SilentlyContinue
		& $dotnet publish -f net10.0-android -c Release "-p:AudialAbi=$rid" "-p:JavaSdkDirectory=$jdk" "-p:AndroidSdkDirectory=$androidSdk" "-p:AudialKeyStore=$keyStore"
		if ($LASTEXITCODE -ne 0) { throw "O build de $rid falhou (veja acima)." }
		$apk = Get-ChildItem $publish -Filter '*-Signed.apk' | Select-Object -First 1
		if (-not $apk) { throw "Não achei o APK em $publish" }
		$target = Join-Path $out $names[$rid]
		Copy-Item $apk.FullName $target -Force

		# assina de novo com a chave do Audial (o apksigner troca qualquer assinatura que já houver) e confere
		& $java -jar $apksigner sign --ks $keyStore --ks-key-alias audial --ks-pass env:AUDIAL_KEY_PASS --key-pass env:AUDIAL_KEY_PASS --min-sdk-version 26 $target
		if ($LASTEXITCODE -ne 0) { throw "Não consegui assinar $target" }
		$check = & $java -jar $apksigner verify --min-sdk-version 26 --print-certs $target 2>&1
		$verified = $LASTEXITCODE -eq 0
		$certPrint = ("$($check | Select-String 'SHA-256 digest:' | Select-Object -First 1)" -replace '.*SHA-256 digest:\s*', '').Trim().ToLower()
		if (-not $verified -or $certPrint -ne $keyPrint) {
			throw "O APK $target não saiu assinado com a chave do Audial:`n$($check -join "`n")"
		}
		Write-Host "$($names[$rid]) assinado e conferido." -ForegroundColor Green
	}

	Get-ChildItem $out -Filter *.apk | ForEach-Object {
		'{0,-18} {1,6:N1} MB' -f $_.Name, ($_.Length / 1MB)
	}
	Write-Host "Pronto: $out" -ForegroundColor Green
}
finally {
	Remove-Item Env:AUDIAL_KEY_PASS -ErrorAction SilentlyContinue
	Stop-Transcript | Out-Null
}
