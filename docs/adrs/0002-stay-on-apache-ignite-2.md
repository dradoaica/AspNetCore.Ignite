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

Apache Ignite has two product lines, 2.x and 3.x, whose clients even share the `Apache.Ignite` NuGet package id
(`.github/dependabot.yml`). The project builds on Ignite 2 only, holds Dependabot to 2.x, and gives its package and
image the version of the Ignite release they target (Supported Versions in `SECURITY.md`, Upgrading Apache Ignite in
`CONTRIBUTING.md`).

This record documents a decision the code already embodies (existing-system map, D2); accepting it
makes it binding.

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
* Bad, because a project change that is not an Ignite upgrade still has to fit the Ignite version scheme, and a release can wait for an Ignite release (`README.md`)
* Bad, because Ignite 2 constraints stay: H2 1.4.197 (`.trivyignore`), Jetty 11 for REST up to Ignite 2.18 (Jetty 12.1
  from 2.19; `REST_ENABLED` in `docs/configuration.md`)
* Bad, because Ignite.NET 2 garbles text with characters outside the Basic Multilingual Plane (e.g., emoji): it counts
  6 bytes for each of them, writes 4, and leaves two NUL characters at the end (`BinaryUtils.GetUtf8ByteCount`, the same
  in the branches `ignite-2.18`, `ignite-2.19` and `master`). Applications trim them (Names and text in
  `docs/client.md`)

### Confirmation

Dependabot ignores major updates of `Apache.Ignite*` (`.github/dependabot.yml`); the chart records the Ignite version
and refuses rolling upgrades across Ignite minor versions (Java modules in `docs/development.md`).

## More Information

Documented in 2.19.0 (Tier 4): text with emoji. On Ignite 2.18.0 (2026-12-24), a value `😀` was read back with two NUL
characters at its end, by .NET as well as by SQL, whose `LENGTH` counts them. .NET clients found the entries of such
keys, and SQL such values as parameters, but not as literals. Ignite's other string format
(`IGNITE_BINARY_MARSHALLER_USE_STRING_SERIALIZATION_VER_2`) is no way out: with it, clients could no longer read such
text that was stored before ("Malformed input").

Open: the move to Apache Ignite 2.19 needs a full cluster stop, as 2.19 nodes cannot join 2.18 ones (Moving to Apache
Ignite 2.19.0 in `docs/upgrading.md`; existing-system map, Risk 3).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D2)
- `.github/dependabot.yml` (nuget ignore)
- `SECURITY.md` (Supported Versions)
- `CONTRIBUTING.md` (Contribution Guidelines)
- `docs/client.md` (Names and text)
