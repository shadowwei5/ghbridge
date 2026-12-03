# ADR 0002: single repository, private domain integrations

Status: accepted (2026-12-03).

Context: the protocol, Python client, examples and tests change together. Domain
geometry scripts and production models must not be published.

Decision: keep a single public repository for the core, client, schema, examples,
tests and docs. Keep domain geometry scripts, production GHX/3DM/STL,
scanner/person data and local configuration in a private repository.

Consequences: protocol changes can update bridge and client in one PR; public
examples use synthetic fixtures only; domain adapters supply component/port names
as data, not defaults in the core.