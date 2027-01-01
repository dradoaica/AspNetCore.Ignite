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
configure the discovery itself, but its `ipFinder` is used only with `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false` and no
`CLUSTER_ENDPOINTS`: the resulting configuration is then checked instead (`IgniteConfigurationFactory.ApplyDiscovery`),
and a multicast IP finder is accepted. Otherwise the endpoints of the settings replace it: `CLUSTER_ENDPOINTS`, or, with
a warning, the node's own address (Usage in `docs/configuration.md`).

This records an existing decision (existing-system map, D8); accepting it makes it binding.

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
* Bad, because nodes that share a `-ConfigFile` with an `ipFinder`, but keep the default
  `USE_TCP_DISCOVERY_STATIC_IP_FINDER=true`, form one-node clusters too: the server warns, but starts
* Bad, because `K8S_NAMESPACE` and `K8S_SERVICE_NAME` alone do not turn Kubernetes discovery on, so such a pod forms a
  one-node cluster too: the server warns, but starts
* Bad, because Kubernetes discovery needs a Role to read endpoints, an API that Kubernetes deprecates (Endpoints API in
  `docs/kubernetes.md`)
* Bad, because nodes use IPv4 only (`-Djava.net.preferIPv4Stack=true` in `IgniteConfigurationFactory.CreateDefault`, and
  `DnsUtils` for a node's own endpoint): on a network with only IPv6, they find each other only with that option turned
  off and `CLUSTER_ENDPOINTS` (`EXTRA_JVM_OPTS` in `docs/configuration.md`)

### Confirmation

Settings and configuration factory unit tests (among them
`IgniteConfigurationFactoryTests.AConfigurationFileWithoutDiscovery_IsRefused_WhenNothingElseConfiguresIt` and
`IgniteConfigurationFactoryTests.ConfigurationFile_Discovery_WithTheDefaultStaticDiscovery` and
`IgniteConfigurationFactoryTests.KubernetesSettings_ThatTheStaticDiscoveryIgnores_AreWarnedAbout`); the chart job runs a
two-node cluster with Kubernetes discovery in kind (job `chart` of `.github/workflows/tests.yml`).

## More Information

Fixed within this decision (Tier 3), in 2.19.0, authorized by the maintainer before acceptance:

* With `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false`, a `-ConfigFile` without a discovery is refused before the JVM starts
  (2026-12-23).
* A warning names the settings that use the `ipFinder` of a `-ConfigFile` when the node's own address replaces it: two
  nodes with such a file ran as two clusters, whose data diverged. Keeping the file's finder instead would change the
  documented precedence (Tier 1) (2026-12-24).
* The node's own endpoint is the address and port it binds, also when a `-ConfigFile` sets them (2026-12-24).
* A warning says that `K8S_NAMESPACE` or `K8S_SERVICE_NAME` has no effect with the default
  `USE_TCP_DISCOVERY_STATIC_IP_FINDER=true` (2027-01-01). Turning Kubernetes discovery on by these settings instead
  would change the contract (Tier 1), and a refusal would stop servers that run as a single node on purpose.

Networks with only IPv6: two nodes with `CLUSTER_ENDPOINTS` formed a cluster only with
`EXTRA_JVM_OPTS=-Djava.net.preferIPv4Stack=false`; their ports then answered over IPv6 (Ignite 2.18.0, 2026-12-24).
Kubernetes discovery on such a network is unverified.

Open: the Kubernetes IP finder reads the deprecated Endpoints API; to revisit with Ignite upgrades (existing-system map,
Risk 8).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D8)
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `src/AspNetCore.IgniteServer/config/spring-config.xml`
- `docs/configuration.md` (Node, memory and discovery; JVM, timeouts, thread pools and storage paths)
- `docs/kubernetes.md`
- ADR-0005
