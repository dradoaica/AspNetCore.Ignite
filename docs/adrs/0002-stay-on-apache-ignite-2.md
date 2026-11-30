---
id: ADR-0002
status: Proposed
date: 2026-11-30
decides: "Apache Ignite product line and version policy of the project"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ]
supersedes: [ ]
superseded-by: ""
---

# Stay on Apache Ignite 2.x, with the project version following the Ignite version

## Context and Problem Statement

Apache Ignite has two product lines, 2.x and 3.x, whose clients even share the `Apache.Ignite` NuGet
package id (`.github/dependabot.yml:8-11`). The project builds on Ignite 2 only, holds Dependabot to 2.x, and gives
its package and image the version of the Ignite release they target (`SECURITY.md:5-6`, `CONTRIBUTING.md:87-93`).

This record documents a decision the code already embodies (existing-system map, D2); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* Apache Ignite 2.x, the project version following the Ignite version
* Apache Ignite 3.x (unverified – please confirm; another product with another API and storage)
* Apache Ignite 2.x with an independent project version

## Decision Outcome

Chosen option: "Apache Ignite 2.x, the project version following the Ignite version", because the
server embeds the Ignite 2 node and its .NET API, its users' data and caches are Ignite 2's, and a matching version
tells users at once which Ignite release, data format and client protocol they get.

### Consequences

* Good, because users read the Ignite version from the project version
* Good, because Dependabot cannot move the package to Ignite 3 by accident
* Bad, because a project change that is not an Ignite upgrade still has to fit the Ignite version scheme, and a release can wait for an Ignite release (`README.md:10`)
* Bad, because Ignite 2 constraints stay: H2 1.4.197 (`.trivyignore:3-7`), Jetty 11 for REST (`docs/configuration.md:112-114`)

### Confirmation

Dependabot ignores major updates of `Apache.Ignite*` (`.github/dependabot.yml:7-11`); the chart
records the Ignite version and refuses rolling upgrades across Ignite minor versions (`docs/development.md:12-15`).

## More Information

Open: the move to Apache Ignite 2.19 needs a full cluster stop, as 2.19 nodes cannot join 2.18 ones (`docs/upgrading.md:136-140`; existing-system map, Risk 3).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D2)
- `.github/dependabot.yml` (nuget ignore)
- `SECURITY.md` (Supported Versions)
- `CONTRIBUTING.md` (Contribution Guidelines)
