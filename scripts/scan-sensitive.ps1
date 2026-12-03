$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$patterns = @(
  'H:\\ccwork',
  'I:\\TempCache',
  'C:\\Users\\Administrator',
  'D:\\Program Files\\Rhino 8',
  'py41',
  'py51',
  'FrontFrame',
  'staging',
  'example\.invalid',
  'M2Probe',
  'RunnerProbe',
  'DemoProbe'
)
$found = @()
Get-ChildItem $repo -Recurse -File |
  Where-Object {
    ($_.FullName -notmatch '\\(bin|obj|build|\.git|__pycache__)\\') -and
    ($_.Name -ne 'scan-sensitive.ps1') -and
    ($_.Extension -notin '.png','.jpg','.3dm','.stl','.ghx')
  } |
  ForEach-Object {
    $file = $_
    $text = Get-Content $file.FullName -Raw -ErrorAction SilentlyContinue
    foreach ($p in $patterns) {
      if ($text -match $p) { $found += "$($file.FullName): $p" }
    }
  }
if ($found.Count) {
  $found | ForEach-Object { Write-Host "SENSITIVE: $_" }
  exit 1
}
Write-Host "No sensitive patterns found."
exit 0