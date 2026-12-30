# Existing system map: AspNetCore.Ignite

- **Commit:** `main` at the 2.19.0 squash-merge (the code of 836cff5247710384abf2fb1c1d6dd7d0b7631878, plus the fixes of
  the repository reviews up to 2026-12-30); first mapped at 70533d57d3570ec087e3fe0d54ab643376c0c423
- **Helm chart read at:** `dradoaica/helm-charts` local clone, its 2.19.0 branch (to be merged into `main`), commit
  f285c40204f69e16eacbf777714a70f39aa40baf (not fetched: the remote may be newer). Chart paths below are relative to
  that repository and start with `charts/aspnetcore-ignite-server/` unless they start with `templates/`, `values.yaml`
  or `README.md` (then the same folder is meant).
- **Date:** 2026-11-30, last refreshed 2026-12-30
- **Companion files:** [public-contracts.md](public-contracts.md) (every setting, endpoint, metric and API member),
  [capabilities.md](capabilities.md) (features as built), [product-intent.md](product-intent.md) (intent, for the
  maintainer), and the `Proposed` ADR-0001 to ADR-0027 in `docs/adrs/`
- **Persona:** systems-architect (`.agents/agents/systems-architect.md`)
- **Citations** name files, symbols and headings, not line numbers, which would go stale with every change of the code.
  `Class.Member` is found in `Class.cs`.
- **Read:** every tracked file of `src/`, `docs/`, `scripts/`, `.github/`, the root build and container files, the
  vendor adapter files, and every file of the chart. Not read, or only in part: `.agents/` and `README(cogov-a-sdlc).md`
  (the agent governance framework, not the product), `CODE_OF_CONDUCT.md`, `LICENSE.md` and `.gitignore` (standard
  texts), the setup lines of the tests, and the generated values table of the chart's `README.md`.

This map says what exists, not what should be built. It is input data and authorizes no work
(`docs/initial-product-specs/README.md`).

## Purpose

- A .NET host that runs one Apache Ignite 2 server node per process in Ignite.NET embedded mode (a JVM in the process),
  with authentication on by default and TLS available but off (`README.md`, `docs/architecture.md`). Shipped as the
  `aspnetcore.ignite-server` container image (Quick start in `README.md`) and run in Kubernetes by the
  `aspnetcore-ignite-server` Helm chart (`charts/aspnetcore-ignite-server/Chart.yaml`).
- A thin-client library, `AspNetCore.Ignite`, for ASP.NET Core applications: dependency injection, options, logging,
  health checks and resilient connections (`src/AspNetCore.Ignite/AspNetCore.Ignite.csproj`, `docs/client.md`).
- Version 2.19.0 targets Apache Ignite 2.19.0 but runs Ignite 2.18.0 until 2.19.0 is released
  (`Directory.Packages.props`). The project version follows the Ignite version (Contribution Guidelines in
  `CONTRIBUTING.md`).
- Origin: extracted from the Tarzan project (`README.md`). License MIT (`LICENSE.md`).

## Components and boundaries

Paths in this section are under `src/AspNetCore.IgniteServer/` unless stated.

