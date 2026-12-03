# Minimal round trip

1. Start Rhino/Grasshopper with `GHBRIDGE_QUEUE` set to a writable directory.
2. Run:

```powershell
python clients/python/ghbridge_client.py "$env:GHBRIDGE_QUEUE" ping
```

3. To exercise a real document, open `minimal.ghx` (a synthetic single Python 3
   component containing only `a = "Hello Python 3 in Grasshopper!"`), then:

```python
from ghbridge_client import BridgeClient
import os

with BridgeClient(os.environ["GHBRIDGE_QUEUE"]) as b:
    b.wait_ready()
    b.open_document("examples/minimal-roundtrip/minimal.ghx")
    print(b.inspect())
    b.solve()
```

The fixture is synthetic and contains no customer geometry, paths or GUIDs.