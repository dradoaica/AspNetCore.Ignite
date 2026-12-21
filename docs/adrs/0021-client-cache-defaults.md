---
id: ADR-0021
status: Proposed
date: 2026-11-30
decides: "defaults of the caches the client library creates"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ]
supersedes: [ ]
superseded-by: ""
---

# Create partitioned caches with one backup, a query entity, and one cache group per value type

## Context and Problem Statement

`GetOrCreateCacheClient` (and `GetOrCreateCache` for thick clients) creates PARTITIONED caches with one
backup, a `QueryEntity` from the key and value types, and puts every cache of the same value type into one cache group
named after the type without assembly versions (`CacheFactory.GetOrCreateCache`, `CacheFactory.GetOrCreateCacheClient`,
`CacheFactory.GetGroupName`, `IgniteCacheOptions`). Platform caches are opt-in and refused for thin clients.

This record documents a decision the code already embodies (existing-system map, D21); accepting it
makes it binding.

## Considered Options

* Partitioned, 1 backup, query entity, a group per value type
* Ignite's defaults (no backups, no query entity, one group per cache)

## Decision Outcome

Chosen option: "Partitioned, 1 backup, query entity, a group per value type", because one node can then
leave without data loss, caches are SQL-queryable, and caches of one type share partitions and storage.

### Consequences

* Good, because survives the loss of one node
* Good, because fewer partitions with many caches of one type
* Bad, because caches of one group share partition maps and partitions (Ignite documentation, Cache Groups), so they are distributed, exchanged and stored together; the documentation does not say whether a rebalance of one moves the others
* Bad, because the defaults are durable: an existing cache keeps its group and backups, and the 2.19.0 group naming change puts new caches of some generic types in another group (Client library in `docs/upgrading.md`)
* Bad, because Ignite requires the same number of backups in a whole group: with the default grouping, a second cache of
  a value type with another `Backups` is refused (checked on Ignite 2.18.0, 2026-12-21), also when another application
  created the first. Such a cache needs `GroupByValueType=false` (`docs/client.md`)

### Confirmation

`CacheFactoryTests`, `SystemExtensionsTests`.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D21)
- `src/AspNetCore.Ignite/CacheFactory.cs`
- `src/AspNetCore.Ignite/Options/IgniteCacheOptions.cs`
- `docs/client.md`
