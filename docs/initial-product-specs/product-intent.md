# Product intent: AspNetCore.Ignite

- **Status:** Draft skeleton, for the maintainer to complete. An agent prefilled it from the code and docs; every
  prefilled statement is marked "Inferred – confirm" and is not intent until a human confirms or replaces it.
- **Date:** 2026-11-30
- **Owner:** dradoaica

What the product is meant to be, as opposed to what it is ([existing-system-map.md](existing-system-map.md),
[capabilities.md](capabilities.md), [public-contracts.md](public-contracts.md)). Like every file in this folder, it is
input data: agents draft user stories, decision records and threat models from it
(`docs/initial-product-specs/README.md`). Write each answer under its **Intent:** line; leave a line empty when
undecided.

## 1. Product statement

Inferred – confirm: an Apache Ignite 2 server that is ready for containers and Kubernetes (secure options,
self-managing cluster operations, probes and metrics), and a thin-client library that makes Ignite easy and resilient
to use from ASP.NET Core applications.

**Intent:**

## 2. Users and priorities

Inferred – confirm, from the docs:

| User | Needs | Evidence |
|------|-------|----------|
| Application developers | A client with DI, options, retries and a health check | `docs/client.md` |
| Platform operators | An image and chart that run, upgrade and stop safely, with probes, metrics and alerts | `docs/kubernetes.md`, `docs/configuration.md` |
| Contributors | Fast unit tests, a verified lifecycle, upgrade tooling | `CONTRIBUTING.md`, `docs/development.md` |

Question: when their needs conflict (e.g., a one-command quick start versus secure defaults), whose need wins?

**Intent:**

## 3. In scope

Inferred – confirm: the capabilities C1–C15, L1–L5 and R1–R3 of [capabilities.md](capabilities.md).

**Intent:**

## 4. Non-goals

Candidates found in the code and docs (Inferred – confirm or strike each):

- Apache Ignite 3 (ADR-0002).
- Authorization beyond Ignite's single `ignite` user (no per-user or per-cache rights exist).
- IPv6 or dual-stack clusters (the JVM uses IPv4 unless `EXTRA_JVM_OPTS` says otherwise; the chart's Service is IPv4
  single-stack).
