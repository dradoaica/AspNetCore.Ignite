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
With `AUTO_RESET_LOST_PARTITIONS` (default `true`), every node logs the loss, and the oldest server node resets the
caches: a persistent cluster once a node that owns them returns, an in-memory cluster after dropping the departed nodes
from the baseline, so their data is gone (`LostPartitionsListener`, its `Reset` and `DropDepartedBaselineNodes`).

This record documents a decision the code already embodies (existing-system map, D14); accepting it
makes it binding.

## Considered Options

* Automatic reset by the oldest server node
* Manual reset with the control utility (`AUTO_RESET_LOST_PARTITIONS=false`)

## Decision Outcome

Chosen option: "Automatic reset by the oldest server node", because caches become usable again without
an operator, and data loss is always logged and reported as a metric for alerting.

### Consequences

* Good, because caches recover without manual steps
* Good, because persistent data is waited for, not discarded
* Bad, because in-memory clusters drop the lost data for good
* Bad, because a reset hides the loss from applications that only read; alerting must watch the metric (`docs/kubernetes.md`, Alerts)
* Neutral, because the cluster counts as persistent when any data region is (`IgniteConfigurationFactory.IsPersistent`),
  so a region that only a `-ConfigFile` makes persistent has its lost partitions waited for, not dropped

### Confirmation

`LostPartitionsListenerTests`; `IgniteConfigurationFactoryTests.Persistent_WhenAnyDataRegionIsPersistent`; integration
tests `LostPartitions_AreReset_AndTheCacheIsUsableAgain` and `LostPersistentPartitions_AreResetOnceTheirNodeReturns_WithTheirData`.

## More Information

Until the repository review of 2026-12-05, "persistent" meant the default data region only: when a `-ConfigFile` made
only another region persistent (with `ENABLE_AUTHENTICATION=false`), the oldest node treated the cluster as in-memory,
dropped the departed nodes from the baseline and reset their partitions, discarding that region's data instead of
waiting for it. A bug fix (Tier 3) within this decision. Implemented in 2.19.0, before this record reached `main`: the
maintainer authorized implementation before acceptance on 2026-12-05, as the decision-record gate binds from the move to
`main` onward. Acceptance remains the maintainer's.

`docs/upgrading.md` (Settings and behavior) lists that change: after the upgrade, the lost partitions of such a cluster
stay lost until a node that owns them returns, instead of being reset at once without their data; the second pass of
the repository review of 2026-12-05 found it missing.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D14)
- `src/AspNetCore.IgniteServer/Listeners/LostPartitionsListener.cs`
- `src/AspNetCore.IgniteServer/IgniteServerRunner.cs`
- `docs/configuration.md` (Persistence, activation and partitions)
- ADR-0013
