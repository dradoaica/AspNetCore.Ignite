---
id: ADR-0016
status: Proposed
date: 2026-11-30
decides: "health and metrics interface of the server and its network exposure"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0027 ]
supersedes: [ ]
superseded-by: ""
---

# Serve health probes and Prometheus metrics on a separate, open, read-only Kestrel port, with optional OTLP

## Context and Problem Statement

Kubernetes needs startup, liveness and readiness probes, and operators need metrics. With `MANAGEMENT_ENABLED`
(default), the server hosts Kestrel on `MANAGEMENT_PORT` (9464) with `/health/startup`, `/health/liveness`,
`/health/readiness` and Prometheus `/metrics`, and pushes the same instruments over OTLP when
`OTEL_EXPORTER_OTLP_ENDPOINT` is set (`BuildWithManagement` in `src/AspNetCore.IgniteServer/Program.cs`,
`IgniteNodeMetrics`). It replaces the OpenCensus metrics of earlier versions (Security and defaults in
`docs/upgrading.md`). This documents a decision the code already embodies (existing-system map, D16).

The port is plain HTTP, without authentication, on all interfaces (`ListenAnyIP`): any pod that reaches it reads the
cluster's topology and cache names (label `cache`). The endpoints only read. Should the server restrict the port
(existing-system map, Risk 10)?

## Considered Options

* Kestrel endpoints on a management port, Prometheus plus optional OTLP, open and read-only
* Ignite's own REST API or JMX for health and metrics: cannot express joined, active and caught up
* TCP probes only: the same, and no metrics
* A bind-address setting (e.g., `MANAGEMENT_HOST`), default all interfaces: probes come from outside the pod, so it
  only helps outside Kubernetes, with a new setting
* Authentication on `/metrics` (e.g., a bearer token), health left open: every scraper must carry a token that needs
  rotation
* Two ports, health open and metrics on a second one: a second listener and port in the image, the chart and the docs

## Decision Outcome

Chosen option: "Kestrel endpoints on a management port, Prometheus plus optional OTLP, open and read-only", because the
probes can then express Ignite states that TCP probes and Ignite's REST API cannot, Prometheus and OTLP are what
monitoring stacks consume, probes and scrapers expect the port open, and the chart's `networkPolicy.ingress`
(ADR-0027) narrows port 9464 where cache names are sensitive.

### Consequences

* Good, because probes reflect the cluster state, and metrics need no JMX exporter
* Good, because nothing to configure for probes and scrapers; no credential to manage
* Bad, because cache names and topology are readable by any pod that reaches 9464 unless the operator narrows it;
  `SECURITY.md` and `docs/configuration.md` say how
* Bad, because a scrape reads the lost partitions of every cache while it holds the snapshot lock
  (`IgniteNodeMetrics.GetSnapshot`, `NodeSnapshot.Take`): when Ignite answers slowly, scrapes wait behind each other.
  Measured on one node (2026-11-30): a median of 9 ms without caches and 18 ms with 100; the default data region (1 GiB)
  ran out at about 200 caches before the scrape cost mattered
* Bad, because a second listener per pod
* Bad, because `/metrics` repeats the last value of a series for 5 minutes once it is no longer measured (the default of
  prometheus-net's `MeterAdapterOptions.MetricsExpireAfter`), so an alert on it ends that much later

### Confirmation

Integration tests `ManagementEndpoints_ReportHealthAndMetrics` and `Metrics_ArePushedToAnOpenTelemetryCollector`;
`IgniteNodeMetricsTests`; `SECURITY.md` (Securing Your Deployment) and `docs/configuration.md` (Management) say what
the port exposes and how to narrow it.

## More Information

The documentation of the exposure was added in 2.19.0, authorized by the maintainer on 2026-11-30 before acceptance,
which remains the maintainer's (the decision-record gate binds from `main` onward).

Corrected in 2.19.0 (Tier 4, documentation): `docs/configuration.md` (Management) said that the cache metrics and
`ignite_cluster_lost_partitions` are left out while the cluster is inactive. That holds for OTLP, from the next export
on, but `/metrics` repeats their last values for 5 minutes, as it does those of a destroyed cache (measured on
2026-12-24). `IgniteNodeMetricsTests.InactiveCluster_IsReportedWithoutItsCaches` reads the instruments, not the
endpoint. The page now names the 5 minutes.

Also corrected in 2.19.0 (Tier 4, documentation): the same page said that the other `OTEL_*` settings apply. Those for
one signal do not: with only `OTEL_EXPORTER_OTLP_METRICS_ENDPOINT` set, nothing was pushed, and beside
`OTEL_EXPORTER_OTLP_ENDPOINT` it was ignored (shown with a collector, 2026-12-25). The page now says so. The server
pushes nothing but metrics, so the general settings cover every case.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D16; Risks, 10)
- `src/AspNetCore.IgniteServer/Program.cs`
- `src/AspNetCore.IgniteServer/Management/IgniteNodeMetrics.cs`
- `docs/configuration.md` (Management (health and metrics))
- `SECURITY.md` (Securing Your Deployment)
- ADR-0027