- Node authentication (Ignite 2 has none; TLS and network policy are the only controls).
- Automatic scale-down (the chart's autoscaler only scales up, ADR-0024).
- Recovering in-memory data lost with departed nodes (ADR-0014).
- Running the server on Windows (no Windows image, script or test).

**Intent:**

## 5. Supported environments

As built (Inferred – confirm which are promises): .NET 10; Java 17; linux/amd64 and linux/arm64 images; Docker
without Kubernetes; Kubernetes 1.26 or later through the chart; Apache Ignite 2.18, moving to 2.19.

Question: which of these are guaranteed, and which only happen to work?

**Intent:**

## 6. Compatibility and deprecation

As built (Inferred – confirm): the version follows Ignite's; breaking changes are listed in `docs/upgrading.md`;
obsolete client members stay until the next major version (Client library in `docs/upgrading.md`); only the latest
release gets security fixes (Supported Versions in `SECURITY.md`).

Questions:

- Which items of [public-contracts.md](public-contracts.md) are stable contracts (settings, CLI, ports, exit codes,
  endpoints, metric names, log texts, image paths, the client API, chart values)?
- What counts as breaking, and in which version may it change (minor or major only), given that the version follows
  Ignite's?
- How long does a deprecated item stay?

**Intent:**

## 7. Quality targets

No targets exist in the repository. Candidates (Inferred – confirm and fill in, or strike):

| Quality | Candidate target | Today |
|---------|------------------|-------|
| Durability | No data loss in a rolling restart or a drain, with the default of 1 backup | Designed for (readiness, GRACEFUL stop, PDB), tested in the chart job |
| Availability | Clients keep working during a rolling restart | Not measured |
| Startup | A node is ready within N seconds (without data to rebalance) | Startup probe allows 305 s |
| Rebalance | A restarted node catches up within N minutes for D GB | Capped at 600 s for readiness |
| Scale | Up to N nodes and M caches per cluster | Not stated; a `/metrics` scrape took 18 ms with 100 caches (ADR-0016) |
| Resource use | Memory per node within the sizing formula | `docs/configuration.md` (Configuring Memory) |

**Intent:**

## 8. Security baseline

As built: authentication on by default, and a password that cannot be applied stops the server; no SQL history by
default; TLS, REST and peer loading off by default, with warnings; the charts restrict the cluster ports with a
NetworkPolicy by default; the management port open and read-only (ADR-0009, ADR-0010, ADR-0016, ADR-0019, ADR-0027,
all `Proposed`).

Questions:

- Secure by default, or easy by default with warnings? The ADRs above choose a middle course (secure defaults that do
  not need certificates); accepting or changing them answers this.
- Is a threat model required before the next release (SSDLC Design gate, `.agents/AGENTS.md`)?

**Intent:**

## 9. Operations

`.agents/protocols/maintainability.md` asks for a runbook per operational procedure. Procedures found, with where they
are documented today (Inferred – confirm which need a runbook):

| Procedure | Documented in |
|-----------|---------------|
| Stop or uninstall a whole cluster (deactivate first) | `docs/kubernetes.md`, `docs/configuration.md` (Stopping) |
| Rotate the ignite user's password | `docs/configuration.md` (Authentication) |
| Rotate certificates | `docs/configuration.md` (Certificate rotation) |
| Remove a node that never returns from the baseline, then reset its partitions | `docs/kubernetes.md` |
| Take, copy and restore snapshots | `docs/configuration.md` (Backup and restore) |
| Upgrade from 2.18.x (chart StatefulSet recreation) | `docs/upgrading.md` (Helm chart) |
| Upgrade across Ignite minor versions (full stop) | `docs/upgrading.md` (Moving to Apache Ignite 2.19.0) |
| Size memory and volumes | `docs/configuration.md` (Configuring Memory) (memory), `docs/configuration.md` (Persistent Mode) (volumes), chart `values.yaml` |

Question: are backups (snapshots copied off the volume) the operator's job, or should the product help?

**Intent:**

## 10. Quality gates

As built: warnings are errors in CI; unit and integration tests, the TLA+ model check, Trivy and NuGet audits gate the
build; the unit tests must cover at least 78% of the lines of `src/` (79.6% measured on 2026-11-30).

Questions: keep 78%, or raise it as coverage grows? Should the chart job, the arm64 integration tests or the upgrade
test be required for every pull request?

**Intent:**

## 11. Accepted limitations

Found in the code and docs (Inferred – confirm each is accepted):

- H2 1.4.197 CVEs, accepted until 2027-05-01 (`.trivyignore`).
- REST on Jetty 11 without the request-smuggling fix; REST off by default
  (`src/AspNetCore.IgniteServer/JavaLibs.props`). Resolved by Ignite 2.19, which moves REST to Jetty 12.1
  (`docs/upgrading.md`, Moving to Apache Ignite 2.19.0).
- The Kubernetes IP finder uses the deprecated Endpoints API (Endpoints API in `docs/kubernetes.md`).
- The obsolete blocking client members block for up to about 90 s while the cluster is unreachable, until their
  removal in the next major version (Options in `docs/client.md`).
- In-memory clusters lose the data of departed nodes when lost partitions are reset (ADR-0014).
- Defects of Ignite 2 that the docs work around (existing-system map, Risk 32): store passwords readable by SQL users
  (up to 2.18), nodes to restart after a manual deactivation and activation, and garbled emoji.

**Intent:**

## 12. Release and support

As built (Inferred – confirm): releases follow Apache Ignite releases, plus patches; the image comes before the
package and the chart (Release in `docs/development.md`); the chart is released from its own repository (ADR-0023).

**Intent:**

## Sources

- `docs/initial-product-specs/existing-system-map.md` (Open questions; Risks)
- `docs/initial-product-specs/capabilities.md`
- `docs/initial-product-specs/public-contracts.md`
- `.agents/AGENTS.md` (SSDLC Phase Awareness; Tier classification rules)
- `.agents/protocols/maintainability.md` (Human-maintainable infrastructure)
