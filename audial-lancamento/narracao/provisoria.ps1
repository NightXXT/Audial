# Gera uma narração provisória com a voz Maria do Windows, só para montar o vídeo até os MP3 do ElevenLabs chegarem.
param([string]$Dir)
Add-Type -AssemblyName System.Speech
$s = New-Object System.Speech.Synthesis.SpeechSynthesizer
$s.SelectVoice('Microsoft Maria Desktop'); $s.Rate = 2
$i = 0
foreach ($l in [IO.File]::ReadAllLines("$Dir\roteiro.txt", [Text.Encoding]::UTF8)) {
  if (-not $l.Trim()) { continue }
  $i++; $f = "$Dir\provisoria\{0:D2}.wav" -f $i
  $s.SetOutputToWaveFile($f); $s.Speak(($l -replace '\[[^\]]*\]\s*', '').Replace('…', '...')); $s.SetOutputToNull()
}
