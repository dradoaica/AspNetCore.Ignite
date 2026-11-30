---
id: ADR-0009
status: Proposed
date: 2026-11-30
decides: "default authentication of the server and its effect on persistence"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ]
supersedes: [ ]
superseded-by: ""
---

# Enable authentication by default, which turns on native persistence

## Context and Problem Statement

Ignite 2 authenticates thin clients, JDBC and REST only when authentication is on, and stores its users
on disk, so authentication needs a persistent data region. `ENABLE_AUTHENTICATION` defaults to `true`, and the server
turns persistence on whenever authentication or `PERSISTENCE_ENABLED` is set, never off
(`src/AspNetCore.IgniteServer/IgniteServerSettings.cs:83-84`, `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs:375-380`).

This record documents a decision the code already embodies (existing-system map, D9); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* Authentication on by default, forcing persistence
* Authentication off by default (in-memory by default)
* Authentication on, with persistence only when `PERSISTENCE_ENABLED` is set (not possible in Ignite 2, which stores users on disk)

## Decision Outcome

Chosen option: "Authentication on by default, forcing persistence", because an image that accepts
anonymous clients by default is unsafe, and Ignite 2 cannot authenticate without persistence.

### Consequences

* Good, because clients must authenticate by default
* Good, because users survive restarts
* Bad, because the default image is a persistent cluster (baseline, activation, lost-partition semantics), which surprises users who expect an in-memory cache
* Bad, because without a volume, data lives in the container layer, or in an `emptyDir` in the chart (the chart warns in its notes)
* Bad, because the default `ignite` user keeps its well-known password until `IGNITE_USER_PASSWORD` is set (warned)

### Confirmation

`IgniteConfigurationFactoryTests.Authentication_EnablesPersistence`;
`IgniteServerSettingsTests.Defaults_SecureAndObservable`.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D9)
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `docs/configuration.md` (Authentication and SSL)
