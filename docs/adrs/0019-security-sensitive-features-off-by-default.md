---
id: ADR-0019
status: Proposed
date: 2026-11-30
decides: "defaults of TLS, REST and peer code loading in the server"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ]
supersedes: [ ]
superseded-by: ""
---

# Keep TLS, REST and peer code loading off by default

## Context and Problem Statement

Since 2.19.0, node-to-node TLS (`USE_SSL`) and thin-client TLS (`USE_CLIENT_SSL`) are off by default and the image has
no sample keystores; REST and the TCP binary protocol (`REST_ENABLED`) and peer assembly and class loading are off
(Security and defaults in `docs/upgrading.md`, `IgniteServerSettings.PeerClassLoadingEnabled`,
`IgniteServerSettings.PeerAssemblyLoading`, `IgniteServerSettings.ToSpringConfigXmlPlaceholders`). The server logs a
warning when `USE_SSL` is off or peer assembly loading is on (`IgniteServerHostedService.LogSecurityWarnings`).

This record documents a decision the code already embodies (existing-system map, D19); it changes nothing. Accepting it
makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* TLS off (no default certificates), REST and peer loading off, with warnings
* TLS on with bundled sample certificates (as before 2.19.0)
* TLS required: the server refuses to start without stores

## Decision Outcome

Chosen option: "TLS off, REST and peer loading off, with warnings", because shipped sample keys would
be public keys in production, a required TLS would break the quick start, and REST (plain HTTP, Jetty 11) and peer
loading (remote code execution between nodes) are attack surface most deployments do not need.

### Consequences

* Good, because no publicly known keys in the image
* Good, because less exposed surface by default
* Bad, because by default nodes join and clients connect unencrypted, and any host reaching 47500/47100 can join (Network security in `docs/configuration.md`): the Helm chart restricts those ports with a NetworkPolicy by default; other deployments must enable TLS or restrict them
* Bad, because outside the chart, secure deployment depends on operators heeding warnings

### Confirmation

`IgniteServerSettingsTests.Defaults_SecureAndObservable`; integration tests
`Rest_IsOffByDefault_AndServesRequestsWhenEnabled` and `PeerClassLoading_IsOffByDefault`.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D19)
- `docs/upgrading.md` (Security and defaults)
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `src/AspNetCore.IgniteServer/IgniteServerHostedService.cs`
- `SECURITY.md` (Securing Your Deployment)
