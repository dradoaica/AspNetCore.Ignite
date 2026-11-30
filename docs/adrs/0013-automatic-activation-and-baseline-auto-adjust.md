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

A persistent Ignite 2 cluster starts inactive and records its baseline at first activation. The server
activates the cluster itself once `ACTIVATION_MIN_SERVER_NODES` server nodes have joined (at once in memory, or after
its last node restarted), then turns on baseline auto-adjust after `BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS`: 300 s
with persistence, 30 s without (`src/AspNetCore.IgniteServer/ClusterActivator.cs:47-102`, `:200-223`, `src/AspNetCore.IgniteServer/IgniteServerSettings.cs:245-250`).

This record documents a decision the code already embodies (existing-system map, D13); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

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
* Bad, because a persistent node that never returns has to be removed from the baseline by hand

### Confirmation

`IgniteServerLifecycleTests`; integration tests
`PersistentCluster_IsActivatedOnceTheMinimumServerNodesJoined` and the last-node rotation tests.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D13)
- `src/AspNetCore.IgniteServer/ClusterActivator.cs`
- `docs/configuration.md` (Persistent Mode)
- `docs/architecture.md` (Cluster maintenance on the node)
- ADR-0009
