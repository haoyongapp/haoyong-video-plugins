# Builds the plugin into out\ (plugin.json and the program), ready to zip or to install unsigned
# with Developer mode. Needs the .NET 10 SDK and the Visual Studio C++ build tools (Native AOT).
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$vs = "C:\Program Files (x86)\Microsoft Visual Studio\Installer"
if (Test-Path $vs) { $env:PATH = "$vs;" + $env:PATH }
dotnet publish (Join-Path $here "BilibiliResolver.csproj") -c Release -o (Join-Path $here "bin\publish")
if ($LASTEXITCODE -ne 0) { throw "publish failed" }
$out = Join-Path $here "out"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item (Join-Path $here "bin\publish$3"), (Join-Path $here "plugin.json") $out
"built $out"
