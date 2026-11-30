---
id: ADR-0010
status: Proposed
date: 2026-11-30
decides: "how the password of the ignite user is set and rotated"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0009 ]
supersedes: [ ]
superseded-by: ""
---

# Let each node apply IGNITE_USER_PASSWORD through a thin client to its own connector

## Context and Problem Statement

With authentication, Ignite's `ignite` user starts with the password `ignite`. The server makes `IGNITE_USER_PASSWORD`
its password after activation: it connects as a thin client to its own connector only (loopback, or an address of this
machine), and runs `ALTER USER` through a temporary cache; it tries the most likely current password first, with
`IGNITE_USER_PREVIOUS_PASSWORD` for rotation (`IgniteUserPasswordManager.Apply`,
`IgniteUserPasswordManager.GetThinClientEndpoint`). A password that cannot be applied stops the server with exit code 1
(`ClusterActivator.ActivateAsync`), and the server keeps no SQL query history by default, so that the `ALTER USER`
statement does not stay readable.

This record documents a decision the code already embodies (existing-system map, D10); it changes nothing. Accepting it
makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* The node applies the password through its own connector
* An operator applies it (e.g., with the control utility or SQL)
* A separate job or init container applies it (unverified – please confirm)

## Decision Outcome

Chosen option: "The node applies the password through its own connector", because the password then
follows the deployment's secret with no extra step, and connecting only to the node itself keeps the password away from
other nodes, whose certificates the self-connection does not validate.

### Consequences

* Good, because password rotation is a configuration change
* Good, because the password never travels to another host
* Bad, because a misconfigured password (e.g., a wrong `IGNITE_USER_PREVIOUS_PASSWORD`) stops every node that starts with it, until the secret is fixed
* Bad, because with a SQL history (`SQL_QUERY_HISTORY_SIZE` above 0), the `ALTER USER` statement stays readable in `SYS.SQL_QUERIES_HISTORY` until the node restarts (`docs/configuration.md`, Authentication)
* Bad, because clients must switch password with the rollout

### Confirmation

`IgniteUserPasswordManagerTests`; the integration tests `DefaultUserPassword_IsChangedOnStartup`,
`PasswordRotation_ReplacesThePreviousPassword`, `PasswordThatCannotBeApplied_StopsTheServerWithExitCodeOne` and
`SqlQueryHistorySize_Zero_KeepsNoHistory`.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D10)
- `src/AspNetCore.IgniteServer/IgniteUserPasswordManager.cs`
- `src/AspNetCore.IgniteServer/ClusterActivator.cs`
- `docs/configuration.md` (Authentication)
- `docs/architecture.md` (Cluster maintenance on the node)
- ADR-0009
