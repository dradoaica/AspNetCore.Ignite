---
id: ADR-0027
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
and the image ships no certificates (ADR-0019), and the chart's NetworkPolicy was off by default too: the only
protection was a warning in the log and in the chart's notes. What should protect these ports by default
(existing-system map, Risk 10)?

## Decision Drivers

* The production path, the chart, must not let any pod join the cluster by default.
* The Docker quick start keeps working without certificates.
* Existing installations keep working on upgrade: clients and monitoring still reach 10800 and 9464.

## Considered Options

* Warnings only (until 2.19.0): the default chart installation lets any pod join
* Node TLS required by the server, with an opt-out setting: every user, the quick start included, must provide
  certificates or set a new setting (a contract change, ADR-0006), and rotation becomes mandatory
* An ingress NetworkPolicy by default in the chart, for the cluster ports only
* Both: the costs of both

## Decision Outcome

Chosen option: "An ingress NetworkPolicy by default in the chart, for the cluster ports only", because it protects the
production path without certificates and without changing the image: it admits 47500 and 47100 from the release's own
pods only, and 10800 and 9464 from anywhere (narrowed with `networkPolicy.ingress`), as the example in
`docs/kubernetes.md` does. Egress is unchanged (e.g., to an OTLP collector), unless `networkPolicy.restrictEgress` is
set.

### Consequences

* Good, because, in the chart, a pod outside the release can no longer join the cluster by default
* Good, because nothing changes for Docker users or for clients
* Bad, because it protects only clusters whose network plugin enforces NetworkPolicies (which plugins to support is
  unverified – please confirm); the server still warns when `USE_SSL` is off, and traffic between nodes stays
  unencrypted without it
* Bad, because thick clients outside the release (client nodes, e.g., `IgniteClientFactory.ConnectAsClient` with an
  `IgniteConfiguration`) also join through 47500 and 47100, so they need a `networkPolicy.ingress` rule; the example is
  in `docs/kubernetes.md`, and the chart's values and `docs/client.md` point to it
* Bad, because the chart's `networkPolicy` defaults change (`create: true`, ingress only), a release note in the other
  repository (ADR-0023): an installation that already had `networkPolicy.create: true` loses its egress rules unless it
  sets `networkPolicy.restrictEgress: true` (`docs/upgrading.md`, Helm chart)

### Confirmation

`helm lint`, and `helm template` of the default, of REST with restricted egress, of custom ingress rules and of the
policy off. The chart job (`.github/workflows/tests.yml`, chart) installs with the policy on and passes `helm test`; a
test pod outside the release cannot reach 47500. kind enforces NetworkPolicies from v0.24.0 on (release notes:
"Out-of-the-box support for network policy via sigs.k8s.io/kube-network-policies"), so the job exercises the policy
where the runner's kind is that recent (its version is not checked).

## More Information

The helm-charts repository's `ignite` chart (Apache Ignite's own image) follows the same default from its 2.19.5: the
cluster ports from the release's pods only; its thin client, REST (which the kubelet probes), TCP binary and metrics
ports from anywhere; egress only with `networkPolicy.restrictEgress`.

Implemented on `release/2.19.0` while this record is `Proposed`: the maintainer authorized implementation before
acceptance on 2026-11-30, as the decision-record gate binds from the move to `main` onward. Acceptance remains the
maintainer's. Independent of the Apache Ignite version.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (Risks, 10)
- `docs/initial-product-specs/product-intent.md` (section 8)
- `docs/configuration.md` (Network security)
- `docs/kubernetes.md` (NetworkPolicy example)
- `.github/workflows/tests.yml` (chart job)
- ADR-0019
- ADR-0023
- ADR-0024
