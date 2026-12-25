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
(`IgniteServerSettings.EnableAuthentication`, `IgniteConfigurationFactory.ApplyStorage`).

This record documents a decision the code already embodies (existing-system map, D9); accepting it
makes it binding.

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
* Bad, because every node by default needs disk for a WAL, however little data it has: 10 segments of 256 MB (the
  server's segment size, `IgniteConfigurationFactory.CreateDefault`) and an archive of up to 1 GB. A node that runs out
  of disk halts (exit code `130`), and halts again at every start until there is space. A `-ConfigFile` can make the WAL
  smaller (Persistent Mode in `docs/configuration.md`)
* Bad, because the default `ignite` user keeps its well-known password until `IGNITE_USER_PASSWORD` sets another one
  (warned, `IgniteServerHostedService.LogSecurityWarnings`)

### Confirmation

`IgniteConfigurationFactoryTests.Authentication_EnablesPersistence`;
`IgniteServerSettingsTests.Defaults_SecureAndObservable`;
`IgniteServerHostedServiceTests.SecurityWarnings_FollowTheConfigurationFileToo`;
`IgniteServerHostedServiceTests.DefaultPassword_IsWarnedAbout_AlsoWhenItIsSet`.

## More Information

Fixed within this decision (Tier 3): the warning about the default password was missing in two cases in which the
cluster accepted that password. With `ENABLE_AUTHENTICATION=false` and a `-ConfigFile` that sets
`authenticationEnabled`, it looked at the setting only; it now follows the configuration of the node. With
`IGNITE_USER_PASSWORD=ignite`, it took any value for a password of the operator's; it now compares the value with the
default one. Implemented in 2.19.0, authorized by the maintainer on 2026-12-23 and 2026-12-25 before acceptance, which
remains the maintainer's (the decision-record gate binds from `main` onward).

Documented in 2.19.0 (Tier 4), as no document named them (measured on Ignite 2.18.0, 2026-12-24):

* The disk space of the WAL: a node with 45 MB of data wrote 3 GB of WAL and archive (450 MB with 4 segments of 64 MB
  and an archive of 256 MB). On a volume of 1 GB, a node halted after 146 MB of writes ("Failed to archive WAL
  segment"), and on each of three starts afterward. Persistent Mode in `docs/configuration.md` now names 4 GB per node.
* `scripts/ignite-run-inmem.cmd` starts a persistent node despite its name, as authentication is on by default. The
  script and Examples in `docs/configuration.md` now say how to keep the data in memory only.

Up to Ignite 2.18, a JDBC client of a protocol version before 2.5.0 connected to the client connector (10800, where
JDBC is enabled, as the server leaves Ignite's default) without credentials, even with authentication enabled; Ignite
2.19 authenticates it with empty credentials and rejects it (its 2.19.0 release notes, SSL and security; found on
2026-12-11). Images up to 2.18.x have the gap; 2.19.0 waits for Ignite 2.19.0, so it does not. No setting turns JDBC off
for 2.19.0: it would add a setting and change a default only to close a gap that the release no longer has. Until a
cluster runs 2.19.0, port 10800 admits trusted hosts only (`docs/upgrading.md`, `SECURITY.md`). Proposed, for the
maintainer's review.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D9)
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `docs/configuration.md` (Authentication and SSL; Persistent Mode; Examples)
- `scripts/ignite-run-inmem.cmd`
