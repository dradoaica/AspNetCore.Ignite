---
id: ADR-0006
status: Proposed
date: 2026-11-30
decides: "configuration contract of the server (keys, sources, precedence and validation)"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ]
supersedes: [ ]
superseded-by: ""
---

# Configure the server with flat, validated settings: appsettings, then environment, then command line

## Context and Problem Statement

The server is configured in containers and by a Helm chart. Its settings are flat keys (e.g.,
`ENABLE_AUTHENTICATION`), read from `appsettings.json` (empty as shipped), `serilog.config.json`, the environment and
the command line, each overriding the previous (`Program.cs:43-48`). `IgniteServerSettings` binds 70 keys, and the
OTLP exporter reads the `OTEL_*` variables; all errors are listed before the server exits with `1`
(`IgniteServerSettings.cs:166-176`).

This record documents a decision the code already embodies (existing-system map, D6); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* Flat keys from appsettings, environment and command line, validated before start
* Nested configuration sections (e.g., `Ignite__Discovery__Port`)
* An Ignite.NET or Spring configuration file only

## Decision Outcome

Chosen option: "Flat keys from appsettings, environment and command line, validated before start",
because flat environment variables are what Docker and Kubernetes set most easily, validation turns misconfiguration
into one clear exit code, and a list setting comes from one source only, so sources never merge index by index
(`IgniteServerSettings.cs:130-163`).

### Consequences

* Good, because every key is documented, which a unit test enforces (`DocumentationTests`)
* Good, because invalid settings fail fast with every error listed
* Bad, because the keys are a public contract: renaming or removing one breaks deployments and the chart
* Bad, because a large surface to document and keep compatible

### Confirmation

`DocumentationTests.ServerSettings_AreInTheConfigurationDocs`; the settings tests; new settings
must be environment-configurable with safe, backward-compatible defaults (`CONTRIBUTING.md:103-105`).

## More Information

The maintainer decided on 2026-11-27 to keep every server setting, as the chart passes them through
(recorded outside the repository; to confirm at review).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D6)
- `src/AspNetCore.IgniteServer/Program.cs`
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `docs/configuration.md` (Settings)
- `CONTRIBUTING.md` (Contribution Guidelines)
