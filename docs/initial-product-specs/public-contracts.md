# Public contracts: AspNetCore.Ignite

- **Commit:** d4b3e1e86329d189b0d373e4c7f6750201cc00cf (branch `release/2.19.0`), the commit of
  [existing-system-map.md](existing-system-map.md)
- **Date:** 2026-11-30
- **Persona:** systems-architect (`.agents/agents/systems-architect.md`)

## Changed since the recorded commit

Line citations below refer to the recorded commit. Since then, on the same branch (a refresh, step 1 of
`.agents/commands/cmd-map-existing-code.md`, will move them):

- ADR-0028 (`Proposed`, implemented): a password that cannot be applied stops the server with exit code 1 (Risk 11;
  the TLA+ spec models it, all four configs hold).
- ADR-0029 (`Proposed`, implemented): `SQL_QUERY_HISTORY_SIZE` defaults to 0; empty for Ignite's default (Risk 12).
- ADR-0030 (`Proposed`, implemented in the chart repository's working tree, chart 2.19.4): the chart creates an
  ingress-only NetworkPolicy by default; `networkPolicy.restrictEgress` restricts egress (Risk 10).
- ADR-0031 (`Proposed`, implemented): the management port stays open and read-only; `SECURITY.md` and
  `docs/configuration.md` describe its exposure (Risk 10).
- ADR-0032 (`Proposed`, implemented): `IIgniteManager.GetOrCreateCacheClient` and `DestroyCache` are obsolete,
  `DestroyCacheAsync` is new, and `Client`, never released, is removed (Risk 17).
- ADR-0033 (`Proposed`, implemented): the client library retries without Polly, one dependency less (Risk 18).
- Audit fixes: a missing `CONFIG_FILE` is a validation error; `DnsUtils` picks the address through a tested method;
  the JSON config files are no longer watched for changes.
- Second audit: CI fails below 78% line coverage of `src/` (Risk 23); exit code 130 (Ignite halting the JVM after a
  critical failure) is documented; `SECURITY.md` warns about heap dumps; thick clients' NetworkPolicy rule is
  documented; the chart passes an empty `sqlQueryHistorySize` through, so that it keeps meaning Ignite's default.

Everything here is observable by users of the image, the chart or the package, and so can break them when it changes.
This inventory records what exists, with evidence; it authorizes no work and does not say which items are promised to
stay stable. That is a question for [product-intent.md](product-intent.md) (Compatibility). A change to a public API,
exported interface or configuration schema is Tier 1 (`.agents/AGENTS.md` → Tier classification rules).

Paths are under `src/AspNetCore.IgniteServer/` for the server and `src/AspNetCore.Ignite/` for the client library,
unless stated. Anything inferred starts with "Inferred:".

## 1. Server settings

Sources and precedence: `appsettings.json` (`{}` as shipped) < `serilog.config.json` < environment < command line
(`Program.cs:43-48`). A list setting (`CLUSTER_ENDPOINTS`, `SQL_SCHEMAS`) is comma-separated or indexed (`KEY__0`,
`KEY__1`, ...), and comes from the single source of the highest priority (`IgniteServerSettings.cs:115-163`). Invalid
values fail the start with every error listed and exit code `1` (`IgniteServerSettings.cs:166-176`). Each key is
documented in `docs/configuration.md:51-182`, which `DocumentationTests` enforces; with
`OTEL_EXPORTER_OTLP_ENDPOINT` (below), the documentation lists 71 settings.

"Unset" means the setting applies only when set; the default configuration (or `-ConfigFile`) decides otherwise.

| Key | Default | CLI option | Declared at |
|-----|---------|------------|-------------|
| `CONFIG_FILE` | unset | `-ConfigFile` | `IgniteServerSettings.cs:30` |
| `SPI_PORT` | unset (Ignite: 47500, the first free one) | `-SpiPort` | `IgniteServerSettings.cs:33` |
| `CLUSTER_ENDPOINTS` | empty list | `-Cluster` (repeatable) | `IgniteServerSettings.cs:36` |
| `USE_TCP_DISCOVERY_STATIC_IP_FINDER` | `true` | | `IgniteServerSettings.cs:39` |
| `DEFAULT_CONSISTENT_ID` | unset (Ignite derives one) | `-ConsistentId` | `IgniteServerSettings.cs:42` |
| `SPRING_EXTRA_BEANS_FILE` | unset | | `IgniteServerSettings.cs:49` |
| `SPRING_EXTRA_PROPERTIES_FILE` | unset | | `IgniteServerSettings.cs:59` |
| `SQL_SCHEMAS` | empty list | | `IgniteServerSettings.cs:66` |
| `SQL_QUERY_HISTORY_SIZE` | unset (Ignite: 1000) | | `IgniteServerSettings.cs:73` |
| `PEER_CLASS_LOADING_ENABLED` | `false` | | `IgniteServerSettings.cs:77` |
| `PEER_ASSEMBLY_LOADING` | `false` | | `IgniteServerSettings.cs:80` |
| `ENABLE_AUTHENTICATION` | `true` (forces persistence) | | `IgniteServerSettings.cs:83` |
| `IGNITE_USER_PASSWORD` | unset (the user keeps `ignite`) | | `IgniteServerSettings.cs:86` |
| `IGNITE_USER_PREVIOUS_PASSWORD` | unset | | `IgniteServerSettings.cs:89` |
| `K8S_NAMESPACE` | unset | | `IgniteServerSettings.cs:92` |
| `K8S_SERVICE_NAME` | unset | | `IgniteServerSettings.cs:95` |
| `ACTIVATION_MIN_SERVER_NODES` | `1` | | `IgniteServerSettings.cs:98` |
| `BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS` | unset: 300 with persistence, 30 without | | `IgniteServerSettings.cs:102` |
| `AUTO_RESET_LOST_PARTITIONS` | `true` | | `IgniteServerSettings.cs:105` |
| `DEFAULT_ON_HEAP_MEMORY` | `1024` (MB; initial = max heap) | `-OnHeap` | `IgniteServerSettings.Jvm.cs:10` |
| `DEFAULT_OFF_HEAP_MEMORY` | `2048` (MB; default region) | `-OffHeap` | `IgniteServerSettings.Jvm.cs:13` |
| `JVM_MAX_METASPACE_MB` | unset (256) | | `IgniteServerSettings.Jvm.cs:16` |
| `JVM_RESERVED_CODE_CACHE_MB` | unset (240) | | `IgniteServerSettings.Jvm.cs:19` |
| `JVM_MAX_DIRECT_MEMORY_MB` | unset | | `IgniteServerSettings.Jvm.cs:22` |
| `JVM_G1_HEAP_REGION_MB` | unset (power of 2, 1–32) | | `IgniteServerSettings.Jvm.cs:25` |
| `EXTRA_JVM_OPTS` | unset (shell-style quoting) | | `IgniteServerSettings.Jvm.cs:32` |
| `EXTRA_CLASSPATH` | unset (`:`-separated; a directory adds its jars) | | `IgniteServerSettings.Jvm.cs:36` |
| `FAILURE_DETECTION_TIMEOUT_MS` | unset (30000) | | `IgniteServerSettings.Jvm.cs:39` |
| `CLIENT_FAILURE_DETECTION_TIMEOUT_MS` | unset (60000; not below the metrics update frequency) | | `IgniteServerSettings.Jvm.cs:42` |
| `NETWORK_TIMEOUT_MS` | unset (10000) | | `IgniteServerSettings.Jvm.cs:45` |
| `PUBLIC_THREAD_POOL_SIZE` | unset | | `IgniteServerSettings.Jvm.cs:48` |
| `SYSTEM_THREAD_POOL_SIZE` | unset | | `IgniteServerSettings.Jvm.cs:51` |
| `QUERY_THREAD_POOL_SIZE` | unset | | `IgniteServerSettings.Jvm.cs:54` |
| `SERVICE_THREAD_POOL_SIZE` | unset | | `IgniteServerSettings.Jvm.cs:57` |
| `STRIPED_THREAD_POOL_SIZE` | unset | | `IgniteServerSettings.Jvm.cs:60` |
| `DATA_STREAMER_THREAD_POOL_SIZE` | unset | | `IgniteServerSettings.Jvm.cs:63` |
| `REST_ENABLED` | `false` | | `IgniteServerSettings.Management.cs:9` |
| `READY_WHEN_REBALANCED` | `true` | | `IgniteServerSettings.Management.cs:12` |
| `REBALANCE_READINESS_MAX_WAIT_IN_SECONDS` | `600` | | `IgniteServerSettings.Management.cs:15` |
| `METRICS_EXPIRE_TIME_IN_HOURS` | `24` | | `IgniteServerSettings.Management.cs:18` |
| `METRICS_LOG_FREQUENCY_IN_MINUTES` | `5` | | `IgniteServerSettings.Management.cs:21` |
| `METRICS_UPDATE_FREQUENCY_IN_SECONDS` | `60` | | `IgniteServerSettings.Management.cs:24` |
| `METRICS_PER_CACHE` | `true` | | `IgniteServerSettings.Management.cs:28` |
| `ENABLE_OFF_HEAP_METRICS` | `true` | | `IgniteServerSettings.Management.cs:31` |
| `MANAGEMENT_ENABLED` | `true` | | `IgniteServerSettings.Management.cs:34` |
| `MANAGEMENT_PORT` | `9464` | | `IgniteServerSettings.Management.cs:37` |
| `GRACEFUL_STOP_TIMEOUT_IN_SECONDS` | `20` (below the shutdown timeout) | | `IgniteServerSettings.Management.cs:40` |
| `SHUTDOWN_TIMEOUT_IN_SECONDS` | `30` | | `IgniteServerSettings.Management.cs:43` |
| `USE_SSL` | `false` | | `IgniteServerSettings.Ssl.cs:9` |
| `SSL_PROTOCOL` | `TLS` | | `IgniteServerSettings.Ssl.cs:12` |
| `SSL_KEY_STORE_TYPE` | `JKS` | | `IgniteServerSettings.Ssl.cs:15` |
| `SSL_TRUST_STORE_TYPE` | `JKS` | | `IgniteServerSettings.Ssl.cs:18` |
| `SSL_KEY_ALGORITHM` | `SunX509` | | `IgniteServerSettings.Ssl.cs:21` |
| `SSL_CLIENT_AUTH` | `true` | | `IgniteServerSettings.Ssl.cs:25` |
| `SSL_KEY_STORE_FILE_PATH` | unset (required with SSL) | | `IgniteServerSettings.Ssl.cs:28` |
| `SSL_KEY_STORE_PASSWORD` | unset (empty) | | `IgniteServerSettings.Ssl.cs:31` |
| `SSL_TRUST_STORE_FILE_PATH` | unset (required with SSL) | | `IgniteServerSettings.Ssl.cs:34` |
| `SSL_TRUST_STORE_PASSWORD` | unset (empty) | | `IgniteServerSettings.Ssl.cs:37` |
| `USE_CLIENT_SSL` | `false` | | `IgniteServerSettings.Ssl.cs:40` |
| `SSL_CLIENT_CERTIFICATE_PATH` | unset (required with client SSL and client auth) | | `IgniteServerSettings.Ssl.cs:43` |
| `SSL_CLIENT_CERTIFICATE_PASSWORD` | unset | | `IgniteServerSettings.Ssl.cs:46` |
| `RESTART_ON_SSL_FILE_CHANGE` | `true` | | `IgniteServerSettings.Ssl.cs:49` |
| `SSL_RESTART_MAX_JITTER_IN_SECONDS` | `60` | | `IgniteServerSettings.Ssl.cs:52` |
| `PERSISTENCE_ENABLED` | `false` (but on with authentication) | `-PersistenceEnabled` | `IgniteServerSettings.Storage.cs:10` |
| `STORAGE_PATH` | unset (under `/app/work`) | | `IgniteServerSettings.Storage.cs:14` |
| `WAL_PATH` | unset (under `/app/work`) | | `IgniteServerSettings.Storage.cs:18` |
| `WAL_ARCHIVE_PATH` | unset (under `/app/work`) | | `IgniteServerSettings.Storage.cs:21` |
| `PAGE_EVICTION_MODE` | unset (`Random2Lru`; in memory only) | | `IgniteServerSettings.Storage.cs:28` |
| `WAL_COMPACTION_ENABLED` | unset (Ignite's default) | | `IgniteServerSettings.Storage.cs:31` |
| `WAL_MODE` | unset (Ignite: `LogOnly`) | | `IgniteServerSettings.Storage.cs:35` |

Enum values accept both naming styles (`LogOnly` or `LOG_ONLY`, `IgniteServerSettings.cs:285-289`).

Other keys the server reads:

| Key | Effect | Evidence |
|-----|--------|----------|
| `OTEL_EXPORTER_OTLP_ENDPOINT` | With management on, also push the metrics over OTLP | `Program.cs:138-146` |
| `OTEL_SERVICE_NAME` | Service name of the OTLP resource (default `aspnetcore-ignite-server`) | `Program.cs:143` |
| other `OTEL_*` | Read by the OpenTelemetry exporter (e.g., `OTEL_EXPORTER_OTLP_PROTOCOL`) | `docs/configuration.md:150-152` |
| `Serilog__*` | Serilog settings (sinks, levels); the image sets the console formatter | `Dockerfile:38-39`, `docs/configuration.md:223-228` |

## 2. Command line

`dotnet AspNetCore.IgniteServer.dll [options]`: `-ConfigFile`, `-OffHeap`, `-OnHeap`, `-SpiPort`, `-Cluster`
(repeatable), `-ConsistentId`, `-PersistenceEnabled`, and `-?`/`-h`/`--help`/`-Help`; names are case-sensitive
(`ServerCommandLine.cs:17-66`, `docs/configuration.md:5-22`). An invalid argument exits with `1`; help exits with `0`
without starting (`tests/AspNetCore.Ignite.UnitTests/ServerCommandLineTests.cs:71-91`).

## 3. Exit codes

| Code | Meaning | Evidence |
|------|---------|----------|
| `0` | Stopped gracefully (SIGTERM/CTRL+C) | `docs/configuration.md:43-49` |
| `1` | Invalid arguments or settings, failed start, node stopped on its own, SSL restart timed out | `ServerExit.cs:11-12`, `SslFileRestarter.cs:120-129` |
| `2` | Stopped, but the node did not stop gracefully within `GRACEFUL_STOP_TIMEOUT_IN_SECONDS` | `ServerExit.cs:14-18` |

The first cause wins (`ServerExit.cs:4-8`).

## 4. Network ports

| Port | Protocol | When | Evidence |
|------|----------|------|----------|
| 10800 | Thin client, JDBC, ODBC, control utility (TLS with `USE_CLIENT_SSL`) | always | `Dockerfile:58-60` |
| 47100 | Communication SPI (TLS with `USE_SSL`) | always | `Dockerfile:58-60` |
| 47500 | Discovery SPI (TLS with `USE_SSL`) | always; `SPI_PORT` changes it | `Dockerfile:58-60` |
| 9464 | HTTP management, all interfaces, no authentication | `MANAGEMENT_ENABLED`; `MANAGEMENT_PORT` changes it | `Program.cs:129` |
| 8080, 11211 | REST (Jetty), TCP binary protocol, unencrypted | `REST_ENABLED` | `IgniteServerSettings.cs:268-270` |

## 5. HTTP management endpoints

| Path | Healthy (200) when | Evidence |
|------|--------------------|----------|
| `/health/liveness` | the process serves HTTP (no checks) | `Program.cs:155-161` |
| `/health/startup` | the node has joined the topology (also before activation); check `ignite-node-started` | `Program.cs:150`, `:162-168` |
| `/health/readiness` | the node runs, the cluster is active, and (with `READY_WHEN_REBALANCED`) it has caught up; check `ignite-node` | `Program.cs:149`, `:169-175` |
| `/metrics` | Prometheus exposition | `Program.cs:176` |

Unhealthy answers are 503 (`docs/configuration.md:190-193`). The two health checks are also exported to Prometheus
(`Program.cs:151`). Inferred: their series name comes from prometheus-net.AspNetCore.HealthChecks (not checked).

## 6. Metrics

Meter `Ignite`; prometheus-net prefixes the names with `ignite_` (`Management/IgniteNodeMetrics.cs:21-22`). Labels:
`region` (data region), `cache` (cache name).

| Instruments | Kind | Condition | Evidence |
|-------------|------|-----------|----------|
| `node_ready`, `node_rebalancing_caches` | gauge | always | `IgniteNodeMetrics.cs:51-60` |
| `cluster_active`, `cluster_server_nodes`, `cluster_baseline_nodes` | gauge | node running | `IgniteNodeMetrics.cs:62-64` |
| `cluster_lost_partitions` | gauge | cluster active | `IgniteNodeMetrics.cs:66-71` |
| `node_heap_used_bytes`, `node_heap_committed_bytes`, `node_heap_max_bytes`, `node_non_heap_used_bytes`, `node_cpu_load_ratio`, `node_gc_cpu_load_ratio`, `node_threads`, `node_active_jobs`, `node_waiting_jobs`, `node_outbound_messages_queue` | gauge | node running | `IgniteNodeMetrics.cs:73-92` |
| `node_sent_bytes`, `node_received_bytes` | counter (unit `bytes`) | node running | `IgniteNodeMetrics.cs:93-104` |
| `data_region_off_heap_size_bytes`, `data_region_off_heap_used_bytes`, `data_region_physical_memory_bytes`, `data_region_total_allocated_bytes`, `data_region_checkpoint_buffer_used_bytes`, `data_region_dirty_pages`, `data_region_page_fill_factor_ratio`, `data_region_eviction_rate` | gauge, by `region` | `ENABLE_OFF_HEAP_METRICS` | `IgniteNodeMetrics.cs:106-144` |
| `cache_local_entries`, `cache_lost_partitions`, `cache_rebalancing` | gauge, by `cache` | `METRICS_PER_CACHE`, cluster active | `IgniteNodeMetrics.cs:146-174` |

Inferred: the exposed names of the two counters may carry a `_total` suffix added by the exporter (not checked). The
.NET runtime metrics of prometheus-net are exposed too (`docs/configuration.md:194-197`). OTLP pushes the same meter.
The alert rules in `docs/kubernetes.md:65-97` depend on `ignite_cluster_lost_partitions`,
`ignite_cluster_baseline_nodes`, `ignite_cluster_server_nodes`, `ignite_cluster_active`, `ignite_node_ready` and
`ignite_data_region_eviction_rate`.

## 7. Logs

- Console only; JSON lines with rendered messages in the image (`RenderedCompactJsonFormatter`, `Dockerfile:38-39`);
  properties `Application=AspNetCore.IgniteServer`, `Audience=System`, machine name and thread id
  (`serilog.config.json:1-25`).
- Ignite's own messages are logged verbatim, Info and above, with the Ignite category as `SourceContext`
  (`Utils/SerilogIgniteLogger.cs:30-46`).
- Texts that tools (the integration tests) wait for, kept in the code by `ServerLogTests`
  (`tests/AspNetCore.Ignite.IntegrationTests/ServerLog.cs:1-22`): `Ignite server runner is running`,
  `Ignite server runner stopped.`, `server nodes before activating the cluster`, `Rebalancing of cache`, `finished in`,
  `Partition data lost`, `were reset; their data is gone`, `with the data of the nodes that returned`,
  `once a node that owns them returns`, `SSL files changed, restarting the Ignite node`,
  `deactivating the cluster so that it stops at once`, `again after the restart of its last server node`.
- Invalid settings are also written to stderr as `ERROR: <message>` (`Program.cs:64-72`).

## 8. Image layout

| Item | Value | Evidence |
|------|-------|----------|
| Name | `ghcr.io/dradoaica/aspnetcore.ignite-server` | `.github/workflows/release.yml:77-80` |
| Tags | the version; `<major>.<minor>`, `<major>`, `latest` only for the highest release of their line; none for a prerelease | `scripts/ci/release-tags.sh:1-28` |
| Platforms | linux/amd64, linux/arm64; SBOM and provenance attached | `.github/workflows/release.yml:137-200` |
| Entry point | `dotnet AspNetCore.IgniteServer.dll` in `/app` | `Dockerfile:41`, `:56` |
| User | 1001 (group 0 may write `/app/work`) | `Dockerfile:44-49` |
| Data | `/app/work` (persistence, WAL; `snapshots/` for snapshots) | `Dockerfile:44-46`, `docs/configuration.md:217-221` |
| Java | `/usr/lib/jvm/java-17` (`JAVA_HOME`); Ignite jars in `/app/libs` | `Dockerfile:33-34`, `docs/upgrading.md:43-45` |
| Shipped `-ConfigFile`s | `config/default-config.xml`, `config/persistent-config.xml` | `ManagementAndLifecycleTests.cs:72-75` (integration tests) |
| Control utility | `control.sh` on `PATH` | `Dockerfile:46-47` |
| Temporary files | `/tmp/aspnetcore-ignite-server-<pid>/` (rendered Spring file); `/tmp/heapdump.hprof` on out-of-memory | `Utils/SpringConfigRenderer.cs:13-15`, `IgniteConfigurationFactory.cs:131-134` |
| Docker health check | `/health/liveness` every 30 s, unless `MANAGEMENT_ENABLED=false` | `Dockerfile:51-54` |

## 9. Spring XML extension points

- `SPRING_EXTRA_BEANS_FILE`: `<bean>` elements inserted next to the `IgniteConfiguration` bean.
- `SPRING_EXTRA_PROPERTIES_FILE`: `<property>` elements inserted into the `IgniteConfiguration` bean; the .NET
  configuration wins for SQL, encryption, discovery, communication, data storage and the client connector
  (`docs/configuration.md:93-101`).
- Both are inserted verbatim and must make well-formed XML (`IgniteServerHostedService.cs:148-160`). Values the server
  inserts are XML-escaped, and `#{` is refused in them (`IgniteServerSettings.cs:225-240`).
- `-ConfigFile` (Ignite.NET XML): the root properties it names override the defaults; the server keeps its JVM options
  and event types (`docs/configuration.md:24-34`).

## 10. Control utility (`control.sh`)

Ignite's `CommandHandler` in its own JVM (heap up to 256 MB), connecting to the node of its container with the node's
user and password and, with `USE_CLIENT_SSL`, its stores, unless `--user` or `--keystore` are given; without
`IGNITE_USER_PASSWORD`, it uses the default password (`control.sh:1-60`, `docs/configuration.md:201-221`).

## 11. Client library (`AspNetCore.Ignite`)

Package `AspNetCore.Ignite`, `net10.0`, MIT, published to GitHub Packages and, with a key, nuget.org
(`AspNetCore.Ignite.csproj:4-11`, `docs/client.md:3-11`).

| Public type | Members | Evidence |
|-------------|---------|----------|
| `IIgniteManager` | `Client`, `GetClientAsync`, `GetOrCreateCacheClient<TKey, TData>`, `GetOrCreateCacheClientAsync<TKey, TData>`, `DestroyCache` | `Abstractions/IIgniteManager.cs:10-56` |
| `IgniteManager` | constructors from `IConfiguration`, `IOptions<IgniteClientOptions>`, `IgniteClientOptions`; the members above; `Dispose`, `protected virtual Dispose(bool)` | `IgniteManager.cs:21-145` |
| `IgniteExtensions` | `AddIgnite(IServiceCollection, Action<IgniteClientOptions>?)`, `AddIgnite(IServiceCollection, IConfiguration)`, `AddIgnite(IHealthChecksBuilder, name = "ignite", failureStatus, tags, timeout)` | `IgniteExtensions.cs:17-86` |
| `IgniteClientOptions` | `Endpoints`, `UserName`, `Password`, `UseSsl`, `SslCertificatePath`, `SslCertificatePassword`, `SslSkipServerCertificateValidation`, `SslCheckCertificateRevocation` (true), `EnableClusterDiscovery` (true), `RetryLimit` (5), `SocketTimeout` (30 s), `ConnectRetryCount` (6), `OperationRetryCount` (3), `Cache`, `ApplyConfigurationKeys` | `Options/IgniteClientOptions.cs:9-92` |
| `IgniteCacheOptions` | `Backups` (1), `EnablePlatformCache` (false), `GroupByValueType` (true) | `Options/IgniteCacheOptions.cs:4-22` |
| `IgniteClientFactory` | `DefaultEndpoint` (`127.0.0.1`), `GetIgniteClientConfiguration` (two overloads), `ConnectAsClient` (thin; thick: starts a JVM in the process) | `IgniteClientFactory.cs:14-113` |
| `CacheFactory` | `GetOrCreateCache` (thick), `GetOrCreateCacheClient` (thin); obsolete: `DefaultEndpoint`, `GetIgniteClientConfiguration`, `ConnectAsClient` (removal planned for the next major version) | `CacheFactory.cs:18-160`, `docs/upgrading.md:65-67` |
| `IgniteHealthCheck` | `DefaultTimeout` (10 s), constructors, `CheckHealthAsync` | `HealthChecks/IgniteHealthCheck.cs:10-62` |
| `IgniteLoggerAdapter` | `CategoryName` (`Apache.Ignite`), constructors, `Log`, `IsEnabled` | `Logging/IgniteLoggerAdapter.cs:9-55` |
| `SystemExtensions` | `FullNameWithoutAssemblyInfo(Type)` (cache group names) | `Utils/SystemExtensions.cs:7-20` |

Flat configuration keys: `ASPNETCORE_IGNITE_ENDPOINT` (comma-separated), `ASPNETCORE_IGNITE_USER_NAME`,
`ASPNETCORE_IGNITE_PASSWORD`, `ASPNETCORE_IGNITE_USE_SSL`, `ASPNETCORE_IGNITE_SSL_CERTIFICATE_PATH`,
`ASPNETCORE_IGNITE_SSL_CERTIFICATE_PASSWORD`, `ASPNETCORE_IGNITE_SSL_SKIP_SERVER_CERTIFICATE_VALIDATION`,
`ASPNETCORE_IGNITE_SSL_CHECK_CERTIFICATE_REVOCATION`, `ASPNETCORE_IGNITE_ENABLE_CLUSTER_DISCOVERY`
(`Options/IgniteClientOptions.cs:62-88`). A bound section's `Endpoints` replace those of the flat key
(`IgniteExtensions.cs:47-67`).

Behavior users rely on (`docs/client.md:20-60`):

- Connection on first use, one shared attempt; retry waits 2, 4, 8, 16, then 30 seconds (`IgniteManager.cs:147-210`).
- Only transient failures are retried: socket, IO and timeout errors, and a cluster not active yet
  (`IgniteManager.cs:212-222`).
- Created caches: partitioned, `Cache.Backups` backups, a query entity of the key and value types, a cache group per
  value type (`CacheFactory.cs:142-163`); `EnablePlatformCache` with a thin client throws `NotSupportedException`
  (`CacheFactory.cs:132-140`).
- The health check is healthy when the cluster is reachable and active, within its timeout
  (`HealthChecks/IgniteHealthCheck.cs:22-60`).

## 12. Helm chart (other repository)

The `aspnetcore-ignite-server` chart, in the maintainer's helm-charts repository, read from a local clone at commit
10b9424 (see the map). Its contracts are its values and the resources it creates:

- Top-level values: `global`, `image`, `igniteVersion`, `serviceAccount`, `rbac`, `podManagementPolicy`,
  `updateStrategy`, `terminationGracePeriodSeconds`, security contexts, `resources`, the three probes, `container`,
  `service`, `persistence`, scheduling keys, `networkPolicy`, `podDisruptionBudget`, `autoscaling`, `ingress`,
  `replicaCount`, `memory`, `extraBeans`, `authentication`, peer loading, `timeouts`, `threadPools`, the Spring sections
  (`userAttributes`, `binaryConfiguration`, `cacheConfiguration`, `executorConfiguration`, `transactionConfiguration`,
  four SPIs), `dataStorage`, `sqlSchemas`, `sqlQueryHistorySize`, `ssl`, `rest`, `metrics`, `env` (values.yaml).
- Server settings it derives from values, which `env` may not override, and the ones it always sets
  (`DEFAULT_CONSISTENT_ID` = pod name, Kubernetes discovery, passwords from Secrets) (templates/_helpers.tpl:162-253,
  templates/stateful-set.yaml:107-139).
- Resource names: StatefulSet `<fullname>-cluster`, Services `<fullname>` and `<fullname>-svc-headless`, Secrets
  `<fullname>-auth` and `<fullname>-ssl`, ConfigMap `<fullname>`.
- Render guards: grace period above the shutdown timeout, client certificate with client auth, no rolling upgrade
  across Ignite minor versions, no `--reuse-values` from an older chart.
