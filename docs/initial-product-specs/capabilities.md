# Capabilities as built: AspNetCore.Ignite

- **Commit:** `main` at the 2.19.0 squash-merge (the code of 836cff5247710384abf2fb1c1d6dd7d0b7631878), the commit of
  [existing-system-map.md](existing-system-map.md)
- **Date:** 2026-12-01, last refreshed 2026-12-30
- **Persona:** systems-architect (`.agents/agents/systems-architect.md`)

What the product does today, one capability at a time: how it is used, its defaults and limits, the decision record
that covers it, and the tests that verify it. This is the baseline that user stories for new work start from; it
records what exists and authorizes no work. Settings, endpoints and API members are listed in full in
[public-contracts.md](public-contracts.md). Anything inferred starts with "Inferred:".

Test names refer to `tests/AspNetCore.Ignite.UnitTests` (unit) and `tests/AspNetCore.Ignite.IntegrationTests`
(integration, the image under Docker). Paths are under `src/AspNetCore.IgniteServer/` unless stated.

## Server

### C1. Run an Ignite 2 server node

- **What:** one Apache Ignite 2 server node per process, as a container (`docker run`, Quick start in `README.md`) or
  from the build output with Java 17 (Building and Testing in `CONTRIBUTING.md`). Ports: `public-contracts.md` § 4.
- **Defaults and limits:** linux/amd64 and linux/arm64 images; .NET 10, Java 17; one node per process.
- **Decisions:** ADR-0001, ADR-0002, ADR-0004, ADR-0026.
- **Verified by:** every integration test (the image); the arm64 smoke test (job `image-arm64` in
  `.github/workflows/tests.yml`).

### C2. Configure the node and fail fast on invalid settings

- **What:** settings from the environment, the command line or `appsettings.json`, and an Ignite.NET XML `-ConfigFile`;
  all errors are reported together, with exit code `1` (`IgniteServerSettings.Validate`).
- **Defaults and limits:** a list comes from one source; the JVM options that the server needs always stay
  (Configuration file in `docs/configuration.md`).
- **Decisions:** ADR-0005, ADR-0006.
- **Verified by:** unit `IgniteServerSettingsTests`, `ServerCommandLineTests`, `IgniteConfigurationFactoryTests`
  (including that a `-ConfigFile` applies every scalar property); integration `InvalidSettings_ExitWithOne`,
  `ShippedConfigurationFiles_Start`.

### C3. Form a cluster (discovery)

- **What:** static discovery (`CLUSTER_ENDPOINTS`, or the node itself), or the Kubernetes IP finder
  (`USE_TCP_DISCOVERY_STATIC_IP_FINDER=false`, `K8S_NAMESPACE`, `K8S_SERVICE_NAME`) (`docs/kubernetes.md`).
- **Defaults and limits:** the node's own address, which also replaces the `ipFinder` of a `-ConfigFile`; no multicast;
  IPv4, unless `EXTRA_JVM_OPTS` turns it off (JVM, timeouts, thread pools and storage paths in `docs/configuration.md`).
- **Decisions:** ADR-0008.
- **Verified by:** unit `SpiPortAndClusterEndpoints_ConfigureDiscovery`,
  `ConfigurationFile_Discovery_WithTheDefaultStaticDiscovery`,
  `Validate_KubernetesDiscovery_NeedsItsNamespaceAndService`; integration clusters with `CLUSTER_ENDPOINTS`; Kubernetes
  discovery only in the chart job in kind.

### C4. Store data in memory or on disk

- **What:** a default data region, and native persistence with its paths, WAL mode and compaction
  (`IgniteConfigurationFactory.ApplyStorage`, `IgniteConfigurationFactory.IsPersistent`).
- **Defaults and limits:** persistent, because authentication is on; volumes and memory:
  `docs/configuration.md` (Persistent Mode; Configuring Memory).
- **Decisions:** ADR-0009.
- **Verified by:** unit `Authentication_EnablesPersistence`, `Memory_ConfiguresTheDefaultRegionAndTheJvm`,
  `PageEviction_PersistentRegionsKeepTheLayoutOfStoredData`, `Persistent_WhenAnyDataRegionIsPersistent`; integration
  persistent scenarios (`LostPersistentPartitions_…`, password rotation on the same data).

