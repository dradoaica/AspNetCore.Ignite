# Capabilities as built: AspNetCore.Ignite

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

What the product does today, one capability at a time: how it is used, its defaults and limits, the decision record
that covers it, and the tests that verify it. This is the baseline that user stories for new work start from; it
records what exists and authorizes no work. Settings, endpoints and API members are listed in full in
[public-contracts.md](public-contracts.md). Anything inferred starts with "Inferred:".

Test names refer to `tests/AspNetCore.Ignite.UnitTests` (unit) and `tests/AspNetCore.Ignite.IntegrationTests`
(integration, the image under Docker). Paths are under `src/AspNetCore.IgniteServer/` unless stated.

## Server

### C1. Run an Ignite 2 server node

- **What:** one Apache Ignite 2 server node per process, as a container (`docker run`, `README.md:12-20`) or from the
  build output with Java 17 (`CONTRIBUTING.md:41-46`). Ports: `public-contracts.md` § 4.
- **Defaults and limits:** linux/amd64 and linux/arm64 images; .NET 10, Java 17; one node per process.
- **Decisions:** ADR-0001, ADR-0002, ADR-0004, ADR-0027.
- **Verified by:** every integration test (the image); the arm64 smoke test (`.github/workflows/tests.yml:120-156`).

### C2. Configure the node and fail fast on invalid settings

- **What:** 70 flat settings (71 documented, with `OTEL_EXPORTER_OTLP_ENDPOINT`) from `appsettings.json`, the
  environment or the command line; an Ignite.NET XML `-ConfigFile`; all errors reported together with exit code `1`
  (`IgniteServerSettings.cs:166-176`).
- **Defaults and limits:** list settings come from one source; JVM options the server needs are always kept
  (`docs/configuration.md:24-34`).
- **Decisions:** ADR-0005, ADR-0006.
- **Verified by:** unit `IgniteServerSettingsTests`, `ServerCommandLineTests`, `IgniteConfigurationFactoryTests`
  (including that a `-ConfigFile` applies every scalar property); integration `InvalidSettings_ExitWithOne`,
  `ShippedConfigurationFiles_Start`.

### C3. Form a cluster (discovery)

- **What:** static discovery (`CLUSTER_ENDPOINTS`, or the node itself), or the Kubernetes IP finder
  (`USE_TCP_DISCOVERY_STATIC_IP_FINDER=false`, `K8S_NAMESPACE`, `K8S_SERVICE_NAME`) (`docs/kubernetes.md:6-9`).
- **Defaults and limits:** static, self-endpoint; multicast refused; IPv4 (`-Djava.net.preferIPv4Stack=true`,
  `IgniteConfigurationFactory.cs:126`).
- **Decisions:** ADR-0008.
- **Verified by:** unit `SpiPortAndClusterEndpoints_ConfigureDiscovery`,
  `Validate_KubernetesDiscovery_NeedsItsNamespaceAndService`;
  integration clusters with `CLUSTER_ENDPOINTS`; Kubernetes discovery only in the chart job in kind.

### C4. Store data in memory or on disk

- **What:** a default data region of `DEFAULT_OFF_HEAP_MEMORY` MB; native persistence with configurable storage, WAL
  and WAL-archive paths, WAL mode and compaction; page eviction for in-memory regions
  (`IgniteConfigurationFactory.cs:369-397`).
- **Defaults and limits:** persistent by default, because authentication is on; data under `/app/work`; memory sizing
  rules in `docs/configuration.md:306-331`.
- **Decisions:** ADR-0009.
- **Verified by:** unit `Authentication_EnablesPersistence`, `Memory_ConfiguresTheDefaultRegionAndTheJvm`,
  `PageEviction_OnlyForInMemoryRegions`; integration persistent scenarios (`LostPersistentPartitions_…`, password
  rotation on the same data).

### C5. Authenticate clients and manage the ignite user's password

- **What:** thin client, JDBC and REST authentication; the node sets `IGNITE_USER_PASSWORD` at every start and rotates
  from `IGNITE_USER_PREVIOUS_PASSWORD` (`docs/configuration.md:241-256`).
- **Defaults and limits:** on; one user (`ignite`), no per-cache authorization; without a password, the default one
  stays (warning); a failed change is logged and the node stays ready; the `ALTER USER` statement stays in the SQL
  history unless `SQL_QUERY_HISTORY_SIZE=0`.
- **Decisions:** ADR-0009, ADR-0010.
- **Verified by:** unit `IgniteUserPasswordManagerTests`; integration `DefaultUserPassword_IsChangedOnStartup`,
  `PasswordRotation_ReplacesThePreviousPassword`, `SqlQueryHistorySize_Zero_KeepsNoHistory`,
  `NodeAttributes_ShowNoSecrets`.

### C6. Encrypt traffic (TLS)

