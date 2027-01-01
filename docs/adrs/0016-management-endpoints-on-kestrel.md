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
`docs/upgrading.md`). This records an existing decision (existing-system map, D16).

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
  Measured on one node (2026-11-30): a median of 9 ms without caches and 18 ms with 100; a data region of 1 GiB, half
  the default, ran out at about 200 caches before the scrape cost mattered
* Bad, because a second listener per pod
* Bad, because `/metrics` repeats the last value of a series for 5 minutes once it is no longer measured (the default of
  prometheus-net's `MeterAdapterOptions.MetricsExpireAfter`), so an alert on it ends that much later
* Good, because the port still answers while a node stops: the host stops the node before Kestrel
  (`IgniteServerHostedService.StoppingAsync`), so a node that waits for copies of its partitions reports `503`, for as
  long as `GRACEFUL_STOP_TIMEOUT_IN_SECONDS`. Of its metrics, only those of the server itself stay current:
  `ignite_node_ready` (0), the caches it rebalances and the reported losses. Those read from Ignite (heap, cluster,
  regions, caches) repeat their last values, as `IgniteServerRunner.Node` is null once a stop is requested: reading them
  from a node that is stopping can fail or wait
* Bad, because an alert on a value needs a node that reports it: when all nodes crash again and again, only the absence
  of the metric shows (`IgniteNoNodeReady` in `docs/kubernetes.md`, Alerts)

### Confirmation

Integration tests `ManagementEndpoints_ReportHealthAndMetrics`, `Metrics_ArePushedToAnOpenTelemetryCollector` and
`AStoppingNodeThatWaitsForItsPartitions_AnswersThatItIsNotReady`; `IgniteNodeMetricsTests`; `SECURITY.md` (Securing Your
Deployment) and `docs/configuration.md` (Management) say what the port exposes and how to narrow it.

## More Information

The documentation of the exposure was added in 2.19.0 on 2026-11-30, authorized by the maintainer before acceptance.

Checked with a collector and a scraper (2026-12-24 and 2026-12-25): OTLP leaves out the series of a destroyed cache, or
of an inactive cluster, from the next export on; the `OTEL_*` settings for one signal (e.g.,
`OTEL_EXPORTER_OTLP_METRICS_ENDPOINT`) have no effect. The server pushes nothing but metrics, so the general ones cover
every case.

Fixed within this decision (Tier 3), in 2.19.0 on 2026-12-31, authorized by the maintainer before acceptance: on
SIGTERM, Kestrel had stopped first, so probes and scrapes were refused while the node still waited. The example alerts
got `IgniteNoNodeReady`, tried with `promtool test rules`: no other rule fires while all nodes crash again and again.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D16; Risks, 10)
- `src/AspNetCore.IgniteServer/Program.cs`
- `src/AspNetCore.IgniteServer/Management/IgniteNodeMetrics.cs`
- `docs/configuration.md` (Management (health and metrics))
- `SECURITY.md` (Securing Your Deployment)
- ADR-0027
