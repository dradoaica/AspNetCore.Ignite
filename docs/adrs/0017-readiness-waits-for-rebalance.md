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

Fixed within this decision (Tier 3), in 2.19.0; acceptance remains the maintainer's (the decision-record gate binds from
`main` onward):

* A node in the baseline was reported ready whenever no cache was rebalancing at that moment, so a probe in the pause
  between two rebalances let a rolling restart move on.
* A probe just after `RebalanceTracker.Reset` was told that the node held its data. Before a node runs, it now always
  counts as catching up (authorized by the maintainer on 2026-12-23).
* Ignite raises no `CacheRebalanceStopped` for a cache that is destroyed while a node receives its partitions, so a
  joining node stayed unready, up to `REBALANCE_READINESS_MAX_WAIT_IN_SECONDS`. The tracker now also listens to
  `CacheStopped` (`RebalanceTracker.OnDestroyed`); other destroyed caches do not count, as an application that keeps
  destroying temporary ones would hold a starting node back. The end of such a rebalance is logged as "cut off", not as
  "finished" (authorized by the maintainer on 2026-12-24).

Caches with `eventsDisabled`: a joining node was ready after 10 s with 1,024 partitions of one still to receive; the
next node's graceful stop still waits for the copies.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D17)
- `src/AspNetCore.IgniteServer/Listeners/RebalanceTracker.cs`
- `docs/architecture.md` (Node lifecycle)
- ADR-0016
