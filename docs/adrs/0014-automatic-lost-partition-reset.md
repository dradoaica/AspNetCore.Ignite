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

When nodes leave without backups of their partitions, Ignite marks those partitions lost and blocks
them until reset. With `AUTO_RESET_LOST_PARTITIONS` (default `true`), every node logs the loss, and the oldest server
node resets the caches: a persistent cluster once a node that owns them returns, an in-memory cluster after dropping
the departed nodes from the baseline, so their data is gone (`src/AspNetCore.IgniteServer/Listeners/LostPartitionsListener.cs:13-30`, `:200-289`).

This record documents a decision the code already embodies (existing-system map, D14); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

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

### Confirmation

`LostPartitionsListenerTests`; integration tests `LostPartitions_AreReset_AndTheCacheIsUsableAgain`
and `LostPersistentPartitions_AreResetOnceTheirNodeReturns_WithTheirData`.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D14)
- `src/AspNetCore.IgniteServer/Listeners/LostPartitionsListener.cs`
- `docs/configuration.md` (Persistence, activation and partitions)
- ADR-0013