| Component | Path | Boundary / responsibility |
|---|---|---|
| Server host | `src/AspNetCore.IgniteServer` | Exe, `net10.0`, not packable (`AspNetCore.IgniteServer.csproj`); references the client library |
| `Program` | `Program.cs` | SIGTERM handling, config build, validation (exit 1), host with or without Kestrel, DI registrations (`AddServerServices`) |
| `ServerCommandLine` | `ServerCommandLine.cs` | System.CommandLine options mapped to settings keys; the host, not the parser, handles SIGTERM (`ServerCommandLine.InvokeAsync`) |
| `IgniteServerSettings` (partial ×5) | `IgniteServerSettings*.cs` | Binding (`IgniteServerSettings.Load`, `IgniteServerSettings.GetList`) and validation (`IgniteServerSettings.Validate`) of 70 `ConfigurationKeyName` keys |
| `IgniteServerHostedService` | `IgniteServerHostedService.cs` | Owns the node for the host lifetime; renders Spring XML; stop and exit code (`IgniteServerHostedService.StopAsync`); security warnings (`IgniteServerHostedService.LogSecurityWarnings`) |
| `IgniteServerRunner` | `IgniteServerRunner.cs` | Phase state machine (`IgniteServerRunner.AllowedTransitions`, `IgniteServerRunner.Transition`); `Run`/`Restart`/`Stop`/`Dispose`; one lock `gate`, never held while Ignite is called |
| `NodeRun` | `NodeRun.cs` | One start of the node: start/stopping/stopped signals; the node is stopped once (`NodeRun.BeginStop`) |
| `INodeLauncher` | `INodeLauncher.cs` | Seam over `Ignition.Start/Stop`, faked in unit tests (`FakeNodeLauncher`) |
| `ClusterActivator` | `ClusterActivator.cs` | Activation, baseline auto-adjust, deactivation by the last server node, under its own `stateLock` (`ClusterActivator.stateLock`) |
| `IgniteUserPasswordManager` | `IgniteUserPasswordManager.cs` | Applies `IGNITE_USER_PASSWORD` via a thin client to its own connector (`IgniteUserPasswordManager.Apply`) |
| `SslFileRestarter`, `FileChangeWatcher` | `SslFileRestarter.cs`, `Utils/FileChangeWatcher.cs` | Polls the SSL files (of a `-ConfigFile` too), debounce 10 s + jitter, waits while unsafe (`SslFileRestarter.DelayRestart`), graceful restart or exit 1 (`SslFileRestarter.OnFilesChanged`) |
| `SpringConfigRenderer` | `Utils/SpringConfigRenderer.cs` | Renders `{{NAME}}` tokens (escaped) and XML fragments (verbatim; none is dropped, `SpringConfigRenderer.Render`) into a private temp file |
| `IgniteConfigurationFactory` | `IgniteConfigurationFactory.cs` | The .NET `IgniteConfiguration`: defaults, `-ConfigFile`, JVM, timeouts, storage, discovery, auth, node SSL |
| Listeners | `Listeners/*.cs` | `RebalanceTracker` (readiness catch-up), `LostPartitionsListener` (reset), `DiscoveryEventListener` (logging) |
| Management | `Management/*.cs`, `Program.cs` (`BuildWithManagement`) | Health checks and `System.Diagnostics.Metrics` instruments exported to Prometheus and optionally OTLP |
| Logging bridge | `Utils/SerilogIgniteLogger.cs` | Ignite (Java and .NET) logs to Serilog, verbatim; Debug and Trace not forwarded (`SerilogIgniteLogger.IsEnabled`) |
| `IgniteNodeState`, `ServerExit` | `IgniteNodeState.cs`, `ServerExit.cs` | What health/metrics read; first-cause-wins exit code |
| Control utility wrapper | `control.sh` | Runs Ignite's `CommandHandler` in its own JVM with the node's credentials from an argument file |
| Client library | `src/AspNetCore.Ignite` | NuGet package `AspNetCore.Ignite`, `net10.0` (`AspNetCore.Ignite.csproj`) |
| JVM / Ignite node | in-process | Ignite jars from the `Apache.Ignite` package plus Maven modules in `/app/libs` (`JavaLibs.props`) |
| Helm chart (other repository) | `charts/aspnetcore-ignite-server/templates/` | StatefulSet, two Services, Role, Secrets, ConfigMap, optional NetworkPolicy, PDB, HPA, Ingress, `helm test` pod |

The lifecycle, its locks and its TLA+ model are described in `docs/architecture.md` (Node lifecycle) and
`docs/tlaplus/README.md`; `DocumentationTests.LifecycleSpec_AllowsThePhaseChangesOfTheRunner` compares the transitions
of the model with those of the code.

The server references the library (`AspNetCore.IgniteServer.csproj`), sees its internals (`AspNetCore.Ignite.csproj`),
and reuses its `IgniteClientFactory`, `CacheFactory` and `IgniteLoggerAdapter.Format`
(`IgniteUserPasswordManager.TryChangePassword`, `IgniteUserPasswordManager.Connect`,
`IgniteUserPasswordManager.GetClientConfiguration`, `SerilogIgniteLogger.Log`).

## Interfaces (APIs, events, CLIs, files)

[public-contracts.md](public-contracts.md) lists what users see: settings, command line, exit codes, ports, endpoints,
metrics, `control.sh` and the library's public API. Inside the server:

- **Settings:** defaults live in the code (`appsettings.json` is `{}`). An empty setting keeps its default, a list comes
  from one source (`IgniteServerSettings.Load`, `IgniteServerSettings.GetList`), and validation collects every error
  before exit 1 (`IgniteServerSettings.Validate`).
- **`-ConfigFile`:** only the root properties it names are applied, nested ones as a whole; a `springConfigUrl` is
  skipped with a warning (`IgniteConfigurationFactory.ApplyConfigurationFile`). The settings follow, and the node's own
  address replaces the file's `ipFinder` (`IgniteConfigurationFactory.ApplyDiscovery`).
