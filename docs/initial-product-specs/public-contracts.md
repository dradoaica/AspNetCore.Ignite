# Public contracts: AspNetCore.Ignite

- **Commit:** `main` at the 2.19.0 squash-merge (the code of 836cff5247710384abf2fb1c1d6dd7d0b7631878), the commit of
  [existing-system-map.md](existing-system-map.md)
- **Date:** 2026-12-01, last refreshed 2026-12-30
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
Invalid values fail the start with every error listed and exit code `1` (`IgniteServerSettings.cs:209-221`). The
contract itself is the Settings section of `docs/configuration.md:69-208`: 71 settings, each with its default, command
line option and effect. 70 are declared in `IgniteServerSettings*.cs`, one property each, and `DocumentationTests`
fails on one that is not documented; the other is `OTEL_EXPORTER_OTLP_ENDPOINT` (below). The default of a setting that
applies only when set comes from `IgniteConfigurationFactory.cs`, a `-ConfigFile` or Ignite.

Enum values accept both naming styles (`LogOnly` or `LOG_ONLY`, `IgniteServerSettings.cs:345-354`).

Other keys the server reads:

| Key | Effect | Evidence |
|-----|--------|----------|
| `OTEL_EXPORTER_OTLP_ENDPOINT` | With management on, also push the metrics over OTLP | `Program.cs:139-149` |
| `OTEL_SERVICE_NAME` | Service name of the OTLP resource (default, also when empty, `aspnetcore-ignite-server`) | `Program.cs:144-146` |
| other `OTEL_*` | Read by the OpenTelemetry exporter (e.g., `OTEL_EXPORTER_OTLP_PROTOCOL`) | `docs/configuration.md:182-185` |
| `Serilog__*` | Serilog settings (sinks, levels); the image sets the console formatter | `Dockerfile:41-42`, `docs/configuration.md:257-262` |

## 2. Command line

`dotnet AspNetCore.IgniteServer.dll [options]`: `-ConfigFile`, `-OffHeap`, `-OnHeap`, `-SpiPort`, `-Cluster`
(repeatable), `-ConsistentId`, `-PersistenceEnabled` (`-PersistenceEnabled false` overrides a `PERSISTENCE_ENABLED=true`
of the environment), and `-?`/`-h`/`--help`/`-Help`; names are case-sensitive (`ServerCommandLine.cs:17-66`,
`docs/configuration.md:5-22`). An invalid argument exits with `1`; help exits with `0` without starting
(`tests/AspNetCore.Ignite.UnitTests/ServerCommandLineTests.cs:84-104`).

## 3. Exit codes

`0`, `1`, `2`, `3` and `130`, as in `docs/configuration.md:59-67`. The server sets `0` to `2`, and the first cause wins
(`ServerExit.cs:5-21`); a restart for renewed SSL files that times out also exits with `1`
(`SslFileRestarter.cs:212-221`). The JVM ends the process with `3` (`IgniteConfigurationFactory.cs:149`) and Ignite's
failure handler with `130`: the server cannot set its code then.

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

Unhealthy answers are 503 (`docs/configuration.md:216-218`). The two health checks are also exported to Prometheus
(`Program.cs:154`). Inferred: their series name comes from prometheus-net.AspNetCore.HealthChecks (not checked).

## 6. Metrics

Meter `Ignite`; prometheus-net prefixes the names with `ignite_` (`Management/IgniteNodeMetrics.cs:21-22`). Labels:
`region` (data region), `cache` (cache name).

| Instruments | Kind | Condition | Evidence |
|-------------|------|-----------|----------|
| `node_ready`, `node_rebalancing_caches` | gauge | always | `IgniteNodeMetrics.cs:51-60` |
| `node_reported_lost_partitions` | counter | always, from 0 | `IgniteNodeMetrics.cs:62-67` |
| `cluster_active`, `cluster_server_nodes`, `cluster_baseline_nodes` | gauge | node running | `IgniteNodeMetrics.cs:69-71` |
| `cluster_lost_partitions` | gauge | cluster active | `IgniteNodeMetrics.cs:73-78` |
| `node_heap_used_bytes`, `node_heap_committed_bytes`, `node_heap_max_bytes`, `node_non_heap_used_bytes`, `node_cpu_load_ratio`, `node_gc_cpu_load_ratio`, `node_threads`, `node_active_jobs`, `node_waiting_jobs`, `node_outbound_messages_queue` | gauge | node running | `IgniteNodeMetrics.cs:80-99` |
| `node_sent_bytes`, `node_received_bytes` | counter (unit `bytes`) | node running | `IgniteNodeMetrics.cs:100-111` |
| `data_region_off_heap_size_bytes`, `data_region_off_heap_used_bytes`, `data_region_physical_memory_bytes`, `data_region_total_allocated_bytes`, `data_region_checkpoint_buffer_used_bytes`, `data_region_dirty_pages`, `data_region_page_fill_factor_ratio`, `data_region_eviction_rate` | gauge, by `region` | `ENABLE_OFF_HEAP_METRICS` | `IgniteNodeMetrics.cs:113-151` |
| `cache_local_entries`, `cache_lost_partitions`, `cache_rebalancing` | gauge, by `cache` | `METRICS_PER_CACHE`, cluster active | `IgniteNodeMetrics.cs:153-181` |

