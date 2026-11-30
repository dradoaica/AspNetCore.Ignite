---
id: ADR-0011
status: Proposed
date: 2026-11-30
decides: "how renewed SSL key stores, trust stores and client certificates take effect"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0012 ]
supersedes: [ ]
superseded-by: ""
---

# Rotate certificates by watching the SSL files and restarting the node gracefully

## Context and Problem Statement

Ignite reads its SSL stores at start. With SSL on, the server polls the store and client-certificate
files (polling sees Kubernetes Secret updates), waits 10 seconds without changes plus a random delay of up to
`SSL_RESTART_MAX_JITTER_IN_SECONDS`, and restarts the node gracefully; if the stop times out, it exits with `1` so the
container restarts (`src/AspNetCore.IgniteServer/SslFileRestarter.cs:99-131`, `src/AspNetCore.IgniteServer/Utils/FileChangeWatcher.cs:46-77`). `RESTART_ON_SSL_FILE_CHANGE`
turns it off.

This record documents a decision the code already embodies (existing-system map, D11); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* Poll the files and restart the node gracefully in the process, with jitter
* Leave restarts to Kubernetes (e.g., a reloader) (`docs/configuration.md:277-281`)
* Reload SSL contexts without a restart (unverified – please confirm Ignite 2 support)

## Decision Outcome

Chosen option: "Poll the files and restart the node gracefully in the process", because renewed
certificates (e.g., from cert-manager) then take effect without external tooling, and the jitter spreads the restarts
of nodes renewed together.

### Consequences

* Good, because no extra component for rotation
* Good, because the last server node deactivates and reactivates its cluster around the restart, so it does not wait for itself
* Bad, because the jitter does not guarantee that restarts never overlap; in-memory clusters can lose data, so the docs recommend Kubernetes-driven rolling restarts there
* Bad, because a restart is an outage of that node

### Confirmation

`SslFileRestarterTests`, `FileChangeWatcherTests` (including Kubernetes symlink swaps); the
integration tests of `SslScenarioTests`.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D11)
- `src/AspNetCore.IgniteServer/SslFileRestarter.cs`
- `src/AspNetCore.IgniteServer/Utils/FileChangeWatcher.cs`
- `docs/configuration.md` (Certificate rotation)
- ADR-0012
