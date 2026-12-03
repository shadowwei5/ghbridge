param(
  [string]$Configuration = "Release",
  [string]$RhinoSystemDir = $env:RHINO_SYSTEM_DIR,
  [string]$RhinoGrasshopperDir = $env:RHINO_GRASSHOPPER_DIR
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo "src\GHBridge\GhBridge.csproj"
if (-not $RhinoSystemDir) { $RhinoSystemDir = "C:\Program Files\Rhino 8\System" }
if (-not $RhinoGrasshopperDir) { $RhinoGrasshopperDir = "C:\Program Files\Rhino 8\Plug-ins\Grasshopper" }

dotnet build $project -c $Configuration `
  -p:RhinoSystemDir="$RhinoSystemDir" `
  -p:RhinoGrasshopperDir="$RhinoGrasshopperDir"

Write-Host "Built: $repo\src\GHBridge\bin\$Configuration\net7.0-windows\GhBridge.dll"
Write-Host "Package only this .gha; do not copy RhinoCommon/Grasshopper DLLs."