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

This records an existing decision (existing-system map, D22); accepting it makes it binding.

## Considered Options

* One version, image first, then the package
* Independent versions for the package and the image

## Decision Outcome

Chosen option: "One version, image first, then the package", because the client and server are tested
together, users match them by version, and a failed image push publishes no package.

### Consequences

* Good, because one tag releases everything consistently
* Good, because floating tags never move backwards, also when a release is run again: which ones move is asked right
  before the move (job `image-manifest`)
* Good, because a tag that is not the built version is refused (`scripts/ci/release-version.sh`): a package on nuget.org
  can be unlisted, but not deleted
* Good, because a version that is already published from another commit is refused before the image is built
  (`scripts/ci/check-package-commit.sh`): the push of the package skips a version that exists, so the image would have
  moved to the new commit without it. Running a release again from the same commit stays possible
* Bad, because only GitHub Packages is asked, as every release goes there first; a package deleted there but not on
  nuget.org is not noticed
* Bad, because a client-only fix releases an image too, and the reverse
* Bad, because installing from GitHub Packages needs a token, even for a public package (`docs/client.md`)

### Confirmation

In every build, `scripts/ci/test-release-tags.sh`, `scripts/ci/test-scripts.sh` (the refused versions; every workflow
fails when a part of a pipe fails) and `scripts/ci/check-docs.sh` (the package's readme has no relative links); the
release dry run. The `tests` job packs the package too, so that a package that cannot be built fails before the image is
public.

## More Information

Fixed within this decision (Tier 3), in 2.19.0, authorized by the maintainer before acceptance:

* A build cache that cannot be written does not fail a release (`ignore-error=true` in `.github/workflows/release.yml`,
  2026-12-21).
* Every workflow runs `bash` with `pipefail`: without the list of releases, `scripts/ci/release-tags.sh` counts every
  release as the highest, which would have moved floating tags backwards (2026-12-25).
* The package's readme is `docs/client.md`, not the repository's `README.md`, which is about the server (2026-12-25).
* The `packages` job does not leave its token, which can publish packages, on the disk for third-party build targets
  (`persist-credentials: false`, 2026-12-25).
* A mistyped tag (e.g., `2.91.0`) fails the `version` job; the package is packed in the `tests` job; a re-run of an
  older release leaves the floating tags alone; and two unneeded grants are gone, the write access of the `image` job to
  Actions and the full history in `packages` (2026-12-31).
* A version published from another commit is refused, tried with the published 2.18.0; and a release without a
  `NUGET_API_KEY` warns that nuget.org did not get the package, which it had skipped in silence (2027-01-01).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D22)
- `src/Directory.Build.props`
- `.github/workflows/release.yml`
- `scripts/ci/release-tags.sh`
- `scripts/ci/release-version.sh`
- `scripts/ci/check-package-commit.sh`
- `scripts/ci/test-scripts.sh`
- `scripts/ci/check-docs.sh`
- `src/AspNetCore.Ignite/AspNetCore.Ignite.csproj` (package metadata)
- `docs/client.md`
- `docs/development.md` (Release)
- ADR-0002
