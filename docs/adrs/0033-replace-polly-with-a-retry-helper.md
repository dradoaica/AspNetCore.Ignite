---
id: ADR-0033
status: Proposed
date: 2026-11-30
decides: "how the client library implements its retries"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0020, ADR-0026 ]
supersedes: [ ]
superseded-by: ""
---

# Replace Polly with a small retry helper in the client library

## Context and Problem Statement

ADR-0020 records the client's retries: connecting, and transient failures of its operations, with waits of 2, 4, 8, 16,
then 30 seconds. They used Polly 8 through its v7-style API (`Policy.Handle`, `RetryPolicy`, `AsyncRetryPolicy`), not
its v8 resilience pipelines (`IgniteManager`'s retry policies, `src/AspNetCore.Ignite/IgniteManager.cs`), and Polly was
the library's only dependency beyond Apache.Ignite and Microsoft.Extensions. The use is small: a fixed number of
attempts, a delay function and a transient-error predicate, synchronous and asynchronous. (Repository audit, finding 8;
existing-system map, Risk 18.)

## Decision Drivers

* No reliance on an API style a future Polly major could drop.
* Fewer dependencies for every application that uses the library (ADR-0026: every input is pinned and scanned).
* The same retry behavior: attempts, delays, predicate, cancellation of the async wait.

## Considered Options

* Keep Polly's v7-style API (today)
* Move to Polly's v8 API (`Polly.Core`, `ResiliencePipeline`)
* Replace Polly with a small internal retry helper

## Decision Outcome

Chosen option (proposed): "Replace Polly with a small internal retry helper", because the library uses none of Polly's
strategies beyond a counted retry, which a helper of a few dozen lines expresses with the existing `RetryDelay` and
`IsTransient`, and it removes a dependency from every user's application.

### Consequences

* Good, because one dependency less, and no exposure to Polly's API changes.
* Bad, because the library owns its retry loop: it must be tested (attempt count, delays, predicate, cancellation),
  which the existing `IgniteManagerTests` and new helper tests cover.
* Bad, because a removed package is a dependency change, listed in `docs/upgrading.md`; applications that used Polly
  only through this library must reference it themselves.

### Confirmation

`IgniteManagerTests` keep passing unchanged (transient classification, delays, shared connection, no retry of a failed
connection, cancellation); the helper's unit tests (`Retry_RetriesTransientFailures_UpToTheRetryCount`,
`Retry_ThrowsTheLastFailure_OnceTheRetriesAreUsedUp`, `Retry_DoesNotRetryAFailureThatIsNotTransient`,
`RetryAsync_RetriesTransientFailures_UpToTheRetryCount`, `RetryAsync_StopsWaitingWhenCancelled`); `Polly` is gone from
`Directory.Packages.props` and the library's project.

## Pros and Cons of the Options

### Keep Polly's v7-style API

* Good, because nothing changes.
* Bad, because the library depends on an API style Polly keeps for compatibility only (unverified – please confirm
  Polly's plans).

### Move to Polly's v8 API

* Good, because it is Polly's current API, with telemetry hooks.
* Bad, because the dependency stays, and v8 rejects a retry count of 0 (`MaxRetryAttempts` must be at least 1,
  unverified – please confirm), which the options allow today.

### Replace Polly with a small internal retry helper

* Good, because the simplest code that does the job, and one dependency less.
* Bad, because a hand-written loop instead of a well-known library.

## More Information

Independent of the Apache Ignite version.

Implemented on `release/2.19.0` while this record is `Proposed`: the maintainer authorized implementation before
acceptance on 2026-11-30, as the decision-record gate binds from the move to `main` onward. Acceptance remains the
maintainer's.

## Sources

- `src/AspNetCore.Ignite/IgniteManager.cs`
- `src/AspNetCore.Ignite/AspNetCore.Ignite.csproj`
- `Directory.Packages.props`
- ADR-0020
- ADR-0026
