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

Fixed within this decision (Tier 3): a value type with a long name halted persistent servers. Ignite keeps a persistent
group in the directory `cacheGroup-<name>`, and a file name has at most 255 bytes, which leaves 244 for the group.
`CacheFactory.GetGroupName` set no limit, and the name of a generic type holds the full name and assembly of every type
argument: 287 characters for `Dictionary<string, List<Dictionary<string, int>>>`. Shown on Ignite 2.18.0 (2026-12-24):

* Creating a cache of such a type halted both nodes of a cluster with exit code `130` ("Failed to initialize cache
  working directory").
* The client took the halt for a lost connection and asked again: with a restart policy, one start of the application
  halted a single node four times.
* A group name of 228 to 244 bytes worked, but its snapshots could not be restored, as Ignite then prefixes the
  directory with `_tmp_snp_restore_`.

A name of more than 227 bytes is now the type's short name and a SHA-256 hash of the full name. Shorter names stay, and
existing caches keep their group; new caches of a type with a longer name join another one (Client library in
`docs/upgrading.md`).

Fixed within this decision (Tier 1, as the public methods now refuse input that they accepted): the name of a cache, and
of a group that the caller sets in `extendConfigurationAction`, went to the servers unchecked, and one call of a client
could halt all of them with exit code `130`. Shown on Ignite 2.18.0 (2026-12-24):

* Without a group, a name of 250 bytes halted the node, and one of 249 did not (its directory is `cache-<name>`); for a
  group, 245 and 244 bytes.
* So did an emoji in a group's name, or in the name of a cache without a group: Ignite.NET adds NUL characters to such
  text, and no file name can hold them. In a group, the thin client does not find the cache that it has just created
  ("Cache doesn't exist").

`GetOrCreateCache` and `GetOrCreateCacheClient` now refuse these names (`ArgumentException`) before a server sees them.
In-memory servers accepted the long ones: such a cache is renamed, or created through Ignite's own API (Client library
in `docs/upgrading.md`).

Both were implemented in 2.19.0, authorized by the maintainer on 2026-12-24 before acceptance, which remains the
maintainer's (the decision-record gate binds from `main` onward).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D21)
- `src/AspNetCore.Ignite/CacheFactory.cs`
- `src/AspNetCore.Ignite/Options/IgniteCacheOptions.cs`
- `docs/client.md`
- `docs/upgrading.md` (Client library)
