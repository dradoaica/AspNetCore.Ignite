---
id: ADR-0017
status: Proposed
date: 2026-11-30
decides: "readiness semantics of a server node"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0016 ]
supersedes: [ ]
superseded-by: ""
---

# Report a started node ready only once it holds its data

## Context and Problem Statement

A rolling restart moves on when the restarted pod is ready. If readiness meant only "the cluster is
active", the next node could stop while the previous one still receives its partitions. With `READY_WHEN_REBALANCED`
(default), a node is ready once it is in the baseline and has not rebalanced for 10 seconds, or after
`REBALANCE_READINESS_MAX_WAIT_IN_SECONDS` (600) at most; later rebalances do not make it unready
(`src/AspNetCore.IgniteServer/Listeners/RebalanceTracker.cs:22`, `:115-140`, `src/AspNetCore.IgniteServer/IgniteServerRunner.cs:183-202`).

This record documents a decision the code already embodies (existing-system map, D17); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* Ready after the catch-up, capped by a maximum wait
* Ready as soon as the cluster is active

## Decision Outcome

Chosen option: "Ready after the catch-up, capped by a maximum wait", because a rolling restart then
keeps every partition's copies, and the cap keeps a node from being unready forever.

### Consequences

* Good, because rolling restarts and drains wait for data, not only for processes
* Bad, because rollouts are slower; `helm upgrade --wait` needs a long timeout (`docs/kubernetes.md`)
* Bad, because the catch-up is advanced by readiness reads, so it depends on probes or the `node_ready` gauge being read

### Confirmation

`RebalanceTrackerTests`; integration test `JoiningNode_RebalancesBeforeItIsReady`.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D17)
- `src/AspNetCore.IgniteServer/Listeners/RebalanceTracker.cs`
- `docs/architecture.md` (Node lifecycle)
- ADR-0016
