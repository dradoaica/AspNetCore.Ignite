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
* Bad, because nodes that share a `-ConfigFile` with an `ipFinder`, but keep the default
  `USE_TCP_DISCOVERY_STATIC_IP_FINDER=true`, form one-node clusters too: the server warns, but starts
* Bad, because Kubernetes discovery needs a Role to read endpoints, an API that Kubernetes deprecates (Endpoints API in
  `docs/kubernetes.md`)
* Bad, because nodes use IPv4 only (`-Djava.net.preferIPv4Stack=true` in `IgniteConfigurationFactory.CreateDefault`, and
  `DnsUtils` for a node's own endpoint): on a network with only IPv6, they find each other only with that option turned
  off and `CLUSTER_ENDPOINTS` (`EXTRA_JVM_OPTS` in `docs/configuration.md`)

### Confirmation

Settings and configuration factory unit tests (among them
`IgniteConfigurationFactoryTests.AConfigurationFileWithoutDiscovery_IsRefused_WhenNothingElseConfiguresIt` and
`IgniteConfigurationFactoryTests.ConfigurationFile_Discovery_WithTheDefaultStaticDiscovery`); the chart job runs a
two-node cluster with Kubernetes discovery in kind (job `chart` of `.github/workflows/tests.yml`).

## More Information

Fixed within this decision (Tier 3):

* With `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false`, a `-ConfigFile` without a discovery was accepted, and the node failed
  in Java or fell back to multicast, which finds no other pods. It is now refused before the JVM starts.
* The node's own address replaced the `ipFinder` of a `-ConfigFile` without a word: two nodes with a file that named
  both ran as two active clusters of one node each, so their data diverged. A warning now names the settings that use
  the file's finder or other nodes (`IgniteConfigurationFactory.ApplyDiscovery`). Keeping the file's finder instead
  would change the documented precedence of the settings over the file (Tier 1).
* The node's own endpoint was the machine's address and `SPI_PORT` or 47500, also when a `-ConfigFile` bound the
  discovery elsewhere (`localPort` or `localAddress` of its `discoverySpi`, or `localhost`): the node looked for itself
  where it did not listen, and never started. The endpoint is now the address and port it binds.

Implemented in 2.19.0, authorized by the maintainer on 2026-12-23 (the first) and 2026-12-24 (the others) before
acceptance, which remains the maintainer's (the decision-record gate binds from `main` onward).

Documented in 2.19.0 (Tier 4): networks with only IPv6. On one, two nodes with `CLUSTER_ENDPOINTS` never became ready
("Failed to resolve address from IP finder"); with `EXTRA_JVM_OPTS=-Djava.net.preferIPv4Stack=false`, they formed a
cluster at once, and the thin client, communication and management ports answered over IPv6 (Ignite 2.18.0,
2026-12-24). Kubernetes discovery on such a network is unverified.

Open: the Kubernetes IP finder reads the Endpoints API, which Kubernetes deprecates; to revisit with Ignite upgrades
(Endpoints API in `docs/kubernetes.md`; existing-system map, Risk 8).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D8)
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `src/AspNetCore.IgniteServer/config/spring-config.xml`
- `docs/configuration.md` (Node, memory and discovery; JVM, timeouts, thread pools and storage paths)
- `docs/kubernetes.md`
- ADR-0005
