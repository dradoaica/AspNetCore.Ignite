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
with rendered messages in the image (`Dockerfile`, `src/AspNetCore.IgniteServer/serilog.config.json`). Ignite's
messages are written verbatim, Info and above (`SerilogIgniteLogger`); a file sink is opt-in
(Logging in `docs/configuration.md`).

This records an existing decision (existing-system map, D18); accepting it makes it binding.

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
* Good, because every node that joins, leaves or fails is logged with its addresses, also while a new cluster waits for
  its server nodes, when any host that reaches the ports can join (`DiscoveryEventListener`)
* Neutral, because the log does not show unhealthy probes, nor an exception inside a health check, which only answers
  503 then: ASP.NET Core would log each as an error (More Information)

### Confirmation

`LoggerAdapterTests`; `IgniteServerLifecycleTests.DiscoveryEvents_AreListenedToBeforeTheNodeStarts`; `ServerLogTests`
with `tests/AspNetCore.Ignite.IntegrationTests/ServerLog.cs`.

## More Information

Fixed within this decision (Tier 3), in 2.19.0 on 2026-12-24, authorized by the maintainer before acceptance: unhealthy
probes are not logged (a `MinimumLevel.Override` of `Fatal` for `Microsoft.Extensions.Diagnostics.HealthChecks` in
`src/AspNetCore.IgniteServer/serilog.config.json`). Each was an error, so an alert on errors, the level at which the
server logs lost data, fired at every rollout.

Fixed in the same way on 2027-01-01: the server listens to the discovery events from the start of the node
(`LocalEventListeners` in `IgniteServerRunner`), no longer only once its cluster is active, so joins before the
activation were missing. Checked on two nodes that waited for a third one.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D18)
- `src/AspNetCore.IgniteServer/Utils/SerilogIgniteLogger.cs`
- `src/AspNetCore.IgniteServer/serilog.config.json`
- `docs/configuration.md` (Logging)
