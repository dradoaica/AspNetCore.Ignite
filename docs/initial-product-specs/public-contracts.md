# Public contracts: AspNetCore.Ignite

- **Commit:** `main` at the 2.19.0 squash-merge (the code of 836cff5247710384abf2fb1c1d6dd7d0b7631878), the commit of
  [existing-system-map.md](existing-system-map.md)
- **Date:** 2026-12-01
- **Persona:** systems-architect (`.agents/agents/systems-architect.md`)


Everything here is observable by users of the image, the chart or the package, and so can break them when it changes.
This inventory records what exists, with evidence; it authorizes no work and does not say which items are promised to
stay stable. That is a question for [product-intent.md](product-intent.md) (Compatibility). A change to a public API,
exported interface or configuration schema is Tier 1 (`.agents/AGENTS.md` → Tier classification rules).

Paths are under `src/AspNetCore.IgniteServer/` for the server and `src/AspNetCore.Ignite/` for the client library,
unless stated. Anything inferred starts with "Inferred:".

## 1. Server settings

Sources and precedence: `appsettings.json` (`{}` as shipped) < `serilog.config.json` < environment < command line
(`Program.cs:43-49`). A list setting (`CLUSTER_ENDPOINTS`, `SQL_SCHEMAS`) is comma-separated, indexed (`KEY__0`,
`KEY__1`, ...) or both, and comes from the single source of the highest priority (`IgniteServerSettings.cs:144-206`).
Invalid values fail the start with every error listed and exit code `1` (`IgniteServerSettings.cs:209-221`). Each key is
documented in `docs/configuration.md:76-217`, which `DocumentationTests` enforces; with `OTEL_EXPORTER_OTLP_ENDPOINT`
(below), the documentation lists 71 settings.

"Unset" means the setting applies only when set; the default configuration (or `-ConfigFile`) decides otherwise.

