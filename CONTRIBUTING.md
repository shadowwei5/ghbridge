# Contributing

Pre-alpha. Keep changes small and reproducible.

1. Open an issue with the Rhino version, .NET version, queue path and a minimal
   synthetic `.ghx` reproduction. Do not attach production models, customer data
   or scanner captures.
2. For bridge changes, run:
   - `dotnet build src/GHBridge/GhBridge.csproj -c Release` with your Rhino paths.
   - `python -m pytest` for the client/protocol tests.
   - the synthetic Rhino smoke in `tests/integration/`.
3. A PR must not add absolute local paths, production GUIDs, business geometry
   defaults or generated binaries. Run `scripts/scan-sensitive.ps1`.
4. Apache-2.0: by contributing you agree your contribution is licensed under
   the repository license. Do not copy code from a project with incompatible terms.

The maintainers may request a design note before accepting protocol or
compatibility changes.