- **Spring XML:** the template `config/spring-config.xml` (rendered by `IgniteServerHostedService`), with the thin
  client connector (`IgniteServerSettings.ClientSslConnectorConfiguration`,
  `IgniteServerSettings.ToSpringConfigXmlPlaceholders`) and the `SPRING_EXTRA_*` files inserted
  (`IgniteServerSettings.SpringExtraBeansFile`, `IgniteServerSettings.SpringExtraPropertiesFile`,
  `IgniteServerSettings.ToSpringConfigXmlPlaceholders`); the result must be well-formed
  (`IgniteServerHostedService.EnsureWellFormed`).
- **JVM options:** `config/jvm-add-opens.args`, read by the server and `control.sh`
  (`IgniteConfigurationFactory.ReadAddOpensJvmOptions`, `control.sh`), then `EXTRA_JVM_OPTS`
  (`IgniteConfigurationFactory.ApplyJvmOptions`, `IgniteConfigurationFactory.SplitJvmOptions`).
- **Ignite events:** only those in `RequiredEventTypes`, plus a `-ConfigFile`'s
  (`IgniteConfigurationFactory.RequiredEventTypes`, `IgniteConfigurationFactory.Create`). `RebalanceTracker` listens
  from before the join (`IgniteServerRunner`), `LostPartitionsListener` and `DiscoveryEventListener` from after the
  activation (`IgniteServerRunner.ListenToEvents`). No message bus.
- **Metrics:** one node snapshot per second at most, a failed one cached too (`IgniteNodeMetrics.GetSnapshot`).

## Data stores and schemas

- **Ignite native persistence** (data, indexes, WAL) under `/app/work` (`IgniteConfigurationFactory.CreateDefault`,
  `Dockerfile`), unless `STORAGE_PATH`, `WAL_PATH` or `WAL_ARCHIVE_PATH` move it
  (`IgniteConfigurationFactory.ApplyStorage`). WAL segments of 256 MiB (`IgniteConfigurationFactory.WalSegmentSize`),
  not memory-mapped (`IgniteConfigurationFactory.CreateDefault`).
- **On by default**, because authentication needs it, and only ever turned on
  (`IgniteConfigurationFactory.ApplyStorage`). The cluster counts as persistent when any data region is
  (`IgniteConfigurationFactory.IsPersistent`). Persistent regions keep `Random2Lru`, the layout of data stored up to
  2.18 (`IgniteConfigurationFactory.ApplyStorage`).
- **Memory:** a region "default" of `DEFAULT_OFF_HEAP_MEMORY` (`IgniteConfigurationFactory.ApplyStorage`) and
  a fixed heap (`IgniteConfigurationFactory.ApplyJvmOptions`); sizing in `docs/configuration.md` (Configuring Memory).
- **Caches of the client library:** partitioned, one backup, a `QueryEntity`, one cache group per value type
  (`CacheFactory.GetOrCreateCache`, `CacheFactory.GetOrCreateCacheClient`). Inferred: an existing cache cannot change
  its group or backups, so these defaults are durable. Names and their limits: `docs/client.md` (Names and text).
- **SQL schemas** from `SQL_SCHEMAS` (`IgniteConfigurationFactory.Create`); no application schema or migration.
- **Users:** the built-in `ignite` user only, changed with `ALTER USER` through a temporary cache of the node
  (`IgniteUserPasswordManager.GetDdlCacheName`, `IgniteUserPasswordManager.BuildAlterUserPasswordSql`,
  `IgniteUserPasswordManager.DestroyDdlCache`).
- **Kubernetes volumes** (chart): PVC `storage` 8Gi at `/app/work` and PVC `wal` 8Gi at `/wal`, kept by default
  (`persistence` in `values.yaml`, `templates/stateful-set.yaml`); an `emptyDir` without persistence
  (`templates/stateful-set.yaml`), which the chart warns about with authentication (`templates/NOTES.txt`).
- **Upgrade of stored data:** the on-demand `chart-upgrade` job reads data written by the 2.18.0 image
  (job `chart-upgrade` in `.github/workflows/tests.yml`).

## Dependencies and runtimes

- .NET 10 (`global.json`), nullable, warnings as errors in CI (`Directory.Build.props`); package versions in
  `Directory.Packages.props`.
- Java modules from Maven Central, pinned by SHA-256 (`src/AspNetCore.IgniteServer/JavaLibs.props`, which also
  verifies them) and derived from the modules' POMs by `scripts/update-java-libs.py`. Jackson is newer than Ignite's,
  for its CVEs.
