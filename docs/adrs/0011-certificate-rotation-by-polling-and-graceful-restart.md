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
container restarts (`SslFileRestarter.OnFilesChanged`, `FileChangeWatcher`). Since 2.19.0 a restart first waits, for at
most 10 minutes, while a node of the baseline is offline and other server nodes are online, or while this node is still
catching up after its start (`IgniteServerRunner.GetRestartBlocker`, `SslFileRestarter.MaxRestartDelay`); the cluster's
last server node does not wait. `RESTART_ON_SSL_FILE_CHANGE`
turns it off.

This record documents a decision the code already embodies (existing-system map, D11); accepting it
makes it binding.

## Considered Options

* Poll the files and restart the node gracefully in the process, with jitter
* Leave restarts to Kubernetes (e.g., a reloader) (Certificate rotation in `docs/configuration.md`)
* Reload SSL contexts without a restart (unverified – please confirm Ignite 2 support)

## Decision Outcome

Chosen option: "Poll the files and restart the node gracefully in the process", because renewed
certificates (e.g., from cert-manager) then take effect without external tooling, and the jitter, with the wait while
a restart is unsafe, spreads the restarts of nodes renewed together.

### Consequences

* Good, because no extra component for rotation
* Good, because the last server node deactivates and reactivates its cluster around the restart, so it does not wait for itself
* Good, because a node does not restart while another one of the baseline is away (e.g., restarting for the same
  renewal): the jitter alone made overlap the usual case, as three nodes whose files change at the same moment draw
  their delays from 0 to 60 s and all restart at least 20 s apart with a probability of only (1 − 40/60)³ ≈ 4%
* Bad, because overlap stays possible: a node that has returned may still be receiving its partitions, which this node
  cannot see. Its `GRACEFUL` stop then waits, and after `GRACEFUL_STOP_TIMEOUT_IN_SECONDS` (20 s) the server exits with
  `1` while its node holds the only copy of some partitions: a persistent cluster has them back once the pod restarts;
  an in-memory cluster loses them, so the docs recommend Kubernetes-driven rolling restarts there
* Bad, because rotation can be late by up to 10 minutes, and after that a node restarts even while it is unsafe (e.g.,
  a baseline node gone for good), with a warning
* Bad, because a restart is an outage of that node

### Confirmation

`SslFileRestarterTests` (among them `OfflineBaselineNode_DelaysTheRestart_AtMostTheMaxDelay`,
`BaselineNodesOnline_DoNotDelayTheRestart`, `LastServerNode_IsNotDelayed_ByTheOfflineBaselineNodes` and
`NodeCatchingUp_DelaysTheRestart`), `FileChangeWatcherTests` (including
Kubernetes symlink swaps); the integration tests of `SslScenarioTests`.

## More Information

The wait for a safe restart replaces reliance on the jitter alone (found by the repository review of 2026-12-05).
Options:

* Before `IgniteServerRunner.Restart`, `SslFileRestarter.OnFilesChanged` asks the watcher again, as
  `RestartOnceStarted` does, while a baseline node is offline or this node is still catching up (`RebalanceTracker`),
  for at most 10 minutes. No new setting; it covers a peer that has not returned yet, not one that is still receiving
  its partitions (chosen). A node that activates its cluster is not held back by the catch-up: it holds no data yet,
  and may need its renewed certificates to let the others join. The cluster's last server node is not held back by
  offline nodes: it deactivates the cluster and stops at once, and waiting would only delay its rotation (the second
  pass of the review found that the first version held it back, which
  `RotationOfTheLastServerNode_ActivatesTheClusterAgain_WithoutWaitingForTheMinimumServerNodes` caught;
  `LastServerNode_IsNotDelayed_ByTheOfflineBaselineNodes` now covers it in the unit tests)
* The same, also waiting while any server node rebalances, read from cluster-wide cache metrics (unverified – please
  confirm that Ignite.NET reports them without cache statistics enabled)
* A larger default `SSL_RESTART_MAX_JITTER_IN_SECONDS`: a changed default of the configuration contract, and overlap
  stays possible

Implemented in 2.19.0, before this record reached `main`: the maintainer authorized implementation before acceptance on
2026-12-05, as the decision-record gate binds from the move to `main` onward. Acceptance remains the maintainer's.

`docs/upgrading.md` (Settings and behavior) lists the wait, so that operators who rotate certificates know why a node
restarts late; the second pass of the repository review of 2026-12-05 found it missing.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D11)
- `src/AspNetCore.IgniteServer/SslFileRestarter.cs`
- `src/AspNetCore.IgniteServer/Utils/FileChangeWatcher.cs`
- `docs/configuration.md` (Certificate rotation)
- ADR-0012