### C5. Authenticate clients and manage the ignite user's password

- **What:** thin client, JDBC and REST authentication; the node sets `IGNITE_USER_PASSWORD` at every start and rotates
  from `IGNITE_USER_PREVIOUS_PASSWORD` (Authentication in `docs/configuration.md`).
- **Defaults and limits:** on; one user (`ignite`), no authorization; without a password, the default one stays, with a
  warning; one that cannot be applied stops the server.
- **Decisions:** ADR-0009, ADR-0010, ADR-0019.
- **Verified by:** unit `IgniteUserPasswordManagerTests`, `PasswordThatCannotBeApplied_FailsTheRun_AndTheNodeIsStopped`,
  `PasswordWithAnEmoji_IsRefused_WithoutRepeatingIt`, `DefaultPassword_IsWarnedAbout_AlsoWhenItIsSet`;
  integration `DefaultUserPassword_IsChangedOnStartup`, `PasswordRotation_ReplacesThePreviousPassword`,
  `PasswordThatCannotBeApplied_StopsTheServerWithExitCodeOne`, `SqlQueryHistorySize_Zero_KeepsNoHistory`,
  `NodeAttributes_ShowNoSecrets`.

### C6. Encrypt traffic (TLS)

- **What:** TLS between nodes (`USE_SSL`) and for thin clients with client certificates (`USE_CLIENT_SSL`,
  `SSL_CLIENT_AUTH`), JKS or PKCS12 stores.
- **Defaults and limits:** both off; no certificates in the image; a missing or unreadable file fails the start; nodes
  are trusted by their certificate only (Network security in `docs/configuration.md`).
- **Decisions:** ADR-0019, ADR-0027.
- **Verified by:** unit `ClientSsl_WithoutClientAuth_NeedsNoClientCertificate`, `SslFiles_MustExist`,
  `SpringExpressions_AreRejectedInTheSpringConfiguration`; integration
  `ClientCertificate_IsRequired_ServerCertificateIsValidated_AndRotationRestartsTheNode`; `scripts/ci/test-scripts.sh`
  (the certificates that `scripts/ssl/ssl.sh` generates).

### C7. Rotate certificates without manual restarts

- **What:** renewed store or certificate files restart the node gracefully, after a debounce and a random delay
  (Certificate rotation in `docs/configuration.md`).
- **Defaults and limits:** on with SSL; waits, at most 10 minutes, while the restart would leave partitions without a
  copy; an in-memory cluster can still lose data when nodes overlap.
- **Decisions:** ADR-0011.
- **Verified by:** unit `SslFileRestarterTests` (among them `OfflineBaselineNode_DelaysTheRestart_AtMostTheMaxDelay`,
  `LastServerNode_IsNotDelayed_ByTheOfflineBaselineNodes`, `SslFiles_OfAConfigurationFile_AreItsStores`,
  `AStoreThatDoesNotOpen_KeepsTheNodeRunning_UntilItIsRepaired`), `SslStoreTests`, `FileChangeWatcherTests`
  (`KubernetesSecretUpdate_IsSeen`); integration `RotationOfTheLastServerNode_…` (two tests).

### C8. Activate the cluster and manage the baseline

- **What:** automatic activation once `ACTIVATION_MIN_SERVER_NODES` server nodes joined; baseline auto-adjust; the last
  server node deactivates the cluster to stop or restart and reactivates it (Persistent Mode in
  `docs/configuration.md`).
- **Defaults and limits:** minimum 1; 300 s with persistence, 30 s without; a persistent node that never returns is
  removed by hand (`docs/kubernetes.md`).
- **Decisions:** ADR-0013, ADR-0012.
- **Verified by:** unit `IgniteServerLifecycleTests`; integration
  `PersistentCluster_IsActivatedOnceTheMinimumServerNodesJoined`, `LastServerNode_DeactivatesTheCluster_AndStopsAtOnce`.

### C9. Recover from lost partitions

