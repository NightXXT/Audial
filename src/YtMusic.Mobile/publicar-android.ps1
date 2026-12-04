# Gera os APKs de lançamento do Audial para Android, assinados com a chave do Audial.
#   powershell -ExecutionPolicy Bypass -File publicar-android.ps1
# Saída: a pasta "lancamento" aqui ao lado, com Audial-arm64.apk (celulares de hoje) e Audial-arm.apk (32 bits).
# A senha da chave é perguntada aqui e só vive durante o build (nunca é gravada em lugar nenhum).

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$keyStore = Join-Path $env:USERPROFILE 'Documents\Audial-backups\assinatura\audial-android.keystore'
$jdk = Join-Path $env:LOCALAPPDATA 'Audial-mobile-tools\jdk-17.0.21.1+2'
$keytool = if ($env:JAVA_HOME) { Join-Path $env:JAVA_HOME 'bin\keytool.exe' } else { Join-Path $jdk 'bin\keytool.exe' }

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

$secure = Read-Host 'Senha da chave do Audial' -AsSecureString
$env:AUDIAL_KEY_PASS = [System.Net.NetworkCredential]::new('', $secure).Password

$dotnetRoot = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet10'
$dotnet = if (Test-Path (Join-Path $dotnetRoot 'dotnet.exe')) { $env:DOTNET_ROOT = $dotnetRoot; Join-Path $dotnetRoot 'dotnet.exe' } else { 'dotnet' }

$out = Join-Path $PSScriptRoot 'lancamento'
New-Item -ItemType Directory -Force $out | Out-Null
# um build por processador: cada APK leva só as bibliotecas do seu (metade do tamanho de um APK com os dois)
$names = [ordered]@{ 'android-arm64' = 'Audial-arm64.apk'; 'android-arm' = 'Audial-arm.apk' }
try {
	foreach ($rid in $names.Keys) {
		# -r não serve aqui: passaria o processador para as bibliotecas, que fixam win-x64
		$publish = Join-Path $PSScriptRoot 'bin\Release\net10.0-android\publish'
		Remove-Item $publish -Recurse -Force -ErrorAction SilentlyContinue
		& $dotnet publish -f net10.0-android -c Release "-p:AudialAbi=$rid"
		if ($LASTEXITCODE -ne 0) { throw "O build de $rid falhou (veja acima)." }
		$apk = Get-ChildItem $publish -Filter '*-Signed.apk' | Select-Object -First 1
		if (-not $apk) { throw "Não achei o APK assinado em $publish" }
		Copy-Item $apk.FullName (Join-Path $out $names[$rid]) -Force
	}
}
finally {
	Remove-Item Env:AUDIAL_KEY_PASS -ErrorAction SilentlyContinue
}

Get-ChildItem $out -Filter *.apk | ForEach-Object {
	'{0,-18} {1,6:N1} MB' -f $_.Name, ($_.Length / 1MB)
}
Write-Host "Pronto: $out" -ForegroundColor Green
