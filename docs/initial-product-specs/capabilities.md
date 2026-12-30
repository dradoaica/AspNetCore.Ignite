# Capabilities as built: AspNetCore.Ignite

- **Commit:** `main` at the 2.19.0 squash-merge (the code of 836cff5247710384abf2fb1c1d6dd7d0b7631878), the commit of
  [existing-system-map.md](existing-system-map.md)
- **Date:** 2026-12-01, last refreshed 2026-12-30
- **Persona:** systems-architect (`.agents/agents/systems-architect.md`)

What the product does today: one row per capability, with its limits, the decision records that cover it and the tests
that verify it. User stories for new work start from here; it records what exists and authorizes no work. How each
capability is used is in the guides (`docs/configuration.md`, `docs/kubernetes.md`, `docs/client.md`), and every
setting, endpoint and API member in [public-contracts.md](public-contracts.md). Anything inferred starts with
"Inferred:".

Unit tests are in `tests/AspNetCore.Ignite.UnitTests`; integration tests, in *italics*, in
`tests/AspNetCore.Ignite.IntegrationTests` (the image under Docker). Jobs are those of `.github/workflows/tests.yml`.

## Server

| Capability | Defaults and limits | Decisions | Verified by |
|---|---|---|---|
| **C1.** Run an Ignite 2 server node, as a container or from the build output | One node per process; .NET 10, Java 17; images for linux/amd64 and linux/arm64 | ADR-0001, ADR-0002, ADR-0004, ADR-0026 | Every integration test; job `image-arm64` (smoke test) |
| **C2.** Configure the node from the environment, the command line, `appsettings.json` and a `-ConfigFile` | All errors reported together, with exit code `1`; a list comes from one source; the JVM options that the server needs always stay | ADR-0005, ADR-0006 | `IgniteServerSettingsTests`, `ServerCommandLineTests`, `IgniteConfigurationFactoryTests`; *`InvalidSettings_ExitWithOne`*, *`ShippedConfigurationFiles_Start`* |
| **C3.** Form a cluster, by static or Kubernetes discovery | The node's own address by default, which also replaces the `ipFinder` of a `-ConfigFile`; no multicast; IPv4 unless `EXTRA_JVM_OPTS` turns it off | ADR-0008 | `SpiPortAndClusterEndpoints_ConfigureDiscovery`, `ConfigurationFile_Discovery_WithTheDefaultStaticDiscovery`, `Validate_KubernetesDiscovery_NeedsItsNamespaceAndService`; *clusters with `CLUSTER_ENDPOINTS`*; Kubernetes discovery only in job `chart` |
| **C4.** Store data in memory or on disk | Persistent, because authentication is on | ADR-0009 | `Authentication_EnablesPersistence`, `Memory_ConfiguresTheDefaultRegionAndTheJvm`, `PageEviction_PersistentRegionsKeepTheLayoutOfStoredData`, `Persistent_WhenAnyDataRegionIsPersistent`; *the persistent scenarios of C5 and C9* |
| **C5.** Authenticate thin clients, JDBC and REST, and set or rotate the `ignite` user's password at the start | On; one user, no authorization; without a password, the default one stays, with a warning; one that cannot be applied stops the server | ADR-0009, ADR-0010, ADR-0019 | `IgniteUserPasswordManagerTests`, `PasswordThatCannotBeApplied_FailsTheRun_AndTheNodeIsStopped`, `PasswordWithAnEmoji_IsRefused_WithoutRepeatingIt`, `DefaultPassword_IsWarnedAbout_AlsoWhenItIsSet`; *`DefaultUserPassword_IsChangedOnStartup`*, *`PasswordRotation_ReplacesThePreviousPassword`*, *`PasswordThatCannotBeApplied_StopsTheServerWithExitCodeOne`*, *`SqlQueryHistorySize_Zero_KeepsNoHistory`*, *`NodeAttributes_ShowNoSecrets`* |
| **C6.** Encrypt traffic between nodes and with thin clients (TLS, client certificates) | Both off; JKS or PKCS12 stores, none in the image; a missing or unreadable file fails the start; nodes are trusted by their certificate only | ADR-0019, ADR-0027 | `ClientSsl_WithoutClientAuth_NeedsNoClientCertificate`, `SslFiles_MustExist`, `SpringExpressions_AreRejectedInTheSpringConfiguration`; *`ClientCertificate_IsRequired_ServerCertificateIsValidated_AndRotationRestartsTheNode`*; `scripts/ci/test-scripts.sh` (the certificates of `scripts/ssl/ssl.sh`) |
| **C7.** Restart gracefully when certificate files are renewed | On with SSL; waits, at most 10 minutes, while the restart would leave partitions without a copy; an in-memory cluster can still lose data when nodes overlap | ADR-0011 | `SslFileRestarterTests`, `SslStoreTests`, `FileChangeWatcherTests`; *`RotationOfTheLastServerNode_…` (two tests)* |
| **C8.** Activate the cluster and manage its baseline; the last server node deactivates it to stop or restart | Minimum of 1 node; auto-adjust after 300 s with persistence, 30 s without; a persistent node that never returns can need removal by hand | ADR-0013, ADR-0012 | `IgniteServerLifecycleTests`; *`PersistentCluster_IsActivatedOnceTheMinimumServerNodesJoined`*, *`LastServerNode_DeactivatesTheCluster_AndStopsAtOnce`* |
| **C9.** Log, count and reset lost partitions, also those found at the activation | On; persistent ones once their owner returns; in memory, the data of departed nodes is lost | ADR-0014 | `LostPartitionsListenerTests`; *`LostPartitions_AreReset_AndTheCacheIsUsableAgain`*, *`LostPersistentPartitions_AreResetOnceTheirNodeReturns_WithTheirData`*, *`PartitionsLostAtTheActivation_AreResetOnceTheirNodeReturns_WithTheirData`*, *`NodesThatFailedOneAfterAnother_LeaveCopiesThatTheRepairMakesEqual`* |
| **C10.** Report readiness only once a node is in the baseline and has its data | On; at most 600 s; caches with `eventsDisabled` are not waited for | ADR-0017 | `RebalanceTrackerTests`; *`JoiningNode_RebalancesBeforeItIsReady`*, *`ACacheDestroyedDuringItsRebalance_DoesNotHoldTheJoiningNodeBack`* |
| **C11.** Expose probes and Prometheus metrics, and push metrics over OTLP | On, port 9464, plain HTTP without authentication; OTLP and per-cache series optional | ADR-0016 | `IgniteNodeMetricsTests`, `IgniteNodeHealthCheckTests`; *`ManagementEndpoints_ReportHealthAndMetrics`*, *`Metrics_ArePushedToAnOpenTelemetryCollector`* |
| **C12.** Stop gracefully on SIGTERM, with meaningful exit codes | 20 s for the graceful stop, 30 s for the shutdown (the chart: 240 and 270); stopping a whole cluster needs a deactivation first | ADR-0012, ADR-0015 | `IgniteServerHostedServiceTests`, `IgniteServerLifecycleTests`, `NodeRunTests`; the TLA+ model check (job `tla`); *`GracefulStop_ExitsWithZero`* |
| **C13.** Operate the cluster with `control.sh`: state, baseline, caches, snapshots | A JVM of its own (up to 256 MB); snapshots stay on the data volume until copied elsewhere; restore only into caches that do not exist | None specific (Inferred: part of ADR-0007, which brings the module) | *`ControlUtility_ManagesTheNode`*, *`Snapshot_RestoresADestroyedCache`*, *the SSL scenario of C6*; job `image-arm64` |
| **C14.** Extend the node: Spring beans and properties, SQL schemas, peer loading, REST, JVM options, classpath, timeouts, thread pools | REST and peer loading off; the .NET configuration wins for what it sets; these inputs are trusted (they can run code) | ADR-0005, ADR-0019 | `SpringFragments_GoInsideTheTemplates`, `Options_SetJvmOptionsTimeoutsPoolsAndStorage`; *`SpringConfigurationSections_ConfigureTheNode`*, *`Rest_IsOffByDefault_AndServesRequestsWhenEnabled`*, *`PeerClassLoading_IsOffByDefault`* |
| **C15.** Log the server and Ignite through Serilog, as JSON lines in the image | Information; Ignite's Debug and Trace not forwarded; unhealthy probes not logged; a file sink is opt-in | ADR-0018 | `LoggerAdapterTests`, `ServerLogTests` |

