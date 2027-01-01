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
code 130, before the server can set its code (`docs/configuration.md`, Exit codes). A JVM that runs out of memory (e.g.,
its heap) ends the process with `3` in the same way (`-XX:+ExitOnOutOfMemoryError` in
`IgniteConfigurationFactory.CreateDefault`).

This records an existing decision (existing-system map, D12); accepting it makes it binding.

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
* Bad, because the stop timeouts must be ordered: graceful < shutdown < termination grace period (validated, and refused
  by the chart); outside Kubernetes, the operator has to raise the container runtime's own limit (Usage in
  `docs/configuration.md`)
* Bad, because stopping all pods at once needs a deactivation first (`docs/kubernetes.md`), or nodes wait for each other
* Bad, because Ignite admits only nodes with the cluster's shutdown policy, thick clients (client nodes) included, and
  Ignite.NET has no property for it: they need a Spring file (Thick clients in `docs/client.md`)

### Confirmation

Integration tests `GracefulStop_ExitsWithZero`, `InvalidSettings_ExitWithOne`,
`LastServerNode_DeactivatesTheCluster_AndStopsAtOnce`; `IgniteServerHostedServiceTests` (among them
`SslFilesThatCannotBeWatched_StopTheServerWithExitCodeOne`, `StopThatThrows_HasExitCodeTwo` and
`StopWhileTheNodeStarts_WaitsNoLongerThanTheGracefulStopTimeout`);
`IgniteServerLifecycleTests.Restart_StartsTheNodeAgain_AndStopEndsTheRun` (a node with peers does not deactivate the
cluster).

## More Information

Fixed within this decision (Tier 3), in 2.19.0 on 2026-12-21 and the dates below, authorized by the maintainer before
acceptance:

* An exception while the `SslFileRestarter` is created (e.g., a key store in a missing directory) ends the server with
  `1`, no longer with `0`.
* A stop of the node that throws ends with `2`, and is no longer logged as a failed start; after a failed certificate
  restart the exit code stays `1`.
* A stop during a long start (e.g., a WAL recovery) ends after `GRACEFUL_STOP_TIMEOUT_IN_SECONDS`, as documented, no
  longer after `SHUTDOWN_TIMEOUT_IN_SECONDS`: the host had also waited for `IgniteServerRunner.Run`, which returns its
  task only once the node has started (`IgniteServerHostedService.RunAsync`, 2027-01-01).

Docker's own stop limit (Stopping in `docs/configuration.md`) is shorter than `GRACEFUL_STOP_TIMEOUT_IN_SECONDS` by
default: Docker 29.9 killed a node that was waiting for copies of its partitions (exit code 137).

The exit codes `1`, `3` and `130` count on something that starts the container again, which Kubernetes does and Docker,
by default, does not. Since 2026-12-30, the quick start in `README.md` and the Compose example in
`docs/configuration.md` set `unless-stopped` (Tier 4, authorized by the maintainer before acceptance), which also
repeats a start that fails on a wrong setting.

A server with the default settings refuses a thick client until its `IgniteConfiguration` sets
`AuthenticationEnabled = true`, and then for its shutdown policy, Ignite's default `IMMEDIATE` (Ignite 2.18.0,
2026-12-24).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D12)
- `src/AspNetCore.IgniteServer/ServerExit.cs`
- `src/AspNetCore.IgniteServer/ClusterActivator.cs`
- `src/AspNetCore.IgniteServer/config/spring-config.xml`
- `docs/configuration.md` (Usage; Exit codes)
- ADR-0015
