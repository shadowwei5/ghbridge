# GHBridge protocol (pre-alpha)

Protocol version: `0.1` (string, not the plugin version).

## Transport

The bridge has no network port. The client and the `.gha` exchange UTF-8 JSON files
in one directory:

```
<queue>/
  in/          request files; client writes atomically
  out/         response files; bridge writes atomically
  archive/     processed request files
  snapshots/  pre_<request_id>.ghx
  bridge.log
```

A request filename is `<request_id>.json`. The bridge also accepts a `request_id`
field inside the JSON and uses it for the response. Responses are cached in memory
by request ID, so retrying the same ID returns the same response.

## Ready handshake

On start the bridge writes `out/_starting.json` and removes any stale
`out/_started.json`. On the first queue tick it writes `out/_started.json` with
`status: ready`, `pid` and `session`. Auto-start is enabled only in interactive
`Rhino.exe` when `GHBRIDGE_QUEUE` is set; Rhino.Compute/Hops children must not
claim the same queue. Clients must not treat a pre-existing `_started.json` as
evidence of the current process; compare its `session` with the new
`_starting.json`, or use the client library's `wait_ready()`.

## Request envelope

```json
{
  "request_id": "uuid",
  "command": "patch",
  "args": {},
  "snapshot": true
}
```

`snapshot` is honored for `patch` and `solve`; default `true`. A failed command
restores the snapshot and sets `rolled_back: true`.

## Response envelope

```json
{
  "request_id": "uuid",
  "command": "patch",
  "status": "ok",
  "result": {},
  "elapsed_ms": 12
}
```

On error: `status: "error"`, `error: {code, message}`. A client timeout is a
client-side result, not a bridge response.

## Commands

| Command | Args | Result |
|---|---|---|
| `ping` / `status` | — | running, document_loaded, object_count, queue_dir, pid, session |
| `new_document` | — | snapshot of an empty GH_Document |
| `open_document` | `path` | object counts, components, params |
| `inspect_document` | — | snapshot (see below) |
| `patch` | `operations[]`, optional `snapshot` | per-op results + object_count |
| `solve` | optional `snapshot` | elapsed_ms, errors, warnings |
| `bake` | `layer`, `mode`, `clear`, `session`, `seq`, `path` | bakeable, new_ids, layer_objects, bbox |
| `export_port` | `out_dir`, `component`, `port` | per-part STL paths, tris/verts, closed, volumes, bbox |
| `save_document` | `path` | saved, path, object_count |
| `rollback` | `path` (optional; last snapshot) | restored, path, object_count |
| `stop` | — | stopped |

`bake` modes: `acceptance` (default; fixed layer, clear then bake) and
`production` (append; provenance tag `gh_bridge:<mode>:<session>:<seq>`).

`export_port` is deliberately generic: no component nickname or port name is
compiled into the bridge. The caller supplies both.

## Patch operations

| Op | Args | Notes |
|---|---|---|
| `add_component` | `type` (`Python3Component` or `NumberSlider`), `nickname`, optional `value` | returns instance_guid |
| `remove_component` | `component` | GUID or nickname |
| `add_port` | `component`, `side`, `name`, `nickname`, `access`, `optional` | Python3 only |
| `remove_port` | `component`, `side`, `name` | Python3 only |
| `connect` | `source{component,port}`, `target{component,port}` | ports can be GUIDs |
| `disconnect` | same as connect | removes one source |
| `rename` | `component`, `name`, `nickname` | — |
| `set_slider` | `component`, `value`, `min`, `max` | — |
| `set_text` | `component`, `text` | legacy; may rebuild ports |
| `set_code` | `component`, `code` (or `text`), `rebuild_ports` (default false) | source injection; keeps typed ports unless opt-in |
| `set_value` | `target`, `value` | persistent ScriptVariableParam |
| `sleep` | `ms` | diagnostic only |

## Snapshot and rollback

`patch`/`solve` save `snapshots/pre_<request_id>.ghx` before dispatch. On a bridge
error or exception the bridge restores it and reports `rolled_back`. The
document must be open; snapshots of a closed document fail with `SNAPSHOT_FAILED`.

## Error codes

`BAD_REQUEST`, `BAD_ARGS`, `UNSUPPORTED`, `UNSUPPORTED_OP`, `UNSUPPORTED_TYPE`,
`NO_DOCUMENT`, `NO_RHINO_DOC`, `OPEN_FAILED`, `SAVE_FAILED`,
`PROTECTED_PATH_BLOCKED`, `SNAPSHOT_FAILED`, `ROLLBACK_FAILED`, `NO_SNAPSHOT`,
`NOT_FOUND`, `CREATE_FAILED`, `DOC_NOT_EMPTY`, `STL_WRITE_FAILED`, `EXCEPTION`.

## Inspection shape

`inspect_document` returns `object_count`, `python3_count`, `component_count`,
`param_count`, `total_sources`, `python3_components[]`, `components[]`, `params[]`,
`errors[]`, `warnings[]`. Do not assume all Rhino object types are represented;
only GH objects are inspected.

## Security model

The bridge executes operations in the Rhino process and opens GHX files supplied
by the caller. It is a local trusted-user tool, not a sandbox. See
[`security.md`](security.md).