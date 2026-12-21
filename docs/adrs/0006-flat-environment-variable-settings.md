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

The server is configured in containers and by a Helm chart. Its settings are flat keys (e.g., `ENABLE_AUTHENTICATION`),
read from `src/AspNetCore.IgniteServer/appsettings.json` (empty as shipped),
`src/AspNetCore.IgniteServer/serilog.config.json`, the environment and the command line, each overriding the previous
(`RunServerAsync` in `src/AspNetCore.IgniteServer/Program.cs`). `IgniteServerSettings` binds 70 keys; with
`OTEL_EXPORTER_OTLP_ENDPOINT`, read for the OTLP exporter, `docs/configuration.md` documents 71 settings; all errors are
listed before the server exits with `1` (`IgniteServerSettings.Validate`).

This record documents a decision the code already embodies (existing-system map, D6); accepting it
makes it binding.

## Considered Options

* Flat keys from appsettings, environment and command line, validated before start
* Nested configuration sections (e.g., `Ignite__Discovery__Port`)
* An Ignite.NET or Spring configuration file only

## Decision Outcome

Chosen option: "Flat keys from appsettings, environment and command line, validated before start",
because flat environment variables are what Docker and Kubernetes set most easily, validation turns misconfiguration
into one clear exit code, and a list setting comes from one source only, so sources never merge index by index
(`IgniteServerSettings.GetList`).

### Consequences

* Good, because every key is documented, which a unit test enforces (`DocumentationTests`)
* Good, because the invalid settings that `IgniteServerSettings.Validate` covers fail fast, all listed at once
* Bad, because the keys are a public contract: renaming or removing one breaks deployments and the chart
* Bad, because a large surface to document and keep compatible
* Bad, because the settings are applied after a `-ConfigFile`, so one with a default replaces what the file sets for the
  same property (e.g., heap and off-heap sizes, metrics frequencies, SQL history): such values belong in the settings,
  while the settings that apply only when set leave the file's value (Usage in `docs/configuration.md`)

### Confirmation

`DocumentationTests.ServerSettings_AreInTheConfigurationDocs`; the settings tests (among them
`IgniteServerSettingsTests.MetricsTimes_ThatIgniteRefuses_AreInvalid`); new settings
must be environment-configurable with safe, backward-compatible defaults (Configuration in `CONTRIBUTING.md`).

## More Information

On 2026-11-27 the maintainer decided to keep all 71 settings, including those that a `-ConfigFile` or
`EXTRA_JVM_OPTS` could replace (thread pools, `JVM_*` sizes, metrics frequencies): the chart passes `env` through,
so removing one would break chart users. That decision is recorded only here; accepting this record confirms it.

Until the repository review of 2026-12-21, `Validate` did not check `METRICS_UPDATE_FREQUENCY_IN_SECONDS` and
`METRICS_EXPIRE_TIME_IN_HOURS`: with `0`, the JVM started and Ignite refused the value in a Java stack trace that names
its own property, not the setting. Both must now be positive, as Ignite requires; `METRICS_LOG_FREQUENCY_IN_MINUTES`
needs no check, as a node starts with `0` or less. A bug fix (Tier 3) within this decision. Implemented in 2.19.0,
authorized by the maintainer on 2026-12-21 before acceptance, which remains the maintainer's (the decision-record gate
binds from `main` onward).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D6)
- `src/AspNetCore.IgniteServer/Program.cs`
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `docs/configuration.md` (Settings)
- `CONTRIBUTING.md` (Contribution Guidelines)