| Key | Default | CLI option | Declared at |
|-----|---------|------------|-------------|
| `CONFIG_FILE` | unset | `-ConfigFile` | `IgniteServerSettings.cs:58` |
| `SPI_PORT` | unset (Ignite: 47500, the first free one) | `-SpiPort` | `IgniteServerSettings.cs:61` |
| `CLUSTER_ENDPOINTS` | empty list | `-Cluster` (repeatable, comma-separated) | `IgniteServerSettings.cs:64` |
| `USE_TCP_DISCOVERY_STATIC_IP_FINDER` | `true` | | `IgniteServerSettings.cs:67` |
| `DEFAULT_CONSISTENT_ID` | unset (Ignite derives one) | `-ConsistentId` | `IgniteServerSettings.cs:70` |
| `SPRING_EXTRA_BEANS_FILE` | unset | | `IgniteServerSettings.cs:77` |
| `SPRING_EXTRA_PROPERTIES_FILE` | unset | | `IgniteServerSettings.cs:87` |
| `SQL_SCHEMAS` | empty list | | `IgniteServerSettings.cs:94` |
| `SQL_QUERY_HISTORY_SIZE` | `0` (empty: Ignite's 1000) | | `IgniteServerSettings.cs:102` |
| `PEER_CLASS_LOADING_ENABLED` | `false` | | `IgniteServerSettings.cs:106` |
| `PEER_ASSEMBLY_LOADING` | `false` | | `IgniteServerSettings.cs:109` |
| `ENABLE_AUTHENTICATION` | `true` (forces persistence) | | `IgniteServerSettings.cs:112` |
| `IGNITE_USER_PASSWORD` | unset (the user keeps `ignite`); an emoji is refused | | `IgniteServerSettings.cs:115` |
| `IGNITE_USER_PREVIOUS_PASSWORD` | unset | | `IgniteServerSettings.cs:118` |
| `K8S_NAMESPACE` | unset | | `IgniteServerSettings.cs:121` |
| `K8S_SERVICE_NAME` | unset | | `IgniteServerSettings.cs:124` |
| `ACTIVATION_MIN_SERVER_NODES` | `1` | | `IgniteServerSettings.cs:127` |
| `BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS` | unset: 300 with persistence, 30 without | | `IgniteServerSettings.cs:131` |
| `AUTO_RESET_LOST_PARTITIONS` | `true` | | `IgniteServerSettings.cs:134` |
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
| `SSL_KEY_STORE_FILE_PATH` | unset (required with SSL; must exist) | | `IgniteServerSettings.Ssl.cs:28` |
| `SSL_KEY_STORE_PASSWORD` | unset (empty) | | `IgniteServerSettings.Ssl.cs:31` |
| `SSL_TRUST_STORE_FILE_PATH` | unset (required with SSL; must exist) | | `IgniteServerSettings.Ssl.cs:34` |
| `SSL_TRUST_STORE_PASSWORD` | unset (empty) | | `IgniteServerSettings.Ssl.cs:37` |
| `USE_CLIENT_SSL` | `false` | | `IgniteServerSettings.Ssl.cs:40` |
| `SSL_CLIENT_CERTIFICATE_PATH` | unset (required with client SSL and client auth; must exist when set) | | `IgniteServerSettings.Ssl.cs:43` |
| `SSL_CLIENT_CERTIFICATE_PASSWORD` | unset | | `IgniteServerSettings.Ssl.cs:46` |
| `RESTART_ON_SSL_FILE_CHANGE` | `true` | | `IgniteServerSettings.Ssl.cs:49` |
| `SSL_RESTART_MAX_JITTER_IN_SECONDS` | `60` | | `IgniteServerSettings.Ssl.cs:52` |
| `PERSISTENCE_ENABLED` | `false` (but on with authentication) | `-PersistenceEnabled` (or with `false`) | `IgniteServerSettings.Storage.cs:10` |
| `STORAGE_PATH` | unset (under `/app/work`) | | `IgniteServerSettings.Storage.cs:14` |
| `WAL_PATH` | unset (under `/app/work`) | | `IgniteServerSettings.Storage.cs:18` |
| `WAL_ARCHIVE_PATH` | unset (under `/app/work`) | | `IgniteServerSettings.Storage.cs:21` |
| `PAGE_EVICTION_MODE` | unset (`Random2Lru`; in memory only) | | `IgniteServerSettings.Storage.cs:28` |
| `WAL_COMPACTION_ENABLED` | unset (Ignite's default) | | `IgniteServerSettings.Storage.cs:31` |
| `WAL_MODE` | unset (Ignite: `LogOnly`) | | `IgniteServerSettings.Storage.cs:35` |

Enum values accept both naming styles (`LogOnly` or `LOG_ONLY`, `IgniteServerSettings.cs:345-349`).

Other keys the server reads:

| Key | Effect | Evidence |
|-----|--------|----------|
| `OTEL_EXPORTER_OTLP_ENDPOINT` | With management on, also push the metrics over OTLP | `Program.cs:139-149` |
| `OTEL_SERVICE_NAME` | Service name of the OTLP resource (default, also when empty, `aspnetcore-ignite-server`) | `Program.cs:144-146` |
| other `OTEL_*` | Read by the OpenTelemetry exporter (e.g., `OTEL_EXPORTER_OTLP_PROTOCOL`) | `docs/configuration.md:185-188` |
| `Serilog__*` | Serilog settings (sinks, levels); the image sets the console formatter | `Dockerfile:41-42`, `docs/configuration.md:265-271` |

## 2. Command line

`dotnet AspNetCore.IgniteServer.dll [options]`: `-ConfigFile`, `-OffHeap`, `-OnHeap`, `-SpiPort`, `-Cluster`
(repeatable), `-ConsistentId`, `-PersistenceEnabled` (`-PersistenceEnabled false` overrides a `PERSISTENCE_ENABLED=true`
of the environment), and `-?`/`-h`/`--help`/`-Help`; names are case-sensitive (`ServerCommandLine.cs:17-66`,
`docs/configuration.md:5-22`). An invalid argument exits with `1`; help exits with `0` without starting
(`tests/AspNetCore.Ignite.UnitTests/ServerCommandLineTests.cs:84-104`).

## 3. Exit codes

| Code | Meaning | Evidence |
|------|---------|----------|
| `0` | Stopped gracefully (SIGTERM/CTRL+C) | `docs/configuration.md:61-67` |
| `1` | Invalid arguments or settings, failed start (a password that cannot be applied included), node stopped on its own, SSL restart timed out | `ServerExit.cs:11-15`, `SslFileRestarter.cs:169-178` |
| `2` | Stopped, but the node did not stop gracefully within `GRACEFUL_STOP_TIMEOUT_IN_SECONDS`, or its stop failed | `ServerExit.cs:17-21` |
| `3` | The JVM ran out of memory (`ExitOnOutOfMemoryError`), usually of heap | `IgniteConfigurationFactory.cs:143`, `docs/configuration.md:61-74` |
| `130` | Ignite's failure handler halted the JVM, and so the process, after a critical failure (e.g., a full data region or disk) | `docs/configuration.md:61-74` |

The first cause wins (`ServerExit.cs:5-8`); `3` and `130` bypass the server, which cannot set its code then.

## 4. Network ports

| Port | Protocol | When | Evidence |
|------|----------|------|----------|
| 10800 | Thin client, JDBC, ODBC, control utility (TLS with `USE_CLIENT_SSL`) | always | `Dockerfile:61-63` |
| 47100 | Communication SPI (TLS with `USE_SSL`) | always | `Dockerfile:61-63` |
| 47500 | Discovery SPI (TLS with `USE_SSL`) | always; `SPI_PORT` changes it | `Dockerfile:61-63` |
| 9464 | HTTP management, all interfaces, no authentication | `MANAGEMENT_ENABLED`; `MANAGEMENT_PORT` changes it | `Program.cs:130` |
| 8080, 11211 | REST (Jetty), TCP binary protocol, unencrypted | `REST_ENABLED` | `IgniteServerSettings.cs:331-333` |

## 5. HTTP management endpoints

| Path | Healthy (200) when | Evidence |
|------|--------------------|----------|
| `/health/liveness` | the process serves HTTP (no checks) | `Program.cs:158-164` |
| `/health/startup` | the node has joined the topology (also before activation); check `ignite-node-started` | `Program.cs:153`, `:165-171` |
| `/health/readiness` | the node runs, the cluster was activated, and (with `READY_WHEN_REBALANCED`) it has caught up; check `ignite-node` | `Program.cs:152`, `:172-178` |
| `/metrics` | Prometheus exposition | `Program.cs:179` |

Unhealthy answers are 503 (`docs/configuration.md:225-229`). The two health checks are also exported to Prometheus
(`Program.cs:154`). Inferred: their series name comes from prometheus-net.AspNetCore.HealthChecks (not checked).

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
.NET runtime metrics of prometheus-net are exposed too (`docs/configuration.md:230-233`). OTLP pushes the same meter.
`/metrics` repeats the last value of a series that is no longer measured (e.g., of a destroyed cache, or of an inactive
cluster) for 5 minutes (`docs/configuration.md:234-236`).
The alert rules in `docs/kubernetes.md:89-129` depend on `ignite_cluster_lost_partitions`,
`ignite_cluster_baseline_nodes`, `ignite_cluster_server_nodes`, `ignite_cluster_active`, `ignite_node_ready` and
`ignite_data_region_eviction_rate`.

## 7. Logs

- Console only; JSON lines with rendered messages in the image (`RenderedCompactJsonFormatter`, `Dockerfile:41-42`);
  properties `Application=AspNetCore.IgniteServer`, `Audience=System`, machine name and thread id
  (`serilog.config.json:1-26`).
- Ignite's own messages are logged verbatim, Info and above, with the Ignite category as `SourceContext`
  (`Utils/SerilogIgniteLogger.cs:30-46`).
- Texts that tools (the integration tests) wait for, kept in the code by `ServerLogTests`
  (`tests/AspNetCore.Ignite.IntegrationTests/ServerLog.cs:1-24`): `Ignite server runner is running`,
  `Ignite server runner stopped.`, `server nodes before activating the cluster`, `Rebalancing of cache`, `finished in`,
  `Partition data lost`, `were reset; their data is gone`, `with the data of the nodes that returned`,
  `once a node that owns them returns`, `SSL files changed, restarting the Ignite node`,
  `deactivating the cluster so that it stops at once`, `again after the restart of its last server node`,
  `IGNITE_USER_PASSWORD was not applied`, `created while it accepted the default password`.
- Unhealthy probes are not logged (`serilog.config.json:7`).
- Invalid settings are also written to stderr as `ERROR: <message>` (`Program.cs:65-73`).

## 8. Image layout

| Item | Value | Evidence |
|------|-------|----------|
| Name | `ghcr.io/dradoaica/aspnetcore.ignite-server` | `.github/workflows/release.yml:82-85` |
| Tags | the version; `<major>.<minor>`, `<major>`, `latest` only for the highest release of their line; none for a prerelease | `scripts/ci/release-tags.sh:1-28` |
| Platforms | linux/amd64, linux/arm64; SBOM and provenance attached | `.github/workflows/release.yml:142-205` |
| Entry point | `dotnet AspNetCore.IgniteServer.dll` in `/app` | `Dockerfile:44`, `:59` |
| User | 1001 (group 0 may write `/app/work`) | `Dockerfile:47-52` |
| Data | `/app/work` (persistence, WAL; `snapshots/` for snapshots) | `Dockerfile:47-49`, `docs/configuration.md:259-263` |
| Java | `/usr/lib/jvm/java-17` (`JAVA_HOME`); Ignite jars in `/app/libs` | `Dockerfile:33-34`, `docs/upgrading.md:65-67` |
| Locale | `LANG=C.UTF-8`, so that Java can name files after caches with names outside ASCII | `Dockerfile:35-37` |
| Shipped `-ConfigFile`s | `config/default-config.xml`, `config/persistent-config.xml` | `ManagementAndLifecycleTests.cs:68-71` (integration tests) |
| Control utility | `control.sh` on `PATH` | `Dockerfile:49-50` |
| Temporary files | `/tmp/aspnetcore-ignite-server-<pid>/` (rendered Spring file); `/tmp/heapdump.hprof` on out-of-memory | `Utils/SpringConfigRenderer.cs:13-15`, `IgniteConfigurationFactory.cs:141-144` |
| Docker health check | `/health/liveness` every 30 s, unless `MANAGEMENT_ENABLED=false` | `Dockerfile:54-57` |

## 9. Spring XML extension points

- `SPRING_EXTRA_BEANS_FILE`: `<bean>` elements inserted next to the `IgniteConfiguration` bean.
- `SPRING_EXTRA_PROPERTIES_FILE`: `<property>` elements inserted into the `IgniteConfiguration` bean; the .NET
  configuration wins for SQL, encryption, discovery, communication, data storage and the client connector
  (`docs/configuration.md:126-134`).
- Both are inserted verbatim and must make well-formed XML (`IgniteServerHostedService.cs:152-164`). Values the server
  inserts are XML-escaped, and `#{` is refused in them (`IgniteServerSettings.cs:285-300`).
- `-ConfigFile` (Ignite.NET XML): the root properties it names override the defaults; the server keeps its JVM options
  and event types (`docs/configuration.md:24-44`).

## 10. Control utility (`control.sh`)

Ignite's `CommandHandler` in its own JVM (heap up to 256 MB), connecting to the node of its container with the node's
user and password and, with `USE_CLIENT_SSL`, its stores, unless `--user` or `--keystore` are given; without
`IGNITE_USER_PASSWORD`, it uses the default password (`control.sh:1-62`, `docs/configuration.md:243-263`).

## 11. Client library (`AspNetCore.Ignite`)

Package `AspNetCore.Ignite`, `net10.0`, MIT, published to GitHub Packages and, with a key, nuget.org
(`AspNetCore.Ignite.csproj:4-11`, `docs/client.md:6-14`); its readme is `docs/client.md`
(`AspNetCore.Ignite.csproj:15-16`).

| Public type | Members | Evidence |
|-------------|---------|----------|
| `IIgniteManager` | `GetClientAsync`, `GetOrCreateCacheClientAsync<TKey, TData>`, `DestroyCacheAsync`; obsolete (blocking, removal planned for the next major version): `GetOrCreateCacheClient<TKey, TData>`, `DestroyCache` | `Abstractions/IIgniteManager.cs:10-63` |
| `IgniteManager` | constructors from `IConfiguration`, `IOptions<IgniteClientOptions>`, `IgniteClientOptions`; the members above; `Dispose`, `protected virtual Dispose(bool)` | `IgniteManager.cs:19-167` |
| `IgniteExtensions` | `AddIgnite(IServiceCollection, Action<IgniteClientOptions>?)`, `AddIgnite(IServiceCollection, IConfiguration)`, `AddIgnite(IHealthChecksBuilder, name = "ignite", failureStatus, tags, timeout)` | `IgniteExtensions.cs:17-98` |
| `IgniteClientOptions` | `Endpoints`, `UserName`, `Password`, `UseSsl`, `SslCertificatePath`, `SslCertificatePassword`, `SslSkipServerCertificateValidation`, `SslCheckCertificateRevocation` (true), `EnableClusterDiscovery` (true), `RetryLimit` (5), `SocketTimeout` (30 s), `ConnectRetryCount` (6), `OperationRetryCount` (3), `Cache`, `ApplyConfigurationKeys` | `Options/IgniteClientOptions.cs:8-97` |
| `IgniteCacheOptions` | `Backups` (1), `EnablePlatformCache` (false), `GroupByValueType` (true) | `Options/IgniteCacheOptions.cs:4-22` |
| `IgniteClientFactory` | `DefaultEndpoint` (`127.0.0.1`), `GetIgniteClientConfiguration` (two overloads), `ConnectAsClient` (thin; thick: starts a JVM in the process) | `IgniteClientFactory.cs:14-115` |
| `CacheFactory` | `GetOrCreateCache` (thick), `GetOrCreateCacheClient` (thin); obsolete: `DefaultEndpoint`, `GetIgniteClientConfiguration`, `ConnectAsClient` (removal planned for the next major version) | `CacheFactory.cs:21-173`, `docs/upgrading.md:102-104` |
| `IgniteHealthCheck` | `DefaultTimeout` (10 s), constructors, `CheckHealthAsync` | `HealthChecks/IgniteHealthCheck.cs:10-62` |
| `IgniteLoggerAdapter` | `CategoryName` (`Apache.Ignite`), constructors, `Log`, `IsEnabled` | `Logging/IgniteLoggerAdapter.cs:9-55` |
| `SystemExtensions` | `FullNameWithoutAssemblyInfo(Type)` (cache group names) | `Utils/SystemExtensions.cs:7-20` |

Flat configuration keys: `ASPNETCORE_IGNITE_ENDPOINT` (comma-separated), `ASPNETCORE_IGNITE_USER_NAME`,
`ASPNETCORE_IGNITE_PASSWORD`, `ASPNETCORE_IGNITE_USE_SSL`, `ASPNETCORE_IGNITE_SSL_CERTIFICATE_PATH`,
`ASPNETCORE_IGNITE_SSL_CERTIFICATE_PASSWORD`, `ASPNETCORE_IGNITE_SSL_SKIP_SERVER_CERTIFICATE_VALIDATION`,
`ASPNETCORE_IGNITE_SSL_CHECK_CERTIFICATE_REVOCATION`, `ASPNETCORE_IGNITE_ENABLE_CLUSTER_DISCOVERY`
(`Options/IgniteClientOptions.cs:61-84`); a true/false key takes only `true` or `false` (or nothing), and another
value fails when the options are first read (`:89-96`). A bound section's `Endpoints` replace those of the flat key
and may be a list or one comma-separated value (`IgniteExtensions.cs:47-79`).

Behavior users rely on (`docs/client.md:23-73`):

- Connection on first use, one shared attempt; retry waits 2, 4, 8, 16, then 30 seconds, by the library's own retry
  helpers (`IgniteManager.cs:183-302`).
- Only transient failures are retried: socket, IO and timeout errors, and a cluster not active yet
  (`IgniteManager.cs:304-314`), when a cache is created or destroyed too (`IgniteManager.cs:90-138`).
- With `EnableClusterDiscovery` off, the client connects to its endpoints only and sends no heartbeats
  (`IgniteClientFactory.cs:70-73`).
- Created caches: partitioned, `Cache.Backups` backups, a query entity of the key and value types, a cache group per
  value type (`CacheFactory.cs:154-194`), named after the type, or after its short name and a hash when that name is
  longer than 227 bytes (`CacheFactory.cs:196-211`); `EnablePlatformCache` with a thin client throws
  `NotSupportedException` (`CacheFactory.cs:144-152`), and a name with an emoji, or too long for a directory of the
  servers, `ArgumentException` (`CacheFactory.cs:175-191`).
- The health check is healthy when the cluster is reachable and active, within its timeout
  (`HealthChecks/IgniteHealthCheck.cs:22-60`).

## 12. Helm chart (other repository)

The `aspnetcore-ignite-server` chart, in the maintainer's helm-charts repository, read from a local clone (its 2.19.0
branch, to be merged into `main`; commit 68bb7d6, chart 2.19.4). Its contracts are its values and its resources:

- Top-level values: `global`, `image`, `igniteVersion`, `serviceAccount`, `rbac`, `podManagementPolicy`,
  `updateStrategy`, `terminationGracePeriodSeconds`, security contexts, `resources`, the three probes, `container`,
  `service`, `persistence`, scheduling keys, `networkPolicy`, `podDisruptionBudget`, `autoscaling`, `ingress`,
  `replicaCount`, `memory`, `extraBeans`, `authentication`, peer loading, `timeouts`, `threadPools`, the Spring sections
  (`userAttributes`, `binaryConfiguration`, `cacheConfiguration`, `executorConfiguration`, `transactionConfiguration`,
  four SPIs), `dataStorage`, `sqlSchemas`, `sqlQueryHistorySize`, `ssl`, `rest`, `metrics`, `env` (values.yaml).
- Server settings it derives from values, which `env` may not override, and the ones it always sets
  (`DEFAULT_CONSISTENT_ID` = pod name, Kubernetes discovery, passwords from Secrets) (templates/_helpers.tpl:165-256,
  templates/stateful-set.yaml:107-139).
- Resource names: StatefulSet `<fullname>-cluster`, Services `<fullname>` and `<fullname>-svc-headless`, Secrets
  `<fullname>-auth` and `<fullname>-ssl`, ConfigMap `<fullname>`, NetworkPolicy `<fullname>` (by default).
- The NetworkPolicy, on by default: ingress only; the discovery and communication ports admit the release's pods only,
  the thin client and management ports (and REST) everyone unless `networkPolicy.ingress` replaces that opening;
  egress only with `networkPolicy.restrictEgress` (`templates/network-policy.yaml`, values.yaml).
- `sqlQueryHistorySize` is always passed: empty as `SQL_QUERY_HISTORY_SIZE=""`, which the server reads as Ignite's
  default.
- Render guards: grace period above the shutdown timeout, client certificate with client auth, no rolling upgrade
  across Ignite minor versions, no `--reuse-values` from an older chart.
