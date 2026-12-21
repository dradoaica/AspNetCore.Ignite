---
id: ADR-0012
status: Proposed
date: 2026-11-30
decides: "node stop semantics and process exit codes of the server"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0015 ]
supersedes: [ ]
superseded-by: ""
---

# Stop the node gracefully, let the last server node deactivate its cluster, and report exit codes 0, 1 and 2

## Context and Problem Statement

A node stopping in Kubernetes must not lose the only copy of its partitions. The Spring template sets Ignite's
`GRACEFUL` shutdown policy (`shutdownPolicy` in `src/AspNetCore.IgniteServer/config/spring-config.xml`), which waits
until other nodes hold copies, within `GRACEFUL_STOP_TIMEOUT_IN_SECONDS`. The cluster's last server node deactivates the
cluster first and stops at once (`ClusterActivator.DeactivateIfLastServerNode`). The JVM ignores signals (`-Xrs`), so
the .NET host handles SIGTERM (`IgniteConfigurationFactory.ReduceSignalUsageJvmOption`, the `SIGTERM` registration in
`src/AspNetCore.IgniteServer/Program.cs`). The process exits `0` after a graceful stop, `1` after a failure (a password
that cannot be applied included), `2` when the stop was not graceful (`src/AspNetCore.IgniteServer/ServerExit.cs`). On a
critical failure (e.g., a full data region), Ignite's own failure handler halts the JVM, and so the process, with exit
code 130, before the server can set its code (`docs/configuration.md`, Exit codes).

This record documents a decision the code already embodies (existing-system map, D12); accepting it
makes it binding.

## Considered Options

* GRACEFUL policy, last-node deactivation, host-handled signals, exit codes 0/1/2
* Ignite's `IMMEDIATE` shutdown policy (the other value of `org.apache.ignite.ShutdownPolicy` in ignite-core 2.18.0)
* The JVM's own signal handling and shutdown hook

## Decision Outcome

Chosen option: "GRACEFUL policy, last-node deactivation, host-handled signals, exit codes 0/1/2",
because rolling restarts then keep data available, a lone node does not wait forever, and the exit code tells the
orchestrator what happened.

### Consequences

* Good, because rolling restarts do not drop partitions with backups
* Good, because operators can tell a clean stop from a failure
* Bad, because the stop timeouts must be ordered: graceful < shutdown < termination grace period (validated, and refused by the chart)
* Bad, because stopping all pods at once needs a deactivation first (`docs/kubernetes.md`), or nodes wait for each other

### Confirmation

Integration tests `GracefulStop_ExitsWithZero`, `InvalidSettings_ExitWithOne`,
`LastServerNode_DeactivatesTheCluster_AndStopsAtOnce`; `IgniteServerHostedServiceTests` (among them
`SslFilesThatCannotBeWatched_StopTheServerWithExitCodeOne` and `StopThatThrows_HasExitCodeTwo`).

## More Information

Until the repository review of 2026-12-21, `IgniteServerHostedService.RunAsync` created the `SslFileRestarter` before
its `try`, so an exception there ended the server with `0`: with a key store in a missing directory (e.g., a secret that
is not mounted), an orchestrator that restarts only on failure (e.g., Docker's `on-failure`) left it down. It is now
created inside the `try`, whose handler sets `1`. A bug fix (Tier 3) within this decision. Implemented in 2.19.0,
authorized by the maintainer on 2026-12-21 before acceptance, which remains the maintainer's (the decision-record gate
binds from `main` onward).

Until the second pass of the repository review of 2026-12-21, a stop of the node that threw (shown with a fake node
only; Ignite's stop rarely throws) reached the host from `IgniteServerHostedService.StopAsync`, so the server logged
"The Ignite server failed to start" after it ran, and exited with `1`. `StopAsync` now logs the failed stop and sets
`2`, as for a stop that was not graceful; after a failed certificate restart the exit code stays `1`. A bug fix (Tier 3)
within this decision. Implemented in 2.19.0, authorized by the maintainer on 2026-12-21 before acceptance, which remains
the maintainer's (the decision-record gate binds from `main` onward).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D12)
- `src/AspNetCore.IgniteServer/ServerExit.cs`
- `src/AspNetCore.IgniteServer/ClusterActivator.cs`
- `src/AspNetCore.IgniteServer/config/spring-config.xml`
- `docs/configuration.md` (Exit codes)
- ADR-0015
