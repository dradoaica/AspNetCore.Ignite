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
* Bad, because the partitions of a persistent node that never returns stay lost, even once it is removed from the
  baseline, until another node joins or leaves, or an operator resets them (`control.sh --cache reset_lost_partitions`)
* Bad, because in-memory clusters drop the lost data for good
* Bad, because a reset hides the loss from applications that only read; alerting must watch the metric
  (`docs/kubernetes.md`, Alerts)
* Neutral, because the cluster counts as persistent when any data region is (`IgniteConfigurationFactory.IsPersistent`),
  so a region that only a `-ConfigFile` makes persistent has its lost partitions waited for, not dropped

### Confirmation

`LostPartitionsListenerTests` (among them `LossesWithoutAnEvent_AreResetOnceANodeThatOwnsThemReturns`);
`IgniteConfigurationFactoryTests.Persistent_WhenAnyDataRegionIsPersistent`; integration tests
`LostPartitions_AreReset_AndTheCacheIsUsableAgain`,
`LostPersistentPartitions_AreResetOnceTheirNodeReturns_WithTheirData` and
`PartitionsLostAtTheActivation_AreResetOnceTheirNodeReturns_WithTheirData`.

## More Information

Fixed within this decision (Tier 3); `docs/upgrading.md` (Settings and behavior) lists the first two:

* "Persistent" meant the default data region only, so when a `-ConfigFile` made only another region persistent (with
  `ENABLE_AUTHENTICATION=false`), the oldest node treated the cluster as in-memory, dropped the departed nodes from the
  baseline and reset their partitions, discarding that region's data instead of waiting for it. After the upgrade, the
  lost partitions of such a cluster stay lost until a node that owns them returns, instead of being reset at once
  without their data.
* The listener remembered the events, so the partitions that were lost when a node activated the cluster stayed lost,
  even once every node was back with its data. With `ACTIVATION_MIN_SERVER_NODES` below the size of a persistent cluster
  (its default is 1), the first node that starts after a full stop activates the cluster alone. With every node back,
  507 of 1,000 entries could not be read in a two-node cluster without backups, and 336 in a three-node cluster with one
  backup, until `control.sh --cache reset_lost_partitions`. With the fix, every entry could be read in both.
* After a reset, the server logged that the partitions were reset "with the data of the nodes that returned", also when
  a node returned with an empty disk: in a two-node cluster without backups, half of the entries were gone. The message
  now adds that what the disks of those nodes no longer have is gone.
* When Ignite refused the reset, the server logged that the partitions are reset once their owner "is removed from the
  baseline", but they stayed lost. The message now names `control.sh`, which resets them.

Implemented in 2.19.0, authorized by the maintainer on 2026-12-05 (the first) and 2026-12-24 (the others) before
acceptance, which remains the maintainer's (the decision-record gate binds from `main` onward).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D14)
- `src/AspNetCore.IgniteServer/Listeners/LostPartitionsListener.cs`
- `src/AspNetCore.IgniteServer/IgniteServerRunner.cs`
- `docs/configuration.md` (Persistence, activation and partitions)
- ADR-0013
