# Open, patch, save a copy

```python
from ghbridge_client import BridgeClient

with BridgeClient(r"%LOCALAPPDATA%\GHBridge\queue") as b:
    b.wait_ready()
    b.open_document("tests/fixtures/minimal.ghx")
    b.patch([
        {"op": "add_component", "type": "NumberSlider", "nickname": "s"},
        {"op": "add_port", "component": "s", "side": "output", "name": "value", "access": "item"},
    ])
    b.solve()
    b.save_copy(r"%TEMP%\ghbridge-copy.ghx")
```

`save_document` refuses exact paths listed in `GHBRIDGE_PROTECTED_PATHS`; it does
not sandbox arbitrary filesystem access.