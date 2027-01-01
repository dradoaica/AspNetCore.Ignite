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

`GetOrCreateCacheClient` (and `GetOrCreateCache` for thick clients) creates PARTITIONED caches with one backup, read
from the primary copy only, with a `QueryEntity` from the key and value types, and puts every cache of the same value
type into one cache group named after the type without assembly versions, or after its short name and a hash where that
name is too long for a directory (`CacheFactory.GetOrCreateCache`, `CacheFactory.GetOrCreateCacheClient`,
`CacheFactory.GetGroupName`, `IgniteCacheOptions`). Platform caches are opt-in and refused for thin clients. Names that
do not work are refused for both (`CacheFactory.RefuseUnusableNames`).

This records an existing decision (existing-system map, D21); accepting it makes it binding.

## Considered Options

* Partitioned, 1 backup, query entity, a group per value type, reads from the primary copy
* The same, with reads from backups too, Ignite's default (as up to 2.18.x)
* Ignite's defaults (no backups, no query entity, one group per cache)

## Decision Outcome

Chosen option: "Partitioned, 1 backup, query entity, a group per value type, reads from the primary copy", because one
node can then leave without data loss, caches are SQL-queryable, caches of one type share partitions and storage, and a
read returns the last write.

### Consequences

* Good, because the data survives the loss of one node
* Bad, because Ignite's default write mode stays (`PrimarySync`): a write returns before the backups have it. When the
  backup node was killed right after 1,000 writes and the primary one after it, the backup's disk lacked 507 of them in
  4 of 16 runs, and in none of 16 with `FullSync` (two persistent nodes, Ignite 2.18.0, 2026-12-30). `FullSync` as the
  default would slow down every write; callers set it per cache (`Cache.Backups` in `docs/client.md`)
* Good, because a read right after a write returns it (`ReadFromBackup=false`). With backups, which do not have the last
  write yet, 98 and 64 (in two runs) of 128,000 such reads returned the previous value, and none without (three
  persistent nodes, Ignite 2.18.0, 2026-12-30)
* Bad, because a node that holds a backup copy no longer reads it locally, but asks the primary one; callers can set
  `ReadFromBackup=true` per cache. How much this costs a thick client or server node was not measured
* Bad, because existing caches keep reading from backups, so old and new caches of a type differ until the old ones are
  created anew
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
* Bad, because it also accepts names whose snapshots cannot be restored, for the same reason: Ignite's prefix of 17
  bytes (More Information) makes the directory name too long for a group of more than 227 bytes, and for a cache without
  a group of more than 232 (Ignite 2.18.0, 2027-01-01: the snapshot of a name of 232 bytes was restored, of 233 not).
  `docs/client.md` gives the limits

### Confirmation

`CacheFactoryTests` (among them `Reads_AreFromThePrimaryCopy_UnlessTheCallerChangesIt`,
`AGroupNameTooLongForADirectory_IsShortened`, which pins the shortened name, and
`AGroupName_FitsADirectoryName_AlsoWhileASnapshotIsRestored`; `NamesThatDoNotWork_AreRefused_BeforeAnyServerSeesThem`
and `NamesThatFitADirectoryName_AreCreated` for the names that a caller chooses), `SystemExtensionsTests`; the
integration test `NamesThatAreNoPlainFileNames_DoNotHaltTheNode` creates a cache of a type with a long name, and one
with the longest name that is accepted without a group.

## More Information

**New caches read from the primary copy** (Tier 1, as it changes a public default), implemented in 2.19.0 on 2026-12-30,
authorized by the maintainer before acceptance. The strongest argument against is that Ignite's default lets a node read
its own copy; but thin clients, for which the library is made, hold none, and most callers expect to read what they just
wrote. The integration test `ANewCache_ReadsFromThePrimaryCopy_InAGroupWhoseCachesReadFromBackups` shows that new caches
still join the group of the existing ones.

Both other changes were implemented in 2.19.0 on 2026-12-24, authorized by the maintainer before acceptance, after tests
on Ignite 2.18.0:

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
