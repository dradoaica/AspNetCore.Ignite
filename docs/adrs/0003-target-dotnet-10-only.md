---
id: ADR-0003
status: Proposed
date: 2026-11-30
decides: "target framework of the server and the client library"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ]
supersedes: [ ]
superseded-by: ""
---

# Target .NET 10 only, for the server and the client library

## Context and Problem Statement

The server and the client library are built for `net10.0` with the .NET 10 SDK (`global.json`,
`src/AspNetCore.Ignite/AspNetCore.Ignite.csproj`); the library dropped .NET Standard 2.1 in 2.19.0 (Client library in
`docs/upgrading.md`). Raising the target framework needs a discussion first (Library compatibility in
`CONTRIBUTING.md`).

This record documents a decision the code already embodies (existing-system map, D3); it changes nothing. Accepting it
makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* net10.0 only
* Multi-target the library (e.g., netstandard2.1 and net10.0), as up to 2.18.x
* An older long-term-support .NET (unverified – please confirm which)

## Decision Outcome

Chosen option: "net10.0 only", because one target keeps the code on current APIs (e.g., `Lock`,
`TimeProvider`, `GeneratedRegex`) with one analysis level (`src/Directory.Build.props`), and the server and the
library are built and tested together.

### Consequences

* Good, because one build, one set of analyzers and tests
* Good, because the server uses the same runtime as its image
* Bad, because applications on earlier .NET versions stay on 2.18.x of the library (Client library in `docs/upgrading.md`)
* Bad, because each .NET major upgrade is a breaking change for library users

### Confirmation

`TargetFramework` in both projects; Dependabot holds `Microsoft.Extensions.*` and the .NET images
to 10.x (`.github/dependabot.yml`).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D3)
- `global.json`
- `src/AspNetCore.Ignite/AspNetCore.Ignite.csproj`
- `src/AspNetCore.IgniteServer/AspNetCore.IgniteServer.csproj`
- `docs/upgrading.md` (Client library)
