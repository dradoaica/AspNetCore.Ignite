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
finder reads the endpoints of a headless Service (`IgniteServerSettings.UsesKubernetesDiscovery`,
`IgniteConfigurationFactory.ApplyDiscovery`, `discoverySpi` in `src/AspNetCore.IgniteServer/config/spring-config.xml`).
Settings that would fall back to multicast are refused (`IgniteServerSettings.ValidateCluster`). A `-ConfigFile` may
configure the discovery itself, so with one, the resulting configuration is checked instead
(`IgniteConfigurationFactory.ApplyDiscovery`); a file that names a multicast IP finder is accepted.

This record documents a decision the code already embodies (existing-system map, D8); accepting it
makes it binding.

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
* Bad, because pods without the Kubernetes settings form one-node clusters (`docs/kubernetes.md`)
* Bad, because Kubernetes discovery needs a Role to read endpoints, an API that Kubernetes deprecates (Endpoints API in
  `docs/kubernetes.md`)

### Confirmation

Settings and configuration factory unit tests (among them
`IgniteConfigurationFactoryTests.AConfigurationFileWithoutDiscovery_IsRefused_WhenNothingElseConfiguresIt`); the chart
job runs a two-node cluster with Kubernetes discovery in kind (job `chart` of `.github/workflows/tests.yml`).

## More Information

Fixed within this decision (Tier 3): with `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false`, a `-ConfigFile` without a
discovery was accepted, and the node failed in Java or fell back to multicast, which finds no other pods. It is now
refused before the JVM starts. Implemented in 2.19.0, authorized by the maintainer on 2026-12-23 before acceptance,
which remains the maintainer's (the decision-record gate binds from `main` onward).

Open: the Kubernetes IP finder reads the Endpoints API, which Kubernetes deprecates; to revisit with Ignite upgrades
(Endpoints API in `docs/kubernetes.md`; existing-system map, Risk 8).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D8)
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `src/AspNetCore.IgniteServer/config/spring-config.xml`
- `docs/kubernetes.md`
- ADR-0005
