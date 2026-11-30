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

Since 2.19.0, node-to-node TLS (`USE_SSL`) and thin-client TLS (`USE_CLIENT_SSL`) are off by default and
the image has no sample keystores; REST and the TCP binary protocol (`REST_ENABLED`) and peer assembly and class loading
are off (`docs/upgrading.md:14-19`, `src/AspNetCore.IgniteServer/IgniteServerSettings.cs:76-81`, `:268-270`). The server logs a warning when
`USE_SSL` is off or peer assembly loading is on (`src/AspNetCore.IgniteServer/IgniteServerHostedService.cs:165-191`).

This record documents a decision the code already embodies (existing-system map, D19); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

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
* Bad, because by default nodes join and clients connect unencrypted, and any host reaching 47500/47100 can join (`docs/configuration.md:230-239`); deployments must enable TLS or restrict the ports
* Bad, because secure deployment depends on operators heeding warnings (existing-system map, Risk 10)

### Confirmation

`IgniteServerSettingsTests.Defaults_SecureAndObservable`; integration tests
`Rest_IsOffByDefault_AndServesRequestsWhenEnabled` and `PeerClassLoading_IsOffByDefault`.

## More Information

Open: whether TLS should stay off by default, or the server refuse to start without it (existing-system map, Risk 10; `docs/initial-product-specs/product-intent.md`, section 8). A change would supersede this record. ADR-0030 proposes a NetworkPolicy by default in the chart instead, which keeps this record's TLS default.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D19)
- `docs/upgrading.md` (Security and defaults)
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `src/AspNetCore.IgniteServer/IgniteServerHostedService.cs`
- `SECURITY.md` (Securing Your Deployment)
