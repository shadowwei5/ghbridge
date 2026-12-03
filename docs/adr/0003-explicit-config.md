# ADR 0003: explicit queue configuration

Status: accepted (2026-12-03).

Context: the original automation plugin contained an absolute queue path and started on load.
That is unsuitable for a public plugin and makes tests hard to isolate.

Decision: the plugin auto-starts only when `GHBRIDGE_QUEUE` is set. Protected
save paths come from `GHBRIDGE_PROTECTED_PATHS`. No project path is compiled in.

Consequences: users must set one environment variable before starting Rhino/GH;
test harnesses can use isolated queues; no accidental writes to a fixed development path.