# Export a named output port to STL

`export_port` is domain-neutral: the caller supplies the component nickname and
port name. There is no domain-specific component/port default in the core.

```python
from ghbridge_client import BridgeClient

with BridgeClient(r"%LOCALAPPDATA%\GHBridge\queue") as b:
    b.wait_ready()
    b.open_document("tests/fixtures/minimal.ghx")
    b.solve()
    print(b.export_port(r"%TEMP%\ghbridge-export", "Py", "a"))
```

The active Rhino document must be empty (`/notemplate`) because the host writes
each part to a temporary Rhino object for STL export. The command returns each
part's path, triangle/vertex count and `closed` flag.