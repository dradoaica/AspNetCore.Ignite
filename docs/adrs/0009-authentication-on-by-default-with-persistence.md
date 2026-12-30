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

This records an existing decision (existing-system map, D9); accepting it makes it binding.

## Considered Options

* Authentication on by default, forcing persistence
* Authentication off by default (in-memory by default)
* Authentication on, with persistence only when `PERSISTENCE_ENABLED` is set (not possible in Ignite 2, which stores
  users on disk)

## Decision Outcome

Chosen option: "Authentication on by default, forcing persistence", because an image that accepts
anonymous clients by default is unsafe, and Ignite 2 cannot authenticate without persistence.

### Consequences

* Good, because clients must authenticate by default
* Good, because users survive restarts
* Bad, because the default image is a persistent cluster (baseline, activation, lost-partition semantics), which
  surprises users who expect an in-memory cache
* Bad, because without a volume, data lives in the container layer, or in an `emptyDir` in the chart (the chart warns in
  its notes)
* Bad, because every node by default needs disk for a WAL, however little data it has: 10 segments of 256 MB (the
  server's segment size, `IgniteConfigurationFactory.CreateDefault`) and an archive of up to 1 GB. A node that runs out
  of disk halts (exit code `130`), and halts again at every start until there is space. A `-ConfigFile` can make the WAL
  smaller (Persistent Mode in `docs/configuration.md`)
* Bad, because the layout of the stored rows depends on the page eviction mode, although a persistent region evicts
  nothing: every persistent node must keep `Random2Lru`, the mode of servers up to 2.18, and Ignite warns at every start
  that it has no effect (`IgniteConfigurationFactory.ApplyStorage`)
* Bad, because the default `ignite` user keeps its well-known password until `IGNITE_USER_PASSWORD` sets another one
  (warned, `IgniteServerHostedService.LogSecurityWarnings`)
* Good, because the chart does not fall back to the default password when somebody else provides the Secret
  (`authentication.existingSecret.name`, or `authentication.manageSecret=false`): the pods wait until it exists
* Neutral, because authentication can be turned off, which opens all data to whoever reaches the thin client port: the
  server warns about it, unless clients need a certificate (`USE_CLIENT_SSL` with `SSL_CLIENT_AUTH`)

* Bad, because data that the default keeps on disk needs a backup, which is the operator's to take (Backup and restore
  in `docs/configuration.md`)

### Confirmation

`IgniteConfigurationFactoryTests.Authentication_EnablesPersistence`;
`IgniteConfigurationFactoryTests.PageEviction_PersistentRegionsKeepTheLayoutOfStoredData`; the `chart-upgrade` job of
the Tests workflow (`upgrade-test`), which reads data that a 2.18 node wrote to its data files;
`IgniteServerSettingsTests.Defaults_SecureAndObservable`;
`IgniteServerHostedServiceTests.SecurityWarnings_FollowTheConfigurationFileToo`;
`IgniteServerHostedServiceTests.DefaultPassword_IsWarnedAbout_AlsoWhenItIsSet`;
`IgniteServerHostedServiceTests.DisabledAuthentication_IsWarnedAbout_UnlessClientsNeedACertificate`;
the integration test `Snapshot_RestoresADestroyedCache`.

## More Information

Fixed within this decision, in 2.19.0, authorized by the maintainer before acceptance:

* The warning about the default password follows the configuration of the node (2026-12-23), and also comes with
  `IGNITE_USER_PASSWORD=ignite` (2026-12-25) (Tier 3).
* A server without authentication warns too. The strongest argument against is that whoever turns authentication off
  knows it; but that is also the documented way to keep data in memory only (Examples in `docs/configuration.md`), where
  the open port is a side effect (Tier 3, 2026-12-30).
* Persistent regions always have `Random2Lru`, whatever `PAGE_EVICTION_MODE` says (Tier 1, as it decides how stored data
  is read; 2026-12-25). With any other mode, Ignite stores the cache id in each row
  (`CacheGroupContext.storeCacheIdInDataPage`) and takes the rows of 2.18 servers for corrupted: with `Disabled`, an
  upgraded node halted at every start, and a table's rows were lost for good (2.19.0-rc1). The strongest argument
  against is that it keeps a warning and 4 bytes per row for the sake of old data; but the settings do not show the mode
  of existing data, so a second mode would need a choice at every upgrade, and a wrong one loses data.
* In chart 2.19.4, `authentication.manageSecret=false` requires the Secret (Tier 3, 2026-12-30). Before, the pods
  started without it, so a password in `authentication.igniteUserPassword` was ignored and the default one stayed; only the
  server's log warned. Checked by rendering the chart.

The disk space of the WAL, measured on Ignite 2.18.0 (2026-12-24): a node with 45 MB of data wrote 3 GB of WAL and
archive (450 MB with 4 segments of 64 MB and an archive of 256 MB); on a volume of 1 GB, it halted after 146 MB of
writes.

Up to Ignite 2.18, a JDBC client of a protocol version before 2.5.0 connected to port 10800 without credentials, even
with authentication enabled; Ignite 2.19 rejects it (its release notes, SSL and security). No setting turns JDBC off for
2.19.0, as it would only close a gap that the release no longer has. Until a cluster runs 2.19.0, port 10800 admits
trusted hosts only (`docs/upgrading.md`, `SECURITY.md`). Proposed, for the maintainer's review.

Backup and restore (Tier 3 and 4, 2026-12-30, authorized by the maintainer before acceptance): the steps in
`docs/configuration.md` were run on a new two-node cluster after all volumes were lost (Ignite 2.18.0). The page had
left out the confirmation that `control.sh --snapshot restore` asks for, on which a script hangs, that every node of the
baseline needs its own part of the snapshot, and that the caches must not exist, which applications recreate on first
use. `Snapshot_RestoresADestroyedCache` runs the commands on one node; no test covers several nodes or SSL.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D9)
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `docs/configuration.md` (Authentication and SSL; Persistent Mode; Examples)
- `.github/workflows/tests.yml` (`chart-upgrade`)
- `scripts/ignite-run-inmem.sh`
