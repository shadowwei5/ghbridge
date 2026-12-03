# ADR 0001: Apache-2.0

Status: accepted (2026-12-03).

Context: GHBridge is a reusable infrastructure bridge that may receive corporate
contributions and be embedded in other tools. It references McNeel developer
assemblies under the MIT License but does not distribute Rhino binaries.

Decision: license the repository under Apache-2.0; keep a NOTICE and
THIRD_PARTY_NOTICES.md. Do not use McNeel names or logos as project branding.

Consequences: contributors get an express patent grant and a trademark boundary;
maintainers must preserve NOTICE and mark modified files where required.