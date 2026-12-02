# Builds LibVLC's plugin cache (plugins\plugins.dat) for a published Audial, plus plugins.stamp, the
# fingerprint of the plugin DLLs the cache was made for. With the cache LibVLC starts in milliseconds
# instead of loading ~320 DLLs; the app compares the stamp and rebuilds the cache if the DLLs changed.
# Runs after "dotnet publish" (target AudialVlcPluginCache in YtMusic.App.csproj).
param([Parameter(Mandatory)] [string]$LibVlcDir)
$ErrorActionPreference = 'Stop'
$plugins = Join-Path $LibVlcDir 'plugins'
if (-not (Test-Path (Join-Path $LibVlcDir 'libvlc.dll'))) { throw "libvlc.dll nao encontrado em $LibVlcDir" }

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class AudialVlcCache {
  [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SetDllDirectory(string path);
  [DllImport("libvlc.dll", CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr libvlc_new(int argc, string[] argv);
  [DllImport("libvlc.dll", CallingConvention = CallingConvention.Cdecl)] public static extern void libvlc_release(IntPtr instance);
}
"@
Remove-Item (Join-Path $plugins 'plugins.dat'), (Join-Path $plugins 'plugins.stamp') -ErrorAction SilentlyContinue
[void][AudialVlcCache]::SetDllDirectory($LibVlcDir)
$argv = @('--no-video', '--quiet', '--reset-plugins-cache')
$vlc = [AudialVlcCache]::libvlc_new($argv.Length, $argv)
if ($vlc -eq [IntPtr]::Zero) { throw 'libvlc_new falhou' }
[AudialVlcCache]::libvlc_release($vlc)
if (-not (Test-Path (Join-Path $plugins 'plugins.dat'))) { throw 'O LibVLC nao gerou o plugins.dat' }

# Same fingerprint as NativeAudioPlayer.PluginStamp: count|bytes|newest write time (Unix seconds) of the plugin DLLs.
$dlls = @(Get-ChildItem $plugins -Recurse -File | Where-Object { $_.Extension -eq '.dll' })
$bytes = [long]0
$newest = [long]0
foreach ($d in $dlls) {
  $bytes += $d.Length
  $t = [DateTimeOffset]::new($d.LastWriteTimeUtc).ToUnixTimeSeconds()
  if ($t -gt $newest) { $newest = $t }
}
$stamp = '{0}|{1}|{2}' -f $dlls.Count, $bytes, $newest
[IO.File]::WriteAllText((Join-Path $plugins 'plugins.stamp'), $stamp)
"Cache do LibVLC pronto: $($dlls.Count) plugins ($stamp)"
