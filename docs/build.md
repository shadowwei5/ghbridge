# Build and package

## Prerequisites

- Rhino 8.9 installed and licensed
- .NET 7 SDK
- Yak.exe (ships with Rhino)

## Build

```powershell
./scripts/build-gha.ps1 `
  -RhinoSystemDir "C:\Program Files\Rhino 8\System" `
  -RhinoGrasshopperDir "C:\Program Files\Rhino 8\Plug-ins\Grasshopper"
```

The `.csproj` does not contain a machine-specific Rhino path. If `RhinoSystemDir`
is omitted, it defaults to `%ProgramFiles%\Rhino 8\System`; override it for a
different installation.

## Package

```powershell
./scripts/pack-yak.ps1 -Version 0.1.0
```

The package directory must contain `net7.0/GhBridge.gha` plus `manifest.yml`.
`Private=false` on every Rhino reference means no RhinoCommon/Grasshopper DLLs
should be copied into the output. Verify the package contains only the plugin,
manifest and any explicitly allowed assets.

## Test

```powershell
python -m pytest clients/python
```

The `.gha` integration smoke requires a self-hosted Windows runner with Rhino 8.9.
Do not use a hosted runner that lacks Rhino for the build/integration jobs.