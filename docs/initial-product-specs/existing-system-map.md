# Existing system map: AspNetCore.Ignite

- **Commit:** `main` at the 2.19.0 squash-merge (the code of 836cff5247710384abf2fb1c1d6dd7d0b7631878, plus the fixes of
  the repository reviews up to 2026-12-30); first mapped at 70533d57d3570ec087e3fe0d54ab643376c0c423
- **Helm chart read at:** `dradoaica/helm-charts` local clone, its 2.19.0 branch (to be merged into `main`), commit
  68bb7d6252527c6a88d60a053a569d18c027ad56 (not fetched: the remote may be newer). Chart paths below are relative to
  that repository and start with `charts/aspnetcore-ignite-server/` unless they start with `templates/`, `values.yaml`
  or `README.md` (then the same folder is meant).
- **Date:** 2026-11-30, last refreshed 2026-12-30
- **Companion files:** [public-contracts.md](public-contracts.md) (every setting, endpoint, metric and API member),
  [capabilities.md](capabilities.md) (features as built), [product-intent.md](product-intent.md) (intent, for the
  maintainer), and the `Proposed` ADR-0001 to ADR-0027 in `docs/adrs/`
- **Persona:** systems-architect (`.agents/agents/systems-architect.md`)
- **Read:** every tracked file of `src/`, `docs/`, `scripts/`, `.github/`, the root build and container files, the
  vendor adapter files, and every file of the chart. Not read, or only in part: `.agents/` and `README(cogov-a-sdlc).md`
  (the agent governance framework, not the product), `CODE_OF_CONDUCT.md`, `LICENSE.md` and `.gitignore` (standard
  texts), the setup lines of the tests, and the generated values table of the chart's `README.md`.

This map says what exists, not what should be built. It is input data and authorizes no work
(`docs/initial-product-specs/README.md`).

## Purpose

- A .NET host that runs one Apache Ignite 2 server node per process in Ignite.NET embedded mode (a JVM in the
  process), with authentication on by default and TLS available but off (`README.md:3-10`,
  `docs/architecture.md:5-7`). Shipped as the `aspnetcore.ignite-server` container image (`README.md:42-46`) and run
  in Kubernetes by the `aspnetcore-ignite-server` Helm chart (`charts/aspnetcore-ignite-server/Chart.yaml:1-6`).
- A thin-client library, `AspNetCore.Ignite`, for ASP.NET Core applications: dependency injection, options, logging,
  health checks and resilient connections (`src/AspNetCore.Ignite/AspNetCore.Ignite.csproj:6`, `docs/client.md:1-35`).
- Version 2.19.0 targets Apache Ignite 2.19.0 but runs Ignite 2.18.0 until 2.19.0 is released
  (`Directory.Packages.props:4-7`). The project version follows the Ignite version (`CONTRIBUTING.md:83-89`).
- Origin: extracted from the Tarzan project (`README.md:1`). License MIT (`LICENSE.md:1-3`).

## Components and boundaries

Paths in this section are under `src/AspNetCore.IgniteServer/` unless stated.