- **What:** losses are logged and counted; the oldest server node resets them, once their owner returns (persistent)
  or after dropping departed nodes from the baseline (in memory), also those found when the cluster was activated.
- **Defaults and limits:** on (`AUTO_RESET_LOST_PARTITIONS`); in-memory data of departed nodes is lost.
- **Decisions:** ADR-0014.
- **Verified by:** unit `LostPartitionsListenerTests`; integration `LostPartitions_AreReset_AndTheCacheIsUsableAgain`,
  `LostPersistentPartitions_AreResetOnceTheirNodeReturns_WithTheirData`,
  `PartitionsLostAtTheActivation_AreResetOnceTheirNodeReturns_WithTheirData`,
  `NodesThatFailedOneAfterAnother_LeaveCopiesThatTheRepairMakesEqual`.

### C10. Report readiness only once a node holds its data

- **What:** `/health/readiness` and `node_ready` wait until a started node is in the baseline and has rebalanced, so
  rolling restarts keep copies (Persistence, activation and partitions in `docs/configuration.md`).
- **Defaults and limits:** on (`READY_WHEN_REBALANCED`); at most 600 s; caches with `eventsDisabled` are not waited for.
- **Decisions:** ADR-0017.
- **Verified by:** unit `RebalanceTrackerTests`; integration `JoiningNode_RebalancesBeforeItIsReady`,
  `ACacheDestroyedDuringItsRebalance_DoesNotHoldTheJoiningNodeBack`.

### C11. Expose health and metrics

- **What:** startup, liveness and readiness probes and Prometheus metrics on port 9464; optional OTLP push; alert rules
  documented (Alerts in `docs/kubernetes.md`).
- **Defaults and limits:** on (`MANAGEMENT_ENABLED`); plain HTTP without authentication; per-cache series can be
  turned off (`METRICS_PER_CACHE`).
- **Decisions:** ADR-0016.
- **Verified by:** unit `IgniteNodeMetricsTests`, `IgniteNodeHealthCheckTests`; integration
  `ManagementEndpoints_ReportHealthAndMetrics`, `Metrics_ArePushedToAnOpenTelemetryCollector`.

### C12. Stop gracefully with meaningful exit codes

- **What:** SIGTERM stops the node with Ignite's GRACEFUL policy, within `GRACEFUL_STOP_TIMEOUT_IN_SECONDS`; exit codes:
  `docs/configuration.md` (Exit codes).
- **Defaults and limits:** 20 s graceful, 30 s shutdown (the chart uses 240 and 270); stopping a whole cluster needs a
  deactivation first.
- **Decisions:** ADR-0012, ADR-0015.
- **Verified by:** unit `IgniteServerHostedServiceTests`, `IgniteServerLifecycleTests`, `NodeRunTests`; TLA+ model
  check (`docs/tlaplus/README.md`); integration `GracefulStop_ExitsWithZero`.

### C13. Operate the cluster with the control utility

- **What:** `control.sh` in the image for state, baseline, caches and snapshots, with the node's credentials
  (Control utility; Backup and restore in `docs/configuration.md`).
- **Defaults and limits:** its own JVM (up to 256 MB); snapshots stay on the data volume until copied elsewhere;
  restore only into caches that do not exist.
- **Decisions:** none specific (Inferred: part of ADR-0007, which brings the module).
- **Verified by:** integration `ControlUtility_ManagesTheNode`, `Snapshot_RestoresADestroyedCache`, the SSL scenario;
  arm64 smoke test.

### C14. Extend the node configuration

- **What:** Spring beans and properties (`SPRING_EXTRA_*`), SQL schemas, peer loading, REST, JVM options, classpath,
  timeouts and thread pools (Settings in `docs/configuration.md`).
- **Defaults and limits:** REST and peer loading off; the .NET configuration wins for the properties it sets; these
  inputs are trusted (they can run code).
- **Decisions:** ADR-0005, ADR-0019.
- **Verified by:** unit `SpringFragments_GoInsideTheTemplates`, `Options_SetJvmOptionsTimeoutsPoolsAndStorage`;
  integration `SpringConfigurationSections_ConfigureTheNode`, `Rest_IsOffByDefault_AndServesRequestsWhenEnabled`,
  `PeerClassLoading_IsOffByDefault`.