The exposed name of `node_reported_lost_partitions` has no `_total` suffix
(`ClusterActivationTests.LostPartitions_AreReset_AndTheCacheIsUsableAgain`); inferred: nor have those of the other two
counters. The .NET runtime metrics of prometheus-net are exposed too (`docs/configuration.md:219-223`). OTLP pushes the
same meter. `/metrics` repeats the last value of a series that is no longer measured (e.g., of a destroyed cache, or of
an inactive cluster) for 5 minutes (`docs/configuration.md:224-225`). The alert rules in `docs/kubernetes.md:94-137`
depend on `ignite_cluster_lost_partitions`, `ignite_node_reported_lost_partitions`, `ignite_cluster_baseline_nodes`,
`ignite_cluster_server_nodes`, `ignite_cluster_active`, `ignite_node_ready` and `ignite_data_region_eviction_rate`.

## 7. Logs

- Console only; JSON lines with rendered messages in the image (`RenderedCompactJsonFormatter`, `Dockerfile:41-42`);
  properties `Application=AspNetCore.IgniteServer`, `Audience=System`, machine name and thread id
  (`serilog.config.json:1-26`).
- Ignite's own messages are logged verbatim, Info and above, with the Ignite category as `SourceContext`
  (`Utils/SerilogIgniteLogger.cs:30-46`).
- The texts that the integration tests wait for are listed in
  `tests/AspNetCore.Ignite.IntegrationTests/ServerLog.cs:1-25`, and kept in the code by `ServerLogTests`.
- Unhealthy probes are not logged (`serilog.config.json:7`).
- Invalid settings are also written to stderr as `ERROR: <message>` (`Program.cs:65-73`).

## 8. Image layout

| Item | Value | Evidence |
|------|-------|----------|
| Name | `ghcr.io/dradoaica/aspnetcore.ignite-server` | `.github/workflows/release.yml:82-85` |
| Tags | the version; `<major>.<minor>`, `<major>`, `latest` only for the highest release of their line; none for a prerelease | `scripts/ci/release-tags.sh:1-28` |
| Platforms | linux/amd64, linux/arm64; SBOM and provenance attached | `.github/workflows/release.yml:144-207` |
| Entry point | `dotnet AspNetCore.IgniteServer.dll` in `/app` | `Dockerfile:44`, `:59` |
| User | 1001 (group 0 may write `/app/work`) | `Dockerfile:47-52` |
| Data | `/app/work` (persistence, WAL; `snapshots/` for snapshots) | `Dockerfile:47-49`, `docs/configuration.md:253-255` |
| Java | `/usr/lib/jvm/java-17` (`JAVA_HOME`); Ignite jars in `/app/libs` | `Dockerfile:33-34`, `docs/upgrading.md:64-66` |
| Locale | `LANG=C.UTF-8`, so that Java can name files after caches with names outside ASCII | `Dockerfile:35-37` |
| Shipped `-ConfigFile`s | `config/default-config.xml`, `config/persistent-config.xml` | `ManagementAndLifecycleTests.cs:68-71` (integration tests) |
| Control utility | `control.sh` on `PATH` | `Dockerfile:49-50` |
| Temporary files | `/tmp/aspnetcore-ignite-server-<pid>/` (rendered Spring file); `/tmp/heapdump.hprof` on out-of-memory | `Utils/SpringConfigRenderer.cs:13-15`, `IgniteConfigurationFactory.cs:147-150` |
| Docker health check | `/health/liveness` every 30 s, unless `MANAGEMENT_ENABLED=false` | `Dockerfile:54-57` |

## 9. Spring XML extension points

- `SPRING_EXTRA_BEANS_FILE`: `<bean>` elements inserted next to the `IgniteConfiguration` bean.
- `SPRING_EXTRA_PROPERTIES_FILE`: `<property>` elements inserted into the `IgniteConfiguration` bean; the .NET
  configuration wins for encryption, discovery, communication, data storage and the client connector
  (`docs/configuration.md:117-125`).
- Both are inserted verbatim and must make well-formed XML (`IgniteServerHostedService.cs:152-164`). Values the server
  inserts are XML-escaped, and `#{` is refused in them (`IgniteServerSettings.cs:285-300`).
