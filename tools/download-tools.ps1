# Downloads the official Chromaprint fpcalc and FLAC Windows binaries into tools\.
# These are embedded into the single-file exe at build time (see THIRD-PARTY-NOTICES.md).
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$tools = Join-Path $root "tools"
New-Item -ItemType Directory -Force $tools | Out-Null
$tmp = Join-Path $env:TEMP "ucm-tools"
New-Item -ItemType Directory -Force $tmp | Out-Null

$fpcalcZip = Join-Path $tmp "fpcalc.zip"
Invoke-WebRequest "https://github.com/acoustid/chromaprint/releases/download/v1.6.2/chromaprint-fpcalc-1.6.2-windows-x86_64.zip" -OutFile $fpcalcZip
Expand-Archive $fpcalcZip -DestinationPath $tmp -Force
Copy-Item (Get-ChildItem $tmp -Recurse -Filter fpcalc.exe | Select-Object -First 1).FullName (Join-Path $tools "fpcalc.exe") -Force

$flacZip = Join-Path $tmp "flac.zip"
Invoke-WebRequest "https://downloads.xiph.org/releases/flac/flac-1.4.3-win.zip" -OutFile $flacZip
Expand-Archive $flacZip -DestinationPath $tmp -Force
$flacExe = Get-ChildItem $tmp -Recurse -Filter flac.exe | Where-Object { $_.FullName -match "Win64" } | Select-Object -First 1
Copy-Item $flacExe.FullName (Join-Path $tools "flac.exe") -Force
Copy-Item (Join-Path $flacExe.DirectoryName "libFLAC.dll") (Join-Path $tools "libFLAC.dll") -Force

Write-Host "Tools ready in $tools"
Get-ChildItem $tools
