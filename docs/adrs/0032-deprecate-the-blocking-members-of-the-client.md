---
id: ADR-0032
status: Proposed
date: 2026-11-30
decides: "the synchronous members of IIgniteManager"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0020 ]
supersedes: [ ]
superseded-by: ""
---

# Deprecate the blocking members of IIgniteManager in 2.19.0, in favor of async ones

## Context and Problem Statement

`IIgniteManager.Client`, `GetOrCreateCacheClient` and `DestroyCache` blocked the calling thread on the shared connection
attempt (`src/AspNetCore.Ignite/IgniteManager.cs`, `GetIgniteClient`), for up to about 90 seconds by default while the cluster is
unreachable (`docs/client.md`). In an ASP.NET Core application that starts before the cluster, every request that uses
them holds a thread-pool thread that long, and the pool can run dry. `GetClientAsync` and
`GetOrCreateCacheClientAsync` exist; `DestroyCache` has no async counterpart. (Repository audit, finding 7.)

## Decision Drivers

* Library users should be steered away from members that can starve the thread pool.
* 2.19.0 is already a minor version with breaking changes (`docs/upgrading.md`); a deprecation fits it, a removal does
  not.
* Every blocking member needs an async replacement before it is deprecated.

## Considered Options

* Keep them, documented (today)
* Mark them `[Obsolete]` in 2.19.0, add `DestroyCacheAsync`, remove them in the next major version
* A shorter connection budget for the blocking members only
* Remove them in 2.19.0

## Decision Outcome

Chosen option (proposed): "Mark them `[Obsolete]` in 2.19.0, add `DestroyCacheAsync`, remove them in the next major
version", because the compiler then points every caller to the async member, the members keep working for one more
version, and the removal follows the deprecation policy already used for `CacheFactory` (`docs/upgrading.md`).

`Client` is the exception: it was added on this branch and never released (2.18.0 has only `GetOrCreateCacheClient`
and `DestroyCache`), so it is removed rather than deprecated; `GetClientAsync` replaces it.

### Consequences

* Good, because callers get a compiler warning with the async member to use.
* Bad, because projects that treat warnings as errors fail to build until they switch or suppress `CS0618`: listed in
  `docs/upgrading.md` (Client library).
* Bad, because `IIgniteManager` gains a member (`DestroyCacheAsync`): implementations outside the library must add it,
  as 2.19.0 already requires for its other new members.

### Confirmation

The integration test `IgniteManager_CreatesUsesAndDestroysCaches` destroys a cache twice with `DestroyCacheAsync` (a
missing cache is ignored, as `DestroyCache` does); the test that remembers the obsolete members' removal covers these
too (`IgniteClientFactoryTests.ObsoleteMembers_AreRemovedInTheNextMajorVersion`);
the integration tests use the async members.

## Pros and Cons of the Options

### Keep them, documented

* Good, because nothing changes.
* Bad, because the trap stays for every new user.

### Mark them obsolete, add DestroyCacheAsync, remove later

* Good, because users are warned and keep a working version to migrate from.
* Bad, because warnings-as-errors builds break until they migrate.

### A shorter connection budget for the blocking members

* Good, because no API change.
* Bad, because a short budget fails more first calls, and threads still block, only less.

### Remove them in 2.19.0

* Good, because the trap is gone at once.
* Bad, because existing code stops compiling without a warning period.

## More Information

Independent of the Apache Ignite version.

Implemented on `release/2.19.0` while this record is `Proposed`: the maintainer authorized implementation before acceptance on 2026-11-30, as the decision-record gate binds from the move to `main` onward. Acceptance remains the maintainer's.

## Sources

- `src/AspNetCore.Ignite/IgniteManager.cs`
- `src/AspNetCore.Ignite/Abstractions/IIgniteManager.cs`
- `docs/client.md`
- `docs/upgrading.md` (Client library)
- ADR-0020
