# Voz de referência (Maria, do Windows) com o tempo exato de cada palavra, para alinhar a locução real.
param([string]$Dir)
Add-Type -AssemblyName System.Speech
Add-Type -ReferencedAssemblies System.Speech -TypeDefinition @"
using System; using System.Text; using System.Speech.Synthesis;
public static class RefVoz {
  public static string Falar(string txt, string wav) {
    var s = new SpeechSynthesizer(); s.SelectVoice("Microsoft Maria Desktop"); s.Rate = 0;
    var sb = new StringBuilder();
    s.SpeakProgress += (o, e) => sb.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "{0}\t{1}\t{2}\n", e.AudioPosition.TotalMilliseconds, e.CharacterPosition, e.Text);
    s.SetOutputToWaveFile(wav, new System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, System.Speech.AudioFormat.AudioBitsPerSample.Sixteen, System.Speech.AudioFormat.AudioChannel.Mono)); s.Speak(txt); s.SetOutputToNull(); s.Dispose();
    return sb.ToString();
  }
}
"@
$i = 0
foreach ($l in [IO.File]::ReadAllLines("$Dir\roteiro.txt", [Text.Encoding]::UTF8)) {
  if (-not $l.Trim()) { continue }
  $i++; $txt = ($l -replace '\[[^\]]*\]\s*', '').Replace('…', '...')
  $r = [RefVoz]::Falar($txt, ("$Dir\ref\{0:D2}.wav" -f $i))
  [IO.File]::WriteAllText(("$Dir\ref\{0:D2}.tsv" -f $i), $r, (New-Object Text.UTF8Encoding $false))
}