- Java 17 with 24 `--add-opens`; G1, a pre-touched heap, exit and heap dump on out-of-memory, IPv4, and `-Xrs`, as the
  .NET host handles SIGTERM (`IgniteConfigurationFactory.ReduceSignalUsageJvmOption`,
  `IgniteConfigurationFactory.CreateDefault`, `IgniteConfigurationFactory.ApplyJvmOptions`).
- Image: ASP.NET Core 10 (Noble) with a jlink'd Temurin 17, pinned by digest (`Dockerfile`). H2 1.4.197,
  with two CVEs accepted (`.trivyignore`).
- TLC v1.7.4, pinned by SHA-256 (`scripts/ci/check-tla.sh`).
- Dependabot: weekly, within the current major of Ignite, .NET and Java (`.github/dependabot.yml`).
- Chart: Kubernetes 1.26 or later (`charts/aspnetcore-ignite-server/Chart.yaml`).

## Build, test, and deploy

`docs/development.md` describes the tests, the CI scripts and the release. As evidence:

- **Build:** `AspNetCore.Ignite.slnx`; the `RestoreJavaLibs` target downloads the Java modules (`JavaLibs.props`),
  and the sample keystores are copied only in Debug (`AspNetCore.IgniteServer.csproj`).
- **Image:** multi-stage, linux/amd64 and linux/arm64, user 1001, Docker health check on
  `/health/liveness` (`Dockerfile`).
- **Tests:** unit tests on `FakeNodeLauncher` (no Docker, no JVM); integration tests on the image, in two parallel
  collections (`IgniteServerCollection`, `IgniteClusterCollection`), which fail in CI without Docker
  (`DockerSupport.IsRequired`). [capabilities.md](capabilities.md) names the tests of each capability.
- **Tests workflow** (`.github/workflows/tests.yml`): `docs`, `tla`, `image` with Trivy, `image-arm64` with a smoke
  test, `tests` with the coverage gate and the dependency scan, `chart` in kind, and `chart-upgrade` on demand.
- **Release workflow** (`.github/workflows/release.yml`): tests again (job `tests`), validates the tag (job `version`),
  pushes the image by digest with SBOM and provenance (jobs `image` and `image-manifest`), then the package (job
  `packages`), and opens a pull request on the chart for a patch release (job `chart`). By hand, it is a dry run.
- **Ignite Upgrade workflow:** regenerates `JavaLibs.props` on Dependabot's pull requests
  (`.github/workflows/ignite-upgrade.yml`).
- **Chart:** a StatefulSet with parallel pods, rolling updates and 300 s of grace (`podManagementPolicy`,
  `updateStrategy`, `terminationGracePeriodSeconds` in `values.yaml`, `templates/stateful-set.yaml`). It sets the
  consistent id, the Kubernetes discovery and the passwords (`templates/stateful-set.yaml`), derives most settings from
  values (`aspnetcore-ignite-server.derivedEnv` in `templates/_helpers.tpl`) and refuses an `env` key that it derives
  (`templates/stateful-set.yaml`). Its defaults differ from the image's: 240 s and 270 s for the graceful stop and the
  shutdown, 2 CPU and 5Gi (`resources`, `env` in `values.yaml`). Rendering fails on settings that contradict each other,
  a rolling upgrade across Ignite minors, and `--reuse-values` from an older chart (`templates/stateful-set.yaml`,
  `aspnetcore-ignite-server.checkValues` in `templates/_helpers.tpl`).

## Security-relevant areas (authentication, authorization, secrets, network exposure)

TM-0001 (`docs/threat-models/`) analyzes the threats, and `SECURITY.md` says what operators do about them. In the code:

- **Authentication:** thin clients, JDBC and REST, on by default (`IgniteServerSettings.EnableAuthentication`,
  `IgniteConfigurationFactory.Create`); nodes are not authenticated.
- **Authorization:** None found beyond the single `ignite` user (`IgniteUserPasswordManager.DefaultUserName`). Inferred:
  every client has full rights on every cache.
- **Password:** the configured one is tried first, then the previous or default one (`IgniteUserPasswordManager.Apply`,
  `IgniteUserPasswordManager.GetCurrentPasswordCandidates`); one that cannot be applied stops the server
  (`ClusterActivator.ActivateAsync`), and one with an emoji, which Ignite would log, is refused
  (`IgniteServerSettings.ValidatePassword`). After a change from the default password, other users are logged as an
  error (`IgniteUserPasswordManager.ReportUsersCreatedWithTheDefaultPassword`).
