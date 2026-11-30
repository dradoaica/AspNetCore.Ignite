---
id: ADR-0018
status: Proposed
date: 2026-11-30
decides: "logging of the server"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ]
supersedes: [ ]
superseded-by: ""
---

# Log with Serilog to the console, as JSON lines in the image

## Context and Problem Statement

The server and the Ignite node (Java and .NET) log through Serilog, to the console only, as compact JSON
with rendered messages in the image (`Dockerfile:38-39`, `src/AspNetCore.IgniteServer/serilog.config.json`). Ignite's
messages are written verbatim, Info and above (`src/AspNetCore.IgniteServer/Utils/SerilogIgniteLogger.cs:13-57`); a file sink is opt-in
(`docs/configuration.md:225-228`).

This record documents a decision the code already embodies (existing-system map, D18); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* Serilog, console only, JSON in the image
* Ignite's own Java logging (e.g., log4j2) next to .NET logging (unverified – please confirm)
* Files by default

## Decision Outcome

Chosen option: "Serilog, console only, JSON in the image", because container platforms collect stdout,
one logger covers both runtimes, and JSON lines parse without patterns.

### Consequences

* Good, because one log stream per pod, structured
* Good, because Ignite's Debug and Trace stay off, as they make the Java side verbose
* Bad, because Ignite debug logging needs configuration changes
* Bad, because integration tests depend on log texts (guarded by `ServerLogTests`)

### Confirmation

`LoggerAdapterTests`; `ServerLogTests` with `tests/AspNetCore.Ignite.IntegrationTests/ServerLog.cs`.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D18)
- `src/AspNetCore.IgniteServer/Utils/SerilogIgniteLogger.cs`
- `src/AspNetCore.IgniteServer/serilog.config.json`
- `docs/configuration.md` (Logging)