| Component | Path | Boundary / responsibility |
|---|---|---|
| Server host | `src/AspNetCore.IgniteServer` | Exe, `net10.0`, not packable (`AspNetCore.IgniteServer.csproj:4-7`); references the client library (`:54`) |
| `Program` | `Program.cs:20-195` | SIGTERM handling, config build, validation (exit 1), host with or without Kestrel, DI registrations (`:183-195`) |
| `ServerCommandLine` | `ServerCommandLine.cs:15-107` | System.CommandLine options mapped to settings keys; the host, not the parser, handles SIGTERM (`:91-98`) |
| `IgniteServerSettings` (partial ×5) | `IgniteServerSettings*.cs` | Binding (`IgniteServerSettings.cs:144-206`) and validation (`:209-221`) of 70 `ConfigurationKeyName` keys |
| `IgniteServerHostedService` | `IgniteServerHostedService.cs:26-244` | Owns the node for the host lifetime; renders Spring XML (`:53-57`); stop and exit code (`:80-111`); security warnings (`:170-237`) |
| `IgniteServerRunner` | `IgniteServerRunner.cs:35-661` | Phase state machine (`:53-62`, `:592-600`); `Run`/`Restart`/`Stop`/`Dispose`; one lock `gate`, never held while Ignite is called (`:23-33`) |
| `NodeRun` | `NodeRun.cs:17-139` | One start of the node: start/stopping/stopped signals; the node is stopped once (`:13-14`, `:117-135`) |
| `INodeLauncher` | `INodeLauncher.cs:6-21` | Seam over `Ignition.Start/Stop`, faked in unit tests (`tests/AspNetCore.Ignite.UnitTests/FakeNodeLauncher.cs:11-17`) |
| `ClusterActivator` | `ClusterActivator.cs:32-238` | Activation, baseline auto-adjust, deactivation by the last server node, under its own `stateLock` (`:18-22`, `:43-45`) |
| `IgniteUserPasswordManager` | `IgniteUserPasswordManager.cs:20-315` | Applies `IGNITE_USER_PASSWORD` via a thin client to its own connector (`:50-92`) |
| `SslFileRestarter`, `FileChangeWatcher` | `SslFileRestarter.cs:25-268`, `Utils/FileChangeWatcher.cs` | Polls the SSL files (of a `-ConfigFile` too), debounce 10 s + jitter, waits while unsafe (`SslFileRestarter.cs:225-251`), graceful restart or exit 1 (`:147-223`) |
| `SpringConfigRenderer` | `Utils/SpringConfigRenderer.cs:11-128` | Renders `{{NAME}}` tokens (escaped) and XML fragments (verbatim; none is dropped, `:36-49`) into a private temp file |
| `IgniteConfigurationFactory` | `IgniteConfigurationFactory.cs:22-528` | The .NET `IgniteConfiguration`: defaults, `-ConfigFile`, JVM, timeouts, storage, discovery, auth, node SSL |
| Listeners | `Listeners/*.cs` | `RebalanceTracker` (readiness catch-up), `LostPartitionsListener` (reset), `DiscoveryEventListener` (logging) |
| Management | `Management/*.cs`, `Program.cs:120-181` | Health checks and `System.Diagnostics.Metrics` instruments exported to Prometheus and optionally OTLP |
| Logging bridge | `Utils/SerilogIgniteLogger.cs:13-57` | Ignite (Java and .NET) logs to Serilog, verbatim; Debug and Trace not forwarded (`:44-46`) |
| `IgniteNodeState`, `ServerExit` | `IgniteNodeState.cs:7-30`, `ServerExit.cs:9-29` | What health/metrics read; first-cause-wins exit code |
| Control utility wrapper | `control.sh:1-63` | Runs Ignite's `CommandHandler` in its own JVM with the node's credentials from an argument file |
| Client library | `src/AspNetCore.Ignite` | NuGet package `AspNetCore.Ignite`, `net10.0` (`AspNetCore.Ignite.csproj:4-5`) |
| JVM / Ignite node | in-process | Ignite jars from the `Apache.Ignite` package plus Maven modules in `/app/libs` (`JavaLibs.props:3-9`) |
| Helm chart (other repository) | `charts/aspnetcore-ignite-server/templates/` | StatefulSet, two Services, Role, Secrets, ConfigMap, optional NetworkPolicy, PDB, HPA, Ingress, `helm test` pod |

The lifecycle, its locks and its TLA+ model are described in `docs/architecture.md` (Node lifecycle) and
`docs/tlaplus/README.md`; `tests/AspNetCore.Ignite.UnitTests/DocumentationTests.cs:29-46` compares the transitions of
the model with those of the code.

The server references the library (`AspNetCore.IgniteServer.csproj:54`), sees its internals
(`AspNetCore.Ignite.csproj:44`), and reuses its `IgniteClientFactory`, `CacheFactory` and `IgniteLoggerAdapter.Format`
(`IgniteUserPasswordManager.cs:226-231`, `:292-314`, `Utils/SerilogIgniteLogger.cs:30`).

## Interfaces (APIs, events, CLIs, files)

[public-contracts.md](public-contracts.md) lists what users see: settings, command line, exit codes, ports, endpoints,
metrics, `control.sh` and the library's public API. Inside the server:

