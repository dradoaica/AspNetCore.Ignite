# Existing system map: AspNetCore.Ignite

- **Commit:** `main` at the 2.19.0 squash-merge (the code of 836cff5247710384abf2fb1c1d6dd7d0b7631878, plus the fixes
  of the repository reviews of 2026-12-05, 2026-12-21, 2026-12-23, 2026-12-24 and 2026-12-25); first mapped at
  70533d57d3570ec087e3fe0d54ab643376c0c423, then refreshed (step 1 of the command) after each round of changes:
  the decisions made since (recorded in ADR-0010, ADR-0016, ADR-0019, ADR-0020 and ADR-0027) and the fixes of the
  repository audits
- **Helm chart read at:** `dradoaica/helm-charts` local clone, its 2.19.0 branch (to be merged into `main`), commit
  68bb7d6252527c6a88d60a053a569d18c027ad56 (not fetched: the remote may be newer). Chart paths below are relative to
  that repository and start with `charts/aspnetcore-ignite-server/` unless they start with `templates/`, `values.yaml`
  or `README.md` (then the same folder is meant).
- **Date:** 2026-11-30 (overview, deep dive, full read), 2026-12-01 (refresh), 2026-12-05 (refresh after the
  repository review)
- **Companion files:** [public-contracts.md](public-contracts.md) (every setting, endpoint, metric and API member),
  [capabilities.md](capabilities.md) (features as built), [product-intent.md](product-intent.md) (intent, for the
  maintainer), and the `Proposed` ADR-0001 to ADR-0027 in `docs/adrs/` (D1–D27 in ADR-0001 to ADR-0026, D24 and D25
  together in ADR-0024)
- **Persona:** systems-architect (`.agents/agents/systems-architect.md`)
- **Read:** every tracked file of `src/`, `docs/`, `scripts/`, `.github/`, the root build and container files, the
  vendor adapter files, and every file of the chart.
- **Not read, or read only in part:**
  - `.agents/` and `README(cogov-a-sdlc).md` beyond its headings: the agent governance framework, not the product.
  - `CODE_OF_CONDUCT.md` and `LICENSE.md` beyond their headers (Contributor Covenant 3.0; MIT).
  - `.gitignore` beyond searches for key, certificate and build-output patterns (the Visual Studio template,
    `.gitignore:1-4`).
  - Test files: read through their method names, comments, assertions and settings, not every setup line.
  - The chart's `README.md` values table, which helm-docs generates from `values.yaml` (read in full).


This map says what exists, not what should be built. It is input data and authorizes no work
(`docs/initial-product-specs/README.md`).

## Purpose

- A .NET host that runs one Apache Ignite 2 server node per process in Ignite.NET embedded mode (a JVM in the
  process), with authentication on by default and TLS available but off (`README.md:3-10`,
  `docs/architecture.md:5-8`). Shipped as the `aspnetcore.ignite-server` container image (`README.md:17-21`) and run
  in Kubernetes by the `aspnetcore-ignite-server` Helm chart (`charts/aspnetcore-ignite-server/Chart.yaml:1-6`).
- A thin-client library, `AspNetCore.Ignite`, for ASP.NET Core applications: dependency injection, options, logging,
  health checks and resilient connections (`src/AspNetCore.Ignite/AspNetCore.Ignite.csproj:6`, `docs/client.md:1-37`).
- Version 2.19.0 targets Apache Ignite 2.19.0 but runs Ignite 2.18.0 until 2.19.0 is released
  (`Directory.Packages.props:4-7`). The project version follows the Ignite version (`CONTRIBUTING.md:91-97`).
- Origin: extracted from the Tarzan project (`README.md:1`). License MIT (`LICENSE.md:1-3`).

## Components and boundaries

Paths in this section are under `src/AspNetCore.IgniteServer/` unless stated.

| Component                               | Path                                                    | Boundary / responsibility                                                                                                       |
|-----------------------------------------|---------------------------------------------------------|---------------------------------------------------------------------------------------------------------------------------------|
| Server host                             | `src/AspNetCore.IgniteServer`                           | Exe, `net10.0`, not packable (`AspNetCore.IgniteServer.csproj:4-7`); references the client library (`:54`)                      |
| `Program`                               | `Program.cs:20-195`                                     | SIGTERM handling, config build, validation (exit 1), host with or without Kestrel, DI registrations (`:183-195`)               |
| `ServerCommandLine`                     | `ServerCommandLine.cs:15-107`                           | System.CommandLine options mapped to settings keys; the host, not the parser, handles SIGTERM (`:91-98`)                       |
| `IgniteServerSettings` (partial ×5)     | `IgniteServerSettings*.cs`                              | Binding (`IgniteServerSettings.cs:144-206`) and validation (`:209-221`) of 70 `ConfigurationKeyName` keys                       |
| `IgniteServerHostedService`             | `IgniteServerHostedService.cs:26-227`                   | Owns the node for the host lifetime; renders Spring XML (`:53-57`); stop and exit code (`:80-111`); security warnings (`:170-220`) |
| `IgniteServerRunner`                    | `IgniteServerRunner.cs:35-653`                          | Phase state machine (`:53-62`, `:592-600`); `Run`/`Restart`/`Stop`/`Dispose`; one lock `gate`, never held while Ignite is called (`:23-33`) |
| `NodeRun`                               | `NodeRun.cs:17-139`                                     | One start of the node: start/stopping/stopped signals; the node is stopped once (`:13-14`, `:117-135`)                          |
| `INodeLauncher`                         | `INodeLauncher.cs:6-21`                                 | Seam over `Ignition.Start/Stop`, faked in unit tests (`tests/AspNetCore.Ignite.UnitTests/FakeNodeLauncher.cs:11-17`)            |
| `ClusterActivator`                      | `ClusterActivator.cs:32-224`                            | Activation, baseline auto-adjust, deactivation by the last server node, under its own `stateLock` (`:18-22`, `:43-45`)          |
| `IgniteUserPasswordManager`             | `IgniteUserPasswordManager.cs:20-315`                   | Applies `IGNITE_USER_PASSWORD` via a thin client to its own connector (`:50-92`)                                                |
| `SslFileRestarter`, `FileChangeWatcher` | `SslFileRestarter.cs:25-268`, `Utils/FileChangeWatcher.cs` | Polls the SSL files (of a `-ConfigFile` too), debounce 10 s + jitter, waits while unsafe (`SslFileRestarter.cs:225-251`), graceful restart or exit 1 (`:147-223`)                          |
| `SpringConfigRenderer`                  | `Utils/SpringConfigRenderer.cs:11-128`                  | Renders `{{NAME}}` tokens (escaped) and XML fragments (verbatim; none is dropped, `:36-49`) into a private temp file            |
| `IgniteConfigurationFactory`            | `IgniteConfigurationFactory.cs:22-518`                  | The .NET `IgniteConfiguration`: defaults, `-ConfigFile`, JVM, timeouts, storage, discovery, auth, node SSL                      |
| Listeners                               | `Listeners/*.cs`                                        | `RebalanceTracker` (readiness catch-up), `LostPartitionsListener` (reset), `DiscoveryEventListener` (logging)                   |
| Management                              | `Management/*.cs`, `Program.cs:120-181`                 | Health checks and `System.Diagnostics.Metrics` instruments exported to Prometheus and optionally OTLP                          |
| Logging bridge                          | `Utils/SerilogIgniteLogger.cs:13-57`                    | Ignite (Java and .NET) logs to Serilog, verbatim; Debug and Trace not forwarded (`:44-46`)                                     |
| `IgniteNodeState`, `ServerExit`         | `IgniteNodeState.cs:7-27`, `ServerExit.cs:9-29`         | What health/metrics read; first-cause-wins exit code                                                                            |
| Control utility wrapper                 | `control.sh:1-63`                                       | Runs Ignite's `CommandHandler` in its own JVM with the node's credentials from an argument file                                 |
| Client library                          | `src/AspNetCore.Ignite`                                 | NuGet package `AspNetCore.Ignite`, `net10.0` (`AspNetCore.Ignite.csproj:4-5`)                                                   |
| JVM / Ignite node                       | in-process                                              | Ignite jars from the `Apache.Ignite` package plus Maven modules in `/app/libs` (`JavaLibs.props:3-9`)                           |
| Helm chart (other repository)           | `charts/aspnetcore-ignite-server/templates/`            | StatefulSet, two Services, Role, Secrets, ConfigMap, optional NetworkPolicy, PDB, HPA, Ingress, `helm test` pod                 |

