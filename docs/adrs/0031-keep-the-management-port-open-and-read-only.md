---
id: ADR-0031
status: Proposed
date: 2026-11-30
decides: "network exposure of the management endpoints"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0016, ADR-0030 ]
supersedes: [ ]
superseded-by: ""
---

# Keep the management port open and read-only, and document its exposure

## Context and Problem Statement

ADR-0016 records the management endpoints: `/health/*` and `/metrics` on port 9464, plain HTTP, no authentication, on
all interfaces (`ListenAnyIP` in `src/AspNetCore.IgniteServer/Program.cs`). Any pod that reaches the port reads the cluster's
topology and cache names (label `cache`, `src/AspNetCore.IgniteServer/Management/IgniteNodeMetrics.cs:179`). The
endpoints only read; they change nothing. Kubernetes probes and Prometheus scrapers must reach the port. Should the
server restrict it? (Repository audit, finding 4; existing-system map, Risk 10.)

## Decision Drivers

* Kubelet probes and Prometheus must keep reaching health and metrics without credentials (their defaults).
* Cache names and topology should not be readable by arbitrary pods where that matters.
* No new setting or credential to manage unless it buys real protection.

## Considered Options

* Keep the port open and read-only, document the exposure, narrow it with the chart's NetworkPolicy rules
* A bind-address setting (e.g., `MANAGEMENT_HOST`), default all interfaces
* Authentication on `/metrics` (e.g., a bearer token), health left open
* Two ports: health open, metrics on a second port

## Decision Outcome

Chosen option (proposed): "Keep the port open and read-only, document the exposure", because the endpoints expose no
data and change nothing, probes and scrapers expect them open, and the chart's `networkPolicy.ingress` (ADR-0030)
already narrows port 9464 where cache names are sensitive. A bind address would not help (probes come from outside the
pod), and a token adds a secret that every scraper must carry for little gain.

### Consequences

* Good, because nothing changes for probes, scrapers or users; no new setting.
* Bad, because cache names and topology stay readable by any pod that reaches 9464 unless the operator narrows it.

### Confirmation

`SECURITY.md` (Securing Your Deployment) and `docs/configuration.md` (Management) say what the port exposes and how to
narrow it; the integration test `ManagementEndpoints_ReportHealthAndMetrics` keeps passing.

## Pros and Cons of the Options

### Keep the port open and read-only, document the exposure

* Good, because it costs a paragraph of documentation.
* Bad, because protection depends on the operator's network rules.

### A bind-address setting

* Good, because a node outside Kubernetes can bind to loopback.
* Bad, because probes and scrapers then fail in Kubernetes; a new setting for an edge case.

### Authentication on `/metrics`

* Good, because cache names are protected everywhere.
* Bad, because every scraper needs a token, and the token needs rotation.

### Two ports

* Good, because each can be exposed separately.
* Bad, because a second listener and port in the image, the chart and the docs.

## More Information

Independent of the Apache Ignite version.

Implemented on `release/2.19.0` while this record is `Proposed`: the maintainer authorized implementation before acceptance on 2026-11-30, as the decision-record gate binds from the move to `main` onward. Acceptance remains the maintainer's.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (Risks, 10)
- `src/AspNetCore.IgniteServer/Program.cs`
- `src/AspNetCore.IgniteServer/Management/IgniteNodeMetrics.cs`
- `SECURITY.md` (Securing Your Deployment)
- `docs/configuration.md` (Management)
- ADR-0016
- ADR-0030
