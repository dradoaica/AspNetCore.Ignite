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

Fixed within this decision (Tier 3), in 2.19.0, authorized by the maintainer before acceptance:

* A build cache that cannot be written does not fail a release (`ignore-error=true` in `.github/workflows/release.yml`,
  2026-12-21).
* Every workflow runs `bash` with `pipefail`: without the list of releases, `scripts/ci/release-tags.sh` counts every
  release as the highest, which would have moved floating tags backwards (2026-12-25).
* The package's readme is `docs/client.md`, not the repository's `README.md`, which is about the server (2026-12-25).
* The `packages` job does not leave its token, which can publish packages, on the disk for third-party build targets
  (`persist-credentials: false`, 2026-12-25).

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
