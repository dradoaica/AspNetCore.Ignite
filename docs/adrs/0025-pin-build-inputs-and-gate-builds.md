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

# Pin the inputs of the image and the package, and gate builds on scans and coverage

## Context and Problem Statement

Base images are pinned by digest (`Dockerfile`), GitHub Actions by commit SHA (`.github/dependabot.yml`), NuGet versions
centrally (`Directory.Packages.props`), Java jars and the TLC jar by SHA-256. CI treats warnings as errors, fails on
high or critical NuGet advisories and on critical image vulnerabilities with a fix (Trivy), fails when the unit tests
cover less than 78% of the lines of `src/` (`scripts/ci/check-coverage.sh`), fails on a finding of the governance
checker or of its tests (`scripts/govern_check.py`, `.agents/rules/02-governance-checks.md`), and releases attach SBOM
and provenance.

This records an existing decision (existing-system map, D26); accepting it makes it binding.

## Considered Options

* Pin by digest, SHA and hash, update with Dependabot, scan in CI
* Floating tags and version ranges

## Decision Outcome

Chosen option: "Pin by digest, SHA and hash", because the image is then built from known inputs, a moved tag cannot run
other code with the release secrets, and updates arrive as reviewable pull requests.

### Consequences

* Good, because a build takes the same inputs again, and updates can be reviewed
* Good, because known vulnerabilities, a coverage drop (the 78% gate sits below the 79.6% that CI's ReportGenerator
  computed on 2026-11-30), and a broken governance rule the checker covers (e.g., an approved record changed beyond its
  status) fail the build, whoever opened the pull request
* Bad, because Dependabot pull requests to review weekly, and accepted findings need expiring exceptions
  (`.trivyignore`)
* Bad, because a pin also keeps out security fixes until somebody moves it: GitHub runs Dependabot from the default
  branch only, so no pull request comes while `.github/dependabot.yml` is not on `main` (More Information)
* Bad, because high image vulnerabilities with a fix are listed in the job's summary but do not fail it
* Bad, because CI sets up Python 3.13 for the checker (the runner has 3.12): one more pinned action
* Bad, because some tools of CI are not pinned: the .NET SDK takes the latest feature band (`rollForward` in
  `global.json`; the image has its own, by digest), Python 3.13 its latest patch, and kind and the rest come with the
  runner. They test the image but are not in it. The package, though, is built with that SDK
* Bad, because the chart is not pinned either: the chart job tests the head of the paired branch of the helm-charts
  repository (`scripts/ci/resolve-chart-ref.sh`), so a re-run of the same commit can test another chart. Pinning a
  commit would need a bump here for every chart change; the paired versions are checked instead
  (`scripts/ci/check-paired-versions.sh`)
* Good, because a rename of a class, member, test, file or heading that the guides, the specs or the threat model cite
  fails the build (`scripts/ci/check-citations.py`)
* Bad, because the check leaves out the decision and change records, which cannot follow a rename once approved: their
  citations can go stale

### Confirmation

The `image` and `tests` jobs; `scripts/check-vulnerable-packages.sh`; the governance check of
`.github/workflows/govern-check.yml`; the `docs` job, which runs the cases of `scripts/ci/check-coverage.sh` and
`scripts/ci/check-docs.sh` (`scripts/ci/test-scripts.sh`). The `tests` job builds and tests in Release, the
configuration of the image and the package.

## More Information

Changed within this decision (Tier 3), in 2.19.0, authorized by the maintainer before acceptance:

* The governance check runs in CI (2026-11-30), once per pull request and push to `main`, from the framework's workflow
  (`.github/workflows/govern-check.yml`). Pushes to `release/**` are checked once they have a pull request (2026-12-29).
* `.dockerignore` keeps the data of local nodes (`work/`) and the private keys that `scripts/ssl/ssl.sh` generates out
  of the build cache; the image never had them (2026-12-24).
* Gates that passed without checking now fail: `scripts/ci/check-docs.sh` when the heading "Where to change what" is
  missing (2026-12-25) or a diagram in a subdirectory of `docs/` is broken (2026-12-29). The governance check still
  passes without a base commit, with a warning, and skips its comparison (GOV-10).
* The documentation tests with `-c Release`, as CI does; the unit test project copies the sample keystores itself, which
  the server project has in Debug builds only (2026-12-25).
* What the documentation cites is checked (2026-12-30; `scripts/ci/test-scripts.sh` has the cases). The strongest
  argument against is one more script to maintain; but nearly 400 citations were kept right by hand until then.
* Helm has a fixed version in CI, 4.3.3, instead of the latest at each run (2026-12-31).
* The arm64 image is scanned as the amd64 one is, in its job `image-arm64` (2027-01-01): its base layers and native
  libraries are others, and it was published unscanned.
* `.dockerignore` no longer lists four patterns of files that the repository does not have (2027-01-01).

The specs in `docs/initial-product-specs` cite symbols, test names and headings since 2026-12-30, as the decision
records do, instead of line numbers, which every added line made wrong without failing a check. The framework's command
for mapping existing code (`.agents/commands/cmd-map-existing-code.md`) still asks for line numbers.

**Outdated base images** (Tier 3, 2026-12-31, authorized by the maintainer before acceptance). `.github/dependabot.yml`
is not on `main` yet, and Dependabot has never opened a pull request here. The three digests of the `Dockerfile` dated
from the beginning of November (.NET 10.0.14), and the `image` job listed 21 high vulnerabilities with a fix. They are
now those of 2026-12-31 (.NET 10.0.16), and Trivy lists 4: Jetty 11 and Spring 5.3, which come with Ignite 2.18.

* The digests are moved again right before the release (`docs/change-records/CR-0001-release-2-19-0.md`,
  Implementation plan): the image is published with what they hold
* Open: fail the `image` job on high vulnerabilities too. Not before Ignite 2.19, as the 4 would need exceptions in
  `.trivyignore`; to decide once the image runs it

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D26)
- `Dockerfile`
- `global.json`
- `.github/dependabot.yml`
- `Directory.Packages.props`
- `Directory.Build.props`
- `.trivyignore`
- `.dockerignore`
- `scripts/check-vulnerable-packages.sh`
- `scripts/ci/check-coverage.sh`
- `scripts/ci/check-docs.sh`
- `scripts/ci/check-citations.py`
- `scripts/ci/test-scripts.sh`
- `scripts/govern_check.py`
- `.github/workflows/tests.yml` (docs and tests jobs)
- `.github/workflows/govern-check.yml`
- `tests/AspNetCore.Ignite.UnitTests/AspNetCore.Ignite.UnitTests.csproj`
- `docs/development.md` (Tests)
