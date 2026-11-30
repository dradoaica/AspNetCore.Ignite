---
id: ADR-0030
status: Proposed
date: 2026-11-30
decides: "default protection of the discovery and communication ports"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0019, ADR-0023, ADR-0024 ]
supersedes: [ ]
superseded-by: ""
---

# Restrict the cluster ports by default in the Helm chart

## Context and Problem Statement

Ignite 2 does not authenticate nodes: any host that reaches the discovery (47500) and communication (47100) ports can
join the cluster and read its data (`docs/configuration.md`, Network security). Node TLS (`USE_SSL`) is off by default
and the image ships no certificates (ADR-0019); the chart's NetworkPolicy was off by default too. The only protection by
default was a warning in the log and in the chart's notes. `docs/kubernetes.md` already recommends a NetworkPolicy that
admits 47500/47100 from the cluster's own pods only. What should protect these ports by default? (Repository audit,
finding 5; existing-system map, Risk 10.)

## Decision Drivers

* The production path (the chart) must not let any pod join the cluster by default.
* The Docker quick start keeps working without certificates (ADR-0019's reason for TLS off).
* Existing chart installations keep working on upgrade: clients and monitoring still reach 10800 and 9464.
* No certificate management forced on users.

## Considered Options

* Warnings only (today)
* Require node TLS in the server, with an explicit opt-out setting
* Create an ingress NetworkPolicy by default in the chart, for the cluster ports only
* Both: node TLS required and the NetworkPolicy by default

## Decision Outcome

Chosen option (proposed): "Create an ingress NetworkPolicy by default in the chart, for the cluster ports only", because
it protects the production path without certificates, leaves the image and its quick start as they are, and keeps
clients working: the policy admits 47500 and 47100 from the release's own pods only, and 10800 and 9464 from anywhere
(narrowed with `networkPolicy.ingress`), as the example in `docs/kubernetes.md` does. It restricts ingress only, so
outbound traffic (e.g., to the OTLP collector or extra beans' data sources) is unchanged.

### Consequences

* Good, because, in the chart, a pod outside the release can no longer join the cluster by default.
* Good, because nothing changes for Docker users or for clients.
* Bad, because it protects only clusters whose network plugin enforces NetworkPolicies (kind's default one does since
  kind v0.24.0, through kube-network-policies; which plugins to support is unverified – please confirm); the server
  still warns when `USE_SSL` is off.
* Bad, because the chart's `networkPolicy` defaults change (`create: true`, ingress only): a chart change in the other
  repository (ADR-0023), released with a note for installations that already define their own policy.
* Bad, because traffic between nodes stays unencrypted unless `USE_SSL` is set.
* Bad, because thick clients outside the release (client nodes, e.g., `IgniteClientFactory.ConnectAsClient` with an
  `IgniteConfiguration`, which `docs/client.md` documents) join through 47500 and 47100 too, so the default policy
  blocks them: they need a `networkPolicy.ingress` rule, with an example in `docs/kubernetes.md` (the chart's values
  and `docs/client.md` point to it).
* Bad, because an installation that already had `networkPolicy.create: true` loses its egress rules unless it sets
  `networkPolicy.restrictEgress: true` (`docs/upgrading.md`, Helm chart).

### Confirmation

`helm lint`, and `helm template` of the default, of REST with restricted egress, of custom ingress rules and of the
policy off. The chart job (`.github/workflows/tests.yml`, chart) installs with the policy on and passes `helm test`; a
test pod outside the release cannot reach 47500. kind enforces NetworkPolicies since v0.24.0 (release notes:
"Out-of-the-box support for network policy via sigs.k8s.io/kube-network-policies"), so the chart job exercises the
policy where the runner's kind is that recent (its version is not checked).

## Pros and Cons of the Options

### Warnings only (today)

* Good, because nothing changes.
* Bad, because the default chart installation lets any pod join.

### Require node TLS in the server, with an explicit opt-out setting

* Good, because it encrypts and authenticates by certificate everywhere.
* Bad, because every user, the quick start included, must provide certificates or set a new opt-out setting (a contract
  change, ADR-0006), and rotation becomes mandatory operations work.

### Create an ingress NetworkPolicy by default in the chart, for the cluster ports only

* Good, because it needs no certificates and no image change.
* Bad, because it depends on the network plugin, and does not encrypt.

### Both

* Good, because it is the strongest default.
* Bad, because it has the costs of both.

## More Information

The management port (9464) keeps its exposure: reachable from anywhere, as probes and scrapers need. Independent of
the Apache Ignite version.

The helm-charts repository's `ignite` chart (Apache Ignite's own image) follows the same default from its 2.19.5: an
ingress-only NetworkPolicy that admits the cluster ports from the release's pods only, and its thin client, REST (which
the kubelet probes) and TCP binary ports, and metrics, from anywhere; egress only with `networkPolicy.restrictEgress`.

Implemented on `release/2.19.0` while this record is `Proposed`: the maintainer authorized implementation before
acceptance on 2026-11-30, as the decision-record gate binds from the move to `main` onward. Acceptance remains the
maintainer's.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (Risks, 10)
- `docs/initial-product-specs/product-intent.md` (section 8)
- `docs/configuration.md` (Network security)
- `docs/kubernetes.md` (NetworkPolicy example)
- `.github/workflows/tests.yml` (chart job)
- ADR-0019
- ADR-0023
- ADR-0024
