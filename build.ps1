# Build TJ's Unreleased Collection Manager: tools -> verification suite -> single-file publish.
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

& (Join-Path $root "tools\download-tools.ps1")

Write-Host "Running verification suite..."
dotnet run --project (Join-Path $root "tests\TJRitzs.UnreleasedCollectionManager.Tests") -c Release
if ($LASTEXITCODE -ne 0) { throw "Verification suite failed." }

Write-Host "Publishing single-file exe..."
dotnet publish (Join-Path $root "src\TJRitzs.UnreleasedCollectionManager") -c Release -o (Join-Path $root "publish")
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }

Write-Host "Done: publish\TJ Ritzs Unreleased Collection Manager.exe"
