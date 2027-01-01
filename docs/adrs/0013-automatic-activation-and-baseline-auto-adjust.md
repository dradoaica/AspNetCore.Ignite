---
id: ADR-0013
status: Proposed
date: 2026-11-30
decides: "cluster activation and baseline topology management"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0009 ]
supersedes: [ ]
superseded-by: ""
---

# Activate the cluster automatically and let the baseline follow the topology

## Context and Problem Statement

A persistent Ignite 2 cluster starts inactive and records its baseline at first activation. The server activates the
cluster itself once `ACTIVATION_MIN_SERVER_NODES` server nodes have joined (at once in memory, or after its last node
restarted), then turns on baseline auto-adjust after `BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS`: 300 s with persistence
(any persistent data region), 30 s without (`ClusterActivator.ActivateAsync`, `ClusterActivator.WaitForServerNodes`,
`IgniteServerSettings.GetBaselineAutoAdjustTimeout`).

This records an existing decision (existing-system map, D13); accepting it makes it binding.

## Considered Options

* Automatic activation and baseline auto-adjust by the server
* Manual activation and baseline changes with the control utility

## Decision Outcome

Chosen option: "Automatic activation and baseline auto-adjust by the server", because a Kubernetes
deployment then needs no operator step to start, scale out or replace nodes.

### Consequences

* Good, because clusters start and scale without manual steps
* Good, because a node that restarts within 5 minutes keeps its place and data
* Bad, because `ACTIVATION_MIN_SERVER_NODES` must match the replicas, and pods must start in parallel
  (`docs/kubernetes.md`)
* Bad, because a persistent node that never returns while it held the only copy of some partitions has to be removed
  from the baseline by hand: auto-adjust does not change the baseline while partitions are lost, and Ignite refuses a
  change by hand while auto-adjust is on (A persistent node that never returns in `docs/kubernetes.md`)
* Bad, because a node away longer than the timeout leaves the baseline, so `ignite_cluster_baseline_nodes` equals
  `ignite_cluster_server_nodes` again: an alert on their difference must fire before the timeout (in memory, 30 s, it
  cannot), and a node gone for good needs a rule on the cluster's size (Alerts in `docs/kubernetes.md`)
* Bad, because `ACTIVATION_MIN_SERVER_NODES` binds only the server: while a new cluster waits, a client that logs in can
  activate it with the nodes that are there, and those become its baseline (seen on Ignite 2.18.0, 2026-12-30). With
  authentication, it needs the default password, which is still valid then (Authentication in `docs/configuration.md`)
* Neutral, because an operator can still deactivate and activate a cluster by hand, but Ignite is not prepared for it:
  the nodes that kept running no longer slow down writers that are faster than the disk, and a heavy load can halt them
  (exit code `130`) until they are restarted (Usage in `docs/configuration.md`). The server's own stop of a cluster does
  not lead there: its last node deactivates the cluster only to stop, and a new node activates it
* Bad, because a node that starts (a new pod, a crash, renewed SSL files) also activates a cluster that an operator has
  deactivated while the other nodes keep running: it cannot tell this from a cluster that was stopped. Seen on three
  nodes of Ignite 2.18.0 (2027-01-01): 2 s after one of them was restarted, the cluster was active again. So stop all
  nodes right after the deactivation (Stopping in `docs/configuration.md`)

### Confirmation

`IgniteServerLifecycleTests`; `IgniteConfigurationFactoryTests.Persistent_WhenAnyDataRegionIsPersistent`; integration
tests `PersistentCluster_IsActivatedOnceTheMinimumServerNodesJoined` and the last-node rotation tests.

## More Information

Fixed within this decision, in 2.19.0, authorized by the maintainer before acceptance:

* A cluster also counts as persistent when only a `-ConfigFile` makes a region persistent: it was activated without
  waiting for `ACTIVATION_MIN_SERVER_NODES`, with a baseline timeout of 30 s (Tier 3, 2026-12-05; Settings and behavior
  in `docs/upgrading.md`).
* `docs/kubernetes.md` (Tier 4): the `IgniteBaselineNodeOffline` example fires before the baseline changes, and the
  commands for a node that never returns were corrected and checked on a two-node cluster.
* `docs/configuration.md` and `docs/kubernetes.md` (Tier 4, 2027-01-01) say that a node that starts ends a deactivation
  by hand. A setting that keeps a cluster inactive was not added: it would be one more setting for a rare case, and
  forgetting it after the maintenance would leave a cluster down.

Why a cluster activated again by hand needs its nodes restarted: Ignite's `CheckpointTimeoutLock` keeps the
`Checkpointer` of the first activation, so the limit on dirty pages no longer triggers a checkpoint. On Ignite 2.18.0
(2026-12-24), a node whose cluster was deactivated and activated during its rebalance halted 5 times out of 5 ("no pages
to replace"), and an ordinary join with the same data 0 times out of 6. The code is the same in Ignite's `ignite-2.19`
and `master` branches.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D13)
- `src/AspNetCore.IgniteServer/ClusterActivator.cs`
- `src/AspNetCore.IgniteServer/IgniteServerRunner.cs`
- `docs/configuration.md` (Usage; Authentication; Persistent Mode)
- `docs/kubernetes.md` (A persistent node that never returns; Alerts)
- Apache Ignite, `CheckpointTimeoutLock.java` and `CheckpointManager.java` (branches `ignite-2.18`, `ignite-2.19`,
  `master`)
- `docs/architecture.md` (Cluster maintenance on the node)
- ADR-0009
