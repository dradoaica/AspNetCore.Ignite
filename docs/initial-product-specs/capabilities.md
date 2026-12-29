# Capabilities as built: AspNetCore.Ignite

- **Commit:** `main` at the 2.19.0 squash-merge (the code of 836cff5247710384abf2fb1c1d6dd7d0b7631878), the commit of
  [existing-system-map.md](existing-system-map.md)
- **Date:** 2026-12-01
- **Persona:** systems-architect (`.agents/agents/systems-architect.md`)


What the product does today, one capability at a time: how it is used, its defaults and limits, the decision record
that covers it, and the tests that verify it. This is the baseline that user stories for new work start from; it
records what exists and authorizes no work. Settings, endpoints and API members are listed in full in
[public-contracts.md](public-contracts.md). Anything inferred starts with "Inferred:".

Test names refer to `tests/AspNetCore.Ignite.UnitTests` (unit) and `tests/AspNetCore.Ignite.IntegrationTests`
(integration, the image under Docker). Paths are under `src/AspNetCore.IgniteServer/` unless stated.

## Server

### C1. Run an Ignite 2 server node

- **What:** one Apache Ignite 2 server node per process, as a container (`docker run`, `README.md:42-50`) or from the
  build output with Java 17 (`CONTRIBUTING.md:45-50`). Ports: `public-contracts.md` § 4.
- **Defaults and limits:** linux/amd64 and linux/arm64 images; .NET 10, Java 17; one node per process.
- **Decisions:** ADR-0001, ADR-0002, ADR-0004, ADR-0026.
- **Verified by:** every integration test (the image); the arm64 smoke test (`.github/workflows/tests.yml:125-162`).

### C2. Configure the node and fail fast on invalid settings

- **What:** 70 flat settings (71 documented, with `OTEL_EXPORTER_OTLP_ENDPOINT`) from `appsettings.json`, the
  environment or the command line; an Ignite.NET XML `-ConfigFile` (which must exist); all errors reported together
  with exit code `1`
  (`IgniteServerSettings.cs:209-221`).
- **Defaults and limits:** list settings come from one source, comma-separated or indexed; JVM options the server
  needs are always kept (`docs/configuration.md:24-42`).
- **Decisions:** ADR-0005, ADR-0006.
- **Verified by:** unit `IgniteServerSettingsTests`, `ServerCommandLineTests`, `IgniteConfigurationFactoryTests`
  (including that a `-ConfigFile` applies every scalar property); integration `InvalidSettings_ExitWithOne`,
  `ShippedConfigurationFiles_Start`.

### C3. Form a cluster (discovery)

- **What:** static discovery (`CLUSTER_ENDPOINTS`, or the node itself), or the Kubernetes IP finder
  (`USE_TCP_DISCOVERY_STATIC_IP_FINDER=false`, `K8S_NAMESPACE`, `K8S_SERVICE_NAME`) (`docs/kubernetes.md:9-11`).
- **Defaults and limits:** static, self-endpoint, which replaces the `ipFinder` of a `-ConfigFile` with a warning;
  multicast refused; IPv4 (`-Djava.net.preferIPv4Stack=true`, `IgniteConfigurationFactory.cs:142`), unless
  `EXTRA_JVM_OPTS` turns it off (`docs/configuration.md:190-192`).
- **Decisions:** ADR-0008.
- **Verified by:** unit `SpiPortAndClusterEndpoints_ConfigureDiscovery`,
  `ConfigurationFile_Discovery_WithTheDefaultStaticDiscovery`,
  `Validate_KubernetesDiscovery_NeedsItsNamespaceAndService`;
  integration clusters with `CLUSTER_ENDPOINTS`; Kubernetes discovery only in the chart job in kind.

### C4. Store data in memory or on disk

- **What:** a default data region of `DEFAULT_OFF_HEAP_MEMORY` MB; native persistence with configurable storage, WAL
  and WAL-archive paths, WAL mode and compaction; page eviction for in-memory regions
  (`IgniteConfigurationFactory.cs:400-428`).