- **What:** TLS between nodes (`USE_SSL`) and for thin clients with client certificates (`USE_CLIENT_SSL`,
  `SSL_CLIENT_AUTH`), JKS or PKCS12 stores.
- **Defaults and limits:** both off; no certificates in the image; nodes are never authenticated, only encrypted and
  trusted by certificate (`docs/configuration.md:230-239`).
- **Decisions:** ADR-0019.
- **Verified by:** unit `ClientSsl_WithoutClientAuth_NeedsNoClientCertificate`,
  `SpringExpressions_AreRejectedInTheSpringConfiguration`;
  integration `ClientCertificate_IsRequired_ServerCertificateIsValidated_AndRotationRestartsTheNode`.

### C7. Rotate certificates without manual restarts

- **What:** renewed store or client-certificate files (e.g., a mounted Secret) restart the node gracefully after a
  10 s debounce plus random jitter (`docs/configuration.md:258-272`).
- **Defaults and limits:** on with SSL (`RESTART_ON_SSL_FILE_CHANGE`); jitter up to 60 s; a restart that cannot stop
  gracefully exits with `1`; overlapping restarts are possible.
- **Decisions:** ADR-0011.
- **Verified by:** unit `SslFileRestarterTests`, `FileChangeWatcherTests` (`KubernetesSecretUpdate_IsSeen`);
  integration `RotationOfTheLastServerNode_…` (two tests).

### C8. Activate the cluster and manage the baseline

- **What:** automatic activation once `ACTIVATION_MIN_SERVER_NODES` server nodes joined; baseline auto-adjust; the
  last server node deactivates the cluster to stop or restart and reactivates it (`docs/configuration.md:286-304`).
- **Defaults and limits:** minimum 1; auto-adjust 300 s persistent, 30 s in memory; a persistent node that never
  returns must be removed from the baseline by hand (`docs/kubernetes.md`).
- **Decisions:** ADR-0013, ADR-0012.
- **Verified by:** unit `IgniteServerLifecycleTests`; integration
  `PersistentCluster_IsActivatedOnceTheMinimumServerNodesJoined`,
  `LastServerNode_DeactivatesTheCluster_AndStopsAtOnce`.

### C9. Recover from lost partitions

- **What:** losses are logged and counted; the oldest server node resets them, once their owner returns (persistent)
  or after dropping departed nodes from the baseline (in memory).
- **Defaults and limits:** on (`AUTO_RESET_LOST_PARTITIONS`); in-memory data of departed nodes is lost.
- **Decisions:** ADR-0014.
- **Verified by:** unit `LostPartitionsListenerTests`; integration `LostPartitions_AreReset_AndTheCacheIsUsableAgain`,
  `LostPersistentPartitions_AreResetOnceTheirNodeReturns_WithTheirData`.

### C10. Report readiness only once a node holds its data

- **What:** `/health/readiness` and `node_ready` wait until a started node is in the baseline and has rebalanced, so
  rolling restarts keep copies (`docs/configuration.md:83-86`).
- **Defaults and limits:** on (`READY_WHEN_REBALANCED`); at most 600 s.
- **Decisions:** ADR-0017.
- **Verified by:** unit `RebalanceTrackerTests`; integration `JoiningNode_RebalancesBeforeItIsReady`.

### C11. Expose health and metrics

- **What:** startup, liveness and readiness probes and Prometheus metrics on port 9464; optional OTLP push; alert rules
  documented (`docs/kubernetes.md:65-97`).
- **Defaults and limits:** on (`MANAGEMENT_ENABLED`); plain HTTP without authentication; per-cache series can be
  turned off (`METRICS_PER_CACHE`).
- **Decisions:** ADR-0016.
- **Verified by:** unit `IgniteNodeMetricsTests`, `IgniteNodeHealthCheckTests`; integration
  `ManagementEndpoints_ReportHealthAndMetrics`, `Metrics_ArePushedToAnOpenTelemetryCollector`.

### C12. Stop gracefully with meaningful exit codes

- **What:** SIGTERM stops the node with Ignite's GRACEFUL policy within `GRACEFUL_STOP_TIMEOUT_IN_SECONDS`; exit codes
  0, 1, 2 (`public-contracts.md` § 3).
- **Defaults and limits:** 20 s graceful, 30 s shutdown (the chart uses 240 and 270); stopping a whole cluster needs a
  deactivation first.
- **Decisions:** ADR-0012, ADR-0015.
- **Verified by:** unit `IgniteServerHostedServiceTests`, `IgniteServerLifecycleTests`, `NodeRunTests`; TLA+ model
  check (`docs/tlaplus/README.md`); integration `GracefulStop_ExitsWithZero`.

### C13. Operate the cluster with the control utility

- **What:** `control.sh` in the image for state, baseline, caches and snapshots, with the node's credentials
  (`docs/configuration.md:201-221`).
- **Defaults and limits:** its own JVM (up to 256 MB); snapshots stay on the data volume until copied elsewhere;
  restore only into caches that do not exist.