- **Settings:** defaults live in the code (`appsettings.json` is `{}`). An empty setting keeps its default, a list comes
  from one source (`IgniteServerSettings.cs:144-206`), and validation collects every error before exit 1 (`:209-300`,
  `IgniteServerSettings.Jvm.cs:66-99`, `IgniteServerSettings.Ssl.cs:55-84`,
  `IgniteServerSettings.Management.cs:46-64`).
- **`-ConfigFile`:** only the root properties it names are applied, nested ones as a whole; a `springConfigUrl` is
  skipped with a warning (`IgniteConfigurationFactory.cs:178-227`). The settings follow, and the node's own address
  replaces the file's `ipFinder` (`:482-497`).
- **Spring XML:** the template `config/spring-config.xml` (`IgniteServerHostedService.cs:53-57`), with the thin client
  connector (`IgniteServerSettings.cs:22-44`, `:328-330`) and the `SPRING_EXTRA_*` files inserted (`:73-88`,
  `:325-338`); the result must be well-formed (`IgniteServerHostedService.cs:152-164`).
- **JVM options:** `config/jvm-add-opens.args`, read by the server and `control.sh`
  (`IgniteConfigurationFactory.cs:341-344`, `control.sh:58-60`), then `EXTRA_JVM_OPTS`
  (`IgniteConfigurationFactory.cs:275-335`).
- **Ignite events:** only those in `RequiredEventTypes`, plus a `-ConfigFile`'s (`IgniteConfigurationFactory.cs:32-49`,
  `:79-81`). `RebalanceTracker` listens from before the join (`IgniteServerRunner.cs:100-120`),
  `LostPartitionsListener` and `DiscoveryEventListener` from after the activation (`:420-437`). No message bus.
- **Metrics:** one node snapshot per second at most, a failed one cached too (`IgniteNodeMetrics.cs:222-252`).

## Data stores and schemas

- **Ignite native persistence** (data, indexes, WAL) under `/app/work` (`IgniteConfigurationFactory.cs:157`,
  `Dockerfile:47-49`), unless `STORAGE_PATH`, `WAL_PATH` or `WAL_ARCHIVE_PATH` move it
  (`IgniteConfigurationFactory.cs:420-427`). WAL segments of 256 MiB (`IgniteConfigurationFactory.cs:30`), not
  memory-mapped (`:142`).
- **On by default**, because authentication needs it, and only ever turned on (`IgniteConfigurationFactory.cs:406-411`).
  The cluster counts as persistent when any data region is (`:432-439`). Persistent regions keep `Random2Lru`, the
  layout of data stored up to 2.18 (`:413-418`).
- **Memory:** a region "default" of `DEFAULT_OFF_HEAP_MEMORY` (`IgniteConfigurationFactory.cs:400-405`, `:512-522`) and
  a fixed heap (`:248-251`); sizing in `docs/configuration.md:373-392`.
- **Caches of the client library:** partitioned, one backup, a `QueryEntity`, one cache group per value type
  (`CacheFactory.cs:103-118`, `:154-211`). Inferred: an existing cache cannot change its group or backups, so these
  defaults are durable. Names and their limits: `docs/client.md:81-96`.
- **SQL schemas** from `SQL_SCHEMAS` (`IgniteConfigurationFactory.cs:102-105`); no application schema or migration.
- **Users:** the built-in `ignite` user only, changed with `ALTER USER` through a temporary cache of the node
  (`IgniteUserPasswordManager.cs:22-40`, `:104-116`, `:279-290`).
- **Kubernetes volumes** (chart): PVC `storage` 8Gi at `/app/work` and PVC `wal` 8Gi at `/wal`, kept by default
  (`values.yaml:204-249`, `templates/stateful-set.yaml:208-221`, `:262-308`); an `emptyDir` without persistence
  (`:234-237`), which the chart warns about with authentication (`templates/NOTES.txt:21-24`).
- **Upgrade of stored data:** the on-demand `chart-upgrade` job reads data written by the 2.18.0 image
  (`.github/workflows/tests.yml:294-406`).

## Dependencies and runtimes