**Threading and ordering** (`IgniteServerRunner.cs:23-33`): `Run` runs on a thread-pool thread (since .NET 10 the host
runs all of `ExecuteAsync` there, `IgniteServerHostedService.cs:76-78`); `Restart`, `Stop`, `Dispose` and the node's
own stop come from other threads. Lock order: `gate` → `NodeRun`'s lock; `ClusterActivator.stateLock` is never taken
under either. The node's stop is observed through an `ILifecycleHandler` registered in the configuration, so a stop
before `Ignition.Start` returns is seen (`IgniteServerRunner.cs:639-652`).

**Formal model** (`docs/tlaplus/ServerLifecycle/ServerLifecycle.tla`): every action is one `lock (gate)` block, one
`NodeRun` call or one Ignite call (`ServerLifecycle.tla:6-12`); threads are Run, Stop, up to two Restart callers,
Dispose, one stop task per start, and Ignite (`ServerLifecycle.tla:6-10`). Bounds: at most 1 + restarters runs, one own
stop, the node either alone or with other server nodes (`ServerLifecycle.tla:19-26`, `MC*.cfg`). Safety invariants and
liveness properties are at `ServerLifecycle.tla:501-537`; `Allowed` (`ServerLifecycle.tla:30-36`) equals
`IgniteServerRunner.AllowedTransitions`, which `tests/AspNetCore.Ignite.UnitTests/DocumentationTests.cs:29-46` enforces.
All four configs hold, and eight mutations are each caught (`docs/tlaplus/README.md:65-93`). Not modeled: baseline,
password, rebalancing, `WaitForServerNodes`, time (`docs/tlaplus/README.md:51-63`).

Inferred: the only hard boundary between the two deliverables is the project reference from the server to the library
(`AspNetCore.IgniteServer.csproj:54`) and `InternalsVisibleTo AspNetCore.IgniteServer` (`AspNetCore.Ignite.csproj:44`).
The server reuses the library's `IgniteClientFactory`, `CacheFactory` and `IgniteLoggerAdapter.Format`
(`IgniteUserPasswordManager.cs:226-231`, `:292-314`, `Utils/SerilogIgniteLogger.cs:30`).

## Interfaces (APIs, events, CLIs, files)

**Network ports (server image)** (`Dockerfile:61-63`, `SECURITY.md:83-88`):

| Port        | Protocol                                     | Default                                                                                              |
|-------------|----------------------------------------------|------------------------------------------------------------------------------------------------------|
| 10800       | Ignite thin client / JDBC / ODBC (connector) | on; TLS only with `USE_CLIENT_SSL` (`docs/configuration.md:153-154`)                                 |
| 47500       | Discovery SPI                                | on; TLS only with `USE_SSL` (`IgniteConfigurationFactory.cs:111-125`)                                |
| 47100       | Communication SPI                            | on; TLS only with `USE_SSL`                                                                          |
| 9464        | HTTP management (Kestrel)                    | on, all interfaces, no authentication (`Program.cs:130`, `IgniteServerSettings.Management.cs:34-38`) |
| 8080, 11211 | REST (Jetty) and TCP binary protocol         | off: the connector configuration is set to null (`IgniteServerSettings.cs:331-333`)                  |

**HTTP management endpoints** (`Program.cs:158-179`, `docs/configuration.md:219-236`):

- `/health/liveness`: no checks, so it answers 200 while Kestrel runs.
- `/health/startup`: healthy once the node has joined the topology, also before activation
  (`Management/IgniteNodeHealthCheck.cs:23-35`).
- `/health/readiness`: healthy when the node runs, the cluster was activated, and, with `READY_WHEN_REBALANCED`, the
  node has caught up (`IgniteNodeHealthCheck.cs:7-20`, `IgniteServerRunner.cs:190-210`); later rebalances
  (`Listeners/RebalanceTracker.cs:133-134`), or a later deactivation of the cluster, do not make a ready node unready.
- `/metrics`: Prometheus. Instruments of meter `Ignite`, exported with the `ignite_` prefix
  (`Management/IgniteNodeMetrics.cs:21-22`): `node_ready`, `node_rebalancing_caches`, `cluster_active`,
  `cluster_server_nodes`, `cluster_baseline_nodes`, `cluster_lost_partitions`, JVM heap/CPU/GC/thread/job/message
  gauges, `node_sent_bytes`/`node_received_bytes` counters, eight `data_region_*` gauges (label `region`), and, with
  `METRICS_PER_CACHE`, `cache_local_entries`, `cache_lost_partitions`, `cache_rebalancing` (label `cache`)
  (`IgniteNodeMetrics.cs:51-174`). One node snapshot per second at most, a failed one cached too
  (`IgniteNodeMetrics.cs:215-245`). Health results and .NET runtime metrics are also exported (`Program.cs:151-154`).
- OTLP push of the same meter when `OTEL_EXPORTER_OTLP_ENDPOINT` is set (`Program.cs:139-149`).
- Recommended Prometheus alerts: lost partitions, offline baseline node (before it leaves the baseline), missing server
  nodes, inactive cluster, node not ready, evicting entries (`docs/kubernetes.md:89-129`).

**CLI** (`ServerCommandLine.cs:17-64`, `docs/configuration.md:5-22`): `-Cluster`, `-ConfigFile`, `-ConsistentId`,
`-OffHeap`, `-OnHeap`, `-PersistenceEnabled` (or with `false`), `-SpiPort`, `-Help`; case-sensitive; invalid arguments
exit 1 (`tests/AspNetCore.Ignite.UnitTests/ServerCommandLineTests.cs:84-92`).

**Control utility** (`control.sh:1-63`, `docs/configuration.md:243-263`): Ignite's `CommandHandler` in a separate JVM
(heap up to 256 MB). It passes the node's credentials and, with `USE_CLIENT_SSL`, its stores through a temporary
argument file rather than the command line (`control.sh:13-55`); without `IGNITE_USER_PASSWORD` it uses the default
password (`control.sh:47-49`). Snapshots go to `/app/work/snapshots` (`docs/configuration.md:259-263`).

**Configuration contract** (`Program.cs:43-49`): `appsettings.json` < `serilog.config.json` < environment < command
line. `appsettings.json` is `{}` (`src/AspNetCore.IgniteServer/appsettings.json:1`); defaults live in code. List
settings (`CLUSTER_ENDPOINTS`, `SQL_SCHEMAS`) come from the single highest-priority source, each item split at commas
(`IgniteServerSettings.cs:182-206`); an empty setting keeps its default (`:144-180`). Validation collects every error
before exit 1 (`IgniteServerSettings.cs:209-300`, `IgniteServerSettings.Jvm.cs:66-99`,
`IgniteServerSettings.Ssl.cs:55-74`, `IgniteServerSettings.Management.cs:46-64`), including: Kubernetes discovery needs
`K8S_NAMESPACE`/`K8S_SERVICE_NAME` (`IgniteServerSettings.cs:245-254`); `SPI_PORT` without static endpoints is refused,
as it would fall back to multicast (`:256-267`); an emoji in `IGNITE_USER_PASSWORD` is refused (`:270-283`); the SSL
files must exist (`IgniteServerSettings.Ssl.cs:76-84`); `GRACEFUL_STOP_TIMEOUT_IN_SECONDS` <
`SHUTDOWN_TIMEOUT_IN_SECONDS` (`IgniteServerSettings.Management.cs:52-58`). Documented in
`docs/configuration.md:76-217`; `DocumentationTests.cs:11-27` fails on an undocumented key. New settings must work from
environment variables, with safe, backward-compatible defaults (`CONTRIBUTING.md:110-112`).

**Spring XML extension points**: `SPRING_EXTRA_BEANS_FILE` and `SPRING_EXTRA_PROPERTIES_FILE` are inserted verbatim
(`IgniteServerSettings.cs:73-88`, `:325-338`); the result must be well-formed XML
(`IgniteServerHostedService.cs:152-164`). Sections verified on a node: user attributes, binary, cache, executor, SQL
and transaction configuration, and the collision, deployment, failover and load-balancing SPIs; the .NET configuration
wins for encryption, discovery, communication, storage and the connector (`docs/configuration.md:126-134`).
`-ConfigFile` (Ignite.NET XML) applies only the root properties it names; nested configurations replace the defaults
as a whole (`IgniteConfigurationFactory.cs:168-217`); a `springConfigUrl` is skipped with a warning, as the rendered
Spring configuration replaces it (`:204-213`). `EXTRA_JVM_OPTS` (shell-style split, `:269-329`) and
`EXTRA_CLASSPATH` (`:261-266`, `:375-388`) extend the JVM. The settings are applied after the file, so those with a
default replace its values for the same properties (e.g., heap, off-heap, metrics, SQL history;
`docs/configuration.md:24-39`); the node's own address replaces the file's `ipFinder` with a warning, unless
`USE_TCP_DISCOVERY_STATIC_IP_FINDER=false` (`IgniteConfigurationFactory.cs:472-487`).

