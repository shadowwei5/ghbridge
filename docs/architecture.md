# Architecture

## Components

- **GHBridge.gha**: a Grasshopper assembly with `BridgeHost` (static host) and
  `BridgePriority` (assembly load hook). It owns one `GH_Document`.
- **Queue**: local filesystem directories; no socket, no HTTP server.
- **Client**: any process that can read/write files; Python client is included.
- **Rhino**: hosts the `.gha` and owns the `RhinoDoc` used by `bake`/STL export.

## Execution model

`BridgePriority.PriorityLoad()` starts the host only when `GHBRIDGE_QUEUE` is set
and the current process is interactive `Rhino.exe`. Rhino.Compute/Hops hosts can
also load `.gha` assemblies and inherit the environment; they must not claim the
same queue. A `System.Windows.Forms.Timer` (250 ms) polls `queue/in` on the
Grasshopper UI thread. Commands are dispatched on that thread, which is why Rhino/GH API calls
are safe; long commands block the UI and must be time-limited by the client.

`patch` and `solve` snapshot the current `GH_Document` before dispatch. Errors
restore the snapshot. `save_document` writes to a caller path; a configurable
protected-path list blocks exact-path writes.

## What is intentionally absent

- No embedded LLM or prompt logic.
- No business geometry scripts, model files, GUID lists or production paths.
- No automatic Yak push or external telemetry.

## Extension seam

Business integrations should live outside this repository and supply component
nicknames, port names and geometry-specific validation as data. The bridge core
must remain domain-neutral.