- .NET 10 (`global.json:2-6`), nullable, warnings as errors in CI (`Directory.Build.props:4-9`); package versions in
  `Directory.Packages.props:2-40`.
- Java modules from Maven Central, pinned by SHA-256 (`src/AspNetCore.IgniteServer/JavaLibs.props:15-31`, verified at
  `:52-61`) and derived from the modules' POMs by `scripts/update-java-libs.py:2-14`. Jackson is newer than Ignite's,
  for its CVEs.
- Java 17 with 24 `--add-opens`; G1, a pre-touched heap, exit and heap dump on out-of-memory, IPv4, and `-Xrs`, as the
  .NET host handles SIGTERM (`IgniteConfigurationFactory.cs:24-28`, `:137-152`, `:257-265`).
- Image: ASP.NET Core 10 (Noble) with a jlink'd Temurin 17, pinned by digest (`Dockerfile:6`, `:23-37`). H2 1.4.197,
  with two CVEs accepted (`.trivyignore:3-7`).
- TLC v1.7.4, pinned by SHA-256 (`scripts/ci/check-tla.sh:10-18`).
- Dependabot: weekly, within the current major of Ignite, .NET and Java (`.github/dependabot.yml:7-47`).
- Chart: Kubernetes 1.26 or later (`charts/aspnetcore-ignite-server/Chart.yaml:25`).

## Build, test, and deploy

`docs/development.md` describes the tests, the CI scripts and the release. As evidence:

- **Build:** `AspNetCore.Ignite.slnx`; the `RestoreJavaLibs` target downloads the Java modules (`JavaLibs.props:34-68`),
  and the sample keystores are copied only in Debug (`AspNetCore.IgniteServer.csproj:42-51`).
- **Image:** multi-stage, linux/amd64 and linux/arm64 (`Dockerfile:1-4`), user 1001 (`:52`), Docker health check on
  `/health/liveness` (`:56-57`).
- **Tests:** unit tests on `FakeNodeLauncher` (no Docker, no JVM); integration tests on the image, in two parallel
  collections (`IgniteServerFixture.cs:183-193`), which fail in CI without Docker (`:30-58`).
  [capabilities.md](capabilities.md) names the tests of each capability.
- **Tests workflow** (`.github/workflows/tests.yml`): `docs` (`:46-58`), `tla` (`:60-68`), `image` with Trivy
  (`:70-123`), `image-arm64` with a smoke test (`:125-162`), `tests` with the coverage gate and the dependency scan
  (`:164-231`), `chart` in kind (`:233-292`), and `chart-upgrade` on demand (`:294-406`).
- **Release workflow** (`.github/workflows/release.yml`): tests again (`:29-30`), validates the tag (`:42-52`), pushes
  the image by digest with SBOM and provenance (`:143-260`), then the package (`:86-141`), and opens a pull request on
  the chart for a patch release (`:262-345`). By hand, it is a dry run (`:3-13`).
- **Ignite Upgrade workflow:** regenerates `JavaLibs.props` on Dependabot's pull requests
  (`.github/workflows/ignite-upgrade.yml:1-40`).
- **Chart:** a StatefulSet with parallel pods, rolling updates and 300 s of grace (`values.yaml:69-84`,
  `templates/stateful-set.yaml:38-65`). It sets the consistent id, the Kubernetes discovery and the passwords
  (`:114-136`), derives most settings from values (`templates/_helpers.tpl:162-256`) and refuses an `env` key that it
  derives (`templates/stateful-set.yaml:142-146`). Its defaults differ from the image's: 240 s and 270 s for the
  graceful stop and the shutdown, 2 CPU and 5Gi (`values.yaml:126-132`, `:554-557`). Rendering fails on settings that
  contradict each other, a rolling upgrade across Ignite minors, and `--reuse-values` from an older chart
  (`templates/stateful-set.yaml:1-32`, `templates/_helpers.tpl:42-49`).

## Security-relevant areas (authentication, authorization, secrets, network exposure)

TM-0001 (`docs/threat-models/`) analyzes the threats, and `SECURITY.md` says what operators do about them. In the code:

