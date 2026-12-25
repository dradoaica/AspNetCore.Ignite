---
id: ADR-0025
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

This record documents a decision the code already embodies (existing-system map, D26); accepting it
makes it binding.

## Considered Options

* Pin by digest, SHA and hash, update with Dependabot, scan in CI
* Floating tags and version ranges

## Decision Outcome

Chosen option: "Pin by digest, SHA and hash", because builds are then reproducible, a moved tag cannot
run other code with the release secrets, and updates arrive as reviewable pull requests.

### Consequences

* Good, because reproducible builds and reviewable updates
* Good, because known vulnerabilities, a coverage drop (the 78% gate sits below the 79.6% that CI's ReportGenerator
  computed on 2026-11-30), and a broken governance rule the checker covers (e.g., an approved record changed beyond its
  status) fail the build, whoever opened the pull request
* Bad, because Dependabot pull requests to review weekly, and accepted findings need expiring exceptions
  (`.trivyignore`)
* Bad, because CI sets up Python 3.13 for the checker (the runner has 3.12): one more pinned action
* Bad, because one input is not pinned: the chart job tests the head of the paired branch of the helm-charts repository
  (`scripts/ci/resolve-chart-ref.sh`), so a re-run of the same commit can test another chart. Pinning a commit would
  need a bump here for every chart change; the paired versions are checked instead
  (`scripts/ci/check-paired-versions.sh`)

### Confirmation

The `image` and `tests` jobs; `scripts/check-vulnerable-packages.sh`; the governance check of the `docs` job, which also
runs the cases of `scripts/ci/check-coverage.sh` and `scripts/ci/check-docs.sh` (`scripts/ci/test-scripts.sh`). The
`tests` job builds and tests in Release, the configuration of the image and the package.

## More Information

The governance check in CI was added in 2.19.0, authorized by the maintainer on 2026-11-30 before acceptance, which
remains the maintainer's (the decision-record gate binds from `main` onward).

Fixed within this decision (Tier 3), implemented in 2.19.0, authorized by the maintainer on 2026-12-24 (the first two)
and 2026-12-25 before acceptance:

* Two gates failed without a word. `scripts/check-vulnerable-packages.sh` kept the errors of `dotnet` to itself (e.g.,
  with the package source out of reach), and `scripts/ci/check-coverage.sh` never reached its message about a report
  without coverage. Both now say why they fail.
* The Docker build copied the data of local nodes (`work/`) and the private keys that `scripts/ssl/ssl.ps1` generates
  into its build stage, and so into the build cache of the developer's machine. `.dockerignore` now excludes them; the
  image never had them.
* Two gates passed without checking. The governance check skipped the comparison with the base when the base could not
  be fetched, so a change to an approved record would have gone unnoticed; the step now fails (shown with a failing `git
  fetch`). `scripts/ci/check-docs.sh` checked no name once the heading "Where to change what" of `docs/architecture.md`
  was reworded; it now fails when it finds no table.
* The `tests` job failed on seven unit tests that passed on the developer's machine: they read the sample keystores from
  the output of the server project, which has them in Debug builds only. The unit test project now copies the stores
  itself, and `docs/development.md` and `CONTRIBUTING.md` test with `-c Release`, as CI does.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D26)
- `Dockerfile`
- `.github/dependabot.yml`
- `Directory.Packages.props`
- `Directory.Build.props`
- `.trivyignore`
- `.dockerignore`
- `scripts/check-vulnerable-packages.sh`
- `scripts/ci/check-coverage.sh`
- `scripts/ci/check-docs.sh`
- `scripts/ci/test-scripts.sh`
- `scripts/govern_check.py`
- `.github/workflows/tests.yml` (docs and tests jobs)
- `tests/AspNetCore.Ignite.UnitTests/AspNetCore.Ignite.UnitTests.csproj`
- `docs/development.md` (Tests)
