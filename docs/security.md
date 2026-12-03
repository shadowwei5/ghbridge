# Security and trust model

GHBridge is a local automation tool for a trusted user and a trusted Grasshopper
document. It is not a sandbox and must not be exposed as a network service.

## Boundaries

- The queue directory is a local capability. Restrict it to the current OS user.
- A `.ghx` can contain Python/C# scripts; opening it can execute code in Rhino.
- `set_code` intentionally injects source into a Python3 component. Use it only
  on documents you control.
- `save_document` is guarded by `GHBRIDGE_PROTECTED_PATHS`, an exact-path list
  supplied by the caller. The guard is not a substitute for filesystem ACLs.
- `bake` and `export_port` write into the active Rhino document or a caller-chosen
  output directory. Treat snapshots, logs and exported geometry as sensitive.

## Deployment

- Do not put the queue on a network share.
- Do not run the bridge under an administrator account unless Rhino requires it.
- Keep `GHBRIDGE_PROTECTED_PATHS` set for production models.
- Use a separate Windows user/profile for automation if isolation is required.

## Reporting

Report vulnerabilities privately to the maintainers. Do not include customer
models, scans or personal data in a public issue.