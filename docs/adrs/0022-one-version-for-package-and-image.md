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

`scripts/ci/test-release-tags.sh` in every build; the release dry run.

## More Information

Until the repository review of 2026-12-21, the `image` job of `.github/workflows/release.yml` wrote its build cache
without `ignore-error=true`, which `.github/workflows/tests.yml` sets, so a cache that could not be written would have
failed a release whose image was built (found by reading, not reproduced). A bug fix (Tier 3) within this decision.
Implemented in 2.19.0, authorized by the maintainer on 2026-12-21 before acceptance, which remains the maintainer's (the
decision-record gate binds from `main` onward).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D22)
- `src/Directory.Build.props`
- `.github/workflows/release.yml`
- `scripts/ci/release-tags.sh`
- `docs/development.md` (Release)
- ADR-0002