- **Authentication:** thin clients, JDBC and REST, on by default (`IgniteServerSettings.cs:112-113`,
  `IgniteConfigurationFactory.cs:112-115`); nodes are not authenticated.
- **Authorization:** None found beyond the single `ignite` user (`IgniteUserPasswordManager.cs:22`). Inferred: every
  client has full rights on every cache.
- **Password:** the configured one is tried first, then the previous or default one
  (`IgniteUserPasswordManager.cs:44-102`); one that cannot be applied stops the server (`ClusterActivator.cs:96-102`),
  and one with an emoji, which Ignite would log, is refused (`IgniteServerSettings.cs:270-283`). After a change from the
  default password, other users are logged as an error (`IgniteUserPasswordManager.cs:249-277`).
- **The node's own client** does not validate the server certificate, so it connects to its own connector only, with
  cluster discovery off (`IgniteUserPasswordManager.cs:118-183`, `:295-314`, `IgniteClientFactory.cs:70-73`).
- **Transport:** TLS between nodes (`IgniteConfigurationFactory.cs:117-131`) and for thin clients (Spring template),
  both off by default (`IgniteServerSettings.Ssl.cs:9-26`, `:40-41`). The client library validates certificates and
  their revocation by default (`IgniteClientFactory.cs:86-97`).
- **Warnings at the start:** default password, authentication off, no TLS for nodes or for client passwords, REST, peer
  loading (`IgniteServerHostedService.cs:170-237`).
- **Certificate rotation:** `SslFileRestarter.cs:116-251`, `Utils/FileChangeWatcher.cs:46-77`; a store that does not
  open keeps the node running (`Utils/SslStore.cs:18-46`).
- **Secrets on the node:** no environment variables in node attributes (`config/spring-config.xml:27-31`); no SQL
  history; a private rendered Spring file (`Utils/SpringConfigRenderer.cs:13-15`, `:61-108`); `control.sh` keeps
  passwords off the command line (`control.sh:13-29`, `:61-63`). A heap dump can hold passwords
  (`IgniteConfigurationFactory.cs:147-150`), and up to Ignite 2.18, `SYS.CONFIGURATION` shows those of the stores
  (ADR-0019).
- **Injection:** inserted values are XML-escaped (`Utils/SpringConfigRenderer.cs:33`), and `#{` is refused
  (`IgniteServerSettings.cs:285-300`). `SPRING_EXTRA_*`, `-ConfigFile`, `EXTRA_JVM_OPTS` and `EXTRA_CLASSPATH` are used
  as they are. Inferred: they are trusted input that can run code in the node.
- **Network exposure:** port 9464 serves plain HTTP without credentials on all interfaces (`Program.cs:130`); REST is
  off (`IgniteServerSettings.cs:331-333`). The chart's NetworkPolicy, on by default, admits the cluster ports from the
  release's pods only (`values.yaml:268-307`, `templates/network-policy.yaml`); its Role reads `endpoints`
  (`templates/role.yaml:12-21`), and its pods are hardened (`values.yaml:86-110`).
- **Secrets in the repository:** public sample stores and a client certificate in `src/AspNetCore.IgniteServer/config`,
  not in Release builds or the image (`AspNetCore.IgniteServer.csproj:42-51`, `SECURITY.md:69-71`); the Debug profile
  names their password and the default one (`Properties/launchSettings.json:8-20`).
- **CI:** `NUGET_API_KEY`, `HELM_CHARTS_TOKEN`, `DEPENDABOT_PUSH_TOKEN` and `GITHUB_TOKEN` reach only the steps that
  push (`.github/workflows/release.yml:93-107`, `:153-155`, `:271`); the upgrade job runs only for Dependabot's pull
  requests (`.github/workflows/ignite-upgrade.yml:22-23`). Inputs are pinned (ADR-0025).

## Risks and debt observed

The numbers are stable, as the ADRs cite them; a missing one is resolved and has no text left.

- **Risk 1: Version skew**: the 2.19.0 release runs Ignite 2.18.0 (`Directory.Packages.props:4-7`); the release is on
  hold until Ignite 2.19.0 exists (maintainer).
