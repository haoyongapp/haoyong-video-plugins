# Puts the plugin together in out\: plugin.json, LICENSES.txt, and yt-dlp.exe and deno.exe as
# their projects released them, each checked against its SHA-256.
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$out = Join-Path $here "out"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null
function Get-Checked($url, $file, $sha) {
    Invoke-WebRequest $url -OutFile $file
    $got = (Get-FileHash $file -Algorithm SHA256).Hash.ToLower()
    if ($got -ne $sha) { Remove-Item $file; throw "$file: SHA-256 is $got, expected $sha" }
}
Get-Checked "https://github.com/yt-dlp/yt-dlp/releases/download/2026.11.23/yt-dlp.exe" (Join-Path $out "yt-dlp.exe") "622ed48023cac1daa52a3bf3a6ac38f03514de214b5f0fa069389fd0f6d17e5c"
$zip = Join-Path $here "deno.zip"
Get-Checked "https://github.com/denoland/deno/releases/download/v2.9.8/deno-x86_64-pc-windows-msvc.zip" $zip "cba84b26e0df5ae7f74fc66b86a95b866872a86292ebd84fa1e959927edd93bf"
Expand-Archive $zip -DestinationPath $out
Remove-Item $zip
Copy-Item (Join-Path $here "plugin.json"), (Join-Path $here "LICENSES.txt") $out
"built $out"