- **Decisions:** none specific (Inferred: part of ADR-0007, which brings the module).
- **Verified by:** integration `ControlUtility_ManagesTheNode`, the SSL scenario; arm64 smoke test.

### C14. Extend the node configuration

- **What:** extra Spring beans and `IgniteConfiguration` properties (`SPRING_EXTRA_*`), SQL schemas, Java peer class
  loading, .NET peer assembly loading, REST and the TCP binary protocol, extra JVM options and classpath, timeouts and
  thread pools (`docs/configuration.md:91-110`, `:154-176`).
- **Defaults and limits:** REST and peer loading off; the .NET configuration wins for the properties it sets; these
  inputs are trusted (they can run code).
- **Decisions:** ADR-0005, ADR-0019.
- **Verified by:** unit `SpringFragments_GoInsideTheTemplates`, `Options_SetJvmOptionsTimeoutsPoolsAndStorage`;
  integration `SpringConfigurationSections_ConfigureTheNode`, `Rest_IsOffByDefault_AndServesRequestsWhenEnabled`,
  `PeerClassLoading_IsOffByDefault`.

### C15. Log for log collectors

- **What:** server and Ignite logs through Serilog, JSON lines on the console in the image.
- **Defaults and limits:** Information; Ignite Debug/Trace not forwarded; a file sink is opt-in.
- **Decisions:** ADR-0018.
- **Verified by:** unit `LoggerAdapterTests`, `ServerLogTests`.

## Client library

### L1. Register an Ignite client in an ASP.NET Core application

- **What:** `services.AddIgnite()` with flat `ASPNETCORE_IGNITE_*` keys, a configuration section and/or code;
  `IIgniteManager` for the thin client and caches (`docs/client.md:13-29`).
- **Defaults and limits:** endpoint `127.0.0.1`; cluster discovery (partition awareness) on; .NET 10 only.
- **Decisions:** ADR-0003, ADR-0020.
- **Verified by:** unit `IgniteClientOptionsTests`; integration `IgniteManager_CreatesUsesAndDestroysCaches`.

### L2. Connect resiliently

- **What:** connection on first use, shared by concurrent callers; retries of connecting, of transient failures and of
  reads; async members that never block a thread.
- **Defaults and limits:** 6 connect retries (about 90 s), 3 operation retries, 5 read retries; the synchronous members
  block while connecting.
- **Decisions:** ADR-0020.
- **Verified by:** unit `IgniteManagerTests`.

### L3. Create caches with safe defaults

- **What:** `GetOrCreateCacheClient(Async)` and, for thick clients and server nodes, `CacheFactory.GetOrCreateCache`.
- **Defaults and limits:** partitioned, 1 backup, SQL query entity, one cache group per value type; platform caches
  only through thick clients or server nodes.
- **Decisions:** ADR-0021.
- **Verified by:** unit `CacheFactoryTests`, `SystemExtensionsTests`.

### L4. Check the cluster's health from the application

- **What:** `AddHealthChecks().AddIgnite()`: healthy when the cluster is reachable and active.
- **Defaults and limits:** name `ignite`, timeout 10 s; checks share the connection attempt.
- **Decisions:** ADR-0020.
- **Verified by:** unit `IgniteHealthCheckTests`; integration `HealthCheck_ReportsHealthyCluster`.

### L5. Log the client through Microsoft.Extensions.Logging

- **What:** the thin client logs under the category `Apache.Ignite`, messages verbatim.
- **Verified by:** unit `LoggerAdapterTests`.

## Delivery

### R1. Released artifacts

- **What:** a GitHub release publishes the multi-platform image to GHCR and the NuGet package, under one version, with
  floating image tags moved only forward (`docs/development.md:63-79`).
- **Decisions:** ADR-0022, ADR-0026.
- **Verified by:** release dry run; `scripts/ci/test-release-tags.sh` in every build.

### R2. Deploy on Kubernetes with the Helm chart

- **What:** StatefulSet with Kubernetes discovery, storage and WAL volumes, probes, PDB, optional NetworkPolicy,
  scale-up-only autoscaler, REST Ingress, `helm test` (`docs/kubernetes.md`).
- **Defaults and limits:** one replica; persistence on; NetworkPolicy and SSL off; refuses rolling upgrades across
  Ignite minor versions.
- **Decisions:** ADR-0023, ADR-0024, ADR-0025.
- **Verified by:** the `chart` job (two-node persistent cluster in kind) and the on-demand `chart-upgrade` job
  (`.github/workflows/tests.yml:223-399`).

### R3. Upgrade from 2.18.x

- **What:** documented steps for the server, the library and the chart, including recreating the StatefulSet with the
  old volume claim (`docs/upgrading.md`).
- **Verified by:** the `chart-upgrade` job (data written on 2.18.x is read after the upgrade).
