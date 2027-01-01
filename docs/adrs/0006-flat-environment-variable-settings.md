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

This records an existing decision (existing-system map, D6); accepting it makes it binding.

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
* Bad, because such an empty value still hides the one of `appsettings.json`, except for a list
* Good, because a value of the wrong type (e.g., `USE_SSL=1`) is listed with the other errors
* Good, because the invalid settings that `IgniteServerSettings.Validate` covers fail fast, all listed at once
* Bad, because the keys are a public contract: renaming or removing one breaks deployments and the chart
* Bad, because a mistyped name (e.g., `ACTIVATION_MIN_SERVER_NODE`, without the final S) cannot be refused, as the
  environment also holds the variables of other programs. The server logs the names of the settings that it was given at
  the start, never their values (`IgniteServerSettings.GivenNames`): a mistyped one is missing there
* Bad, because `SQL_QUERY_HISTORY_SIZE` is an exception: empty, it means Ignite's default, not the server's
* Bad, because a large surface to document and keep compatible
* Bad, because the settings are applied after a `-ConfigFile`, so one with a default replaces what the file sets for the
  same property (e.g., heap and off-heap sizes, metrics frequencies, SQL history): such values belong in the settings,
  while the settings that apply only when set leave the file's value (Usage in `docs/configuration.md`)
* Good, because a configured file that is missing, or that the server's user may not read, is reported with its setting
  and path (`IgniteServerSettings.RequireReadableFile`); its content is not checked, so a wrong store password still
  fails later, with an error of Ignite or .NET

### Confirmation

`DocumentationTests.ServerSettings_AreInTheConfigurationDocs`; `IgniteServerSettingsTests` (among them
`GivenNames_AreTheKnownSettingsThatAreSet`); `IgniteConfigurationFactoryTests` (among them
`SslSettings_EachReachTheirOwnProperty_OfTheNodeAndOfTheClientConnector` and
`Options_SetJvmOptionsTimeoutsPoolsAndStorage`, with a value of its own for each setting, since 2027-01-01 also for the
metrics times, the failure detection timeouts, the code cache, the G1 region size and the classpath);
`ServerCommandLineTests`; the integration test `Metrics_ArePushedToAnOpenTelemetryCollector` (with an empty
`OTEL_SERVICE_NAME`). New settings must be environment-configurable with safe, backward-compatible defaults
(Configuration in `CONTRIBUTING.md`).

## More Information

On 2026-11-27 the maintainer decided to keep all 71 settings, including those that a `-ConfigFile` or `EXTRA_JVM_OPTS`
could replace (thread pools, `JVM_*` sizes, metrics frequencies): the chart passes `env` through, so removing one would
break chart users. That decision is recorded only here; accepting this record confirms it.

Fixed within this decision (Tier 3), in 2.19.0 between 2026-12-21 and 2027-01-01, authorized by the maintainer before
acceptance:

* Listed as errors before the start: metrics times of `0`, values of the wrong type, missing SSL files, and numbers for
  `WAL_MODE` and `PAGE_EVICTION_MODE` (`WAL_MODE=3` passed as `None`, which turns the write-ahead log off).
* An empty setting is not set, an empty `OTEL_SERVICE_NAME` included.
* Every item of a list setting is split at its commas (`-Cluster "a:47500,b:47500"`), and `-PersistenceEnabled false`
  overrides `PERSISTENCE_ENABLED=true`.
* The log names the settings that were given: a server with a mistyped name had started alone and become ready without a
  hint. Guessing similar names instead could warn about the variables of other programs.
* Each configured file is opened (`AFileWithoutReadPermission_IsAnError_ThatNamesItsSetting`): an unreadable client
  certificate had stopped the server with an error that named neither the file nor the setting. The store passwords are
  not checked there, as that would refuse stores in a format that only Java reads.
* An empty `-Cluster ""` (e.g., from an unset variable in a start script) overrides nothing, as the other options do
  (`EmptyOption_OverridesNothing`, 2026-12-31). It had removed the `CLUSTER_ENDPOINTS` of the environment: a node with
  `CLUSTER_ENDPOINTS=other-node:47500` started alone, as a cluster of its own. An empty list in one source no longer
  hides the list of a lower one, and a list of separators only (e.g., `CLUSTER_ENDPOINTS=$A,$B` without these
  variables), which ended in the same way, is an error (`AnEmptyList_LeavesTheLowerSource_AndSeparatorsOnlyAreAnError`,
  2026-12-31).
* Values that Ignite or .NET refuses are listed before the start (`ValuesThatIgniteOrDotNetRefuses_AreInvalid`,
  2026-12-31, tried on Ignite 2.18.0; `METRICS_EXPIRE_TIME_IN_HOURS` above 256,204,778 h, the longest time span of .NET,
  on 2027-01-01): an `SPI_PORT` below 1024 or above 65435, as Ignite's range of 100 ports must fit;
  an off-heap size of 10 MB or less; and a shutdown timeout above 2,147,483 s, the longest wait of .NET.
* The server warns when `DEFAULT_OFF_HEAP_MEMORY` or `PAGE_EVICTION_MODE` replaces the `maxSize` or `pageEvictionMode`
  of a `-ConfigFile` (`ConfigurationFile_DataRegion_IsReplacedWithAWarning`, 2026-12-31). Ignite.NET fills in its
  defaults, so the file itself is asked whether it sets them (`IgniteConfigurationFactory.ApplyStorage`): a file with 4
  GB and `pageEvictionMode` `Disabled`, without persistence, gives a region of 2 GB with `Random2Lru`. Keeping the
  file's values instead would change the documented precedence (Tier 1). The strongest argument against is that the
  guide already says so; but nothing at run time showed it, and evicted entries are gone.
* A file that is missing or unreadable is reported with its full path (`AMissingFile_IsReportedWithItsFullPath`,
  2027-01-01): relative paths start at the directory of the server, which the message and the guide did not say.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D6)
- `src/AspNetCore.IgniteServer/Program.cs`
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `src/AspNetCore.IgniteServer/IgniteServerSettings.Ssl.cs`
- `src/AspNetCore.IgniteServer/ServerCommandLine.cs`
- `docs/configuration.md` (Usage; Settings)
- `CONTRIBUTING.md` (Contribution Guidelines)
