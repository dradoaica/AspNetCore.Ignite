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

This record documents a decision the code already embodies (existing-system map, D18); accepting it
makes it binding.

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
* Neutral, because the log does not show unhealthy probes, nor an exception inside a health check, which only answers
  503 then: ASP.NET Core would log each as an error (More Information)

### Confirmation

`LoggerAdapterTests`; `ServerLogTests` with `tests/AspNetCore.Ignite.IntegrationTests/ServerLog.cs`.

## More Information

Fixed within this decision (Tier 3): each unhealthy probe was logged as an error, 17 in two minutes, so an alert on
errors, the level at which the server logs lost data, fired at every rollout. A `MinimumLevel.Override` of `Fatal` for
`Microsoft.Extensions.Diagnostics.HealthChecks` in `src/AspNetCore.IgniteServer/serilog.config.json` keeps these lines
out; the probes and `ignite_node_ready` report the state. Implemented in 2.19.0 on 2026-12-24, authorized by the
maintainer before acceptance, which remains the maintainer's (the decision-record gate binds from `main` onward).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D18)
- `src/AspNetCore.IgniteServer/Utils/SerilogIgniteLogger.cs`
- `src/AspNetCore.IgniteServer/serilog.config.json`
- `docs/configuration.md` (Logging)
