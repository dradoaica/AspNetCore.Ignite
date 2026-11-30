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

With authentication, Ignite's `ignite` user starts with the password `ignite`. The server makes
`IGNITE_USER_PASSWORD` its password after activation: it connects as a thin client to its own connector only
(loopback, or an address of this machine), and runs `ALTER USER` through a temporary cache; it tries the most likely
current password first, with `IGNITE_USER_PREVIOUS_PASSWORD` for rotation (`src/AspNetCore.IgniteServer/IgniteUserPasswordManager.cs:38-110`,
`:112-177`). A failure is logged and does not stop the node (`src/AspNetCore.IgniteServer/ClusterActivator.cs:93-105`).

This record documents a decision the code already embodies (existing-system map, D10); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* The node applies the password through its own connector, a failure logged only
* An operator applies it (e.g., with the control utility or SQL)
* A separate job or init container applies it (unverified – please confirm)

## Decision Outcome

Chosen option: "The node applies the password through its own connector", because the password then
follows the deployment's secret with no extra step, and connecting only to the node itself keeps the password away from
other nodes, whose certificates the self-connection does not validate.

### Consequences

* Good, because password rotation is a configuration change
* Good, because the password never travels to another host
* Bad, because the `ALTER USER` statement stays in `SYS.SQL_QUERIES_HISTORY` until restart unless the history is off (`docs/configuration.md:254-256`)
* Bad, because a failed change leaves the node running and ready with its current, possibly default, password (existing-system map, Risk 11)
* Bad, because clients must switch password with the rollout

### Confirmation

`IgniteUserPasswordManagerTests`; the integration tests
`DefaultUserPassword_IsChangedOnStartup` and `PasswordRotation_ReplacesThePreviousPassword`.

## More Information

Open: whether a failed password change should fail readiness or the start (existing-system map, Risk 11), and whether the image should keep no SQL history by default, as the chart does (Risk 12); both wait for the security baseline of `docs/initial-product-specs/product-intent.md` (section 8). A change to either would supersede this record: ADR-0028 (stop the server) and ADR-0029 (no SQL history by default) propose them.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D10)
- `src/AspNetCore.IgniteServer/IgniteUserPasswordManager.cs`
- `src/AspNetCore.IgniteServer/ClusterActivator.cs`
- `docs/configuration.md` (Authentication)
- `docs/architecture.md` (Cluster maintenance on the node)
- ADR-0009
