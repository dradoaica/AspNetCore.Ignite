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

This record documents a decision the code already embodies (existing-system map, D23); accepting it
makes it binding.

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

Changed within this decision (Tier 3), in 2.19.0, authorized by the maintainer before acceptance, which remains the
maintainer's (the decision-record gate binds from `main` onward):

* A prerelease skips the chart: `scripts/ci/bump-chart.sh` read `2.19.1-rc.1` as minor version `2.19.1-rc` (2026-11-30).
* `scripts/ci/resolve-chart-ref.sh` took every failed lookup for a missing branch, so with the chart repository out of
  reach, CI would have tested the wrong chart. Only exit code 2 of `git ls-remote` now means `main`, any other failure
  fails the job, and the branch has to match as a whole (2026-12-24).
* `scripts/ci/bump-chart.sh` and `scripts/ci/check-paired-versions.sh` have tests; they showed no defect (2026-12-25).
* The `chart` job of the Release workflow can run again once it has pushed its branch (e.g., after the pull request
  could not be opened): it replaces the branch, and opens the pull request unless it is open already. Shown with local
  repositories and a fake `gh`; the job runs only at a release, so it is not tested on GitHub (2026-12-25).

Fixed within this decision (Tier 3) on 2026-12-29, authorized by the maintainer before acceptance, which remains the
maintainer's (the decision-record gate binds from `main` onward): the jobs `chart` and `chart-upgrade` of
`.github/workflows/tests.yml` each had a copy of the rule that a release tests the chart branch of its version, which no
test covered. The rule is now in `scripts/ci/resolve-chart-ref.sh`, and `scripts/ci/test-scripts.sh` tests it.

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