- **Risk 2: The chart defaults to an unpublished image**: `appVersion: "2.19.0"`, chart `2.19.4` (`Chart.yaml:2-6`),
  image tag defaulting to `appVersion` (`values.yaml:46-47`); until it is published, the image is built from this
  repository.
- **Risk 3: Moving to Ignite 2.19 is a full-cluster stop**: 2.19 nodes cannot join 2.18 ones
  (`docs/upgrading.md:153-157`); the chart refuses a rolling upgrade across minors
  (`templates/stateful-set.yaml:13-32`).
- **Risk 4: Calcite becomes the default SQL engine in Ignite 2.19**, with SQL that it refuses or answers differently
  (`docs/upgrading.md:158-173`); H2 can be kept as the default. The password change passed the integration tests on
  Calcite (2.19.0-rc2, 2026-12-28).
- **Risk 5: Ignite.NET workaround**: `GetBaselineTopology` throws a Java NPE on a never-activated persistent node; the
  code catches it by message text (`ClusterActivator.cs:178-201`) and says to recheck on an Ignite upgrade.
- **Risk 6: Jetty 11 out of community support** up to Ignite 2.18; REST is off for that reason too. Ignite 2.19 moves to
  Jetty 12.1 (`docs/upgrading.md`).
- **Risk 7: H2 1.4.197 CVEs** accepted with an expiry of 2027-05-01 (`.trivyignore:3-7`).
- **Risk 8: Deprecated Kubernetes Endpoints API** used by the IP finder (`docs/kubernetes.md:179-183`).
- **Risk 9: Java 17 pinned** (`.github/dependabot.yml:45-47`); 24 `--add-opens` (`config/jvm-add-opens.args`). Inferred:
  a JVM upgrade needs this list revalidated.
- **Risk 10: Transport without TLS by default, and an unauthenticated management port** (see Security): both recorded
  decisions (ADR-0016, ADR-0019); the charts restrict the cluster ports with a NetworkPolicy by default (ADR-0027).
- **Risk 11: resolved: a password that cannot be applied stops the server** (exit code 1; ADR-0010).
- **Risk 12: resolved: no SQL history by default**, so a new password does not stay readable there (ADR-0019).
- **Risk 13: IPv4 assumption**: `-Djava.net.preferIPv4Stack=true` (`IgniteConfigurationFactory.cs:142`), the static
  self-endpoint takes the alphabetically first IPv4 address and throws without one (`Utils/DnsUtils.cs:11-23`), and the
  chart's client Service is IPv4 single-stack (`templates/service.yaml:14-16`). `docs/configuration.md:196-198` names
  the option for a network with only IPv6 (ADR-0008).
- **Risk 16: Obsolete public API** still shipped until the next major (`CacheFactory.cs:24-85`,
  `docs/upgrading.md:76-79`).
- **Risk 17: Sync-over-async** in the client: the obsolete `GetOrCreateCacheClient` and `DestroyCache` block on the
  connection task (`IgniteManager.cs:187`), up to about 90 s by default (`docs/client.md:65-67`), until their removal in
  the next major version (ADR-0020).
- **Risk 18: resolved: no more Polly**: the client library retries on its own (ADR-0020).
- **Risk 19: Metrics cost with many caches**: each snapshot (at most once per second) reads lost partitions of every
  cache, also without `METRICS_PER_CACHE` (`IgniteNodeMetrics.cs:24`, `:264-283`). Measured: a scrape took 9 ms without
  caches and 18 ms with 100 (ADR-0016).
- **Risk 20: In-memory lost partitions are reset with data loss** by design
  (`Listeners/LostPartitionsListener.cs:26-31`, `:285-310`, `docs/configuration.md:109-113`).
- **Risk 21: Cross-repository coupling**: chart branch and version pairing (`scripts/ci/resolve-chart-ref.sh:1-29`,
  `scripts/ci/check-paired-versions.sh:1-25`), Ignite version annotation (`docs/development.md:15-17`).
- **Risk 22: Tools that only render the chart reset the replicas to `replicaCount`**, undoing HPA scale-ups (e.g.,
  Argo CD); `helm upgrade` keeps them (`templates/stateful-set.yaml:33-37`, `values.yaml:320-321`).
