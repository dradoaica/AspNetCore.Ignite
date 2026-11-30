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

Base images are pinned by digest (`Dockerfile:1-6`), GitHub Actions by commit SHA
(`.github/dependabot.yml:53-54`), NuGet versions centrally (`Directory.Packages.props`), Java jars and the TLC jar by
SHA-256. CI treats warnings as errors, fails on high or critical NuGet advisories and on critical image
vulnerabilities with a fix (Trivy), fails when the unit tests cover less than 78% of the lines of `src/`
(`scripts/ci/check-coverage.sh`), and releases attach SBOM and provenance.

This record documents a decision the code already embodies (existing-system map, D26); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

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

### Confirmation

The `image` and `tests` jobs; `scripts/check-vulnerable-packages.sh`.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D26)
- `Dockerfile`
- `.github/dependabot.yml`
- `Directory.Packages.props`
- `Directory.Build.props`
- `.trivyignore`
- `scripts/check-vulnerable-packages.sh`
