# Gera o APK de lançamento do Audial para Android (Kotlin), assinado com a chave do Audial.
#   powershell -ExecutionPolicy Bypass -File publicar-android.ps1
# Saída: a pasta "lancamento" aqui ao lado, com Audial.apk e log.txt. A senha da chave é perguntada aqui e só vive
# durante o build; nada é publicado por este script.

# 'Continue': no Windows PowerShell 5, com 'Stop', qualquer aviso que o Gradle ou o keytool escrevem em stderr vira
# erro fatal. Os comandos nativos são conferidos pelo código de saída; os do PowerShell levam -ErrorAction Stop.
$ErrorActionPreference = 'Continue'
Set-Location $PSScriptRoot

# AUDIAL_KEYSTORE troca a chave (só para testar o script com uma chave descartável)
$keyStore = if ($env:AUDIAL_KEYSTORE) { $env:AUDIAL_KEYSTORE } else { Join-Path $env:USERPROFILE 'Documents\Audial-backups\assinatura\audial-android.keystore' }
if (-not (Test-Path $keyStore)) { throw "Não achei a chave do Audial ($keyStore). Sem ela o APK não atualiza o app instalado." }

# o JDK que vem com o Android Studio
$jdk = if ($env:JAVA_HOME) { $env:JAVA_HOME } else { 'C:\Program Files\Android\Android Studio\jbr' }
$androidSdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { Join-Path $env:LOCALAPPDATA 'Android\Sdk' }
if (-not (Test-Path (Join-Path $jdk 'bin\java.exe'))) { throw "Não achei o Java do Android Studio ($jdk)." }
$env:JAVA_HOME = $jdk
$keytool = Join-Path $jdk 'bin\keytool.exe'
$java = Join-Path $jdk 'bin\java.exe'
$buildTools = Get-ChildItem (Join-Path $androidSdk 'build-tools') -Directory | Sort-Object { [version]($_.Name -replace '[^0-9.].*', '') } | Select-Object -Last 1
$apksigner = Join-Path $buildTools.FullName 'lib\apksigner.jar'

if (-not $env:AUDIAL_KEY_PASS) {
	$secure = Read-Host 'Senha da chave do Audial' -AsSecureString
	$env:AUDIAL_KEY_PASS = [System.Net.NetworkCredential]::new('', $secure).Password
}
$env:AUDIAL_KEYSTORE = $keyStore

$out = Join-Path $PSScriptRoot 'lancamento'
New-Item -ItemType Directory -Force $out -ErrorAction Stop | Out-Null
Remove-Item (Join-Path $out '*.apk') -ErrorAction SilentlyContinue
Start-Transcript -Path (Join-Path $out 'log.txt') -Force | Out-Null

try {
	# confere a senha antes do build e pega a impressão digital da chave (o APK tem que sair com ela)
	# em inglês: a tradução em português do keytool quebra ao imprimir o certificado (MissingFormatArgumentException)
	# e devolve erro mesmo com a senha certa
	$listing = & $keytool '-J-Duser.language=en' '-J-Duser.country=US' -list -v -keystore $keyStore -alias audial -storepass:env AUDIAL_KEY_PASS 2>&1
	if ($LASTEXITCODE -ne 0) { throw 'Senha errada (ou a chave não tem o alias "audial"). Nada foi gerado.' }
	$keyPrint = ("$($listing | Select-String 'SHA256:' | Select-Object -First 1)" -replace '.*SHA256:\s*', '' -replace ':', '').Trim().ToLower()
	Write-Host "Chave do Audial: SHA-256 $keyPrint"

	& .\gradlew.bat --no-daemon :app:assembleRelease
	if ($LASTEXITCODE -ne 0) { throw 'O build falhou (veja acima).' }
	$apk = Join-Path $PSScriptRoot 'app\build\outputs\apk\release\app-release.apk'
	if (-not (Test-Path $apk)) { throw "Não achei o APK assinado em $apk" }
	$target = Join-Path $out 'Audial.apk'
	Copy-Item $apk $target -Force -ErrorAction Stop

	$check = & $java -jar $apksigner verify --print-certs $target 2>&1
	$verified = $LASTEXITCODE -eq 0
	$certPrint = ("$($check | Select-String 'SHA-256 digest:' | Select-Object -First 1)" -replace '.*SHA-256 digest:\s*', '').Trim().ToLower()
	if (-not $verified -or $certPrint -ne $keyPrint) {
		throw "O APK não saiu assinado com a chave do Audial:`n$($check -join "`n")"
	}
	'{0,-12} {1,6:N1} MB' -f 'Audial.apk', ((Get-Item $target).Length / 1MB)
	Write-Host "Pronto e conferido: $target" -ForegroundColor Green
}
finally {
	Remove-Item Env:AUDIAL_KEY_PASS -ErrorAction SilentlyContinue
	Remove-Item Env:AUDIAL_KEYSTORE -ErrorAction SilentlyContinue
	Stop-Transcript | Out-Null
}