## Client library

| Capability | Defaults and limits | Decisions | Verified by |
|---|---|---|---|
| **L1.** Register an Ignite client with `AddIgnite`, from flat keys, a section and/or code | Endpoint `127.0.0.1`; cluster discovery (partition awareness) on, without it no heartbeats; .NET 10 only | ADR-0003, ADR-0020 | `IgniteClientOptionsTests`, `IgniteClientFactoryTests`; *`IgniteManager_CreatesUsesAndDestroysCaches`* |
| **L2.** Connect on first use, with one attempt shared by concurrent callers, and retry | 6 retries of connecting, 3 of transient failures (an inactive cluster included), 5 of reads, each wait logged; the obsolete members block meanwhile | ADR-0020 | `IgniteManagerTests`; *`PersistentCluster_IsActivatedOnceTheMinimumServerNodesJoined`* |
| **L3.** Create caches with safe defaults, also for thick clients (`CacheFactory.GetOrCreateCache`) | Partitioned, 1 backup, reads from the primary copy, SQL query entity, one cache group per value type; names that do not work are refused; no platform cache through a thin client | ADR-0021, ADR-0002 | `CacheFactoryTests`, `SystemExtensionsTests`; *`NamesThatAreNoPlainFileNames_DoNotHaltTheNode`* |
| **L4.** Check from the application that the cluster is reachable and active | Name `ignite`, timeout 10 s; checks share the connection attempt | ADR-0020 | `IgniteHealthCheckTests`; *`HealthCheck_ReportsHealthyCluster`* |
| **L5.** Log the client through `Microsoft.Extensions.Logging` | Category `Apache.Ignite`, messages verbatim | None | `LoggerAdapterTests` |

## Delivery

| Capability | Defaults and limits | Decisions | Verified by |
|---|---|---|---|
| **R1.** Release the image (GHCR) and the NuGet package under one version | Floating image tags move only forward | ADR-0022, ADR-0025 | The release dry run; `scripts/ci/test-release-tags.sh`, `scripts/ci/test-scripts.sh` |
| **R2.** Deploy on Kubernetes with the Helm chart: volumes, probes, PDB, NetworkPolicy, scale-up-only autoscaler, REST Ingress, `helm test` | One replica, persistence and an ingress-only NetworkPolicy on, SSL off; no rolling upgrade across Ignite minor versions | ADR-0023, ADR-0024, ADR-0027 | Job `chart` (two-node persistent cluster in kind); `scripts/ci/test-scripts.sh` (which chart revision is tested, and the chart's version changes after a release) |
| **R3.** Upgrade the server, the library and the chart from 2.18.x | Documented steps; the StatefulSet is recreated with the old volume claim | None | Job `chart-upgrade`, on demand (reads data written on 2.18.x) |
