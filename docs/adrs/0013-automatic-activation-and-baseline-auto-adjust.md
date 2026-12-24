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

This record documents a decision the code already embodies (existing-system map, D13); accepting it
makes it binding.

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
  change by hand while auto-adjust is on, so it has to be turned off first (A persistent node that never returns in
  `docs/kubernetes.md`)
* Bad, because a node away longer than the timeout leaves the baseline, so `ignite_cluster_baseline_nodes` equals
  `ignite_cluster_server_nodes` again: an alert on their difference must fire before the timeout, and a node gone for
  good needs a rule on the cluster's size (`IgniteBaselineNodeOffline` and `IgniteServerNodesMissing` in
  `docs/kubernetes.md`, Alerts). With the 30 s in-memory default, the first cannot fire, and only the rule on the
  cluster's size reports a missing node
* Neutral, because an operator can still deactivate and activate a cluster by hand, but Ignite is not prepared for it:
  the nodes that kept running no longer slow down writers that are faster than the disk, and a heavy load can halt them
  (exit code `130`) until they are restarted (Usage in `docs/configuration.md`). The server never does this itself: its
  last node deactivates the cluster only to stop, and a new node activates it

### Confirmation

`IgniteServerLifecycleTests`; `IgniteConfigurationFactoryTests.Persistent_WhenAnyDataRegionIsPersistent`; integration
tests `PersistentCluster_IsActivatedOnceTheMinimumServerNodesJoined` and the last-node rotation tests.

## More Information

Fixed within this decision:

* "Persistent" meant the default data region only: a cluster whose `-ConfigFile` kept the default region in memory and
  made another one persistent (with `ENABLE_AUTHENTICATION=false`) was activated without waiting for
  `ACTIVATION_MIN_SERVER_NODES`, and its baseline followed the topology after 30 s instead of 300 s (Tier 3).
  `docs/upgrading.md` (Settings and behavior) lists the change: after the upgrade, such a cluster stays inactive until
  `ACTIVATION_MIN_SERVER_NODES` server nodes have joined, and its baseline waits 300 s, so its operators set
  `ACTIVATION_MIN_SERVER_NODES` to the cluster's size.
* The `IgniteBaselineNodeOffline` example of `docs/kubernetes.md` waited 10 minutes, twice the 300 s default: it fired
  only while lost partitions held the baseline back, when `IgnitePartitionsLost` fires anyway, and no example rule
  reported a node gone for good. It now waits 4 minutes, and `IgniteServerNodesMissing` compares the server nodes with
  the replicas (Tier 4).
* For a persistent node that never returns, `docs/kubernetes.md` named only `--baseline remove`, which Ignite refuses,
  as every node start turns auto-adjust on (`ClusterActivator.ActivateAsync`). It now lists the commands that work,
  checked on a two-node cluster that had lost one node: auto-adjust off, `--baseline remove`,
  `--cache reset_lost_partitions`, auto-adjust on (Tier 4).
* No document said that a cluster activated again by hand needs its nodes restarted (Tier 4). Ignite's
  `CheckpointTimeoutLock` keeps the `Checkpointer` of the first activation, while an activation creates a new one, so
  the limit on dirty pages no longer triggers a checkpoint. On Ignite 2.18.0 (2026-12-24), a node with a region of
  768 MB whose cluster was deactivated and activated during its rebalance halted 5 times out of 5 ("no pages to
  replace"), while an ordinary join of an empty node with the same data was ready 6 times out of 6. The code is the same
  in Ignite's `ignite-2.19` and `master` branches. `docs/configuration.md` and `docs/kubernetes.md` now name the
  restart.

The first was implemented in 2.19.0, authorized by the maintainer on 2026-12-05 before acceptance, which remains the
maintainer's (the decision-record gate binds from `main` onward).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D13)
- `src/AspNetCore.IgniteServer/ClusterActivator.cs`
- `src/AspNetCore.IgniteServer/IgniteServerRunner.cs`
- `docs/configuration.md` (Usage; Persistent Mode)
- `docs/kubernetes.md` (A persistent node that never returns; Alerts)
- Apache Ignite, `CheckpointTimeoutLock.java` and `CheckpointManager.java` (branches `ignite-2.18`, `ignite-2.19`,
  `master`)
- `docs/architecture.md` (Cluster maintenance on the node)
- ADR-0009
