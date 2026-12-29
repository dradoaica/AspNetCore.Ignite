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

This record documents a decision the code already embodies (existing-system map, D14); accepting it
makes it binding.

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
* Neutral, because such a loss is logged as a warning (with its reset, or the wait for it), not as an error like the
  losses that Ignite reports: alerting on it needs the metric
* Bad, because a node counts as returned by its consistent id, not by its data: with an empty disk (e.g., a pod whose
  volume was replaced), it has the partitions reset at once, without their data
* Bad, because the node that returns first may hold an older copy: with one backup, when one owner fails, the other
  takes more writes and then fails too, the return of the first resets the partitions with its older values. Once the
  second is back, the two copies stay different, and a read returns either; Ignite does not report it. A reset by hand
  after both are back does the same, so the cause is Ignite's reset, not its automation (More Information)
* Neutral, because Ignite refuses the reset of all lost caches while one partition has no owner online, so the server
  then asks for them one by one: a cache does not wait for the nodes of another one
* Bad, because the partitions of a persistent node that never returns stay lost, even once it is removed from the
  baseline, until another node joins or leaves, or an operator resets them (`control.sh --cache reset_lost_partitions`,
  with the names of the cache groups)
* Bad, because in-memory clusters drop the lost data for good
* Bad, because a reset hides the loss from applications that only read; alerting must watch the metric
  (`docs/kubernetes.md`, Alerts), and the counter
  `ignite_node_reported_lost_partitions`, as an in-memory cluster shows the lost partitions for a second or two only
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

Fixed within this decision (Tier 3), in 2.19.0, authorized by the maintainer before acceptance, which remains the
maintainer's (the decision-record gate binds from `main` onward); Settings and behavior in `docs/upgrading.md` lists the
first two:

* "Persistent" meant the default data region only, so when a `-ConfigFile` made only another region persistent, the
  oldest node reset its lost partitions at once, discarding their data instead of waiting for it (2026-12-05).
* The partitions that were lost when a node activated the cluster stayed lost, even once every node was back: after a
  full stop with `ACTIVATION_MIN_SERVER_NODES` below the cluster's size, 507 of 1,000 entries could not be read in a
  two-node cluster without backups, and 336 in a three-node cluster with one backup. With the fix, every entry could be
  read (2026-12-24).
* The log now says that what the disks of returned nodes no longer have is gone, and names `control.sh` when Ignite
  refuses a reset (2026-12-24).

Fixed within this decision (Tier 3; the documentation Tier 4), in 2.19.0 on 2026-12-29, authorized by the maintainer
before acceptance, which remains the maintainer's (the decision-record gate binds from `main` onward), after tests on
persistent three-node clusters of Ignite 2.18.0 whose nodes were killed:

* **Older values came back, and the copies stayed different.** One cache with one backup, 1,000 entries: a node was
  killed, all entries were written again, a second node was killed, and the first one returned. 330 reads gave the old
  value. With all three nodes back, 180 to 200 still did, and `control.sh --cache idle_verify` reported 330 conflicting
  partitions. `AUTO_RESET_LOST_PARTITIONS=false` with a reset by hand ended the same way, and deactivating and
  activating the cluster did not help. Ignite's own repair (`control.sh --consistency repair`, strategy `LWW`) brings
  the newest values back, but nodes refused it ("Consistency violation events recording is disabled on cluster"): the
  server now includes that event type (`IgniteConfigurationFactory.ConsistencyViolation`). The log line of a reset with
  returned data points to the check and the repair (Old values after several nodes failed in `docs/kubernetes.md`). The
  repair also worked for a transactional cache and for an SQL table with an index. It is experimental in Ignite and
  needs an operator who knows that every node is back, so the server does not run it by itself
* **One cache held up the others.** With two of three nodes killed and one of them back, 330 of 1,000 entries of a cache
  with a backup stayed unreadable, because another cache had no backups. `LostPartitionsListener.ResetWhatHasAnOwner`
  now resets what it can, and the log names only the caches that still wait
* **The documented reset did nothing for the client library's caches.** `control.sh --cache reset_lost_partitions` takes
  the name of the cache *group*, although its help says cache names, and exits with `0` when it finds none. The library
  puts its caches in a group named after their value type by default. `docs/configuration.md` (Control utility),
  `docs/kubernetes.md` (A persistent node that never returns) and the log line now say so

Changed within this decision on 2026-12-29 (a new metric: Tier 1, as it adds to the public contract), in 2.19.0,
authorized by the maintainer before acceptance, which remains the maintainer's (the decision-record gate binds from
`main` onward): **the alert missed the data loss of an in-memory cluster.** The reset follows the loss after about a
second, and `ignite_cluster_lost_partitions` is 0 again: in three runs, it was above 0 for 0.9, 1.0 and 2.1 s, while
Prometheus usually scrapes every 15 to 60 s. `LostPartitionsCounter` now counts the losses that Ignite reports to the
node, and `IgnitePartitionsLost` (`docs/kubernetes.md`, Alerts) also fires on their increase. The counter is registered
in the node's configuration, so it sees the losses found during the activation and keeps its count when the node
restarts in the process. It is exported from 0, as Prometheus sees no increase in a series that starts with the loss.
Every node counts every loss, so the alert takes the maximum, not the sum. The strongest argument against a second
metric is that the log already has the loss; but an alert on the log needs a log pipeline, which not every operator has.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D14)
- `src/AspNetCore.IgniteServer/Listeners/LostPartitionsListener.cs`
- `src/AspNetCore.IgniteServer/IgniteServerRunner.cs`
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `docs/configuration.md` (Persistence, activation and partitions; Control utility)
- `docs/kubernetes.md` (A persistent node that never returns; Old values after several nodes failed)
- ADR-0013
