# Roda o conferidor da página de status neste PC e publica o resultado no ramo "status" do GitHub (o mesmo que o
# workflow .github/workflows/status.yml faria). Usado enquanto o GitHub Actions da conta está travado. O Agendador de
# Tarefas do Windows chama este script a cada 30 minutos (tarefa "Audial Status"); com o PC desligado, a página mostra
# "sem conferência recente".
#
#   powershell -ExecutionPolicy Bypass -File tools\status-check\rodar-no-pc.ps1
#
# O conferidor fica compilado em .tools\status-runner (fora do git). O log da última rodada vai para
# .tools\status-runner\ultima-rodada.log.

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$runner = Join-Path $repo '.tools\status-runner'
$exe = Join-Path $runner 'bin\StatusCheck.exe'
$work = Join-Path $runner 'rodada'
$log = Join-Path $runner 'ultima-rodada.log'
New-Item -ItemType Directory -Force $runner | Out-Null
Start-Transcript -Path $log -Force | Out-Null
try {
	# compila só na primeira vez (ou depois de apagar .tools\status-runner\bin): assim a tarefa de 30 em 30 minutos não
	# disputa os arquivos com quem estiver compilando o Audial na mesma pasta
	if (-not (Test-Path $exe)) {
		& (Join-Path $repo '.tools\dotnet10\dotnet.exe') publish (Join-Path $repo 'tools\status-check\StatusCheck.csproj') -c Release -r win-x64 --self-contained false -o (Join-Path $runner 'bin') -v q
		if ($LASTEXITCODE -ne 0) { throw "o conferidor não compilou" }
	}

	if (Test-Path $work) { Remove-Item -Recurse -Force $work }
	New-Item -ItemType Directory -Force $work | Out-Null
	Set-Location $work
	git init -q -b status
	git remote add origin https://github.com/NightXXT/Audial.git
	# o resultado anterior, para o histórico de 7 dias (na primeira vez o ramo ainda não existe)
	cmd /c "git fetch -q --depth=1 origin status 2>nul"
	if ($LASTEXITCODE -eq 0) { git show FETCH_HEAD:status.json | Out-File -Encoding utf8 anterior.json } else { '{}' | Out-File -Encoding utf8 anterior.json }

	# o .NET 10 deste PC fica em .tools\dotnet10 (o do Windows é o 8), então o conferidor roda por ele
	& (Join-Path $repo '.tools\dotnet10\dotnet.exe') (Join-Path $runner 'bin\StatusCheck.dll') --out status.json --previous anterior.json --avisos (Join-Path $repo 'status\avisos.json')
	if ($LASTEXITCODE -ne 0) { throw "o conferidor falhou" }

	git add status.json status-app.json
	git -c user.name="Audial Status" -c user.email="51969031+NightXXT@users.noreply.github.com" commit -qm ("status " + (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mmZ"))
	git push -qf origin status
	if ($LASTEXITCODE -ne 0) { throw "não deu para enviar ao GitHub" }
	Write-Output "Publicado."
}
finally {
	Stop-Transcript | Out-Null
}
