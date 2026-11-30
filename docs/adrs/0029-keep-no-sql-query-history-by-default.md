---
id: ADR-0029
status: Proposed
date: 2026-11-30
decides: "default of SQL_QUERY_HISTORY_SIZE in the server"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0006, ADR-0010 ]
supersedes: [ ]
superseded-by: ""
---

# Keep no SQL query history by default in the server

## Context and Problem Statement

The node that applies a new `IGNITE_USER_PASSWORD` runs `ALTER USER … WITH PASSWORD '…'` (ADR-0010). Ignite keeps each
node's recent SQL queries, statement text included, in `SYS.SQL_QUERIES_HISTORY`, which every authenticated user can
read, until the node restarts (`docs/configuration.md`, Authentication). `SQL_QUERY_HISTORY_SIZE` was unset by default,
so the server kept Ignite's default of 1000 queries
(`src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs:91-92`). The Helm chart already set it to 0; Docker and
other deployments of the image did not. Should the server's default change? (Repository audit, finding 3;
existing-system map, Risk 12.)

## Decision Drivers

* A password must not be readable by other database users.
* One secure default for the image and the chart.
* Diagnostics through the SQL history stay possible on request.

## Considered Options

* Keep Ignite's default history (today)
* Keep no history by default (`SQL_QUERY_HISTORY_SIZE` defaults to 0), as the chart does
* Keep the history, and restart the node after each password change

## Decision Outcome

Chosen option (proposed): "Keep no history by default", because it closes the leak for every deployment with one
default, matches the chart, and leaves the history one setting away for those who use it.

### Consequences

* Good, because no new password is left readable in `SYS.SQL_QUERIES_HISTORY`.
* Good, because the image and the chart behave the same.
* Bad, because deployments that read `SYS.SQL_QUERIES_HISTORY` must now set `SQL_QUERY_HISTORY_SIZE`: a changed
  default of the configuration contract (ADR-0006), so `docs/upgrading.md` and the release's change record list it.
* Neutral, because the chart passes the setting always, an empty `sqlQueryHistorySize` as `SQL_QUERY_HISTORY_SIZE=""`,
  which the server reads as unset: the chart's empty value keeps meaning Ignite's default (1000), as it documents.

### Confirmation

The unit tests `SqlQueryHistorySize_IsZeroByDefault_EmptyForIgnitesDefault_AndNotNegative` and
`SqlQueryHistorySize_IsZeroByDefault_AndIgnitesDefaultWhenUnset`; the integration test
`SqlQueryHistorySize_Zero_KeepsNoHistory`; `docs/configuration.md` states the new default.

## Pros and Cons of the Options

### Keep Ignite's default history (today)

* Good, because nothing changes for anyone.
* Bad, because the password stays readable until the next restart, outside the chart.

### Keep no history by default

* Good, because it is a one-line default change.
* Bad, because SQL diagnostics need an explicit setting.

### Keep the history, and restart the node after each password change

* Good, because the history stays on.
* Bad, because it relies on an operator step, and the password is readable until then.

## More Information

Independent of the Apache Ignite version. The chart sets the same value already (its `sqlQueryHistorySize: 0`).

Implemented on `release/2.19.0` while this record is `Proposed`: the maintainer authorized implementation before acceptance on 2026-11-30, as the decision-record gate binds from the move to `main` onward. Acceptance remains the maintainer's.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (Risks, 12)
- `docs/initial-product-specs/product-intent.md` (section 8)
- `docs/configuration.md` (Authentication)
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- ADR-0006
- ADR-0010