- **Defaults and limits:** persistent by default, because authentication is on; the cluster counts as persistent when
  any data region is (`IgniteConfigurationFactory.cs:432-439`); data under `/app/work`, with about 4 GB for the WAL of
  each node (`docs/configuration.md:363-366`); memory sizing rules in `docs/configuration.md:368-387`.
- **Decisions:** ADR-0009.
- **Verified by:** unit `Authentication_EnablesPersistence`, `Memory_ConfiguresTheDefaultRegionAndTheJvm`,
  `PageEviction_PersistentRegionsKeepTheLayoutOfStoredData`, `Persistent_WhenAnyDataRegionIsPersistent`; integration
  persistent scenarios (`LostPersistentPartitions_…`, password rotation on the same data).

### C5. Authenticate clients and manage the ignite user's password

- **What:** thin client, JDBC and REST authentication; the node sets `IGNITE_USER_PASSWORD` at every start and rotates
  from `IGNITE_USER_PREVIOUS_PASSWORD` (`docs/configuration.md:281-302`).
- **Defaults and limits:** on; one user (`ignite`), no per-cache authorization; without a password, or with the default
  one as its value, the default one stays (warning); a password with an emoji is refused at startup, and one that cannot
  be applied stops the server, both with exit code `1`; no SQL history is kept by default (`SQL_QUERY_HISTORY_SIZE=0`),
  so that the `ALTER USER` statement does not stay readable.
- **Decisions:** ADR-0009, ADR-0010, ADR-0019.
- **Verified by:** unit `IgniteUserPasswordManagerTests`, `PasswordThatCannotBeApplied_FailsTheRun_AndTheNodeIsStopped`,
  `PasswordWithAnEmoji_IsRefused_WithoutRepeatingIt`, `DefaultPassword_IsWarnedAbout_AlsoWhenItIsSet`;
  integration `DefaultUserPassword_IsChangedOnStartup`, `PasswordRotation_ReplacesThePreviousPassword`,
  `PasswordThatCannotBeApplied_StopsTheServerWithExitCodeOne`, `SqlQueryHistorySize_Zero_KeepsNoHistory`,
  `NodeAttributes_ShowNoSecrets`.

### C6. Encrypt traffic (TLS)

- **What:** TLS between nodes (`USE_SSL`) and for thin clients with client certificates (`USE_CLIENT_SSL`,
  `SSL_CLIENT_AUTH`), JKS or PKCS12 stores.
- **Defaults and limits:** both off; no certificates in the image; the server does not start while a store or the client
  certificate is missing; nodes are never authenticated, only encrypted and trusted by certificate
  (`docs/configuration.md:262-279`); up to Ignite 2.18, every user who can log in reads the passwords of the stores in
  `SYS.CONFIGURATION`; the Helm chart's NetworkPolicy, on by default, admits the discovery and communication ports from
  the release's pods only (`docs/kubernetes.md`).
- **Decisions:** ADR-0019, ADR-0027.
- **Verified by:** unit `ClientSsl_WithoutClientAuth_NeedsNoClientCertificate`, `SslFiles_MustExist`,
  `SpringExpressions_AreRejectedInTheSpringConfiguration`;
  integration `ClientCertificate_IsRequired_ServerCertificateIsValidated_AndRotationRestartsTheNode`;
  `scripts/ci/test-scripts.sh` (the certificates that `scripts/ssl/ssl.ps1` generates).

### C7. Rotate certificates without manual restarts

- **What:** renewed store or client-certificate files (e.g., a mounted Secret), also the stores of a `-ConfigFile`,
  restart the node gracefully after a 10 s debounce plus random jitter (`docs/configuration.md:304-333`).
