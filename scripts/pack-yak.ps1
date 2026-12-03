param(
  [string]$Version = "0.1.0",
  [string]$YakExe = $env:YAK_EXE
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$buildDir = Join-Path $repo "src\GHBridge\bin\Release\net7.0-windows"
if (-not $YakExe) { $YakExe = "C:\Program Files\Rhino 8\System\Yak.exe" }
if (-not (Test-Path $YakExe)) { throw "Yak.exe not found: $YakExe" }
if (-not (Test-Path (Join-Path $buildDir "GhBridge.dll"))) { throw "Build GhBridge first" }

$pkg = Join-Path $repo "build\yak"
New-Item -ItemType Directory -Force -Path (Join-Path $pkg "net7.0") | Out-Null
Copy-Item (Join-Path $buildDir "GhBridge.dll") (Join-Path $pkg "net7.0\GhBridge.gha") -Force
Copy-Item (Join-Path $repo "yak\manifest.template.yml") (Join-Path $pkg "manifest.yml") -Force
(Get-Content (Join-Path $pkg "manifest.yml")) -replace "__VERSION__", $Version |
  Set-Content (Join-Path $pkg "manifest.yml") -Encoding utf8

Push-Location $pkg
try { & $YakExe build } finally { Pop-Location }
Write-Host "Built Yak package in $pkg. Do not push without explicit approval."