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
* Good, because an empty setting counts as not set (`IgniteServerSettings.Load`): a variable passed through empty (e.g.,
  `SSL_PROTOCOL=${SSL_PROTOCOL}` in a Compose file) keeps the default
* Good, because a value of the wrong type (e.g., `USE_SSL=1`) is listed with the other errors
* Good, because the invalid settings that `IgniteServerSettings.Validate` covers fail fast, all listed at once
* Bad, because the keys are a public contract: renaming or removing one breaks deployments and the chart
* Bad, because `SQL_QUERY_HISTORY_SIZE` is an exception: empty, it means Ignite's default, not the server's
* Bad, because a large surface to document and keep compatible
* Bad, because the settings are applied after a `-ConfigFile`, so one with a default replaces what the file sets for the
  same property (e.g., heap and off-heap sizes, metrics frequencies, SQL history): such values belong in the settings,
  while the settings that apply only when set leave the file's value (Usage in `docs/configuration.md`)

### Confirmation

`DocumentationTests.ServerSettings_AreInTheConfigurationDocs`; the settings tests (among them
`IgniteServerSettingsTests.MetricsTimes_ThatIgniteRefuses_AreInvalid`,
`IgniteServerSettingsTests.EmptyTextSetting_IsNotSet`, `IgniteServerSettingsTests.EmptyNumberOrSwitch_IsNotSet`,
`IgniteServerSettingsTests.ValuesOfTheWrongType_AreListedWithTheOtherErrors`,
`IgniteServerSettingsTests.SslFiles_MustExist`, `IgniteServerSettingsTests.WalMode_AcceptsNamesOnly` and
`IgniteServerSettingsTests.Load_ClusterEndpoints_CommaSeparated`); `IgniteConfigurationFactoryTests` (among them
`SslSettings_EachReachTheirOwnProperty_OfTheNodeAndOfTheClientConnector` and
`Options_SetJvmOptionsTimeoutsPoolsAndStorage`, with a value of its own for each setting); `ServerCommandLineTests`
(among them `PersistenceEnabled_OverridesItsSetting_AlsoWithFalse`); the integration test
`Metrics_ArePushedToAnOpenTelemetryCollector` (with an empty `OTEL_SERVICE_NAME`); new settings must be
environment-configurable with safe, backward-compatible defaults (Configuration in `CONTRIBUTING.md`).

## More Information

On 2026-11-27 the maintainer decided to keep all 71 settings, including those that a `-ConfigFile` or
`EXTRA_JVM_OPTS` could replace (thread pools, `JVM_*` sizes, metrics frequencies): the chart passes `env` through,
so removing one would break chart users. That decision is recorded only here; accepting this record confirms it.

Fixed within this decision (Tier 3), in 2.19.0, authorized by the maintainer before acceptance, which remains the
maintainer's (the decision-record gate binds from `main` onward):

* `METRICS_UPDATE_FREQUENCY_IN_SECONDS` and `METRICS_EXPIRE_TIME_IN_HOURS` must be positive: Ignite refused `0` in a
  Java stack trace that did not name the setting (2026-12-21).
* An empty setting is not set, and values of the wrong type are listed with the other errors: they were refused as
  invalid, reached Java as an empty name, or stopped the server at the first one (2026-12-23).
* Every item of a list setting is split at its commas (`IgniteServerSettings.GetList`): `-Cluster "a:47500,b:47500"`
  named one host that no node could resolve (2026-12-24).
* An empty `OTEL_SERVICE_NAME` means the default name; it ended the start (`BuildWithManagement` in
  `src/AspNetCore.IgniteServer/Program.cs`, 2026-12-24).
* `-PersistenceEnabled false` overrides `PERSISTENCE_ENABLED=true`; it was ignored (`ServerCommandLine.GetOverrides`,
  2026-12-25).
* Missing SSL files are listed; the client certificate was missed only once the node had activated its cluster
  (2026-12-25).
* `WAL_MODE` and `PAGE_EVICTION_MODE` take names only (`IgniteServerSettings.ParseEnum`): `WAL_MODE=3` passed as `None`,
  which turns the write-ahead log off (2026-12-25).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D6)
- `src/AspNetCore.IgniteServer/Program.cs`
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `src/AspNetCore.IgniteServer/IgniteServerSettings.Ssl.cs`
- `src/AspNetCore.IgniteServer/ServerCommandLine.cs`
- `docs/configuration.md` (Usage; Settings)
- `CONTRIBUTING.md` (Contribution Guidelines)