- **The node's own client** does not validate the server certificate, so it connects to its own connector only, with
  cluster discovery off (`IgniteUserPasswordManager.GetThinClientEndpoint`,
  `IgniteUserPasswordManager.IsAddressOfThisMachine`, `IgniteUserPasswordManager.GetClientConfiguration`,
  `IgniteClientFactory.GetIgniteClientConfiguration`).
- **Transport:** TLS between nodes (`IgniteConfigurationFactory.Create`) and for thin clients (Spring template), both
  off by default (`IgniteServerSettings.UseSsl`, `IgniteServerSettings.UseClientSsl`). The client library validates
  certificates and their revocation by default (`IgniteClientFactory.GetIgniteClientConfiguration`).
- **Warnings at the start:** default password, authentication off, no TLS for nodes or for client passwords, REST, peer
  loading (`IgniteServerHostedService.LogSecurityWarnings`).
- **Certificate rotation:** `SslFileRestarter.GetSslFiles`, `SslFileRestarter.OnFilesChanged`,
  `SslFileRestarter.DelayRestart`, `FileChangeWatcher`; a store that does not open keeps the node running
  (`SslStore.Opens`).
- **Secrets on the node:** no environment variables in node attributes (`config/spring-config.xml`); no SQL history; a
  private rendered Spring file (`SpringConfigRenderer.DefaultOutputDirectory`, `SpringConfigRenderer.RenderToFile`);
  `control.sh` keeps passwords off the command line (`control.sh`). A heap dump can hold passwords
  (`IgniteConfigurationFactory.CreateDefault`), and up to Ignite 2.18, `SYS.CONFIGURATION` shows those of the stores
  (ADR-0019).
- **Injection:** inserted values are XML-escaped (`SpringConfigRenderer.Render`), and `#{` is refused
  (`IgniteServerSettings.ValidateSpringConfig`). `SPRING_EXTRA_*`, `-ConfigFile`, `EXTRA_JVM_OPTS` and `EXTRA_CLASSPATH`
  are used as they are. Inferred: they are trusted input that can run code in the node.
- **Network exposure:** port 9464 serves plain HTTP without credentials on all interfaces (`BuildWithManagement` in
  `Program.cs`); REST is off (`IgniteServerSettings.ToSpringConfigXmlPlaceholders`). The chart's NetworkPolicy, on by
  default, admits the cluster ports from the release's pods only (`networkPolicy` in `values.yaml`,
  `templates/network-policy.yaml`); its Role reads `endpoints` (`templates/role.yaml`), and its pods are hardened
  (`podSecurityContext`, `containerSecurityContext` in `values.yaml`).
- **Secrets in the repository:** public sample stores and a client certificate in `src/AspNetCore.IgniteServer/config`,
  not in Release builds or the image (`AspNetCore.IgniteServer.csproj`, Securing Your Deployment in `SECURITY.md`); the
  Debug profile names their password and the default one (`Properties/launchSettings.json`).
- **CI:** `NUGET_API_KEY`, `HELM_CHARTS_TOKEN`, `DEPENDABOT_PUSH_TOKEN` and `GITHUB_TOKEN` reach only the steps that
  push (jobs `packages`, `image` and `chart` in `.github/workflows/release.yml`); the upgrade job runs only for
  Dependabot's pull requests (job `java-libs` in `.github/workflows/ignite-upgrade.yml`). Inputs are pinned (ADR-0025).

## Risks and debt observed

The numbers are stable, as the ADRs cite them; a missing one is resolved and has no text left.

- **Risk 1: Version skew**: the 2.19.0 release runs Ignite 2.18.0 (`Directory.Packages.props`); the release is on
  hold until Ignite 2.19.0 exists (maintainer).
- **Risk 2: The chart defaults to an unpublished image**: `appVersion: "2.19.0"`, chart `2.19.4` (`Chart.yaml`),
  image tag defaulting to `appVersion` (`image` in `values.yaml`); until it is published, the image is built from this
  repository.
- **Risk 3: Moving to Ignite 2.19 is a full-cluster stop**: 2.19 nodes cannot join 2.18 ones
  (Moving to Apache Ignite 2.19.0 in `docs/upgrading.md`); the chart refuses a rolling upgrade across minors
  (`templates/stateful-set.yaml`).
- **Risk 4: Calcite becomes the default SQL engine in Ignite 2.19**, with SQL that it refuses or answers differently
  (Moving to Apache Ignite 2.19.0 in `docs/upgrading.md`); H2 can be kept as the default. The password change passed the
  integration tests on Calcite (2.19.0-rc2, 2026-12-28).
