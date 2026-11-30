---
id: ADR-0008
status: Proposed
date: 2026-11-30
decides: "cluster discovery mechanism of the server"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0005 ]
supersedes: [ ]
superseded-by: ""
---

# Discover nodes statically by default, and through the Kubernetes API when configured

## Context and Problem Statement

Nodes must find each other. Without settings, a node is its own static discovery endpoint
(`USE_TCP_DISCOVERY_STATIC_IP_FINDER=true`); `CLUSTER_ENDPOINTS` lists others. With
`USE_TCP_DISCOVERY_STATIC_IP_FINDER=false` and neither endpoints nor `SPI_PORT`, the Spring template's Kubernetes IP
finder reads the endpoints of a headless Service (`src/AspNetCore.IgniteServer/IgniteServerSettings.cs:109-114`,
`src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs:401-439`, `src/AspNetCore.IgniteServer/config/spring-config.xml:34-47`). Multicast is refused
(`src/AspNetCore.IgniteServer/IgniteServerSettings.cs:214-225`).

This record documents a decision the code already embodies (existing-system map, D8); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* Static by default, the Kubernetes IP finder when configured
* The Kubernetes IP finder by default
* Multicast discovery (Ignite's default without an IP finder)

## Decision Outcome

Chosen option: "Static by default, the Kubernetes IP finder when configured", because a single node or a
fixed set of hosts works without Kubernetes, while the chart turns on Kubernetes discovery; multicast finds no other
pods, so it is refused.

### Consequences

* Good, because works outside Kubernetes with no API access
* Good, because misconfigured Kubernetes discovery fails at start, not silently
* Bad, because pods without the Kubernetes settings form one-node clusters (`docs/kubernetes.md:6-9`)
* Bad, because Kubernetes discovery needs a Role to read endpoints, an API that Kubernetes deprecates (`docs/kubernetes.md:100-104`)

### Confirmation

Settings and configuration factory unit tests; the chart job runs a two-node cluster with Kubernetes
discovery in kind (`.github/workflows/tests.yml:223-288`).

## More Information

Open: the Kubernetes IP finder reads the Endpoints API, which Kubernetes deprecates; to revisit with Ignite upgrades (`docs/kubernetes.md:100-104`; existing-system map, Risk 8).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D8)
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `src/AspNetCore.IgniteServer/config/spring-config.xml`
- `docs/kubernetes.md`
- ADR-0005
