---
id: ADR-0026
status: Proposed
date: 2026-11-30
decides: "how build inputs are pinned, and which checks gate a build"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ]
supersedes: [ ]
superseded-by: ""
---

# Pin every build input, and gate builds on scans and coverage

## Context and Problem Statement

Base images are pinned by digest (`Dockerfile`), GitHub Actions by commit SHA
(`.github/dependabot.yml`), NuGet versions centrally (`Directory.Packages.props`), Java jars and the TLC jar by
SHA-256. CI treats warnings as errors, fails on high or critical NuGet advisories and on critical image
vulnerabilities with a fix (Trivy), fails when the unit tests cover less than 78% of the lines of `src/`
(`scripts/ci/check-coverage.sh`), fails on a finding of the governance checker or of its tests
(`scripts/govern_check.py`, `.agents/rules/02-governance-checks.md`), and releases attach SBOM and provenance.

This record documents a decision the code already embodies (existing-system map, D26); it changes nothing. Accepting it
makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* Pin by digest, SHA and hash, update with Dependabot, scan in CI
* Floating tags and version ranges

## Decision Outcome

Chosen option: "Pin by digest, SHA and hash", because builds are then reproducible, a moved tag cannot
run other code with the release secrets, and updates arrive as reviewable pull requests.

### Consequences

* Good, because reproducible builds and reviewable updates
* Good, because known vulnerabilities fail the build
* Bad, because Dependabot pull requests to review weekly
* Bad, because accepted findings need expiring exceptions (`.trivyignore`)
* Good, because a build also fails when the unit tests cover less than 78% of the lines of `src/`
  (`scripts/ci/check-coverage.sh`, set below the 79.6% that CI's ReportGenerator computed on 2026-11-30), so that
  coverage cannot drop unnoticed
* Good, because a pull request that breaks a governance rule the checker covers (e.g., an approved record changed
  beyond its status) fails, whoever opened it
* Bad, because CI sets up Python 3.13 for the checker (the runner has 3.12): one more pinned action

### Confirmation

The `image` and `tests` jobs; `scripts/check-vulnerable-packages.sh`; the governance check of the `docs` job.

## More Information

The governance check in CI was added on `release/2.19.0` while this record is `Proposed`: the maintainer authorized
implementation before acceptance on 2026-11-30, as the decision-record gate binds from the move to `main` onward.
Acceptance remains the maintainer's.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D26)
- `Dockerfile`
- `.github/dependabot.yml`
- `Directory.Packages.props`
- `Directory.Build.props`
- `.trivyignore`
- `scripts/check-vulnerable-packages.sh`
- `scripts/govern_check.py`
- `.github/workflows/tests.yml` (docs job)