- **Risk 5: Ignite.NET workaround**: `GetBaselineTopology` throws a Java NPE on a never-activated persistent node; the
  code catches it by message text (`ClusterActivator.GetBaselineTopology`) and says to recheck on an Ignite upgrade.
- **Risk 6: Jetty 11 out of community support** up to Ignite 2.18; REST is off for that reason too. Ignite 2.19 moves to
  Jetty 12.1 (`docs/upgrading.md`).
- **Risk 7: H2 1.4.197 CVEs** accepted with an expiry of 2027-05-01 (`.trivyignore`).
- **Risk 8: Deprecated Kubernetes Endpoints API** used by the IP finder (Endpoints API in `docs/kubernetes.md`).
- **Risk 9: Java 17 pinned** (`.github/dependabot.yml`); 24 `--add-opens` (`config/jvm-add-opens.args`). Inferred:
  a JVM upgrade needs this list revalidated.
- **Risk 10: Transport without TLS by default, and an unauthenticated management port** (see Security): both recorded
  decisions (ADR-0016, ADR-0019); the charts restrict the cluster ports with a NetworkPolicy by default (ADR-0027).
- **Risk 11: resolved: a password that cannot be applied stops the server** (exit code 1; ADR-0010).
- **Risk 12: resolved: no SQL history by default**, so a new password does not stay readable there (ADR-0019).
- **Risk 13: IPv4 assumption**: `-Djava.net.preferIPv4Stack=true` (`IgniteConfigurationFactory.CreateDefault`), the
  static self-endpoint takes the alphabetically first IPv4 address and throws without one
  (`DnsUtils.GetLocalIpAddress`), and the chart's client Service is IPv4 single-stack (`templates/service.yaml`).
  `docs/configuration.md` (JVM, timeouts, thread pools and storage paths) names the option for a network with only IPv6
  (ADR-0008).
- **Risk 16: Obsolete public API** still shipped until the next major (`CacheFactory`, Client library in
  `docs/upgrading.md`).
- **Risk 17: Sync-over-async** in the client: the obsolete `GetOrCreateCacheClient` and `DestroyCache` block on the
  connection task (`IgniteManager.GetIgniteClient`), up to about 90 s by default (Options in `docs/client.md`), until
  their removal in the next major version (ADR-0020).
- **Risk 18: resolved: no more Polly**: the client library retries on its own (ADR-0020).
- **Risk 19: Metrics cost with many caches**: each snapshot (at most once per second) reads lost partitions of every
  cache, also without `METRICS_PER_CACHE` (`IgniteNodeMetrics.SnapshotMaxAge`). Measured: a scrape took 9 ms without
  caches and 18 ms with 100 (ADR-0016).
- **Risk 20: In-memory lost partitions are reset with data loss** by design (`LostPartitionsListener`,
  `LostPartitionsListener.DropDepartedBaselineNodes`, Persistence, activation and partitions in
  `docs/configuration.md`).
- **Risk 21: Cross-repository coupling**: chart branch and version pairing (`scripts/ci/resolve-chart-ref.sh`,
  `scripts/ci/check-paired-versions.sh`), Ignite version annotation (Java modules in `docs/development.md`).
- **Risk 22: Tools that only render the chart reset the replicas to `replicaCount`**, undoing HPA scale-ups (e.g.,
  Argo CD); `helm upgrade` keeps them (`templates/stateful-set.yaml`, `autoscaling` in `values.yaml`).
- **Risk 24: Test gaps** (Inferred, from the test names and the workflows): Kubernetes discovery is exercised only by
  the chart job in kind; nothing covers IPv6 or OOM behavior (a cluster on a network with only IPv6 and the exit codes 3
  and 130 were observed by hand), or arm64 beyond a smoke test.
- **Risk 25: Large configuration surface** (70 keys, 71 documented settings with `OTEL_EXPORTER_OTLP_ENDPOINT`), passed
  through by the chart; kept on purpose (ADR-0006, More Information). Inferred: each key is a public contract.
- **Risk 26: Default password open on a new cluster**, from the opening of port 10800 to the first `ALTER USER`, so also
  while it waits for its nodes (`ClusterActivator.ActivateAsync`, `ClusterActivator.WaitForServerNodes`): documented and
  reported, not prevented (Authentication in `docs/configuration.md`, ADR-0010).
