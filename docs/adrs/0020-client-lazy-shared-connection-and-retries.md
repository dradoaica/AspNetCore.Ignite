---
id: ADR-0020
status: Proposed
date: 2026-11-30
decides: "connection and retry model of the client library"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0003 ]
supersedes: [ ]
superseded-by: ""
---

# Connect the client lazily, share one connection attempt, and retry at three levels

## Context and Problem Statement

Applications resolve `IIgniteManager` at start, possibly before the cluster is up. `IgniteManager`
connects on first use, shares one connection attempt among concurrent callers, and retries at three levels:
connecting (`ConnectRetryCount`), its own operations on transient failures (`OperationRetryCount`), and the thin
client's reads (`RetryLimit`); waits grow 2, 4, 8, 16, then 30 seconds (`IgniteManager`,
`IgniteClientFactory.GetIgniteClientConfiguration`). The retries are the library's own (`IgniteManager.Retry` and
`RetryAsync`); the blocking `GetOrCreateCacheClient` and `DestroyCache` are obsolete in favor of their async members.
The options come from a configuration section, a delegate, or the flat `ASPNETCORE_IGNITE_*` keys; a true/false key
takes only `true` or `false` (or nothing), and another value fails when the options are first read, naming the key, as
an invalid server setting does (`IgniteClientOptions.ApplyConfigurationKeys`).

This record documents a decision the code already embodies (existing-system map, D20); it changes nothing. Accepting it
makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* Lazy shared connection, three retry levels
* Connect during dependency injection, no library retries
* Retries left to the application

## Decision Outcome

Chosen option: "Lazy shared connection, three retry levels", because an application can
start before the cluster, a cluster that is not active yet is a transient state, and other server errors surface at
once instead of after retries.

### Consequences

* Good, because no thread per waiting caller in async code; the health check shares the attempt
* Good, because only transient failures are retried (`IgniteManager.IsTransient`)
* Good, because a mistyped true/false key (e.g., `ASPNETCORE_IGNITE_USE_SSL=1`) fails at once with the key named,
  instead of leaving the setting off until a connection fails after its retries
* Bad, because the obsolete blocking members still block for up to about 90 s by default until their removal in the next major version (`docs/client.md`)
* Bad, because a health check that gives up after its timeout leaves its thread-pool thread waiting for the cluster's answer up to the socket timeout (`IgniteHealthCheck.CheckHealthAsync`): a few threads while a cluster hangs

### Confirmation

`IgniteManagerTests` (transient classification, delays, shared connection, the retry helpers),
`IgniteHealthCheckTests`, `IgniteClientOptionsTests` (flat keys, invalid true/false values); integration test
`IgniteManager_CreatesUsesAndDestroysCaches`.

## More Information

The refusal of invalid true/false keys was added on `release/2.19.0` while this record is `Proposed`: the maintainer
authorized implementation before acceptance on 2026-11-30, as the decision-record gate binds from the move to `main`
onward. Acceptance remains the maintainer's.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D20)
- `src/AspNetCore.Ignite/IgniteManager.cs`
- `src/AspNetCore.Ignite/Options/IgniteClientOptions.cs`
- `docs/client.md`
- `docs/architecture.md` (Client library)
- ADR-0003
