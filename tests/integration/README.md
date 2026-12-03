# Integration gates (require Rhino)

These tests are **not** run by `pytest` on a normal CI runner. They require a
licensed Rhino 8.9 instance on Windows. Do not start Rhino while another user is
using the desktop unless the owner has approved the window.

## Gate 1: cold start

Use a fresh queue directory, set `GHBRIDGE_QUEUE`, start Rhino `/nosplash
/notemplate`, open Grasshopper, then:

```python
from ghbridge_client import BridgeClient
c = BridgeClient(queue, ready_timeout=60, request_timeout=20)
assert c.wait_ready()["session"] == c.ping()["result"]["session"]
```

Repeat 20 times. Reuse the same queue without deleting it; the previous
`_started.json` is the stale-marker case. Acceptance: first `wait_ready()` +
`ping()` succeeds each time; `bridge.log` shows only one new `bridge started` per
interactive Rhino launch (ignore unrelated Rhino.Compute/Hops processes).

## Gate 2: set_code

Build a synthetic Python3 component with inputs `a,b` and output `result`, set
values 2 and 3, then patch:

```json
{"op":"set_code","component":"<guid>","code":"result = a + b\n","rebuild_ports":false}
```

Acceptance: output names remain `["out","a","result"]` (or the pre-existing set),
solve has 0 errors, and `result` is `5`. With `rebuild_ports:true`, record the
port-rebuild behavior separately; it is opt-in.

## Gate 3: true 300-second timeout

Use a disposable queue and a disposable document. Send:

```json
{"op":"sleep","ms":305000}
```

with the client `request_timeout=302`. Acceptance: the client raises
`BridgeTimeout` at ~302 s; the bridge is still alive (or returns the late response);
no request is replayed with a new ID; the document can be reopened/recovered; no
orphan `in/*.json` remains after the bridge processes it. Do not run this gate
unless a human has explicitly allocated the 5-minute window.

## Reporting

Record: Rhino version/build, .NET runtime, queue path hash (not the raw path if
sharing), timestamps, `bridge.log` excerpt, client exception, and whether
`_started.json`/`_starting.json` sessions matched. Do not attach production GHX,
3DM, STL, scanner data or screenshots.