- **Risk 32: Defects of Ignite 2 that the docs only work around**: store passwords in `SYS.CONFIGURATION` (up to 2.18,
  ADR-0019), nodes that no longer slow down writers after the cluster was deactivated and activated by hand (Stopping in
  `docs/configuration.md`, ADR-0013), and text with emoji that Ignite.NET garbles (Names and text in `docs/client.md`,
  ADR-0002). The last two are in Ignite's 2.19 branch too.

The defects that the repository reviews of December 2026 found and fixed are in the ADRs that own them (More
Information).

## Decisions already embedded

| Decision | Evidence | Expensive to reverse? |
|---|---|---|
| D1 (ADR-0001). Run Ignite 2 in Ignite.NET embedded mode (JVM in a .NET process), one node per process | `README.md`, `docs/architecture.md`, `INodeLauncher.Start` | Yes |
| D2 (ADR-0002). Stay on Apache Ignite 2.x (not Ignite 3); repository version tracks the Ignite version | `.github/dependabot.yml`, `SECURITY.md` (Supported Versions), `CONTRIBUTING.md` (Contribution Guidelines) | Yes |
| D3 (ADR-0003). Target .NET 10 (`net10.0`) only, for both server and library | `global.json`, `AspNetCore.Ignite.csproj`, `docs/upgrading.md` (Client library), `CONTRIBUTING.md` (Contribution Guidelines) | Medium |
| D4 (ADR-0004). Java 17 runtime, reduced with jlink, inside the ASP.NET Core image | `Dockerfile`, `.github/dependabot.yml` | Medium |
| D5 (ADR-0005). Configure the node twice: .NET `IgniteConfiguration` plus a rendered Spring XML template | `docs/architecture.md` (Configuration), `IgniteServerHostedService`, `IgniteConfigurationFactory.Create` | Yes |
| D6 (ADR-0006). Flat environment-variable settings, precedence appsettings < env < CLI, all validated before start | `Program.cs` (`RunServerAsync`), `IgniteServerSettings.Validate`, `CONTRIBUTING.md` (Contribution Guidelines) | Yes (public contract) |
| D7 (ADR-0007). Java modules fetched from Maven Central at build, pinned by SHA-256, derived from POMs by a script | `JavaLibs.props`, `scripts/update-java-libs.py` | Low |
| D8 (ADR-0008). Discovery: static by default (self-endpoint), Kubernetes API IP finder when configured | `IgniteServerSettings.UsesKubernetesDiscovery`, `IgniteConfigurationFactory.ApplyDiscovery`, `config/spring-config.xml` | Medium |
| D9 (ADR-0009). Authentication on by default, which forces native persistence | `IgniteServerSettings.EnableAuthentication`, `IgniteConfigurationFactory.ApplyStorage`, `templates/NOTES.txt` | Yes (data on disk) |
| D10 (ADR-0010). Password rotation by the node via a thin client to its own connector (`ALTER USER`), the server stopped when it fails | `IgniteUserPasswordManager`, `ClusterActivator.ActivateAsync` | Medium |
| D11 (ADR-0011). Certificate rotation by file polling and a jittered graceful node restart that waits while unsafe, exit 1 on timeout | `SslFileRestarter.OnFilesChanged`, `FileChangeWatcher` | Medium |
| D12 (ADR-0012). GRACEFUL shutdown policy, last server node deactivates the cluster, exit codes 0/1/2, `-Xrs` | `config/spring-config.xml`, `ClusterActivator.DeactivateIfLastServerNode`, `ServerExit`, `IgniteConfigurationFactory.ReduceSignalUsageJvmOption` | Medium |
| D13 (ADR-0013). Automatic activation after `ACTIVATION_MIN_SERVER_NODES`, baseline auto-adjust (300 s / 30 s) | `ClusterActivator.ActivateAsync`, `ClusterActivator.WaitForServerNodes`, `IgniteServerSettings.GetBaselineAutoAdjustTimeout` | Medium |
| D14 (ADR-0014). Automatic lost-partition reset by the oldest server node; in-memory clusters drop departed nodes (data lost) | `LostPartitionsListener.Reset`, `LostPartitionsListener.DropDepartedBaselineNodes` | Medium |
| D15 (ADR-0015). Explicit node lifecycle state machine, one lock, never held across Ignite calls, verified in TLA+ in CI | `IgniteServerRunner.AllowedTransitions`, `docs/tlaplus/ServerLifecycle/ServerLifecycle.tla`, `CONTRIBUTING.md` (Contribution Guidelines) | Medium |
| D16 (ADR-0016). Management endpoints on Kestrel 9464: startup/readiness/liveness, Prometheus `/metrics`, optional OTLP | `Program.cs` (`BuildWithManagement`), `IgniteNodeMetrics` | Medium |
| D17 (ADR-0017). Readiness waits for catch-up: in baseline and 10 s without rebalance, capped at 600 s | `RebalanceTracker.CatchUpSettleTime`, `RebalanceTracker.ObserveCatchingUp`, `IgniteServerSettings.ReadyWhenRebalanced`, `IgniteServerSettings.RebalanceReadinessMaxWaitInSeconds` | Low |
| D18 (ADR-0018). Serilog, console only, JSON lines in the image; Ignite logs routed through Serilog at Info and above | `Dockerfile`, `serilog.config.json`, `SerilogIgniteLogger.IsEnabled` | Low |
| D19 (ADR-0019). Security-sensitive features off by default: TLS (node and client), REST, peer loading | `docs/upgrading.md` (Security and defaults), `IgniteServerSettings.PeerClassLoadingEnabled`, `IgniteServerSettings.PeerAssemblyLoading`, `IgniteServerSettings.ToSpringConfigXmlPlaceholders` | Medium |
| D20 (ADR-0020). Client library: lazy shared connection, three retry levels (connect, operation, thin-client read) | `IgniteManager.GetOrStartConnecting`, `IgniteManager.ConnectAsync`, `IgniteManager.RetryAsync`, `IgniteClientFactory.GetIgniteClientConfiguration` | Medium (public API) |
| D21 (ADR-0021). Client cache defaults: partitioned, 1 backup, SQL query entity, one cache group per value type | `CacheFactory.GetOrCreateCacheClient`, `CacheFactory.GetGroupName`, `IgniteCacheOptions` | Yes (data layout) |
| D22 (ADR-0022). One version for package and image; distribution via GHCR (multi-arch) and NuGet (GitHub Packages, nuget.org) | `src/Directory.Build.props`, `.github/workflows/release.yml` (jobs `image-manifest` and `packages`) | Medium |
| D23 (ADR-0023). Helm chart in a separate repository, paired by branch and version, tested from this CI | `README.md` (Documentation), `.github/workflows/tests.yml` (job `chart`), `scripts/ci/check-paired-versions.sh` | Medium |
| D24 (ADR-0024). Kubernetes shape: StatefulSet, Parallel pods, separate storage and WAL PVCs, PDB maxUnavailable 1, 300 s grace | `values.yaml` (`podManagementPolicy`, `terminationGracePeriodSeconds`, `persistence`, `podDisruptionBudget`) | Medium |
| D25 (ADR-0024). Chart autoscaling is scale-up only, on CPU (removing nodes can lose data) | `templates/horizontal-pod-autoscaler.yaml`, `values.yaml` (`autoscaling`) | Low |
| D26 (ADR-0025). Supply-chain pinning: images by digest, actions by SHA, central package versions, warnings as errors | `Dockerfile`, `.github/dependabot.yml`, `Directory.Packages.props`, `Directory.Build.props` | Low |
| D27 (ADR-0026). Non-root container (uid 1001, group 0) with a writable `/app/work`; chart adds a read-only root file system | `Dockerfile`, `values.yaml` (`podSecurityContext`, `containerSecurityContext`) | Low |

