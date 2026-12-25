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

Before prereleases skipped the chart, `scripts/ci/bump-chart.sh` read `2.19.1-rc.1` as minor version `2.19.1-rc` and
warned that the chart was on another minor version. The skip was implemented in 2.19.0, authorized by the maintainer on
2026-11-30 before acceptance, which remains the maintainer's (the decision-record gate binds from `main` onward).

Fixed within this decision (Tier 3): `scripts/ci/resolve-chart-ref.sh` took every failed lookup for a missing branch.
With the chart repository out of reach, it printed `main` and succeeded: CI would have tested the wrong chart, and a
release would have opened its pull request on the wrong branch. Only the exit code with which `git ls-remote` reports a
missing branch (2) now means `main`, and any other failure fails the job, also in the Release workflow, where `echo`
hid it. The branch also has to match as a whole: `2.19.0` matched a chart branch `release/2.19.0`. Implemented in
2.19.0, authorized by the maintainer on 2026-12-24 before acceptance.

Tested since 2026-12-25 (Tier 3, authorized by the maintainer before acceptance): `scripts/ci/bump-chart.sh` had no
test, although it runs only at a release, where a mistake goes into a pull request on the chart repository, and neither
had `scripts/ci/check-paired-versions.sh`, whose mistake would let a release branch pair with a chart of another
version. Their cases showed no defect.

Fixed within this decision (Tier 3, authorized by the maintainer on 2026-12-25 before acceptance): the `chart` job of
the Release workflow could not be run again once it had pushed its branch. When the pull request could not be opened
(e.g., a `HELM_CHARTS_TOKEN` that may push but not open pull requests), a re-run with a better token failed at `git
push`, as its new commit is not based on the branch, until someone deleted the branch by hand (shown with local
repositories and a fake `gh`). A re-run now replaces the branch and opens the pull request, or ends with a notice when
it is open already. The job itself runs only at a release, so this step is not tested on GitHub.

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
