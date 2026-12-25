---
id: ADR-0020
status: Proposed
date: 2026-11-30
decides: "connection, retry and blocking model of the client library"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0003, ADR-0025 ]
supersedes: [ ]
superseded-by: ""
---

# Connect the client lazily with one shared attempt and its own retries, and deprecate the blocking members

## Context and Problem Statement

Applications resolve `IIgniteManager` at start, possibly before the cluster is up. `IgniteManager` connects on first
use, shares one connection attempt among concurrent callers, and retries at three levels: connecting
(`ConnectRetryCount`), its own operations on transient failures (`OperationRetryCount`), and the thin client's reads
(`RetryLimit`); waits grow 2, 4, 8, 16, then 30 seconds (`IgniteManager`,
`IgniteClientFactory.GetIgniteClientConfiguration`). The options come from a configuration section, a delegate, or the
flat `ASPNETCORE_IGNITE_*` keys (`IgniteClientOptions.ApplyConfigurationKeys`). This documents a decision the code
already embodies (existing-system map, D20).

Three problems were addressed in 2.19.0:

* The retries used Polly 8 through its v7-style API, the library's only dependency beyond Apache.Ignite and
  Microsoft.Extensions, for a fixed number of attempts, a delay function and a transient-error predicate
  (existing-system map, Risk 18).
* `GetOrCreateCacheClient` and `DestroyCache` block the calling thread on the shared connection attempt, up to about 90
  seconds by default while the cluster is unreachable (`docs/client.md`): in an ASP.NET Core application that starts
  before the cluster, every request that uses them holds a thread-pool thread that long.
* A mistyped true/false key (e.g., `ASPNETCORE_IGNITE_USE_SSL=1`) left the setting off until a connection failed after
  its retries.

## Considered Options

* Lazy shared connection, three retry levels, with a retry helper of the library's own
* Connect during dependency injection, no library retries: the application cannot start before the cluster
* Retries left to the application: every application rewrites them
* Polly kept, through its v7-style API (until 2.19.0) or its v8 API (`ResiliencePipeline`): the dependency stays, and
  v8 rejects a retry count of 0, which the options allow (unverified – please confirm)

For the blocking members:

* Kept and documented (until 2.19.0): the trap stays for every new user
* `[Obsolete]` in 2.19.0, with `DestroyCacheAsync` added, removed in the next major version
* A shorter connection budget for them only: fails more first calls, and threads still block
* Removed in 2.19.0: existing code stops compiling without a warning period

## Decision Outcome

Chosen options: "Lazy shared connection, three retry levels, with a retry helper of the library's own", because an
application can start before the cluster, a cluster that is not active yet is a transient state, other server errors
surface at once, and a counted retry is a few dozen lines with the existing `RetryDelay` and `IsTransient`
(`IgniteManager.Retry`, `IgniteManager.RetryAsync`); and "`[Obsolete]` in 2.19.0, with `DestroyCacheAsync` added",
because the compiler then points every caller to the async member, which follows the deprecation policy already used
for `CacheFactory` (`docs/upgrading.md`). `Client`, added during the 2.19.0 work and never released, is removed instead;
`GetClientAsync` replaces it. A true/false key takes only `true` or `false` (or nothing); another value fails when the
options are first read, naming the key, as an invalid server setting does.

### Consequences

* Good, because no thread per waiting caller in async code; the health check shares the attempt
* Good, because only transient failures are retried (`IgniteManager.IsTransient`)
* Good, because one dependency less, and no exposure to Polly's API changes
* Good, because callers of the blocking members get a compiler warning naming the async member to use
* Good, because a mistyped true/false key fails at once, with the key named
* Good, because the endpoints of a section may be a list or one comma-separated value, as an environment variable gives
  them (`Ignite__Endpoints`, `IgniteExtensions.AddIgnite`)
* Bad, because .NET does not tell from a section which source set what: a single value replaces a list of endpoints even
  when the list comes from the source of the higher priority
* Bad, because the library owns its retry loop, which its tests must cover (attempts, delays, predicate, cancellation)
* Bad, because the removed Polly package and the obsolete members are listed in `docs/upgrading.md` (Client library):
  applications that used Polly only through this library must reference it, and builds that treat warnings as errors
  fail until they switch or suppress `CS0618`
* Bad, because `IIgniteManager` gains `DestroyCacheAsync`, which implementations outside the library must add
* Bad, because the obsolete members still block for up to about 90 s by default until their removal
* Bad, because a health check that gives up after its timeout leaves its thread-pool thread waiting for the cluster's
  answer up to the socket timeout (`IgniteHealthCheck.CheckHealthAsync`): a few threads while a cluster hangs
* Good, because no thread waits between the connection retries (`IgniteManager.RetryAsync`), and `Dispose` ends
  them: waiting callers get an `ObjectDisposedException`
* Bad, because a client without cluster discovery sends no heartbeats either, through which Ignite.NET would discover
  the other nodes all the same: it notices a connection that was dropped in silence (e.g., by a load balancer) only at
  its next call, after the socket timeout at worst (`EnableClusterDiscovery` in `docs/client.md`)
* Bad, because the one client lives as long as the application, and Ignite.NET looks its endpoints' host names up only
  when it is created: once every address that it knows has changed, it stays disconnected until the application restarts
  (`Endpoints` in `docs/client.md`)
