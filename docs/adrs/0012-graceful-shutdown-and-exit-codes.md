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
* Bad, because the stop timeouts must be ordered: graceful < shutdown < termination grace period (validated, and refused
  by the chart); outside Kubernetes, the operator has to raise the container runtime's own limit (Usage in
  `docs/configuration.md`)
* Bad, because stopping all pods at once needs a deactivation first (`docs/kubernetes.md`), or nodes wait for each other
* Bad, because Ignite admits only nodes with the cluster's shutdown policy, thick clients (client nodes) included, and
  Ignite.NET has no property for it: they need a Spring file, which the documentation does not say (open, see More
  Information)

### Confirmation

Integration tests `GracefulStop_ExitsWithZero`, `InvalidSettings_ExitWithOne`,
`LastServerNode_DeactivatesTheCluster_AndStopsAtOnce`; `IgniteServerHostedServiceTests` (among them
`SslFilesThatCannotBeWatched_StopTheServerWithExitCodeOne` and `StopThatThrows_HasExitCodeTwo`).

## More Information

Fixed within this decision (Tier 3):

* `IgniteServerHostedService.RunAsync` created the `SslFileRestarter` before its `try`, so an exception there ended the
  server with `0`: with a key store in a missing directory (e.g., a secret that is not mounted), an orchestrator that
  restarts only on failure (e.g., Docker's `on-failure`) left it down. It is now created inside the `try`, whose handler
  sets `1`.
* A stop of the node that threw (shown with a fake node only; Ignite's stop rarely throws) reached the host from
  `IgniteServerHostedService.StopAsync`, so the server logged "The Ignite server failed to start" after it ran, and
  exited with `1`. `StopAsync` now logs the failed stop and sets `2`, as for a stop that was not graceful; after a
  failed certificate restart the exit code stays `1`.

Both were implemented in 2.19.0, authorized by the maintainer on 2026-12-21 before acceptance, which remains the
maintainer's (the decision-record gate binds from `main` onward).

Documented in 2.19.0 (Tier 4), in `docs/configuration.md`:

* Exit code `3` (Exit codes): an `OutOfMemoryError` of the JVM, whose usual cure is a larger `DEFAULT_ON_HEAP_MEMORY`.
* Docker's own stop limit (Usage), as the docs named only the pod's `terminationGracePeriodSeconds`. By default, it is
  shorter than `GRACEFUL_STOP_TIMEOUT_IN_SECONDS`: Docker 29.9 killed a node that was waiting for copies of its
  partitions after 3 seconds (exit code 137). In a cluster on Docker, `--stop-timeout` (Compose: `stop_grace_period`)
  has to be above `SHUTDOWN_TIMEOUT_IN_SECONDS`.

Open (Tier 4, documentation): a thick client configured as `docs/client.md` and `docs/kubernetes.md` describe, which
name only the ports, cannot join. Shown on Ignite 2.18.0 (2026-12-24): a server with the default settings refuses it
until its `IgniteConfiguration` sets `AuthenticationEnabled = true`, and then for its shutdown policy, Ignite's default
`IMMEDIATE` ("Remote node has shutdoun policy different from local"). It joined and used caches with a `SpringConfigUrl`
that names a Spring file whose `IgniteConfiguration` sets `shutdownPolicy` to `GRACEFUL`. Both pages have to say so,
with that file as an example.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D12)
- `src/AspNetCore.IgniteServer/ServerExit.cs`
- `src/AspNetCore.IgniteServer/ClusterActivator.cs`
- `src/AspNetCore.IgniteServer/config/spring-config.xml`
- `docs/configuration.md` (Usage; Exit codes)
- ADR-0015