**Exit codes** (`ServerExit.cs:11-21`, `docs/configuration.md:61-74`): `0` graceful stop, `1` failure (invalid
settings, failed start, a password that cannot be applied, node stopped on its own, SSL restart timed out), `2` the
node did not stop gracefully within `GRACEFUL_STOP_TIMEOUT_IN_SECONDS`. First cause wins. `3` comes from the JVM, which
ran out of memory (`ExitOnOutOfMemoryError`, `IgniteConfigurationFactory.cs:143`), and `130` from Ignite: its failure
handler halts the JVM, and so the process, after a critical failure (e.g., a full data region).

**Files**: the template `config/spring-config.xml` (`IgniteServerHostedService.cs:53-57`), into which `USE_CLIENT_SSL`
inserts the thin client connector (`IgniteServerSettings.cs:22-44`, `:328-330`); sample `-ConfigFile`s
`config/default-config.xml` (empty) and `config/persistent-config.xml` (persistence on); `config/jvm-add-opens.args`
(Java 17 `--add-opens`, read by the server and `control.sh`, `IgniteConfigurationFactory.cs:331-334`,
`control.sh:58-60`); `serilog.config.json` (level Information, Microsoft at Warning, its health checks at Fatal, so that
unhealthy probes are not logged, machine and thread enrichers,
`src/AspNetCore.IgniteServer/serilog.config.json:1-26`).

