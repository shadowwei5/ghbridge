# Security

GHBridge has no network listener. Its attack surface is the local queue directory
and the Grasshopper document it is told to open.

- Run Rhino under a normal user account.
- Restrict the queue directory to the current user (`%LOCALAPPDATA%\GHBridge\queue`
  is the documented default).
- Only open trusted `.ghx` files; a document may contain scripts that execute in
  the Rhino process.
- Use `GHBRIDGE_PROTECTED_PATHS` (semicolon-separated) to block `save_document`
  writes to production files. This is a guard, not a sandbox.
- Do not expose the queue directory through a network share.
- Treat snapshots, logs and exported geometry as potentially sensitive.

Report a vulnerability privately to the maintainers listed in `NOTICE`; do not
open a public issue with an exploit or a production model.