### C15. Log for log collectors

- **What:** server and Ignite logs through Serilog, JSON lines on the console in the image.
- **Defaults and limits:** Information; Ignite Debug/Trace not forwarded; unhealthy probes not logged; a file sink is
  opt-in.
- **Decisions:** ADR-0018.
- **Verified by:** unit `LoggerAdapterTests`, `ServerLogTests`.

## Client library

### L1. Register an Ignite client in an ASP.NET Core application

- **What:** `services.AddIgnite()` with flat `ASPNETCORE_IGNITE_*` keys, a configuration section and/or code;
  `IIgniteManager` for the thin client and caches (`GetClientAsync`, `GetOrCreateCacheClientAsync`,
  `DestroyCacheAsync`) (`docs/client.md`).
- **Defaults and limits:** endpoint `127.0.0.1`; cluster discovery (partition awareness) on, without it no heartbeats;
  .NET 10 only.
- **Decisions:** ADR-0003, ADR-0020.
- **Verified by:** unit `IgniteClientOptionsTests`, `IgniteClientFactoryTests`; integration
  `IgniteManager_CreatesUsesAndDestroysCaches`.

### L2. Connect resiliently

- **What:** connection on first use, shared by concurrent callers; retries of connecting, of transient failures (an
  inactive cluster included) and of reads; `Dispose` ends them (`IgniteManager.ConnectAsync`); each wait is logged.
- **Defaults and limits:** 6, 3 and 5 retries; the obsolete members block meanwhile (Options in `docs/client.md`).
- **Decisions:** ADR-0020.
- **Verified by:** unit `IgniteManagerTests`; integration
  `PersistentCluster_IsActivatedOnceTheMinimumServerNodesJoined`.

### L3. Create caches with safe defaults

- **What:** `GetOrCreateCacheClientAsync` (and the obsolete `GetOrCreateCacheClient`) and, for thick clients and
  server nodes, `CacheFactory.GetOrCreateCache`.
- **Defaults and limits:** partitioned, 1 backup, SQL query entity, one cache group per value type; names that do not
  work are refused (Names and text in `docs/client.md`); no platform cache through a thin client.
- **Decisions:** ADR-0021, ADR-0002.
- **Verified by:** unit `CacheFactoryTests`, `SystemExtensionsTests`; integration
  `NamesThatAreNoPlainFileNames_DoNotHaltTheNode`.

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

- **What:** a GitHub release publishes the multi-platform image to GHCR and the NuGet package (its readme is
  `docs/client.md`), under one version, with floating image tags moved only forward (Release in `docs/development.md`).
- **Decisions:** ADR-0022, ADR-0025.
- **Verified by:** release dry run; `scripts/ci/test-release-tags.sh` and `scripts/ci/test-scripts.sh` (a workflow fails
  when a part of a pipe fails) in every build.

### R2. Deploy on Kubernetes with the Helm chart

- **What:** StatefulSet with Kubernetes discovery, storage and WAL volumes, probes, PDB, NetworkPolicy,
  scale-up-only autoscaler, REST Ingress, `helm test` (`docs/kubernetes.md`).
- **Defaults and limits:** one replica, persistence and an ingress-only NetworkPolicy on, SSL off; no rolling upgrade
  across Ignite minor versions.
- **Decisions:** ADR-0023, ADR-0024, ADR-0027.
- **Verified by:** the `chart` job (two-node persistent cluster in kind) and the on-demand `chart-upgrade` job (jobs
  `chart` and `chart-upgrade` in `.github/workflows/tests.yml`); `scripts/ci/test-scripts.sh` (which chart revision they
  test, and the version changes for the chart after a release).

### R3. Upgrade from 2.18.x

- **What:** documented steps for the server, the library and the chart, including recreating the StatefulSet with the
  old volume claim (`docs/upgrading.md`).
- **Verified by:** the `chart-upgrade` job (data written on 2.18.x is read after the upgrade).