- **Defaults and limits:** on with SSL (`RESTART_ON_SSL_FILE_CHANGE`); jitter up to 60 s; a restart waits, at most 10
  minutes, while a baseline node is offline and other server nodes are online, or while the node is catching up (not
  on the cluster's last server node); a restart that cannot stop gracefully exits with `1`; overlap remains possible
  with a peer that is back but still receiving its partitions; a renewed file that does not open with its password is
  logged as an error, and the node keeps running.
- **Decisions:** ADR-0011.
- **Verified by:** unit `SslFileRestarterTests` (among them `OfflineBaselineNode_DelaysTheRestart_AtMostTheMaxDelay`,
  `LastServerNode_IsNotDelayed_ByTheOfflineBaselineNodes`, `SslFiles_OfAConfigurationFile_AreItsStores`,
  `AStoreThatDoesNotOpen_KeepsTheNodeRunning_UntilItIsRepaired`), `SslStoreTests`,
  `FileChangeWatcherTests` (`KubernetesSecretUpdate_IsSeen`);
  integration `RotationOfTheLastServerNode_…` (two tests).

### C8. Activate the cluster and manage the baseline

- **What:** automatic activation once `ACTIVATION_MIN_SERVER_NODES` server nodes joined; baseline auto-adjust; the
  last server node deactivates the cluster to stop or restart and reactivates it (`docs/configuration.md:348-361`).
- **Defaults and limits:** minimum 1; auto-adjust 300 s persistent, 30 s in memory; a persistent node that never
  returns must be removed from the baseline by hand (`docs/kubernetes.md`); after a manual deactivation and activation,
  the nodes must be restarted (`docs/configuration.md:53-55`).
- **Decisions:** ADR-0013, ADR-0012.
- **Verified by:** unit `IgniteServerLifecycleTests`; integration
  `PersistentCluster_IsActivatedOnceTheMinimumServerNodesJoined`,
  `LastServerNode_DeactivatesTheCluster_AndStopsAtOnce`.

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
  rolling restarts keep copies (`docs/configuration.md:105-108`).
- **Defaults and limits:** on (`READY_WHEN_REBALANCED`); at most 600 s; caches with `eventsDisabled` are not waited for.
- **Decisions:** ADR-0017.
- **Verified by:** unit `RebalanceTrackerTests`; integration `JoiningNode_RebalancesBeforeItIsReady`,
  `ACacheDestroyedDuringItsRebalance_DoesNotHoldTheJoiningNodeBack`.

### C11. Expose health and metrics

- **What:** startup, liveness and readiness probes and Prometheus metrics on port 9464; optional OTLP push; alert rules
  documented (`docs/kubernetes.md:94-137`).
- **Defaults and limits:** on (`MANAGEMENT_ENABLED`); plain HTTP without authentication; per-cache series can be
  turned off (`METRICS_PER_CACHE`).
- **Decisions:** ADR-0016.
- **Verified by:** unit `IgniteNodeMetricsTests`, `IgniteNodeHealthCheckTests`; integration
  `ManagementEndpoints_ReportHealthAndMetrics`, `Metrics_ArePushedToAnOpenTelemetryCollector`.

### C12. Stop gracefully with meaningful exit codes

- **What:** SIGTERM stops the node with Ignite's GRACEFUL policy within `GRACEFUL_STOP_TIMEOUT_IN_SECONDS`; exit codes
  0, 1, 2, 3 when the JVM runs out of memory, and 130 when Ignite's failure handler halts it after a critical failure
  (`public-contracts.md` § 3).
- **Defaults and limits:** 20 s graceful, 30 s shutdown (the chart uses 240 and 270); stopping a whole cluster needs a
  deactivation first.
- **Decisions:** ADR-0012, ADR-0015.
- **Verified by:** unit `IgniteServerHostedServiceTests`, `IgniteServerLifecycleTests`, `NodeRunTests`; TLA+ model
  check (`docs/tlaplus/README.md`); integration `GracefulStop_ExitsWithZero`.

### C13. Operate the cluster with the control utility

- **What:** `control.sh` in the image for state, baseline, caches and snapshots, with the node's credentials
  (`docs/configuration.md:229-253`).
- **Defaults and limits:** its own JVM (up to 256 MB); snapshots stay on the data volume until copied elsewhere;
  restore only into caches that do not exist.
- **Decisions:** none specific (Inferred: part of ADR-0007, which brings the module).
- **Verified by:** integration `ControlUtility_ManagesTheNode`, the SSL scenario; arm64 smoke test.

### C14. Extend the node configuration

- **What:** extra Spring beans and `IgniteConfiguration` properties (`SPRING_EXTRA_*`), SQL schemas, Java peer class
  loading, .NET peer assembly loading, REST and the TCP binary protocol, extra JVM options and classpath, timeouts and
  thread pools (`docs/configuration.md:115-134`, `:181-202`).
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
  `DestroyCacheAsync`) (`docs/client.md:15-35`).
