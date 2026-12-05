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
* Bad, because `ACTIVATION_MIN_SERVER_NODES` must match the replicas, and pods must start in parallel (`docs/kubernetes.md`)
* Bad, because a persistent node that never returns while it held the only copy of some partitions has to be removed
  from the baseline by hand: auto-adjust does not change the baseline while partitions are lost
  (`LostPartitionsListener`, `docs/kubernetes.md`)
* Bad, because a node away longer than the timeout leaves the baseline, so `ignite_cluster_baseline_nodes` equals
  `ignite_cluster_server_nodes` again: an alert on their difference must fire before the timeout. The
  `IgniteBaselineNodeOffline` example of `docs/kubernetes.md` (Alerts) waits 10 minutes, twice the 300 s default, so
  it fires only while lost partitions hold the baseline back, when `IgnitePartitionsLost` fires anyway; and a node
  gone for good is then reported by no example rule
* Neutral, because the cluster counts as persistent when any data region is (`IgniteConfigurationFactory.IsPersistent`),
  also one that only a `-ConfigFile` makes persistent

### Confirmation

`IgniteServerLifecycleTests`; `IgniteConfigurationFactoryTests.Persistent_WhenAnyDataRegionIsPersistent`; integration
tests `PersistentCluster_IsActivatedOnceTheMinimumServerNodesJoined` and the last-node rotation tests.

## More Information

Until the repository review of 2026-12-05, "persistent" meant the default data region only: a cluster whose
`-ConfigFile` kept the default region in memory and made another one persistent (with `ENABLE_AUTHENTICATION=false`) was
activated without waiting for `ACTIVATION_MIN_SERVER_NODES`, and its baseline followed the topology after 30 s instead
of 300 s. A bug fix (Tier 3) within this decision. Implemented in 2.19.0, before this record reached `main`: the
maintainer authorized implementation before acceptance on 2026-12-05, as the decision-record gate binds from the move to
`main` onward. Acceptance remains the maintainer's.

`docs/upgrading.md` (Settings and behavior) lists that change: after the upgrade, such a cluster stays inactive until
`ACTIVATION_MIN_SERVER_NODES` server nodes have joined, and its baseline waits 300 s, so its operators set
`ACTIVATION_MIN_SERVER_NODES` to the cluster's size; the second pass of the repository review of 2026-12-05 found it
missing.

Open: in `docs/kubernetes.md` (Alerts), make `IgniteBaselineNodeOffline` wait less than the baseline timeout (e.g.,
`for: 4m` with the 300 s default, longer than a pod's restart), and add a rule on the cluster's size, e.g.,
`max by (namespace) (ignite_cluster_server_nodes)` below the expected replicas for 15 minutes (or the StatefulSet's
ready replicas from kube-state-metrics), so that a node gone for good is reported after it has left the baseline. Found
by the third pass of the repository review of 2026-12-05.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D13)
- `src/AspNetCore.IgniteServer/ClusterActivator.cs`
- `src/AspNetCore.IgniteServer/IgniteServerRunner.cs`
- `docs/configuration.md` (Persistent Mode)
- `docs/architecture.md` (Cluster maintenance on the node)
- ADR-0009
