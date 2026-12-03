# Changelog

## 0.1.0 — unreleased

- Initial clean-room repository skeleton.
- Core bridge: queue, idempotency, document inspect, patch, solve, bake, save,
  snapshots and rollback.
- Generic `export_port` (business port mapping is private).
- Explicit `GHBRIDGE_QUEUE` / `GHBRIDGE_PROTECTED_PATHS` configuration.
- `set_code` operation (port rebuild is opt-in).
- Python client with stale-ready handshake protection.
- Apache-2.0 notices, protocol schema, synthetic example and CI skeleton.

Not yet released to Yak or GitHub. Alpha requires `set_code`, cold-start and a
true 300-second timeout test to pass.