**Events (internal)**: the node raises only the event types in `RequiredEventTypes` (plus a `-ConfigFile`'s): node
joined/left/failed/segmented, rebalance started/stopped, partition data lost, cache stopped
(`IgniteConfigurationFactory.cs:32-43`, `:73-75`). Consumers: `RebalanceTracker` (registered in the configuration,
so it sees rebalancing during join, `IgniteServerRunner.cs:100-115`), `LostPartitionsListener` and
`DiscoveryEventListener` (registered after activation, `IgniteServerRunner.cs:412-429`). No external message bus.

**Client library public API** (`docs/client.md:16-81`):

- `IIgniteManager` (`src/AspNetCore.Ignite/Abstractions/IIgniteManager.cs:10-63`): `GetClientAsync`,
  `GetOrCreateCacheClientAsync`, `DestroyCacheAsync`; obsolete and blocking, to be removed in the next major version:
  `GetOrCreateCacheClient`, `DestroyCache`.
- `IgniteExtensions` (`IgniteExtensions.cs:17-111`): `AddIgnite(Action<IgniteClientOptions>?)` applies the flat
  `ASPNETCORE_IGNITE_*` keys of the registered `IConfiguration`, then the delegate (`:19-45`, `:100-109`);
  `AddIgnite(IConfiguration section)` binds a section whose endpoints replace the flat ones (`:47-79`);
  `IHealthChecksBuilder.AddIgnite(...)` (`:81-98`).
- `IgniteManager` (`IgniteManager.cs:19-315`, retries by its own `Retry` and `RetryAsync`), `IgniteClientOptions`
  (`Options/IgniteClientOptions.cs:8-97`), `IgniteCacheOptions` (`Options/IgniteCacheOptions.cs:4-22`),
  `IgniteClientFactory` (`IgniteClientFactory.cs:16-115`), `IgniteHealthCheck`
  (`HealthChecks/IgniteHealthCheck.cs:10-62`), `IgniteLoggerAdapter` (category `Apache.Ignite`, messages passed
  verbatim, `Logging/IgniteLoggerAdapter.cs:9-52`), `SystemExtensions.FullNameWithoutAssemblyInfo`
  (`Utils/SystemExtensions.cs:7-20`).
- `IgniteClientFactory.ConnectAsClient(IgniteConfiguration)` starts a **thick client node** (a JVM) in the calling
  process (`IgniteClientFactory.cs:102-108`); the servers admit it only with their authentication and shutdown policy
  (`docs/client.md:100-135`).
- `CacheFactory` (`CacheFactory.cs:21`): connection members are `[Obsolete]` and forward to `IgniteClientFactory`
  (`:24-85`), to be removed in the next major version (`docs/upgrading.md:104-106`,
  `tests/AspNetCore.Ignite.UnitTests/IgniteClientFactoryTests.cs:13-18`); `GetOrCreateCache` (thick, with platform
  cache, `CacheFactory.cs:87-123`) and `GetOrCreateCacheClient` (thin, `:125-173`) stay.
- Distribution: GitHub Packages (needs a token even for a public package) and nuget.org once the release has a key
  (`docs/client.md:6-14`).

## Data stores and schemas

- **Ignite native persistence** (data, indexes, WAL) under `WorkDirectory` = `<app>/work` = `/app/work`
  (`IgniteConfigurationFactory.cs:151`, `Dockerfile:47-49`); `STORAGE_PATH`, `WAL_PATH`, `WAL_ARCHIVE_PATH` override
  (`IgniteConfigurationFactory.cs:410-417`). WAL segment 256 MiB (`:30`), `IGNITE_WAL_MMAP=false` (`:136`): with 10
  segments and an archive of up to 1 GB, a node needs about 4 GB besides its data (`docs/configuration.md:395-398`).
- **Persistence is on** when `PERSISTENCE_ENABLED` or `ENABLE_AUTHENTICATION` (default `true`) is set: "Authentication
  needs it, because Ignite stores its users on disk"; it is only ever turned on, never off
  (`IgniteConfigurationFactory.cs:396-401`). So the default image is persistent. The cluster counts as persistent
  (activation, baseline timeout, lost partitions) when any data region is, also one that only a `-ConfigFile` makes
  persistent (`IgniteConfigurationFactory.cs:422-429`, `IgniteServerRunner.cs:94`). Persistent regions evict
  nothing but always have `Random2Lru`, the layout of data stored up to 2.18; in-memory regions default to it
  (`IgniteConfigurationFactory.cs:403-408`). The chart
  warns that authentication without chart persistence keeps the data in an `emptyDir` (`templates/NOTES.txt:21-24`).
- **Default data region** "default", max size `DEFAULT_OFF_HEAP_MEMORY` (2048 MB)
  (`IgniteConfigurationFactory.cs:390-395`, `:506-516`, `IgniteServerSettings.Jvm.cs:13-14`); JVM heap fixed at
  `DEFAULT_ON_HEAP_MEMORY` (1024 MB, initial = max) (`IgniteConfigurationFactory.cs:238-241`). Memory sizing formula:
  `docs/configuration.md:400-425`.
- **Cache layout set by the client library**: PARTITIONED caches with one backup and a `QueryEntity` from the key and
  value types (SQL-visible), every cache of the same value type in one cache group named after the type
  (`CacheFactory.cs:103-118`, `:154-194`, `Options/IgniteCacheOptions.cs:6-21`). Group names drop assembly versions
  (`Utils/SystemExtensions.cs:9-20`), and one over 227 bytes, too long for Ignite's directories, becomes the short name
  and a hash (`CacheFactory.cs:27-31`, `:196-211`); the 2.19.0 naming change puts new caches of multi-argument generic
  types in another group than existing ones (`docs/upgrading.md:98-100`). Names that do not work (an emoji, or too long
  for a directory of the servers) are refused (`CacheFactory.cs:175-191`); names in a group that the servers cannot save
  (a `/`, or more than 237 bytes) are not: such a cache is missing after a full restart until an application creates it
  again (`docs/client.md:83-98`). Inferred: group and backups of an existing cache cannot change after creation, so
  these defaults are durable.
- **SQL schemas** created on start from `SQL_SCHEMAS` (`IgniteConfigurationFactory.cs:96-99`). No application schema
  or migration exists in this repository.
- **Users**: Ignite's built-in `ignite` user only, default password `ignite`, changed with `ALTER USER` through a
  temporary per-node cache `alterUserSqlDdlCommand-<sha256(consistentId)[0..8]>` with 0 backups, destroyed afterwards
  (`IgniteUserPasswordManager.cs:22-40`, `:104-116`, `:279-290`).
- **Baseline topology**: set at first activation of a persistent cluster, then auto-adjusted after
  `BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS` (300 s persistent, 30 s in-memory) (`ClusterActivator.cs:77-92`,
  `IgniteServerSettings.cs:302-307`, `docs/configuration.md:375-393`).
- **Snapshots**: `control.sh --snapshot create` into `/app/work/snapshots`; restore only into caches that do not exist
  (`docs/configuration.md:259-263`).
- **Kubernetes volumes** (chart): PVC `storage` 8Gi at `/app/work` and PVC `wal` 8Gi at `/wal` (`WAL_PATH`,
  `WAL_ARCHIVE_PATH=/wal/archive`), both RWO; retention policy off by default (`values.yaml:202-247`,
  `templates/stateful-set.yaml:201-214`, `:255-301`, `templates/_helpers.tpl:221-225`). Without persistence, `/app/work`
  is an `emptyDir` (`templates/stateful-set.yaml:227-230`).
- **Upgrade data compatibility**: the `chart-upgrade` job writes data through REST on chart 2.18.2 (image 2.18.0),
  recreates the StatefulSet with the old claim name and no WAL volume, and reads the data back
  (`.github/workflows/tests.yml:322-434`); on demand only (`:23-26`). The documented steps are
  `docs/upgrading.md:108-159`.

## Dependencies and runtimes

- .NET SDK 10.0.100, `rollForward: latestFeature` (`global.json:2-6`); `net10.0`; `AnalysisLevel 10.0-recommended`,
  nullable on (`src/Directory.Build.props:7-12`); warnings are errors in CI (`Directory.Build.props:4-9`). Server GC
  (`AspNetCore.IgniteServer.csproj:11`).
- Central package management (`Directory.Packages.props:2-4`): `Apache.Ignite` 2.18.0, `Microsoft.Extensions.*`
  10.0.15, OpenTelemetry 1.21.0, prometheus-net 8.2.1, Serilog 4.4.0 (+ sinks/enrichers),
  System.CommandLine 3.0.0; tests: xunit 2.9.3, Xunit.SkippableFact, Testcontainers 4.17.0, coverlet,
  `Microsoft.Extensions.TimeProvider.Testing` (`:11-40`). The library no longer depends on `Apache.Ignite.Linq` or
  Polly (`docs/upgrading.md:77-84`): its retries are its own (`IgniteManager.cs:257-297`).
- Java modules downloaded from Maven Central with pinned SHA-256: ignite-control-utility, ignite-json,
  ignite-kubernetes, ignite-rest-http, Jetty 11.0.24, Jackson 2.21.x (overriding Ignite's 2.19.0 for CVEs), slf4j
  (`src/AspNetCore.IgniteServer/JavaLibs.props:15-31`); verified on build (`:52-61`). `scripts/update-java-libs.py`
  derives them from the modules' POMs minus the jars the NuGet package ships (read from its `.nupkg`), adds the
  dependencies of the package's own modules that it lacks, keeps overrides only while newer, and rewrites the hashes
  (`scripts/update-java-libs.py:2-14`, `:63-93`, `:106-178`).
- JVM: Java 17 with 24 `--add-opens` (`config/jvm-add-opens.args`); defaults G1, `-XX:+AlwaysPreTouch`,
  `-XX:+ExitOnOutOfMemoryError`, heap dump to `/tmp/heapdump.hprof`, `-Djava.net.preferIPv4Stack=true`, `-Xrs` (the
  .NET host, not the JVM, handles SIGTERM) (`IgniteConfigurationFactory.cs:24-28`, `:131-146`, `:251-259`).
- Runtime image: `mcr.microsoft.com/dotnet/aspnet:10.0-noble` + a jlink'd Eclipse Temurin 17 JRE, base images pinned by
  digest (`Dockerfile:6`, `:23-27`, `:31`), with `LANG=C.UTF-8`, as Ignite names files after caches (`:35-37`). Bundled
  H2 1.4.197 (via ignite-indexing) with two CVEs accepted until 2027-05-01 (`.trivyignore:3-7`).
- Kubernetes IP finder of Ignite 2.18 reads the deprecated Endpoints API (warnings from Kubernetes 1.33)
  (`docs/kubernetes.md:149-153`, `templates/role.yaml:12-21`).
- TLC v1.7.4 (`tla2tools.jar`, SHA-256 pinned) for the model check (`scripts/ci/check-tla.sh:10-18`).
- Dependabot: weekly NuGet, Docker and GitHub Actions; Ignite, Microsoft.Extensions and the .NET/Java images are held to
  their current major (`.github/dependabot.yml:7-47`); actions pinned by commit SHA (`:53-54`).
- Chart: `kubeVersion >= 1.26.0` (`charts/aspnetcore-ignite-server/Chart.yaml:25`); image
  `ghcr.io/dradoaica/aspnetcore.ignite-server:<appVersion>` (`values.yaml:41-49`, `templates/_helpers.tpl:116-126`).

## Build, test, and deploy

- **Build**: `dotnet build` of `AspNetCore.Ignite.slnx` (2 src, 2 test projects, `AspNetCore.Ignite.slnx:18-25`). The
  `RestoreJavaLibs` MSBuild target downloads the Java modules (`JavaLibs.props:34-68`). Sample keystores are copied only
  in Debug (`AspNetCore.IgniteServer.csproj:42-51`). Local run: `CONTRIBUTING.md:33-57`,
  `scripts/ignite-run-inmem.cmd:1-4`.
- **Image**: multi-stage `Dockerfile` (build on the build platform, runtime for linux/amd64 and linux/arm64,
  `Dockerfile:1-4`); non-root user 1001 (`:52`); Docker `HEALTHCHECK` on `/health/liveness` (`:56-57`).
- **Unit tests** (`tests/AspNetCore.Ignite.UnitTests`, no Docker, no JVM): 222 test methods in 25 files. Lifecycle
  orderings on `FakeNodeLauncher`, whose starts, stops, cluster reads and activations a test can hold back
  (`FakeNodeLauncher.cs:11-17`; `IgniteServerLifecycleTests.cs`: restarts, own stops, stops during start and activation,
  the TLA+-found restart race at `IgniteServerLifecycleTests.cs:408-436`, last-node deactivation waiting for activation
  at `IgniteServerLifecycleTests.cs:438-467`). Settings and validation (`IgniteServerSettingsTests.cs`), configuration
  factory including that every scalar property Ignite writes to XML is applied from `-ConfigFile`
  (`IgniteConfigurationFactoryTests.cs:120-147`), listeners, metrics, password endpoint selection
  (`IgniteUserPasswordManagerTests.cs:42-108`), Kubernetes secret symlink swaps seen by the watcher
  (`FileChangeWatcherTests.cs:87-118`), client retries and shared connection and the retry helpers
  (`IgniteManagerTests.cs`), the address of `DnsUtils` (`DnsUtilsTests.cs`), and tie-ins to docs: settings documented,
  TLA+ transitions equal, log texts present (`DocumentationTests.cs`, `ServerLogTests.cs:44-47`).
- **Integration tests** (`tests/AspNetCore.Ignite.IntegrationTests`, Docker via Testcontainers): 28 test methods in two
  parallel collections, one shared node and clusters of their own (`IgniteServerFixture.cs:183-193`). The shared node
  uses a password with quotes and XML/SQL special characters (`IgniteServerFixture.cs:93-94`). Scenarios: password
  change, rotation and refusal (exit code 1), client library and health check, cache and type names that are no plain
  file names, no secrets in node attributes, SQL history off (`IgniteServerTests.cs`); activation after minimum nodes,
  each password applied on its own node only, rebalance before readiness, a cache destroyed during its rebalance, lost
  partitions in memory, persistent and found at the activation (`ClusterActivationTests.cs`); endpoints and metrics,
  REST off by default, shipped config files, Spring sections, control utility, OTLP push, peer class loading off, exit
  codes 0/1, last-node deactivation (`ManagementAndLifecycleTests.cs`); client certificates required, server certificate
  validated, rotation restarts, last-node rotation (`SslScenarioTests.cs`). Tests wait for log texts listed in
  `ServerLog.cs:1-25`. Without Docker they skip locally but fail in CI or with `IGNITE_SERVER_IMAGE`
  (`IgniteServerFixture.cs:30-58`, `DockerSupport.cs:8-12`).
- **Tests workflow** (`.github/workflows/tests.yml`): `docs` (architecture names, no relative links in the package's
  readme, Mermaid with mermaid-cli 11.4.2, the cases of the release-tag, chart, coverage, documentation and certificate
  scripts, `bash` with `pipefail` in every workflow, the governance checker and its tests on Python 3.13, which
  `.github/workflows/govern-check.yml` repeats on pull requests and `main`;
  `tests.yml:46-80`, `scripts/ci/check-docs.sh:1-56`, `scripts/ci/test-release-tags.sh:23-32`,
  `scripts/ci/test-scripts.sh:33-125`), `tla` (`tests.yml:82-90`), `image` (build once, Trivy HIGH/CRITICAL with a fix,
  a CRITICAL fails, `tests.yml:92-145`), `image-arm64` (native build and smoke test, `tests.yml:147-184`), `tests` (unit
  with coverage, a coverage gate, dependency scan, integration, `tests.yml:186-253`), `chart` (2-node persistent cluster
  in kind, paired versions, `helm test`, `tests.yml:255-317`, `scripts/test-chart.sh:1-53`), `chart-upgrade` (on demand,
  `tests.yml:319-434`). Coverage is reported to the job summary, and the build fails below 78% of the lines of `src/`
  (`tests.yml:243-245`, `scripts/ci/check-coverage.sh:1-23`).
- **Release workflow** (`.github/workflows/release.yml`): on a published GitHub release, reruns Tests
  (`release.yml:29-30`); validates the tag as a semver before it reaches jobs holding tokens (`release.yml:42-52`);
  moves `latest`/`<major>`/`<major>.<minor>` only for the highest release of a line (`release.yml:63-73`,
  `scripts/ci/release-tags.sh:1-28`); builds per-arch images pushed by digest with SBOM and provenance
  (`release.yml:143-207`) and merges them into one tagged index (`release.yml:209-260`); then packs and pushes NuGet to
  GitHub Packages and, with `NUGET_API_KEY`, nuget.org, only after the image pushed (`release.yml:86-141`); for a final
  patch release (not a prerelease) opens a chart PR with `HELM_CHARTS_TOKEN` (`release.yml:262-345`,
  `scripts/ci/bump-chart.sh:1-49`). Manual dispatch is a dry run (`release.yml:3-13`). Package and image share one
  version (`src/Directory.Build.props:5-7`). Release steps: `docs/development.md:72-88`.
- **Ignite Upgrade workflow**: regenerates `JavaLibs.props` on Dependabot's `Apache.Ignite` PRs and pushes to them
  (`.github/workflows/ignite-upgrade.yml:1-40`).
- **Deploy (chart)**: StatefulSet `<fullname>-cluster`, `podManagementPolicy: Parallel`, `RollingUpdate`,
  `terminationGracePeriodSeconds` 300 (`values.yaml:69-84`, `templates/stateful-set.yaml:33-60`). The chart sets
  `DEFAULT_CONSISTENT_ID` to the pod name, Kubernetes discovery, and the passwords from Secrets
  (`templates/stateful-set.yaml:107-129`), derives most settings from values (`templates/_helpers.tpl:162-256`), and
  refuses an `env` key it derives (`templates/stateful-set.yaml:135-139`). Defaults differ from the image's:
  `GRACEFUL_STOP_TIMEOUT_IN_SECONDS` 240, `SHUTDOWN_TIMEOUT_IN_SECONDS` 270, `SQL_QUERY_HISTORY_SIZE` 0, resources
  2 CPU / 5Gi guaranteed (`values.yaml:126-132`, `:448-450`, `:534-553`). Probes on port `management`: liveness 30 s ×
  3, readiness 10 s × 3, startup 10 s × 30 (`values.yaml:135-171`). Soft spread across Kubernetes nodes
  (`values.yaml:255-264`); PDB `maxUnavailable: 1` with more than one replica (`templates/pod-disruption-budget.yaml`).
  HPA (off by default) only scales up, on CPU, one pod per 10 minutes, and refuses a memory target
  (`templates/horizontal-pod-autoscaler.yaml:1-40`, `values.yaml:315-336`). Ingress (off) requires REST
  (`templates/ingress.yaml:1-3`). `helm test` probes `/health/readiness` from a busybox pod
  (`templates/tests/test-connection.yaml`). Render guards: grace period above the shutdown timeout
  (`templates/stateful-set.yaml:8-12`), client auth needs the server's client certificate (`:1-7`), no rolling upgrade
  across Ignite minors, reading the running StatefulSet with `lookup` (`:13-32`), `--reuse-values` from an older chart
  (`templates/_helpers.tpl:42-49`).

## Security-relevant areas (authentication, authorization, secrets, network exposure)

**Authentication and authorization**

- Thin client/JDBC/REST authentication on by default (`IgniteServerSettings.cs:112-113`,
  `IgniteConfigurationFactory.cs:106-109`); nodes are not authenticated (`docs/configuration.md:275-279`).
- Authorization: None found beyond Ignite's single built-in `ignite` user (`IgniteUserPasswordManager.cs:22`).
  Inferred: every client has full rights on every cache.
- Without `IGNITE_USER_PASSWORD`, or with the default password as its value, that well-known password stays and only a
  warning is logged (`IgniteServerHostedService.cs:172-180`); the chart warns too (`templates/NOTES.txt:26-28`), and its
  password env var is optional unless an existing Secret is named (`templates/_helpers.tpl:258-274`,
  `templates/stateful-set.yaml:119-121`). The chart's default `authentication.igniteUserPassword` is empty
  (`values.yaml:383-384`).
- A password that cannot be applied (none of the configured, previous and default passwords accepted, or the change
  fails) is not caught: the run fails and the server stops with exit code 1, so no node becomes ready with another
  password (`ClusterActivator.cs:93-99`, `IgniteUserPasswordManager.cs:88-91`); tested by
  `PasswordThatCannotBeApplied_StopsTheServerWithExitCodeOne` and the lifecycle unit test. Ignite logs a statement it
  cannot parse, password included, as an emoji makes it one: such a password is refused before the node starts
  (`IgniteServerSettings.cs:270-283`).
- Password rotation (`IgniteUserPasswordManager.cs:44-102`, `docs/configuration.md:294-320`): tries the configured
  password, then the previous or default one; a password another node applied first counts; clients must change
  together with the rollout. On a new cluster the default password is accepted between the activation and the first
  change, while port 10800 is open; the docs tell operators to keep 10800 to the cluster's pods for the first start
  (`docs/configuration.md:309-315`, `SECURITY.md:72-75`), which nothing enforces. A change from the default password
  lists the users (`SYS.METASTORAGE`) and logs an error for any other than `ignite`
  (`IgniteUserPasswordManager.cs:249-277`).
- Self-connection safeguards: connects only to its own connector address (loopback for a wildcard bind; a host name
  only if it resolves to an address of this machine), with cluster discovery off, and so without heartbeats, through
  which Ignite.NET would discover the other nodes all the same (`IgniteClientFactory.cs:70-73`), because it **skips
  server certificate validation** (`IgniteUserPasswordManager.cs:118-183`, `:295-314`; tested at
  `IgniteUserPasswordManagerTests.cs:42-108`).
- With a SQL history, the applied `ALTER USER` statement, password included, would stay in `SYS.SQL_QUERIES_HISTORY`
  until restart, readable by every authenticated user: the server and the chart keep no history by default
  (`SQL_QUERY_HISTORY_SIZE=0`, `docs/configuration.md:317-320`, `values.yaml:448-450`); an integration test covers 0
  (`IgniteServerTests.cs:265-294`).

**Transport security**

- Node-to-node TLS (`USE_SSL`, configured from .NET, `IgniteConfigurationFactory.cs:111-125`) and thin-client TLS with
  client certificates (`USE_CLIENT_SSL`, `SSL_CLIENT_AUTH` default true, via the Spring template) are off by default
  in the image and the chart (`IgniteServerSettings.Ssl.cs:9-26`, `:40-41`, `values.yaml:454-486`). Warnings: server
  log when `USE_SSL` is off (`IgniteServerHostedService.cs:182-197`); chart notes when neither SSL nor the
  NetworkPolicy is on (`templates/NOTES.txt:30-32`).
- `SSL_PROTOCOL` default `TLS`, stores default `JKS`, `SunX509` (`IgniteServerSettings.Ssl.cs:12-23`); the chart can
  mount a cert-manager style Secret at `/certs` (`values.yaml:487-497`, `templates/_helpers.tpl:241-246`).
- Client library: `SslProtocols.None` (OS default), revocation check on by default, server certificate validated by
  default since 2.19.0, opt-out documented as "insecure, for testing only" (`IgniteClientFactory.cs:86-97`,
  `Options/IgniteClientOptions.cs:28-32`, `docs/upgrading.md:88-89`).
- Certificate rotation: polled watch of the node's stores (`USE_SSL` or a `-ConfigFile`) and the client certificate
  (`SslFileRestarter.cs:116-145`; sees Kubernetes Secret symlink swaps), debounce 10 s plus up to
  `SSL_RESTART_MAX_JITTER_IN_SECONDS` (60), graceful restart; on timeout the server exits 1 so the container restarts
  with the new files (`Utils/FileChangeWatcher.cs:46-48`, `:76-77`, `SslFileRestarter.cs:33`, `:147-223`). A restart
  first waits, at most 10 minutes, while a baseline node is offline and other server nodes are online, or while the node
  is still catching up (`SslFileRestarter.cs:27-31`, `:225-251`, `IgniteServerRunner.cs:212-262`); the cluster's last
  server node does not wait (`docs/configuration.md:334-338`). A file that no longer opens with its password is logged,
  and the node keeps running (`Utils/SslStore.cs:18-46`). For in-memory clusters, Kubernetes-driven rolling
  restarts are recommended instead (`docs/configuration.md:346-350`).

**Secrets handling**

- Node attributes exclude environment variables and system properties (`config/spring-config.xml:27-31`; tested at
  `IgniteServerTests.cs:146-160`).
- Up to Ignite 2.18, every user who can log in reads the passwords of the key and trust stores (`USE_SSL`,
  `USE_CLIENT_SSL`) in the system view `SYS.CONFIGURATION` (observed on 2.18.0, 2026-12-24); the docs say so
  (`docs/configuration.md:285-288`, `SECURITY.md:88-91`, ADR-0019).
- The rendered Spring file can contain keystore passwords (with `USE_CLIENT_SSL`): written to
  `/tmp/aspnetcore-ignite-server-<pid>/` with 0700/0600, created with `CreateNew` against a planted file, deleted when
  the run ends or the host is disposed (`Utils/SpringConfigRenderer.cs:13-15`, `:61-108`,
  `IgniteServerHostedService.cs:18-22`, `:145-149`). The chart mounts an `emptyDir` at `/tmp`
  (`templates/stateful-set.yaml:202-203`, `:222-223`).
- `control.sh` writes the node's passwords to a `mktemp` argument file and removes it afterward (also on INT, TERM and
  HUP), so they do not appear in `/proc/<pid>/cmdline` (`control.sh:13-29`, `:61-63`).
- An out-of-memory heap dump at `/tmp/heapdump.hprof`, as large as the heap, can contain passwords held by the JVM
  (`IgniteConfigurationFactory.cs:141-144`, `docs/configuration.md:421-425`); `SECURITY.md:78-80` says how to move it
  or turn it off.
- Spring injection guards: values are XML-escaped (`SpringConfigRenderer.cs:33`); `#{` (SpEL) is refused in the
  inserted values (`IgniteServerSettings.cs:285-300`). The `SPRING_EXTRA_*` files (rendered by the chart from values
  into a ConfigMap, `templates/config-map.yaml`), `-ConfigFile`, `EXTRA_JVM_OPTS` and `EXTRA_CLASSPATH` are inserted or
  loaded as is. Inferred: they are trusted operator input that can run arbitrary code in the node.
- Chart Secrets `<fullname>-auth` and `<fullname>-ssl` are created from values, or existing Secrets are referenced
  (`templates/secret-auth.yaml`, `templates/secret-ssl.yaml`, `templates/stateful-set.yaml:120-129`).

**Code execution**

- `PEER_ASSEMBLY_LOADING` and `PEER_CLASS_LOADING_ENABLED` off by default in the image and the chart; a `-ConfigFile`
  cannot turn peer assembly loading on (`IgniteConfigurationFactory.cs:103-105`, `:195-202`, `values.yaml:399-402`);
  warning when either is on (`IgniteServerHostedService.cs:199-219`).

**Network exposure**

- Management port 9464: plain HTTP, unauthenticated, all interfaces (`Program.cs:130`); health and metrics only.
  Inferred: metrics reveal cache names (label `cache`, `IgniteNodeMetrics.cs:179`).
- REST/TCP binary off unless `REST_ENABLED` (`IgniteServerSettings.cs:331-333`); Jetty 11 lacks a smuggling fix in its
  community line (`docs/configuration.md:142-143`); the chart's Ingress for REST is "not for untrusted networks"
  (`values.yaml:338-342`).
- Chart Services: a ClusterIP client Service with 10800 and 9464 (and REST), IPv4 single-stack
  (`templates/service.yaml:12-30`); a headless Service with all ports, publishing not-ready addresses
  (`templates/service-headless.yaml:12-41`). A Role with `get/list/watch` on `endpoints` (`templates/role.yaml:12-21`).
  A NetworkPolicy, on by default, restricts ingress: the discovery and communication ports admit the release's pods
  only, the thin client and management ports (and REST) everyone unless `networkPolicy.ingress` replaces that opening;
  thick clients outside the release need a rule of their own. With `networkPolicy.restrictEgress`, it also restricts
  egress to intra-release traffic, DNS and the API server on 443/6443/16443 (`values.yaml:266-305`,
  `templates/network-policy.yaml`, `docs/kubernetes.md`).
- Pod hardening (chart): non-root 1001/1001, read-only root file system, no privilege escalation, all capabilities
  dropped, `RuntimeDefault` seccomp (`values.yaml:86-110`).

**Secrets in the repository**

- Sample key stores and a client certificate (`src/AspNetCore.IgniteServer/config/server.jks`, `trust.jks`,
  `thin-client-cert.pfx`); their password in `src/AspNetCore.IgniteServer/Properties/launchSettings.json:13-18`,
  `scripts/ssl/ssl.ps1:1-2`, `docs/configuration.md:214-217` and
  `tests/AspNetCore.Ignite.IntegrationTests/IgniteServerFixture.cs:103`. Documented as public samples, excluded from
  Release builds and the image (`AspNetCore.IgniteServer.csproj:42-51`, `SECURITY.md:60-63`). The password value is
  not copied here. The Debug launch profile also sets `IGNITE_USER_PASSWORD` to the default password
  (`Properties/launchSettings.json:8-20`).
- `scripts/ssl/ssl.ps1` writes CA, server and client private keys into `scripts/ssl/` (`scripts/ssl/ssl.ps1:8-23`),
  which `.gitignore` ignores (`.gitignore:405-412`); `thin-client-cert.pfx` is tracked despite the `*.pfx` rule
  (`.gitignore:239`, added by force).

**CI and supply chain**

- Secrets: `NUGET_API_KEY`, `HELM_CHARTS_TOKEN`, `DEPENDABOT_PUSH_TOKEN`, `GITHUB_TOKEN` with `packages: write`
  (`.github/workflows/release.yml:93-100`, `:153-155`, `:271`, `ignite-upgrade.yml:12-31`); secrets reach only the steps
  that push, not restore and pack (`release.yml:97-100`, and `:106-107` for the token of the checkout). The Ignite
  Upgrade job runs only for PRs authored by `dependabot[bot]` (`ignite-upgrade.yml:22-23`).
- Base images by digest, actions by SHA, Java jars by SHA-256, TLC jar by SHA-256, Trivy, NuGet audit (high/critical
  fatal, `Directory.Build.props:6-8`, `scripts/check-vulnerable-packages.sh:1-27`), SBOM and provenance on release, tag
  validated before use (`release.yml:42-52`).
- Vulnerability reporting: GitHub Security Advisories, latest release only (`SECURITY.md:3-37`).

## Risks and debt observed

1. **Version skew**: the 2.19.0 release runs Ignite 2.18.0 (`Directory.Packages.props:4-7`); the release is on hold
   until Ignite 2.19.0 exists (maintainer).
2. **The chart defaults to an unpublished image**: `appVersion: "2.19.0"`, chart `2.19.4` (`Chart.yaml:2-6`), image
   tag defaulting to `appVersion` (`values.yaml:46-47`); until it is published, the image is built from this
   repository.
3. **Moving to Ignite 2.19 is a full-cluster stop**: 2.19 nodes cannot join 2.18 ones (`docs/upgrading.md:165-170`);
   the chart refuses a rolling upgrade across minors (`templates/stateful-set.yaml:13-32`).
4. **Calcite becomes the default SQL engine in Ignite 2.19** and needs `ignite-calcite`
   (`docs/upgrading.md:171-174`); `JavaLibs.props` has no Calcite module. The password change runs `ALTER USER` through
   SQL (`docs/upgrading.md:191-192`), checked on Calcite with Ignite 2.18.0 only (2026-11-29).
   Update 2026-12-11: the Apache.Ignite 2.19 package bundles `ignite-calcite` with its dependencies, and
   `scripts/update-java-libs.py` counts them as packaged from 2.19.0 on (ADR-0007).
   Update 2026-12-17: the 2.19.0-rc0 package shipped `ignite-calcite` without 15 of the 21 jars of Ignite's
   `libs/ignite-calcite`, and no node could start on it; `scripts/update-java-libs.py` now counts as packaged only the
   jars the package ships and adds the dependencies of its modules that it lacks (ADR-0007). With them, the image built
   on 2.19.0-rc0 passed the integration tests, `ALTER USER` on Calcite included.
   Update 2026-12-25: on 2.19.0-rc1, Calcite refuses SQL that only H2 knows (e.g., `MERGE INTO ... VALUES`), rounds
   fractions written to `DECIMAL` columns declared without a scale, and fails SQL over REST
   (`docs/upgrading.md:175-190`); a `sqlConfiguration` in `SPRING_EXTRA_PROPERTIES_FILE` keeps H2.
5. **Ignite.NET workaround**: `GetBaselineTopology` throws a Java NPE on a never-activated persistent node; the code
   catches it by message text (`ClusterActivator.cs:175-198`) and says to recheck on an Ignite upgrade.
6. **Jetty 11 out of community support**; REST off for that reason (`docs/configuration.md:142-143`); Ignite 2.19 moves
   to Jetty 12.1 (`docs/upgrading.md`). Update 2026-12-11: resolved with Ignite 2.19; the REST setting no longer
   cites the caveat (`docs/configuration.md`, `REST_ENABLED`).
7. **H2 1.4.197 CVEs** accepted with an expiry of 2027-05-01 (`.trivyignore:3-7`).
8. **Deprecated Kubernetes Endpoints API** used by the IP finder (`docs/kubernetes.md:149-153`).
9. **Java 17 pinned** (`.github/dependabot.yml:45-47`); 24 `--add-opens` (`config/jvm-add-opens.args`). Inferred: a JVM
   upgrade needs this list revalidated.
10. **Transport without TLS by default, and an unauthenticated management port** (see Security): both recorded
    decisions (ADR-0016, ADR-0019); the charts restrict the cluster ports with a NetworkPolicy by default (ADR-0027).
11. **Resolved: a password that cannot be applied stops the server** (exit code 1; ADR-0010).
12. **Resolved: no SQL history by default**, so a new password does not stay readable there (ADR-0019).
13. **IPv4 assumption**: `-Djava.net.preferIPv4Stack=true` (`IgniteConfigurationFactory.cs:136`), the static
    self-endpoint takes the alphabetically first IPv4 address and throws without one (`Utils/DnsUtils.cs:11-23`,
    tested by `DnsUtilsTests`), and
    the chart's client Service is IPv4 single-stack (`templates/service.yaml:14-16`). The docs name the option that
    turns it off for a network with only IPv6 (`docs/configuration.md:199-201`; ADR-0008).
14. **Resolved: stale documentation**: `SECURITY.md` points to `docs/kubernetes.md` for the NetworkPolicy and no longer
    says `appsettings.json` ships empty password settings; the chart README no longer calls the 2.18.0 image broken.
15. **Resolved: generated private keys are ignored**: `.gitignore` now ignores what `scripts/ssl/ssl.ps1` writes into
    `scripts/ssl/`, private keys included (`.gitignore:405-412`), and `.dockerignore` keeps it out of the image's build
    context (`.dockerignore:16-18`).
16. **Obsolete public API** still shipped until the next major (`CacheFactory.cs:24-85`, `docs/upgrading.md:104-106`).
17. **Sync-over-async** in the client: the obsolete `GetOrCreateCacheClient` and `DestroyCache` block on the connection
    task (`IgniteManager.cs:187`), up to about 90 s by default (`docs/client.md:67-71`), until their removal in the next
    major version (ADR-0020).
18. **Resolved: no more Polly**: the client library retries on its own (ADR-0020).
19. **Metrics cost with many caches**: each snapshot (at most once per second) reads lost partitions of every cache,
    also without `METRICS_PER_CACHE` (`IgniteNodeMetrics.cs:24`, `:264-283`). Measured: a scrape took 9 ms without
    caches and 18 ms with 100 (ADR-0016).
20. **In-memory lost partitions are reset with data loss** by design (`Listeners/LostPartitionsListener.cs:26-30`,
    `:244-269`, `docs/configuration.md:118-122`).
21. **Cross-repository coupling**: chart branch and version pairing (`scripts/ci/resolve-chart-ref.sh:1-24`,
    `scripts/ci/check-paired-versions.sh:1-25`), Ignite version annotation (`docs/development.md:12-15`).
22. **Every `helm upgrade` resets replicas to `replicaCount`**, undoing HPA scale-ups (`values.yaml:318-319`).
23. **Resolved: a coverage gate**: CI fails below 78% of the lines of `src/` (`scripts/ci/check-coverage.sh`).
24. **Test gaps** (Inferred, from the test names and the workflows): Kubernetes discovery is exercised only by the chart
    job in kind; nothing covers IPv6 or OOM behavior (a cluster on a network with only IPv6 and the exit codes 3 and 130
    were observed by hand), or arm64 beyond a smoke test.
25. **Large configuration surface** (70 keys, 71 documented settings with `OTEL_EXPORTER_OTLP_ENDPOINT`), passed
    through by the chart; kept on purpose (ADR-0006, More Information). Inferred: each key is a public contract.
26. **Default password open for a moment on a new cluster**: between the activation and the first `ALTER USER`, a
    client that reaches port 10800 can log in as `ignite` (`ClusterActivator.cs:80-99`); documented, and a user created
    then is reported once the password changes, not prevented (`docs/configuration.md:309-315`; ADR-0010, More
    Information).
27. **Resolved: persistence judged from the default region only**, **certificate restarts that usually overlapped**, a
    **silently replaced `springConfigUrl`** and **client retries that outlived `Dispose`** (repository review of
    2026-12-05; ADR-0013, ADR-0014, ADR-0011, ADR-0005, ADR-0020).
28. **Resolved: client TLS lost to a `clientConnectorConfiguration` of a `-ConfigFile`**, **client TLS without client
    certificates that did not start**, **exit code `0` when the SSL files cannot be watched** and **metrics times
    checked only by Ignite** (repository review of 2026-12-21; ADR-0005, ADR-0011, ADR-0012, ADR-0006).
29. **Resolved: partitions found lost at the activation that stayed lost**, a **silently replaced `ipFinder`** of a
    `-ConfigFile`, a **node that looked for itself where the file did not bind it**, **comma-separated `-Cluster` values
    that were not split** and an **empty `OTEL_SERVICE_NAME` that ended the start** (repository review of 2026-12-24;
    ADR-0014, ADR-0008, ADR-0006).
30. **Resolved: caches with names outside ASCII that halted the node or were gone after a restart**, **value types with
    long names that halted it**, a **client without cluster discovery that discovered the nodes all the same**, among
    them the one that applies the password, a **destroyed cache that kept a joining node unready** and **no retries of
    destroying a cache** (repository review of 2026-12-24; ADR-0004, ADR-0021, ADR-0020, ADR-0010, ADR-0017).
31. **Resolved: a client that halted the servers with the name of a cache or group**, a **rebalance logged as finished
    although it was cut off**, a **chart revision guessed when the chart repository could not be read**, **CI checks
    that failed without a word** and **certificates of `scripts/ssl/ssl.ps1` that validating clients refused**
    (repository review of 2026-12-24; ADR-0021, ADR-0017, ADR-0023, ADR-0025, ADR-0019).
32. **Defects of Ignite 2 that the docs only work around**: store passwords in `SYS.CONFIGURATION` (up to 2.18,
    ADR-0019), nodes that no longer slow down writers after the cluster was deactivated and activated by hand
    (`docs/configuration.md:53-55`, ADR-0013), and text with emoji that Ignite.NET garbles (`docs/client.md:95-98`,
    ADR-0002). The last two are in Ignite's 2.19 branch too.
33. **Resolved: a password with an emoji written to the log**, **floating image tags that could move backwards when the
    releases could not be listed**, **stores of a `-ConfigFile` whose renewal went unnoticed**, a **default password set
    without a warning**, an **ignored `-PersistenceEnabled false`**, **missing SSL files found late**, **CI checks that
    passed without checking** and a **package readme about the server** (repository review of 2026-12-25; ADR-0010,
    ADR-0022, ADR-0011, ADR-0009, ADR-0006, ADR-0025).
34. **Resolved: a renewed store that does not open stopped every node of the cluster** and a **publishing token left on
    the disk while the package was restored and packed** (second repository review of 2026-12-25; ADR-0011, ADR-0022).

## Decisions already embedded

| Decision                                                                                                               | Evidence                                                                                                         | Expensive to reverse? |
|------------------------------------------------------------------------------------------------------------------------|------------------------------------------------------------------------------------------------------------------|-----------------------|
| D1 (ADR-0001). Run Ignite 2 in Ignite.NET embedded mode (JVM in a .NET process), one node per process                             | `README.md:3-4`, `docs/architecture.md:5-6`, `INodeLauncher.cs:14-20`                                            | Yes                   |
| D2 (ADR-0002). Stay on Apache Ignite 2.x (not Ignite 3); repository version tracks the Ignite version                             | `.github/dependabot.yml:8-11`, `SECURITY.md:5-6`, `CONTRIBUTING.md:91-97`                                        | Yes                   |
| D3 (ADR-0003). Target .NET 10 (`net10.0`) only, for both server and library                                                       | `global.json:3`, `AspNetCore.Ignite.csproj:4`, `docs/upgrading.md:75-76`, `CONTRIBUTING.md:103-104`                | Medium                |
| D4 (ADR-0004). Java 17 runtime, reduced with jlink, inside the ASP.NET Core image                                                  | `Dockerfile:21-37`, `.github/dependabot.yml:45-47`                                                               | Medium                |
| D5 (ADR-0005). Configure the node twice: .NET `IgniteConfiguration` plus a rendered Spring XML template                           | `docs/architecture.md:106-114`, `IgniteServerHostedService.cs:53-57`, `IgniteConfigurationFactory.cs:78-81`      | Yes                   |
| D6 (ADR-0006). Flat environment-variable settings, precedence appsettings < env < CLI, all validated before start                 | `Program.cs:43-74`, `IgniteServerSettings.cs:209-221`, `CONTRIBUTING.md:110-112`                                 | Yes (public contract) |
| D7 (ADR-0007). Java modules fetched from Maven Central at build, pinned by SHA-256, derived from POMs by a script                  | `JavaLibs.props:3-61`, `scripts/update-java-libs.py:2-14`                                                        | Low                   |
| D8 (ADR-0008). Discovery: static by default (self-endpoint), Kubernetes API IP finder when configured                             | `IgniteServerSettings.cs:137-142`, `IgniteConfigurationFactory.cs:431-504`, `config/spring-config.xml:35-48`     | Medium                |
| D9 (ADR-0009). Authentication on by default, which forces native persistence                                                      | `IgniteServerSettings.cs:112-113`, `IgniteConfigurationFactory.cs:396-401`, `templates/NOTES.txt:21-24`            | Yes (data on disk)    |
| D10 (ADR-0010). Password rotation by the node via a thin client to its own connector (`ALTER USER`), the server stopped when it fails | `IgniteUserPasswordManager.cs:44-116`, `ClusterActivator.cs:93-99`                                               | Medium                |
| D11 (ADR-0011). Certificate rotation by file polling and a jittered graceful node restart that waits while unsafe, exit 1 on timeout | `SslFileRestarter.cs:147-223`, `Utils/FileChangeWatcher.cs:46-77`                                                 | Medium                |
| D12 (ADR-0012). GRACEFUL shutdown policy, last server node deactivates the cluster, exit codes 0/1/2, `-Xrs`                      | `config/spring-config.xml:26`, `ClusterActivator.cs:104-157`, `ServerExit.cs:11-21`, `IgniteConfigurationFactory.cs:24-28` | Medium        |
| D13 (ADR-0013). Automatic activation after `ACTIVATION_MIN_SERVER_NODES`, baseline auto-adjust (300 s / 30 s)                      | `ClusterActivator.cs:47-102`, `:200-223`, `IgniteServerSettings.cs:302-307`                                      | Medium                |
| D14 (ADR-0014). Automatic lost-partition reset by the oldest server node; in-memory clusters drop departed nodes (data lost)      | `Listeners/LostPartitionsListener.cs:13-31`, `:163-242`, `:244-269`                                              | Medium                |
| D15 (ADR-0015). Explicit node lifecycle state machine, one lock, never held across Ignite calls, verified in TLA+ in CI           | `IgniteServerRunner.cs:16-62`, `docs/tlaplus/ServerLifecycle/ServerLifecycle.tla:1-36`, `CONTRIBUTING.md:105-109` | Medium                |
| D16 (ADR-0016). Management endpoints on Kestrel 9464: startup/readiness/liveness, Prometheus `/metrics`, optional OTLP            | `Program.cs:120-181`, `Management/IgniteNodeMetrics.cs:13-22`                                                    | Medium                |
| D17 (ADR-0017). Readiness waits for catch-up: in baseline and 10 s without rebalance, capped at 600 s                             | `Listeners/RebalanceTracker.cs:23`, `:138-165`, `IgniteServerSettings.Management.cs:12-16`                       | Low                   |
| D18 (ADR-0018). Serilog, console only, JSON lines in the image; Ignite logs routed through Serilog at Info and above              | `Dockerfile:41-42`, `serilog.config.json:1-26`, `Utils/SerilogIgniteLogger.cs:44-46`                             | Low                   |
| D19 (ADR-0019). Security-sensitive features off by default: TLS (node and client), REST, peer loading                             | `docs/upgrading.md:10-13`, `IgniteServerSettings.cs:105-110`, `:331-333`                                           | Medium                |
| D20 (ADR-0020). Client library: lazy shared connection, three retry levels (connect, operation, thin-client read)                | `IgniteManager.cs:183-242`, `:257-314`, `IgniteClientFactory.cs:62-75`                                           | Medium (public API)   |
| D21 (ADR-0021). Client cache defaults: partitioned, 1 backup, SQL query entity, one cache group per value type                    | `CacheFactory.cs:103-118`, `:154-194`, `Options/IgniteCacheOptions.cs:6-21`                                       | Yes (data layout)     |
| D22 (ADR-0022). One version for package and image; distribution via GHCR (multi-arch) and NuGet (GitHub Packages, nuget.org)      | `src/Directory.Build.props:5-7`, `.github/workflows/release.yml:86-260`                                          | Medium                |
| D23 (ADR-0023). Helm chart in a separate repository, paired by branch and version, tested from this CI                            | `README.md:32-33`, `.github/workflows/tests.yml:255-317`, `scripts/ci/check-paired-versions.sh:1-25`             | Medium                |
| D24 (ADR-0024). Kubernetes shape: StatefulSet, Parallel pods, separate storage and WAL PVCs, PDB maxUnavailable 1, 300 s grace    | `values.yaml:69-84`, `:202-247`, `:307-313`                                                                      | Medium                |
| D25 (ADR-0024). Chart autoscaling is scale-up only, on CPU (removing nodes can lose data)                                         | `templates/horizontal-pod-autoscaler.yaml:1-40`, `values.yaml:315-336`                                           | Low                   |
| D26 (ADR-0025). Supply-chain pinning: images by digest, actions by SHA, central package versions, warnings as errors              | `Dockerfile:3-4`, `.github/dependabot.yml:53-54`, `Directory.Packages.props:2-4`, `Directory.Build.props:4-9`    | Low                   |
| D27 (ADR-0026). Non-root container (uid 1001, group 0) with a writable `/app/work`; chart adds a read-only root file system       | `Dockerfile:47-52`, `values.yaml:86-110`                                                                         | Low                   |

Already recorded: the ADR format itself (`docs/adrs/0000-use-markdown-architectural-decision-records.md`, Accepted).
D1–D27 are recorded, in the same order, as the `Proposed` ADR-0001 to ADR-0026 in `docs/adrs/` (D24 and D25 together
in ADR-0024, so D26 and D27 are ADR-0025 and ADR-0026). The decisions made since (`Proposed`, implemented) are recorded
with the decision they change, in ADR-0010, ADR-0016, ADR-0019 and ADR-0020, and on their own in ADR-0027.

## Open questions

1. Do ADR-0001 to ADR-0026 record D1–D27 as they are (review before setting them `Accepted`)?
2. Should the chart keep `appVersion: "2.19.0"` while that image is unpublished (Risk 2)? Is the local chart clone
   current?
3. For the move to Ignite 2.19: is the full-cluster-stop upgrade path accepted (Risk 3)? Resolved for Risk 4:
   `ignite-calcite` comes with the package, and `scripts/update-java-libs.py` adds the dependencies it lacks (ADR-0007,
   `Proposed`).
4. Resolved: a password that cannot be applied stops the server (ADR-0010, `Proposed`).
5. Resolved: the management port stays open and read-only, its exposure documented (ADR-0016, `Proposed`).
6. Is "authentication forces persistence" (D9) intended product behavior to state explicitly to users of the image?
7. Is the 70-key environment contract, and its pass-through in the chart, governed as a public configuration schema
   (Tier 1 per `.agents/AGENTS.md` → Tier classification rules)?
8. Is IPv4 by default (Risk 13) a stated constraint?
9. Resolved: the server keeps no SQL history by default (ADR-0019, `Proposed`).
10. Resolved: the stale `SECURITY.md` lines are fixed and the `ssl.ps1` output is ignored (Risks 14 and 15).
11. Resolved: CI fails below 78% line coverage (Risk 23); keep or raise it (`product-intent.md`, section 10)?
12. No user stories, threat model, or SDP exist (`docs/user-stories/`, `docs/threat-models/`, `docs/sdps/` hold only
    templates and READMEs): should a threat model for the server's network exposure and secrets handling be drafted
    next?
