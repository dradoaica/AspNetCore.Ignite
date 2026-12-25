---
id: ADR-0022
status: Proposed
date: 2026-11-30
decides: "versioning and distribution of the client package and the server image"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0002 ]
supersedes: [ ]
superseded-by: ""
---

# Release the NuGet package and the server image together, under one version

## Context and Problem Statement

`src/Directory.Build.props` gives every project one version. A published GitHub release whose tag is
that version runs the tests, pushes the multi-platform image to GHCR (with SBOM and provenance), then the NuGet package
to GitHub Packages and, with a key, nuget.org; floating image tags move only for the highest release of their line
(`.github/workflows/release.yml`).

This record documents a decision the code already embodies (existing-system map, D22); accepting it
makes it binding.

## Considered Options

* One version, image first, then the package
* Independent versions for the package and the image

## Decision Outcome

Chosen option: "One version, image first, then the package", because the client and server are tested
together, users match them by version, and a failed image push publishes no package.

### Consequences

* Good, because one tag releases everything consistently
* Good, because floating tags never move backwards
* Bad, because a client-only fix releases an image too, and the reverse
* Bad, because installing from GitHub Packages needs a token, even for a public package (`docs/client.md`)

### Confirmation

In every build, `scripts/ci/test-release-tags.sh`, `scripts/ci/test-scripts.sh` (every workflow fails when a part of a
pipe fails) and `scripts/ci/check-docs.sh` (the package's readme has no relative links); the release dry run.

## More Information

Fixed within this decision (Tier 3), implemented in 2.19.0, authorized by the maintainer before acceptance, which
remains the maintainer's (the decision-record gate binds from `main` onward):

* The `image` job of `.github/workflows/release.yml` wrote its build cache without `ignore-error=true`, which
  `.github/workflows/tests.yml` sets, so a cache that could not be written would have failed a release whose image was
  built (found by reading, not reproduced; 2026-12-21).
* Floating tags could move backwards. The `version` job pipes the list of releases into `scripts/ci/release-tags.sh`,
  and GitHub's default shell ignores a failure on the left side of a pipe: without the list, every release counts as the
  highest. Shown with a failing `gh`: a release of 2.18.3 after 2.19.0 would have moved `latest` and `2` back to it, for
  everyone who pulls them. Every workflow now sets `bash`, which GitHub runs with `pipefail`, so the job fails instead
  (2026-12-25).
* The package's readme was the repository's `README.md`, a page about the server whose links lead to files that are not
  in the package. It is now `docs/client.md`, the documentation of the library, with absolute links only (2026-12-25).
* The `packages` job left its token, which can publish packages, on the disk while it restored and packed:
  `actions/checkout` stores it for later git commands by default. Third-party build targets run in those two steps, and
  the job already kept the other secrets from them. It now checks out with `persist-credentials: false`; no later step
  needs git credentials (found by reading, no misuse known; 2026-12-25).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D22)
- `src/Directory.Build.props`
- `.github/workflows/release.yml`
- `scripts/ci/release-tags.sh`
- `scripts/ci/test-scripts.sh`
- `scripts/ci/check-docs.sh`
- `src/AspNetCore.Ignite/AspNetCore.Ignite.csproj` (package metadata)
- `docs/client.md`
- `docs/development.md` (Release)
- ADR-0002
