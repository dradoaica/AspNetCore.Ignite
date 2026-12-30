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
named after the type without assembly versions, or after its short name and a hash where that name is too long for a
directory (`CacheFactory.GetOrCreateCache`, `CacheFactory.GetOrCreateCacheClient`, `CacheFactory.GetGroupName`,
`IgniteCacheOptions`). Platform caches are opt-in and refused for thin clients. Names that do not work are refused for
both (`CacheFactory.RefuseUnusableNames`).

This records an existing decision (existing-system map, D21); accepting it makes it binding.

## Considered Options

* Partitioned, 1 backup, query entity, a group per value type
* Ignite's defaults (no backups, no query entity, one group per cache)

## Decision Outcome

Chosen option: "Partitioned, 1 backup, query entity, a group per value type", because one node can then
leave without data loss, caches are SQL-queryable, and caches of one type share partitions and storage.

### Consequences

* Good, because the data survives the loss of one node
* Bad, because Ignite's default write mode stays (`PrimarySync`): a write returns before the backups have it. When the
  backup node was killed right after 1,000 writes and the primary one after it, the backup's disk lacked 507 of them in
  4 of 16 runs, and in none of 16 with `FullSync` (two persistent nodes, Ignite 2.18.0, 2026-12-30). `FullSync` as the
  default would slow down every write; callers set it per cache (`Cache.Backups` in `docs/client.md`)
* Bad, because reads may use a backup (Ignite's `ReadFromBackup`) that does not have the last write yet: of 128,000
  reads that directly followed a write to the same key, 98 and 64 (in two runs) returned the previous value, and none
  with `FullSync` or with `ReadFromBackup=false` (three persistent nodes, Ignite 2.18.0, 2026-12-30). Documented in
  `docs/client.md`; whether the library should turn `ReadFromBackup` off by default is open, for the maintainer
* Good, because fewer partitions with many caches of one type
* Bad, because caches of one group share partition maps and partitions (Ignite documentation, Cache Groups), so they are
  distributed, exchanged and stored together; the documentation does not say whether a rebalance of one moves the others
* Bad, because the defaults are durable: an existing cache keeps its group and backups, and the 2.19.0 group naming
  change puts new caches of some generic types in another group (Client library in `docs/upgrading.md`)
* Bad, because Ignite requires the same number of backups in a whole group: with the default grouping, a second cache of
  a value type with another `Backups` is refused (checked on Ignite 2.18.0, 2026-12-21), also when another application
  created the first. Such a cache needs `GroupByValueType=false` (`docs/client.md`)
* Bad, because the group of a type with a long name, as nested generic types have, tells operators only the type's short
  name (e.g., in `control.sh --cache list`)
* Bad, because the group hides names that persistent servers cannot save: a name with a `/`, which Ignite refuses
  without a group, or of more than 237 bytes. Ignite creates the cache and only logs "Error while saving cache
  configurations on disk" on the server. After a restart of the whole cluster, or in a restored snapshot, the cache is
  missing, for SQL and `control.sh` too, until an application asks this library for it again, which brings all its
  entries back. The library accepts such names, as a refusal would cut applications off from caches that work (Names and
  text in `docs/client.md`)

### Confirmation

`CacheFactoryTests` (among them `AGroupNameTooLongForADirectory_IsShortened`, which pins the shortened name, and
`AGroupName_FitsADirectoryName_AlsoWhileASnapshotIsRestored`; `NamesThatDoNotWork_AreRefused_BeforeAnyServerSeesThem`
and `NamesThatFitADirectoryName_AreCreated` for the names that a caller chooses), `SystemExtensionsTests`; the
integration test `NamesThatAreNoPlainFileNames_DoNotHaltTheNode` creates a cache of a type with a long name, and one
with the longest name that is accepted without a group.

## More Information

Both changes were implemented in 2.19.0 on 2026-12-24, authorized by the maintainer before acceptance, after tests on
Ignite 2.18.0:

* **A value type with a long name halted persistent servers** (Tier 3): Ignite keeps a persistent group in the directory
  `cacheGroup-<name>`, a file name has at most 255 bytes, and the name of a generic type holds the full name of every
  type argument. The client took the halt for a lost connection and asked again, so one start of an application halted a
  restarting node four times. A group name over 227 bytes is now the type's short name and a hash of the full name; up
  to 244 bytes would work, but not when a snapshot is restored, as Ignite then prefixes the directory with
  `_tmp_snp_restore_`. Existing caches keep their group.
* **The names that callers choose are checked** (Tier 1, as the public methods now refuse input that they accepted),
  because one call could halt every persistent server: a name of 250 bytes without a group, a group's of 245 bytes, or
  an emoji in either, as Ignite.NET adds NUL characters, which no file name can hold. In-memory servers accepted the
  long ones (Client library in `docs/upgrading.md`).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D21)
- `src/AspNetCore.Ignite/CacheFactory.cs`
- `src/AspNetCore.Ignite/Options/IgniteCacheOptions.cs`
- `docs/client.md`
- `docs/upgrading.md` (Client library)
