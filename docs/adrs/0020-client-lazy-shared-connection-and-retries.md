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
flat `ASPNETCORE_IGNITE_*` keys (`IgniteClientOptions.ApplyConfigurationKeys`). This records an existing decision
(existing-system map, D20).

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
* Bad, because only the text of the server's answer tells an inactive cluster from other failures: the predicate matches
  "cluster is inactive", which has to be rechecked on an Ignite upgrade
* Neutral, because a new cluster that still waits for its server nodes accepts only the default password: a client with
  the configured one is refused at once, without retries (seen on Ignite 2.18.0, 2026-12-30), until the cluster is
  activated and the password applied. A refused login is not retried, as most of them would fail again, and the next
  call connects anew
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
* Good, because each wait is logged as a warning with its reason (`IgniteManager.LogRetry`), so a wrong address shows at
  once instead of looking like a hang; at most six lines per connection attempt, which all callers share
* Bad, because a refused server certificate gives no reason: a wrong host name, an unknown CA and a revocation list that
  cannot be read all end with "The remote certificate was rejected by the provided RemoteCertificateValidationCallback",
  and a missing client certificate, or no TLS at all, with "Software caused connection abort" after the retries (Ignite
  2.18.0, 2026-12-30); TLS errors in `docs/client.md` lists the causes and solutions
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

`IgniteManagerTests` (transient classification, delays, shared connection, cancellation,
`Dispose_EndsTheConnectionRetries`, `AConnectionThatSucceedsAfterDispose_IsClosed`,
`ConnectionRetries_AreLoggedBeforeTheyWait`, and the retry helper);
`IgniteClientFactoryTests` (among them `WithoutClusterDiscovery_ThereAreNoHeartbeats` and
`ObsoleteMembers_AreRemovedInTheNextMajorVersion`); `IgniteHealthCheckTests`; `IgniteClientOptionsTests`; the
integration tests `IgniteManager_CreatesUsesAndDestroysCaches` and
`PersistentCluster_IsActivatedOnceTheMinimumServerNodesJoined`, in which a client waits for the activation.

## More Information

Fixed within this decision (Tier 3):

* `Dispose` ends a connection attempt, which kept retrying for up to about 90 s (2026-12-05).
* A single value for the `Endpoints` of a section is used; the configuration binder ignores a scalar for a list
  (2026-12-23).
* `IgniteClientOptions.EnableClusterDiscovery=false` takes effect, by turning heartbeats off: Ignite.NET starts the
  discovery from the first heartbeat's answer, before it reads the setting. 20 of 20 clients with heartbeats connected
  to a node that was not among their endpoints, none of 20 without (Ignite 2.18.0, 2026-12-24). To recheck on an Ignite
  upgrade.
* `DestroyCacheAsync` and `DestroyCache` are retried, as `OperationRetryCount` promises; destroying a cache twice does
  no harm (2026-12-24).
* The retries are logged. They were silent: with a wrong port, a request of a new application waited 80 s, and its log
  had no line about Ignite in the first 40 s (2026-12-30).
* `docs/client.md` has a complete example, which was run as shown against a cluster of two nodes and, without connection
  retries, also started before the cluster; the earlier one did not compile without a `using` that the page did not name
  (2026-12-30).
* An inactive cluster is retried: the server answers `ClientStatusCode.Fail`, not the
  `ClientStatusCode.InvalidNodeState` that `IgniteManager.IsTransient` expected, so calls had failed after 0.1 s (Ignite
  2.18.0). The strongest argument against matching the text is that it can change without notice; the retry would then
  be lost again, which the integration test notices (2026-12-30).

Implemented in 2.19.0, authorized by the maintainer before acceptance: the retry helper, the deprecation and the refusal
of invalid true/false keys on 2026-11-30, the fixes on the dates above.

For the refused certificates, the maintainer chose a table of the messages, their causes and solutions in
`docs/client.md` on 2026-12-30 (Tier 4); each row was reproduced, except the unreachable revocation list. The
alternative, a stream factory of the library's own that logs the reason, would make the library own security code that
Ignite.NET owns today, and change the type of `SslStreamFactory` in the returned configuration.

Measured for `docs/client.md` (Ignite 2.18.0, 2026-12-25):

* Getting the cache again before every read took 698 instead of 398 µs with one caller, and 94 instead of 64 µs per read
  with 16.
* After a node's container was replaced and had another address, a client failed for the 180 s observed, although the
  name already led to the new address; through an address that stayed, it was back in 2 s. The library does not create a
  new client by itself: the caches that applications keep belong to the old one, and would fail all the same.
* The package leaves Ignite's jars out on purpose, as thin clients do not need them; a thick client needs a reference of
  the application's own to `Apache.Ignite`.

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
