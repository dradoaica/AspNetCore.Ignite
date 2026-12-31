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
the server version, and a final patch release opens a pull request that moves the chart to the new image; a
prerelease does not move the chart (job `chart` of `.github/workflows/tests.yml`, `scripts/ci/check-paired-versions.sh`,
job `chart` of `.github/workflows/release.yml`, `scripts/ci/bump-chart.sh`).

This records an existing decision (existing-system map, D23); accepting it makes it binding.

## Considered Options

* A separate chart repository, paired by branch and version
* The chart in this repository (unverified – please confirm the publishing impact)

## Decision Outcome

Chosen option: "A separate chart repository, paired by branch and version", because the chart repository
publishes several charts together, while pairing keeps the server and chart releases consistent.

### Consequences

* Good, because one chart repository and index for all the maintainer's charts
* Good, because every server change is tested with its chart, and the chart follows final releases only: a prerelease
  image can be tried without the chart moving to it
* Bad, because two repositories to keep in step; CI depends on the other one, and release pull requests need a token
* Bad, because a chart can point at an image that is not published yet (existing-system map, Risk 2)

### Confirmation

The `chart` job of the Tests workflow and `scripts/ci/check-paired-versions.sh`; the `chart` job of the Release
workflow skips a prerelease with a notice; `scripts/ci/test-scripts.sh` checks in every build which chart revision
`scripts/ci/resolve-chart-ref.sh` picks, what `scripts/ci/bump-chart.sh` changes in the chart and when it leaves it
alone, and which versions `scripts/ci/check-paired-versions.sh` refuses.

## More Information

Changed within this decision (Tier 3), in 2.19.0, authorized by the maintainer before acceptance:

* A prerelease skips the chart (2026-11-30), also when it is known only by its version (`2.19.1-rc.1`), not by the
  release's own mark, and its tests take the chart branch of its final version (2026-12-31).
* In `scripts/ci/resolve-chart-ref.sh`, only a missing branch means `main`: any other failed lookup fails the job, as CI
  would test the wrong chart (2026-12-24). It also holds the rule that a release tests the chart branch of its version,
  of which two jobs had untested copies (2026-12-29).
* The `chart` job of the Release workflow can run again once it has pushed its branch. Shown with local repositories and
  a fake `gh`; the job runs only at a release, so it is not tested on GitHub (2026-12-25).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D23)
- `README.md` (Documentation)
- `.github/workflows/tests.yml` (chart job)
- `.github/workflows/release.yml` (chart job)
- `scripts/ci/bump-chart.sh`
- `scripts/ci/resolve-chart-ref.sh`
- `scripts/ci/test-scripts.sh`
- `scripts/ci/check-paired-versions.sh`
- ADR-0022