The ADR format itself is recorded in `docs/adrs/0000-use-markdown-architectural-decision-records.md` (Accepted). The
decisions made since the first map (`Proposed`, implemented) are recorded with the decision they change, in ADR-0010,
ADR-0016, ADR-0019 and ADR-0020, and on their own in ADR-0027.

## Open questions

1. Do ADR-0001 to ADR-0026 record D1–D27 as they are (review before setting them `Accepted`)?
2. Should the chart keep `appVersion: "2.19.0"` while that image is unpublished (Risk 2)? Is the local chart clone
   current?
3. For the move to Ignite 2.19: is the full-cluster-stop upgrade path accepted (Risk 3)?
4. Is "authentication forces persistence" (D9) intended product behavior to state explicitly to users of the image?
5. Is the 70-key environment contract, and its pass-through in the chart, governed as a public configuration schema
   (Tier 1 per `.agents/AGENTS.md` → Tier classification rules)?
6. Is IPv4 by default (Risk 13) a stated constraint?
7. Keep the 78% line coverage gate, or raise it (`product-intent.md`, section 10)?
8. No user stories or SDPs exist (`docs/user-stories/` and `docs/sdps/` hold only templates and READMEs). The threat
   model TM-0001 (`docs/threat-models/`) is a draft: is it accepted?
