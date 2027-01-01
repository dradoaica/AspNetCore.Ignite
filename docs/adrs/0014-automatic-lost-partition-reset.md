---
id: ADR-0014
status: Proposed
date: 2026-11-30
decides: "handling of lost partitions"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0013 ]
supersedes: [ ]
superseded-by: ""
---

# Reset lost partitions automatically from the oldest server node

## Context and Problem Statement

When nodes leave without backups of their partitions, Ignite marks those partitions lost and blocks them until reset.
With `AUTO_RESET_LOST_PARTITIONS` (default `true`), every node logs the losses that Ignite reports to it, and the oldest
server node resets the caches: a persistent cluster once a node that owns them returns, an in-memory cluster after
dropping the departed nodes from the baseline, so their data is gone (`LostPartitionsListener`, its `Reset` and
`DropDepartedBaselineNodes`). That node asks Ignite which partitions are lost, after its start, after each batch of
reported losses and whenever a node joins or leaves, so a reset that Ignite refuses is tried again.

This records an existing decision (existing-system map, D14); accepting it makes it binding.

## Considered Options

* Automatic reset by the oldest server node
* Manual reset with the control utility (`AUTO_RESET_LOST_PARTITIONS=false`)

## Decision Outcome

Chosen option: "Automatic reset by the oldest server node", because caches become usable again without
an operator, and data loss is logged and reported as a metric for alerting.

### Consequences

* Good, because caches recover without manual steps
* Good, because persistent data is waited for, not discarded, while the node that holds it is away
* Good, because partitions that were lost before the node listened to Ignite's events are reset too: those found while
  it activated the cluster (`IgniteServerRunner.RunOnce` registers the listener after that), and those from before it
  joined
* Neutral, because such a loss (found by the server, not reported by Ignite) is logged as a warning (with its reset, or
  the wait for it), not as an error like the losses that Ignite reports: alerting on it needs the metric
* Bad, because a node counts as returned by its consistent id, not by its data: with an empty disk (e.g., a pod whose
  volume was replaced), it has the partitions reset at once, without their data
* Bad, because the node that returns first may hold an older copy, whose values the reset then brings back; once the
  other owner is back too, the copies stay different, a read returns either, and Ignite does not report it. A reset by
  hand does the same, so the cause is Ignite's reset, not its automation (More Information)
* Neutral, because Ignite refuses the reset of all lost caches while one partition has no owner online, so the server
  then asks for them one by one: a cache does not wait for the nodes of another one
* Bad, because the partitions of a persistent node that never returns stay lost, even once it is removed from the
  baseline, until another node joins or leaves, or an operator resets them (`control.sh --cache reset_lost_partitions`,
  with the names of the cache groups)
* Bad, because in-memory clusters drop the lost data for good
* Bad, because a reset hides the loss from applications that only read; alerting must watch the metric
  (`docs/kubernetes.md`, Alerts), and the counter `ignite_node_reported_lost_partitions`, as an in-memory cluster shows
  the lost partitions for a second or two only
* Neutral, because the cluster counts as persistent when any data region is (`IgniteConfigurationFactory.IsPersistent`),
  so a region that only a `-ConfigFile` makes persistent has its lost partitions waited for, not dropped

### Confirmation

`LostPartitionsListenerTests` (among them `LossesWithoutAnEvent_AreResetOnceANodeThatOwnsThemReturns`);
`IgniteConfigurationFactoryTests.Persistent_WhenAnyDataRegionIsPersistent`; integration tests
`LostPartitions_AreReset_AndTheCacheIsUsableAgain`,
`LostPersistentPartitions_AreResetOnceTheirNodeReturns_WithTheirData` and
`PartitionsLostAtTheActivation_AreResetOnceTheirNodeReturns_WithTheirData`,
`NodesThatFailedOneAfterAnother_LeaveCopiesThatTheRepairMakesEqual` (older values, a cache that waits, and the repair);
`LostPartitionsListenerTests.ACacheThatWaitsForItsNode_DoesNotHoldUpTheOthers`;
`IgniteNodeMetricsTests.ReportedLosses_AreCounted_AndStayAfterTheReset`.

