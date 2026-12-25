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
(default), a node is ready once it is in the baseline and has not rebalanced for 10 seconds (a pause between the
rebalances of two caches is still the catch-up), or `REBALANCE_READINESS_MAX_WAIT_IN_SECONDS` (600) after it runs at
most; later rebalances do not make it unready (`RebalanceTracker.CatchUpSettleTime`,
`RebalanceTracker.ObserveCatchingUp`, `IgniteServerRunner.CheckReady`).

This record documents a decision the code already embodies (existing-system map, D17); accepting it
makes it binding.

## Considered Options

* Ready after the catch-up, capped by a maximum wait
* Ready as soon as the cluster is active

## Decision Outcome

Chosen option: "Ready after the catch-up, capped by a maximum wait", because a rolling restart then
keeps every partition's copies, and the cap keeps a node from being unready forever.

### Consequences

* Good, because rolling restarts and drains wait for data, not only for processes
* Bad, because rollouts are slower; `helm upgrade --wait` needs a long timeout (`docs/kubernetes.md`)
* Bad, because every start is ready no sooner than 10 seconds after the node is first seen in the baseline, even with
  nothing to rebalance
* Bad, because the catch-up is advanced by readiness reads, so it depends on probes or the `node_ready` gauge being read
* Bad, because the server knows a rebalance only from Ignite's events: a cache with `eventsDisabled`, which only
  `SPRING_EXTRA_PROPERTIES_FILE` or a Java node can create, raises none and is not waited for (`READY_WHEN_REBALANCED`
  in `docs/configuration.md`)
* Neutral, because readiness does not read the cluster's state again once the node runs
  (`IgniteServerRunner.CheckReady`): a node stays ready when its cluster is deactivated later (e.g., with
  `control.sh --set-state INACTIVE`), which `ignite_cluster_active` and the `IgniteClusterInactive` alert of
  `docs/kubernetes.md` report

### Confirmation

`RebalanceTrackerTests` (among them `ARebalanceRightAfterAnother_IsStillTheCatchUp`,
`InTheBaseline_TheNodeIsReadyOnlyAfterTheSettleTime`,
`InTheBaseline_ContinualRebalances_DelayReadinessAtMostTheMaxWait`,
`ACacheDestroyedDuringItsRebalance_IsNotWaitedFor`,
`ARebalanceThatItsCacheCutOff_IsNotLoggedAsFinished`,
`ADestroyedCacheThatWasNotRebalancing_DoesNotDelayTheEndOfTheCatchUp` and
`Reset_KeepsAProbeThatOverlapsTheRestartUnready`);
`IgniteServerLifecycleTests.Restart_StartsTheNodeAgain_AndStopEndsTheRun` (a restarted node catches up again);
integration tests `JoiningNode_RebalancesBeforeItIsReady` and
`ACacheDestroyedDuringItsRebalance_DoesNotHoldTheJoiningNodeBack`.

## More Information

In 2.19.0, before this record reached `main`, the code was brought in line with it: a node in the baseline had
been reported ready whenever no cache was rebalancing at that moment, so a probe in the pause between two caches'
rebalances, or before the first one began, let a rolling restart move on. A bug fix (Tier 3) within this decision;
acceptance remains the maintainer's.

Also fixed within this decision (Tier 3): a probe that found the node running just before it restarted, and asked the
tracker just after `RebalanceTracker.Reset`, was told that the node held its data. Before a node runs, it now always
counts as catching up. Implemented in 2.19.0, authorized by the maintainer on 2026-12-23 before acceptance.

Also fixed within this decision (Tier 3): Ignite raises no `CacheRebalanceStopped` for a cache that is destroyed while a
node receives its partitions, so `RebalanceTracker` kept waiting for it (Ignite 2.18.0, 2026-12-24). A joining node
stayed unready for the 56 s observed after the destroy (by the code, up to `REBALANCE_READINESS_MAX_WAIT_IN_SECONDS`),
which holds up a rolling restart, and `ignite_node_rebalancing_caches` would have counted the cache until the node
restarted. The tracker now also listens to `CacheStopped` and forgets the cache; the node was then ready 10 s after the
destroy. Other destroyed caches do not count as rebalancing: an application that keeps destroying temporary ones would
otherwise hold a starting node back (`RebalanceTracker.OnDestroyed`). The end of such a rebalance is logged as "cut
off", not as "finished": the same event comes when the cluster is deactivated, and a node that had received only a part
of its data logged that the rebalance had finished. Implemented in 2.19.0, authorized by the maintainer on 2026-12-24
before acceptance.

Documented in 2.19.0 (Tier 4): caches with `eventsDisabled`. A joining node was ready after 10 s with 1,024 partitions
of one still to receive; the next node's graceful stop still waits for the copies.

Corrected in 2.19.0 (Tier 4, texts): `docs/configuration.md` (Management), the health check's answer
(`IgniteNodeHealthCheck`) and the description of `ignite_node_ready` said that a ready node's cluster is active. They
now say that it was activated.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D17)
- `src/AspNetCore.IgniteServer/Listeners/RebalanceTracker.cs`
- `docs/architecture.md` (Node lifecycle)
- ADR-0016
