param(
  [string]$RhinoExe = "C:\Program Files\Rhino 8\System\Rhino.exe",
  [string]$QueueDir = "$env:LOCALAPPDATA\GHBridge\queue"
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path $RhinoExe)) { throw "Rhino.exe not found: $RhinoExe" }
New-Item -ItemType Directory -Force -Path $QueueDir | Out-Null
$env:GHBRIDGE_QUEUE = $QueueDir

# Explicit opt-in: the .gha auto-starts only when GHBRIDGE_QUEUE is set.
# /notemplate keeps the active Rhino document empty for export_host operations.
$p = Start-Process -FilePath $RhinoExe -ArgumentList "/nosplash", "/notemplate" -PassThru
try { $p.PriorityClass = "BelowNormal" } catch {}
Write-Host "Rhino PID=$($p.Id); GHBRIDGE_QUEUE=$QueueDir"
Write-Host "Open Grasshopper once (_Grasshopper _Show); then use the client."