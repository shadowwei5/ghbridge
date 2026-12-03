# GHBridge

> A local, file-queue bridge for **editing a live Grasshopper document** from an external process.
> Pre-alpha source skeleton. Not published yet.

GHBridge lets an external program add/remove components, add/remove input and output
ports, wire and unwire parameters, set sliders/text, solve, bake, save a copy, and
roll back a failed operation. It is intentionally **not** a natural-language model
and **not** tied to one AI client or MCP server.

## What this is (and is not)

- **Document-level bridge**: operations target a real `GH_Document` through the
  Grasshopper/RhinoCommon SDK, not a screenshot or a mock graph.
- **Local and deterministic**: a small JSON file queue with `request_id` idempotency;
  no network port is opened by the bridge.
- **Recoverable**: patch/solve snapshots and explicit rollback.
- **Not a Rhino replacement**: users install and license Rhino separately.
- **Not a business geometry library**: domain scripts, real models and production
  configuration belong in a private integration repository.

### Relation to existing tools

This is a positioning comparison, not a capability audit of third parties:

| Tool | Public positioning | GHBridge difference |
|---|---|---|
| MCP4Rhino / mcp4rhino | MCP connection between AI assistants and Rhino for modeling/analysis | GHBridge is a protocol-level GH document editor; any client can use the file queue, with structural patch + snapshot + bake acceptance |
| RedRhino | Natural-language assistant that executes Rhino commands | GHBridge emits deterministic JSON operations and structured results, designed for diff/test/replay |

GHBridge is not affiliated with McNeel or the projects above.

## Architecture in 30 seconds

```
Agent / script
    │  request JSON
    ▼
<queue>/in/<request_id>.json
    │  timer on the Grasshopper UI thread
    ▼
GHBridge.gha ── GH_Document (objects / params / wires)
    │  solve / bake / save copy
    ▼
<queue>/out/<request_id>.json  +  snapshots/pre_<request_id>.ghx
```

The bridge is a `.gha` loaded by Grasshopper. It does not require a background
HTTP server; the queue directory is the only transport.

## Requirements

- Windows 10/11 x64
- Rhino 8.9 (tested baseline) and its licensed Grasshopper
- .NET 7 SDK for building from source
- A queue directory writable by the Rhino process

The bridge references RhinoCommon, Grasshopper and RhinoCode assemblies from the
installed Rhino. It does **not** redistribute Rhino binaries. Set
`RhinoSystemDir` / `RhinoGrasshopperDir` when building against a non-default
Rhino installation.

## Quick start (source build)

```powershell
dotnet build src/GHBridge/GhBridge.csproj -c Release `
  -p:RhinoSystemDir="C:\Program Files\Rhino 8\System" `
  -p:RhinoGrasshopperDir="C:\Program Files\Rhino 8\Plug-ins\Grasshopper"

# Create a local queue and point Rhino at it before starting Rhino/GH.
$env:GHBRIDGE_QUEUE = "$env:LOCALAPPDATA\GHBridge\queue"
# Optional: protect production files from save_document.
$env:GHBRIDGE_PROTECTED_PATHS = "D:\protected\model.ghx"

# Install the built .gha with your normal Yak workflow; see scripts/pack-yak.ps1.
```

The plugin auto-starts only when `GHBRIDGE_QUEUE` is set. No absolute queue path
is compiled into the plugin. The queue has `in/`, `out/`, `archive/` and
`snapshots/` subdirectories, created on first start.

Minimal Python client:

```python
from ghbridge_client import BridgeClient

with BridgeClient(r"%LOCALAPPDATA%\GHBridge\queue") as bridge:
    bridge.wait_ready()
    print(bridge.ping())
    bridge.patch([{"op": "add_component", "type": "NumberSlider", "nickname": "s"}])
    print(bridge.solve())
```

See [`clients/python/ghbridge_client.py`](clients/python/ghbridge_client.py) and
[`examples/minimal-roundtrip`](examples/minimal-roundtrip).

## Protocol

- [`docs/protocol.md`](docs/protocol.md) — queue lifecycle, commands, patch ops,
  snapshots, idempotency and error codes.
- [`schema/request.schema.json`](schema/request.schema.json) — machine-readable
  request envelope.
- [`schema/response.schema.json`](schema/response.schema.json) — response envelope.

## Safety

GHBridge executes operations against a live Grasshopper document. A `.ghx` may
contain scripts; **only open trusted documents**. The bridge intentionally has no
network listener. Protect production files with `GHBRIDGE_PROTECTED_PATHS` rather
than relying on a path compiled into the binary. See [`docs/security.md`](docs/security.md).

## Compatibility

Rhino/Grasshopper APIs used by this bridge include `Python3Component`,
`ScriptVariableParam`, `GH_Document` and `GH_DocumentIO`. These are version-sensitive;
the tested baseline is Rhino 8.9 / .NET 7. See [`docs/compatibility.md`](docs/compatibility.md).

## License

Apache-2.0. Copyright (c) 2026 程唯. See [`LICENSE`](LICENSE), [`NOTICE`](NOTICE) and
[`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md). Rhino and Grasshopper are McNeel products; GHBridge is not affiliated with McNeel.