- `-ConfigFile` (Ignite.NET XML): the root properties it names override the defaults; the server keeps its JVM options
  and event types (`docs/configuration.md:24-42`).

## 10. Control utility (`control.sh`)

Ignite's `CommandHandler` in its own JVM (heap up to 256 MB), connecting to the node of its container with the node's
user and password and, with `USE_CLIENT_SSL`, its stores, unless `--user` or `--keystore` are given; without
`IGNITE_USER_PASSWORD`, it uses the default password (`control.sh:1-63`, `docs/configuration.md:231-255`).

## 11. Client library (`AspNetCore.Ignite`)

Package `AspNetCore.Ignite`, `net10.0`, MIT, published to GitHub Packages and, with a key, nuget.org
(`AspNetCore.Ignite.csproj:4-11`, `docs/client.md:6-13`); its readme is `docs/client.md`
(`AspNetCore.Ignite.csproj:15-16`).

| Public type | Members | Evidence |
|-------------|---------|----------|
| `IIgniteManager` | `GetClientAsync`, `GetOrCreateCacheClientAsync<TKey, TData>`, `DestroyCacheAsync`; obsolete (blocking, removal planned for the next major version): `GetOrCreateCacheClient<TKey, TData>`, `DestroyCache` | `Abstractions/IIgniteManager.cs:10-63` |
| `IgniteManager` | constructors from `IConfiguration`, `IOptions<IgniteClientOptions>`, `IgniteClientOptions`; the members above; `Dispose`, `protected virtual Dispose(bool)` | `IgniteManager.cs:19-167` |
| `IgniteExtensions` | `AddIgnite(IServiceCollection, Action<IgniteClientOptions>?)`, `AddIgnite(IServiceCollection, IConfiguration)`, `AddIgnite(IHealthChecksBuilder, name = "ignite", failureStatus, tags, timeout)` | `IgniteExtensions.cs:17-98` |
| `IgniteClientOptions` | `Endpoints`, `UserName`, `Password`, `UseSsl`, `SslCertificatePath`, `SslCertificatePassword`, `SslSkipServerCertificateValidation`, `SslCheckCertificateRevocation` (true), `EnableClusterDiscovery` (true), `RetryLimit` (5), `SocketTimeout` (30 s), `ConnectRetryCount` (6), `OperationRetryCount` (3), `Cache`, `ApplyConfigurationKeys` | `Options/IgniteClientOptions.cs:8-97` |
| `IgniteCacheOptions` | `Backups` (1), `EnablePlatformCache` (false), `GroupByValueType` (true) | `Options/IgniteCacheOptions.cs:4-22` |
| `IgniteClientFactory` | `DefaultEndpoint` (`127.0.0.1`), `GetIgniteClientConfiguration` (two overloads), `ConnectAsClient` (thin; thick: starts a JVM in the process) | `IgniteClientFactory.cs:14-115` |
| `CacheFactory` | `GetOrCreateCache` (thick), `GetOrCreateCacheClient` (thin); obsolete: `DefaultEndpoint`, `GetIgniteClientConfiguration`, `ConnectAsClient` (removal planned for the next major version) | `CacheFactory.cs:21-173`, `docs/upgrading.md:76-79` |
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

Behavior users rely on (`docs/client.md:22-79`):

- Connection on first use, one shared attempt; retry waits 2, 4, 8, 16, then 30 seconds, by the library's own retry
  helpers (`IgniteManager.cs:183-302`).
- Only transient failures are retried: socket, IO and timeout errors, and a cluster not active yet
  (`IgniteManager.cs:304-320`), when a cache is created or destroyed too (`IgniteManager.cs:90-138`).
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

The `aspnetcore-ignite-server` chart, read from a local clone (its 2.19.0 branch, commit 68bb7d6, chart 2.19.4). Its
contracts are its values (`values.yaml`) and:

- The server settings that it sets or derives, which `env` may not override (templates/_helpers.tpl:165-256,
  templates/stateful-set.yaml:107-139). It always passes `sqlQueryHistorySize`: empty means Ignite's default.
- Resource names: StatefulSet `<fullname>-cluster`, Services `<fullname>` and `<fullname>-svc-headless`, Secrets
  `<fullname>-auth` and `<fullname>-ssl`, ConfigMap and NetworkPolicy `<fullname>`.
- The NetworkPolicy, on by default: the cluster ports admit the release's pods only, the others everyone unless
  `networkPolicy.ingress` replaces that opening; egress only with `networkPolicy.restrictEgress`.
- What it refuses to render: see [existing-system-map.md](existing-system-map.md) (Build, test, and deploy).
