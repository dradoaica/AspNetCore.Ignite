---
id: ADR-0016
status: Proposed
date: 2026-11-30
decides: "health and metrics interface of the server"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ]
supersedes: [ ]
superseded-by: ""
---

# Serve health probes and Prometheus metrics on a separate Kestrel port, with optional OTLP

## Context and Problem Statement

Kubernetes needs startup, liveness and readiness probes, and operators need metrics. With
`MANAGEMENT_ENABLED` (default), the server hosts Kestrel on `MANAGEMENT_PORT` (9464) with `/health/startup`,
`/health/liveness`, `/health/readiness` and Prometheus `/metrics`, and pushes the same instruments over OTLP when
`OTEL_EXPORTER_OTLP_ENDPOINT` is set (`src/AspNetCore.IgniteServer/Program.cs:120-179`, `src/AspNetCore.IgniteServer/Management/IgniteNodeMetrics.cs:13-22`). It replaces the
OpenCensus metrics of earlier versions (`docs/upgrading.md:18-19`).

This record documents a decision the code already embodies (existing-system map, D16); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* Kestrel endpoints on a management port, Prometheus plus optional OTLP
* Ignite's own REST API or JMX for health and metrics
* TCP probes only

## Decision Outcome

Chosen option: "Kestrel endpoints on a management port", because the probes can then express Ignite
states (joined, active, caught up) that TCP probes and Ignite's REST API cannot, and Prometheus and OTLP are what
monitoring stacks consume.

### Consequences

* Good, because probes reflect the cluster state
* Good, because metrics need no JMX exporter
* Bad, because the port is plain HTTP without authentication, on all interfaces (`src/AspNetCore.IgniteServer/Program.cs:130`), and `/metrics` shows the topology and cache names; it stays so on purpose, for probes and scrapers, and `SECURITY.md` and `docs/configuration.md` say how to narrow it
* Bad, because a scrape reads the lost partitions of every cache while it holds the snapshot lock (`src/AspNetCore.IgniteServer/Management/IgniteNodeMetrics.cs:219-296`): when Ignite answers slowly, scrapes wait behind each other. Measured on one node (2026-11-30): a scrape took a median of 9 ms without caches and 18 ms with 100; the default data region (1 GiB) ran out at about 200 caches before the scrape cost mattered
* Bad, because a second listener per pod

### Confirmation

Integration tests `ManagementEndpoints_ReportHealthAndMetrics` and
`Metrics_ArePushedToAnOpenTelemetryCollector`; `IgniteNodeMetricsTests`.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D16)
- `src/AspNetCore.IgniteServer/Program.cs`
- `src/AspNetCore.IgniteServer/Management/IgniteNodeMetrics.cs`
- `docs/configuration.md` (Management (health and metrics))
