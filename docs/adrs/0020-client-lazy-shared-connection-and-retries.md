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
client's reads (`RetryLimit`); waits grow 2, 4, 8, 16, then 30 seconds (`src/AspNetCore.Ignite/IgniteManager.cs:156-273`,
`src/AspNetCore.Ignite/IgniteClientFactory.cs:62-73`). The retries are the library's own (`IgniteManager.Retry` and
`RetryAsync`); the blocking `GetOrCreateCacheClient` and `DestroyCache` are obsolete in favor of their async members.

This record documents a decision the code already embodies (existing-system map, D20); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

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
* Bad, because the obsolete blocking members still block for up to about 90 s by default until their removal in the next major version (`docs/client.md`)
* Bad, because a health check that gives up after its timeout leaves its thread-pool thread waiting for the cluster's answer up to the socket timeout (`IgniteHealthCheck.CheckHealthAsync`): a few threads while a cluster hangs

### Confirmation

`IgniteManagerTests` (transient classification, delays, shared connection, the retry helpers),
`IgniteHealthCheckTests`; integration test `IgniteManager_CreatesUsesAndDestroysCaches`.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D20)
- `src/AspNetCore.Ignite/IgniteManager.cs`
- `src/AspNetCore.Ignite/Options/IgniteClientOptions.cs`
- `docs/client.md`
- `docs/architecture.md` (Client library)
- ADR-0003
