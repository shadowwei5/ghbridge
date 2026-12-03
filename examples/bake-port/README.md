# Bake a component output

Use a synthetic fixture you control. The bridge bakes all bake-aware outputs of
the loaded document; use a separate Rhino document for acceptance work.

```python
from ghbridge_client import BridgeClient

with BridgeClient(r"%LOCALAPPDATA%\GHBridge\queue") as b:
    b.wait_ready()
    b.open_document("tests/fixtures/minimal.ghx")
    b.solve()
    print(b.bake(mode="acceptance", layer="GH_BRIDGE_BAKE", clear=True, seq=1))
```

`production` mode appends and adds provenance tags instead of clearing the layer.
Pick the mode explicitly in automation.