- **Defaults and limits:** endpoint `127.0.0.1`; cluster discovery (partition awareness) on, without it no heartbeats;
  .NET 10 only.
- **Decisions:** ADR-0003, ADR-0020.
- **Verified by:** unit `IgniteClientOptionsTests`, `IgniteClientFactoryTests`; integration
  `IgniteManager_CreatesUsesAndDestroysCaches`.

### L2. Connect resiliently

- **What:** connection on first use, shared by concurrent callers; retries of connecting, of transient failures and of
  reads, by the library's own retry helpers; async members that never block a thread; no thread waits between the
  connection retries, and `Dispose` ends them (`IgniteManager.cs:142-167`, `:211-242`).
- **Defaults and limits:** 6 connect retries (about 90 s), 3 operation retries, 5 read retries; the obsolete blocking
  members (`GetOrCreateCacheClient`, `DestroyCache`) block while they connect or wait between retries, until their
  removal in the next major version.
- **Decisions:** ADR-0020.
- **Verified by:** unit `IgniteManagerTests` (including the retry helpers and `Dispose_EndsTheConnectionRetries`).

### L3. Create caches with safe defaults

- **What:** `GetOrCreateCacheClientAsync` (and the obsolete `GetOrCreateCacheClient`) and, for thick clients and
  server nodes, `CacheFactory.GetOrCreateCache`.
- **Defaults and limits:** partitioned, 1 backup, SQL query entity, one cache group per value type (a type name over 227
  bytes is shortened); names that do not work are refused (`docs/client.md:78-93`); platform caches only through thick
  clients or server nodes; text with emoji comes back with NUL characters (Ignite.NET).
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
  `docs/client.md`), under one version, with floating image tags moved only forward (`docs/development.md:66-80`).
- **Decisions:** ADR-0022, ADR-0025.
- **Verified by:** release dry run; `scripts/ci/test-release-tags.sh` and `scripts/ci/test-scripts.sh` (a workflow fails
  when a part of a pipe fails) in every build.

### R2. Deploy on Kubernetes with the Helm chart

- **What:** StatefulSet with Kubernetes discovery, storage and WAL volumes, probes, PDB, NetworkPolicy,
  scale-up-only autoscaler, REST Ingress, `helm test` (`docs/kubernetes.md`).
- **Defaults and limits:** one replica; persistence on; SSL off; an ingress-only NetworkPolicy on (cluster ports for
  the release's pods only; thick clients need a rule of their own); refuses rolling upgrades across Ignite minor
  versions.
- **Decisions:** ADR-0023, ADR-0024, ADR-0027.
- **Verified by:** the `chart` job (two-node persistent cluster in kind) and the on-demand `chart-upgrade` job
  (`.github/workflows/tests.yml:233-406`); `scripts/ci/test-scripts.sh` (which chart revision they test, and
  the version changes for the chart after a release).

### R3. Upgrade from 2.18.x

- **What:** documented steps for the server, the library and the chart, including recreating the StatefulSet with the
  old volume claim (`docs/upgrading.md`).
- **Verified by:** the `chart-upgrade` job (data written on 2.18.x is read after the upgrade).