- **Risk 24: Test gaps** (Inferred, from the test names and the workflows): Kubernetes discovery is exercised only by
  the chart job in kind; nothing covers IPv6 or OOM behavior (a cluster on a network with only IPv6 and the exit codes 3
  and 130 were observed by hand), or arm64 beyond a smoke test.
- **Risk 25: Large configuration surface** (70 keys, 71 documented settings with `OTEL_EXPORTER_OTLP_ENDPOINT`), passed
  through by the chart; kept on purpose (ADR-0006, More Information). Inferred: each key is a public contract.
- **Risk 26: Default password open on a new cluster**, from the opening of port 10800 to the first `ALTER USER`, so also
  while it waits for its nodes (`ClusterActivator.cs:83-102`, `:203-237`): documented and reported, not prevented (`docs/configuration.md:297-303`, ADR-0010).
- **Risk 32: Defects of Ignite 2 that the docs only work around**: store passwords in `SYS.CONFIGURATION` (up to 2.18,
  ADR-0019), nodes that no longer slow down writers after the cluster was deactivated and activated by hand
  (`docs/configuration.md:53-55`, ADR-0013), and text with emoji that Ignite.NET garbles (`docs/client.md:93-96`,
  ADR-0002). The last two are in Ignite's 2.19 branch too.

The defects that the repository reviews of December 2026 found and fixed are in the ADRs that own them (More
Information).

## Decisions already embedded

