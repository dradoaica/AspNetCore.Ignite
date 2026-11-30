---
id: ADR-0023
status: Proposed
date: 2026-11-30
decides: "where the Kubernetes deployment (Helm chart) is maintained and how it is paired with the server"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0022 ]
supersedes: [ ]
superseded-by: ""
---

# Keep the Helm chart in a separate repository, paired by branch and version

## Context and Problem Statement

The `aspnetcore-ignite-server` chart lives in the maintainer's helm-charts repository (Documentation in `README.md`).
This repository's CI tests the chart of the branch of the same name (else `main`), checks that its `appVersion` equals
the server version, and a patch release opens a pull request that moves the chart to the new image
(job `chart` of `.github/workflows/tests.yml`, `scripts/ci/check-paired-versions.sh`, `scripts/ci/bump-chart.sh`).

This record documents a decision the code already embodies (existing-system map, D23); it changes nothing. Accepting it
makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* A separate chart repository, paired by branch and version
* The chart in this repository (unverified – please confirm the publishing impact)

## Decision Outcome

Chosen option: "A separate chart repository, paired by branch and version", because the chart repository
publishes several charts together, while pairing keeps the server and chart releases consistent.

### Consequences

* Good, because one chart repository and index for all the maintainer's charts
* Good, because every server change is tested with its chart
* Bad, because two repositories to keep in step; CI depends on the other one and a token for release pull requests
* Bad, because a chart can point at an image that is not published yet (existing-system map, Risk 2)

### Confirmation

The `chart` job of the Tests workflow and `scripts/ci/check-paired-versions.sh`.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D23)
- `README.md` (Documentation)
- `.github/workflows/tests.yml` (chart job)
- `scripts/ci/resolve-chart-ref.sh`
- `scripts/ci/check-paired-versions.sh`
- ADR-0022
