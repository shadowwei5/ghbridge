# Compatibility

## Tested baseline

- Rhino 8.9 (Windows x64), .NET 7
- Grasshopper 8.9 / RhinoCode `Python3Component`
- Yak package flow

## Build dependency

The plugin references assemblies shipped with Rhino:

- `RhinoCommon.dll`
- `Grasshopper.dll`
- `GH_IO.dll`
- `RhinoCodePluginGH.gha`
- `RhinoCodePlatform.Rhino3D.dll`
- `Rhino.Runtime.Code.dll`

`Private=false` means the build must not copy these DLLs into the package. Set
`RhinoSystemDir` and `RhinoGrasshopperDir` for non-default installations. The
NuGet `RhinoCommon` package can compile geometry-only code, but it does not
provide the RhinoCode `Python3Component` types used here.

## Known compatibility risks

- `Python3Component`, `ScriptVariableParam` and `GH_Document` are version-sensitive.
- A future Rhino major/minor may change the RhinoCode assembly layout or parameter
  type conversion behavior.
- Do not claim support for a version that has not been run through the synthetic
  Rhino smoke.

## CI

A licensed, self-hosted Windows runner with Rhino 8.9 is required for `.gha` build
and integration jobs. Protocol/client tests can run on a normal hosted runner.