| Decision | Evidence | Expensive to reverse? |
|---|---|---|
| D1 (ADR-0001). Run Ignite 2 in Ignite.NET embedded mode (JVM in a .NET process), one node per process | `README.md:3-4`, `docs/architecture.md:5-7`, `INodeLauncher.cs:14-20` | Yes |
| D2 (ADR-0002). Stay on Apache Ignite 2.x (not Ignite 3); repository version tracks the Ignite version | `.github/dependabot.yml:8-11`, `SECURITY.md:5-6`, `CONTRIBUTING.md:83-89` | Yes |
| D3 (ADR-0003). Target .NET 10 (`net10.0`) only, for both server and library | `global.json:3`, `AspNetCore.Ignite.csproj:4`, `docs/upgrading.md:72-73`, `CONTRIBUTING.md:95-96` | Medium |
| D4 (ADR-0004). Java 17 runtime, reduced with jlink, inside the ASP.NET Core image | `Dockerfile:21-37`, `.github/dependabot.yml:45-47` | Medium |
| D5 (ADR-0005). Configure the node twice: .NET `IgniteConfiguration` plus a rendered Spring XML template | `docs/architecture.md:101-107`, `IgniteServerHostedService.cs:53-57`, `IgniteConfigurationFactory.cs:84-87` | Yes |
| D6 (ADR-0006). Flat environment-variable settings, precedence appsettings < env < CLI, all validated before start | `Program.cs:43-74`, `IgniteServerSettings.cs:209-221`, `CONTRIBUTING.md:102-104` | Yes (public contract) |
| D7 (ADR-0007). Java modules fetched from Maven Central at build, pinned by SHA-256, derived from POMs by a script | `JavaLibs.props:3-61`, `scripts/update-java-libs.py:2-14` | Low |
| D8 (ADR-0008). Discovery: static by default (self-endpoint), Kubernetes API IP finder when configured | `IgniteServerSettings.cs:137-142`, `IgniteConfigurationFactory.cs:441-514`, `config/spring-config.xml:35-48` | Medium |
| D9 (ADR-0009). Authentication on by default, which forces native persistence | `IgniteServerSettings.cs:112-113`, `IgniteConfigurationFactory.cs:406-411`, `templates/NOTES.txt:21-24` | Yes (data on disk) |
| D10 (ADR-0010). Password rotation by the node via a thin client to its own connector (`ALTER USER`), the server stopped when it fails | `IgniteUserPasswordManager.cs:44-116`, `ClusterActivator.cs:96-102` | Medium |
| D11 (ADR-0011). Certificate rotation by file polling and a jittered graceful node restart that waits while unsafe, exit 1 on timeout | `SslFileRestarter.cs:147-223`, `Utils/FileChangeWatcher.cs:46-77` | Medium |
| D12 (ADR-0012). GRACEFUL shutdown policy, last server node deactivates the cluster, exit codes 0/1/2, `-Xrs` | `config/spring-config.xml:26`, `ClusterActivator.cs:107-160`, `ServerExit.cs:11-21`, `IgniteConfigurationFactory.cs:24-28` | Medium |
| D13 (ADR-0013). Automatic activation after `ACTIVATION_MIN_SERVER_NODES`, baseline auto-adjust (300 s / 30 s) | `ClusterActivator.cs:50-105`, `:203-237`, `IgniteServerSettings.cs:302-307` | Medium |
| D14 (ADR-0014). Automatic lost-partition reset by the oldest server node; in-memory clusters drop departed nodes (data lost) | `Listeners/LostPartitionsListener.cs:13-32`, `:165-283`, `:285-310` | Medium |
| D15 (ADR-0015). Explicit node lifecycle state machine, one lock, never held across Ignite calls, verified in TLA+ in CI | `IgniteServerRunner.cs:16-62`, `docs/tlaplus/ServerLifecycle/ServerLifecycle.tla:1-36`, `CONTRIBUTING.md:97-101` | Medium |
| D16 (ADR-0016). Management endpoints on Kestrel 9464: startup/readiness/liveness, Prometheus `/metrics`, optional OTLP | `Program.cs:120-181`, `Management/IgniteNodeMetrics.cs:13-22` | Medium |
| D17 (ADR-0017). Readiness waits for catch-up: in baseline and 10 s without rebalance, capped at 600 s | `Listeners/RebalanceTracker.cs:23`, `:138-165`, `IgniteServerSettings.Management.cs:12-16` | Low |
| D18 (ADR-0018). Serilog, console only, JSON lines in the image; Ignite logs routed through Serilog at Info and above | `Dockerfile:41-42`, `serilog.config.json:1-26`, `Utils/SerilogIgniteLogger.cs:44-46` | Low |
| D19 (ADR-0019). Security-sensitive features off by default: TLS (node and client), REST, peer loading | `docs/upgrading.md:10-13`, `IgniteServerSettings.cs:105-110`, `:331-333` | Medium |
| D20 (ADR-0020). Client library: lazy shared connection, three retry levels (connect, operation, thin-client read) | `IgniteManager.cs:183-242`, `:257-320`, `IgniteClientFactory.cs:62-75` | Medium (public API) |
| D21 (ADR-0021). Client cache defaults: partitioned, 1 backup, SQL query entity, one cache group per value type | `CacheFactory.cs:103-118`, `:154-194`, `Options/IgniteCacheOptions.cs:6-21` | Yes (data layout) |
| D22 (ADR-0022). One version for package and image; distribution via GHCR (multi-arch) and NuGet (GitHub Packages, nuget.org) | `src/Directory.Build.props:5-7`, `.github/workflows/release.yml:86-260` | Medium |
| D23 (ADR-0023). Helm chart in a separate repository, paired by branch and version, tested from this CI | `README.md:57-58`, `.github/workflows/tests.yml:233-292`, `scripts/ci/check-paired-versions.sh:1-25` | Medium |
| D24 (ADR-0024). Kubernetes shape: StatefulSet, Parallel pods, separate storage and WAL PVCs, PDB maxUnavailable 1, 300 s grace | `values.yaml:69-84`, `:204-249`, `:309-315` | Medium |
| D25 (ADR-0024). Chart autoscaling is scale-up only, on CPU (removing nodes can lose data) | `templates/horizontal-pod-autoscaler.yaml:1-40`, `values.yaml:317-338` | Low |
| D26 (ADR-0025). Supply-chain pinning: images by digest, actions by SHA, central package versions, warnings as errors | `Dockerfile:3-4`, `.github/dependabot.yml:53-54`, `Directory.Packages.props:2-4`, `Directory.Build.props:4-9` | Low |
| D27 (ADR-0026). Non-root container (uid 1001, group 0) with a writable `/app/work`; chart adds a read-only root file system | `Dockerfile:47-52`, `values.yaml:86-110` | Low |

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