* Bad, because `GetOrCreateCacheClientAsync` asks the server on every call and holds the calling thread meanwhile: an
  application that calls it on every request, rather than keeping the cache it returns, waits longer for each read

### Confirmation

`IgniteManagerTests` (transient classification, delays, shared connection, no retry of a failed connection,
cancellation, `Dispose_EndsTheConnectionRetries`, and the helper: `Retry_RetriesTransientFailures_UpToTheRetryCount`,
`Retry_ThrowsTheLastFailure_OnceTheRetriesAreUsedUp`, `Retry_DoesNotRetryAFailureThatIsNotTransient`,
`RetryAsync_RetriesTransientFailures_UpToTheRetryCount`, `RetryAsync_StopsWaitingWhenCancelled`,
`DestroyCacheAsync_RetriesATransientFailure`); `IgniteClientFactoryTests` (among them
`WithoutClusterDiscovery_ThereAreNoHeartbeats` and `ObsoleteMembers_AreRemovedInTheNextMajorVersion`);
`IgniteHealthCheckTests` (among them `ReachableCluster_IsHealthyOnlyWhileActive`); `IgniteClientOptionsTests`
(flat keys, invalid true/false values,
`AddIgnite_SectionEndpoints_MayBeCommaSeparated`); the integration test `IgniteManager_CreatesUsesAndDestroysCaches`
(async members, a cache destroyed twice with `DestroyCacheAsync`). `Polly` is gone from `Directory.Packages.props` and
the library's project.

## More Information

Fixed within this decision (Tier 3):

* A connection attempt outlived `Dispose`, as it checked for disposal only after its retries, so an application that
  stopped while the cluster was unreachable left a thread-pool thread retrying and sleeping for up to about 90 s by
  default.
* A single value for the `Endpoints` of a section (e.g., `Ignite__Endpoints=ignite:10800`) was ignored without a word,
  as the configuration binder ignores a scalar for a list: the client connected to `127.0.0.1`, or to the endpoints of
  `ASPNETCORE_IGNITE_ENDPOINT`.
* `IgniteClientOptions.EnableClusterDiscovery=false` had no effect, because
  `IgniteClientFactory.GetIgniteClientConfiguration` always turned heartbeats on, and Ignite.NET starts the discovery
  from the first heartbeat's answer, before it reads the setting: 20 of 20 clients with heartbeats connected to a node
  that was not among their endpoints, none of 20 without (Ignite 2.18.0, 2026-12-24). Where such a node was unreachable,
  the case `docs/client.md` gives the setting for, `Dispose`, and so the application's shutdown, blocked for 60 s.
  Heartbeats now follow the setting. To recheck on an Ignite upgrade.
* `DestroyCacheAsync` and `DestroyCache` were not retried, as `OperationRetryCount` promises for the operations of
  `IgniteManager`: while a node restarted, destroying a cache failed at once, and creating one succeeded after 6 s. They
  now use the same retry helper; destroying a cache twice does no harm.

Implemented in 2.19.0, authorized by the maintainer before acceptance, which remains the maintainer's (the
decision-record gate binds from `main` onward): the retry helper, the deprecation and the refusal of invalid true/false
keys on 2026-11-30 (independent of the Apache Ignite version), the end of the retries on `Dispose` on 2026-12-05, the
single endpoints value on 2026-12-23, the heartbeats and the retries of destroying a cache on 2026-12-24.

Documented in 2.19.0 (Tier 4): with SSL, the client checks the revocation of the server certificate by default
(`IgniteClientOptions.SslCheckCertificateRevocation`), so it refuses a certificate of a private CA that publishes no
revocation list, even where the machine trusts that CA, with an error that does not name the cause. `docs/client.md`
now says that such a CA needs the setting to be `false`. `docs/client.md` also tells applications to keep the cache
that `GetOrCreateCacheClientAsync` returns, which it did not mention: on a node of the image, on the same machine,
getting the cache again before every read took 698 instead of 398 µs with one caller, and 94 instead of 64 µs per read
with 16 (2026-12-25).

Also documented in 2.19.0 (Tier 4), in `docs/client.md`, both shown on 2026-12-25 (Ignite 2.18.0):

* Host names of the endpoints. After a node's container was replaced and had another address, a client failed for the
  180 s observed, although the name already led to the new address and a new client connected at once. When two nodes
  were replaced one after the other, a client with cluster discovery stayed connected, and one without it did not come
  back. Through an address that stayed, both were back in 2 s, so the page recommends one (in Kubernetes, the Service
  with a cluster IP). The library does not create a new client by itself: the caches that applications keep belong to
  the old one, and would fail all the same.
* The jars of a thick client. An application that references only this package builds without them, and
  `IgniteClientFactory.ConnectAsClient` fails with "Java class is not found". The package leaves them out on purpose, as
  thin clients do not need them; the page now names the reference to `Apache.Ignite` that brings them.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D20; Risks, 18)
- `src/AspNetCore.Ignite/IgniteManager.cs`
- `src/AspNetCore.Ignite/Abstractions/IIgniteManager.cs`
- `src/AspNetCore.Ignite/Options/IgniteClientOptions.cs`
- `src/AspNetCore.Ignite/AspNetCore.Ignite.csproj`
- `Directory.Packages.props`
- `docs/client.md`
- `docs/upgrading.md` (Client library)
- `docs/architecture.md` (Client library)
- ADR-0003
- ADR-0025