## More Information

Fixed within this decision (Tier 3), in 2.19.0, authorized by the maintainer before acceptance:

* The lost partitions of a region that only a `-ConfigFile` makes persistent are waited for, not discarded (2026-12-05).
* Partitions that were lost when a node activated the cluster are reset too. After a full stop with
  `ACTIVATION_MIN_SERVER_NODES` below the cluster's size, 507 of 1,000 entries had stayed unreadable in a two-node
  cluster without backups, also once every node was back (2026-12-24).
* The log says that what the disks of returned nodes no longer have is gone, and names `control.sh` when Ignite refuses
  a reset (2026-12-24).
* One cache no longer holds up the others (`LostPartitionsListener.ResetWhatHasAnOwner`): the log names only the caches
  that still wait (2026-12-29).
* `docs/configuration.md` (Control utility), `docs/kubernetes.md` and the log say that
  `control.sh --cache reset_lost_partitions` takes the name of the cache *group*: with the name of a cache, it resets
  nothing and exits with `0` (Tier 4, 2026-12-29).

**Older values after a reset** (2026-12-29, persistent three-node clusters of Ignite 2.18.0): with one backup, a node
was killed, all 1,000 entries were written again, a second node was killed, and the first one returned. 330 reads gave
the old value; with all nodes back, 180 to 200 still did, and `control.sh --cache idle_verify` reported 330 conflicting
partitions. A reset by hand ended the same way. Ignite's own repair (`control.sh --consistency repair`, strategy `LWW`)
brings the newest values back, for transactional caches and SQL tables too, once the node records consistency
violations, which the server now sets (`IgniteConfigurationFactory.ConsistencyViolation`). It is experimental and needs
every node back, so the server does not run it, but names it in the log of a reset (Old values after several nodes
failed in `docs/kubernetes.md`).

The repair also works when the last node to fail returns late (2026-12-31, the same cluster): it was away for 8 minutes,
longer than `BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS` (300 s), but Ignite kept it in the baseline ("auto-adjust is in
progress"), and the newest values came back. With a timeout of 5 s, 302 of the 1,000 entries were missing once the first
node had returned; the cause was not examined, but it is one more reason not to lower the default with persistence.

**A counter for the alert** (Tier 1, as it adds to the public contract; in 2.19.0 on 2026-12-29, authorized by the
maintainer before acceptance): in memory, the reset follows the loss after about a second, so
`ignite_cluster_lost_partitions` was above 0 for only 0.9 to 2.1 s in three runs, while Prometheus usually scrapes every
15 to 60 s. `LostPartitionsCounter` counts the losses that Ignite reports to the node, also during the activation, and
keeps its count when the node restarts in the process. It is exported from 0, as Prometheus sees no increase in a series
that starts with the loss, and every node counts every loss, so the alert takes the maximum (`IgnitePartitionsLost` in
`docs/kubernetes.md`, Alerts). The strongest argument against a second metric is that the log already has the loss; but
an alert on the log needs a log pipeline, which not every operator has. The name is the same in the OpenMetrics format,
which Prometheus asks for and which could add `_total` to a counter: prometheus-net exposes it as a gauge in both
formats (asserted in `LostPartitions_AreReset_AndTheCacheIsUsableAgain` since 2027-01-01).

`docs/configuration.md` (`AUTO_RESET_LOST_PARTITIONS`) no longer says that every loss is logged as an error (Tier 4,
2027-01-01).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D14)
- `src/AspNetCore.IgniteServer/Listeners/LostPartitionsListener.cs`
- `src/AspNetCore.IgniteServer/IgniteServerRunner.cs`
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `docs/configuration.md` (Persistence, activation and partitions; Control utility)
- `docs/kubernetes.md` (A persistent node that never returns; Old values after several nodes failed)
- ADR-0013
