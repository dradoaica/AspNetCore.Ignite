# Upgrading to 2.19.0

2.19.0 changes defaults, settings and the image layout (below), so it is a minor version rather than a patch. It targets
Apache Ignite 2.19.0 and is built on Apache Ignite 2.18.0 until 2.19.0 is released (`IgniteVersion` in
`Directory.Packages.props`); the data format, the client protocol and the cluster are those of Ignite 2.18.0.

The image 2.18.0 on GHCR (also tagged `2.18`, `2` and `latest`) was republished on 2026-11-29. The image first
published under these tags did not start: its JVM options included `-server`, which the JVM embedded in the server
rejects (`Unrecognized option: -server`, `JNI_CreateJavaVM failed`).
A copy pulled before that date still fails that way; pulling the tag again gets the fixed image.

## Server

### Security and defaults

* SSL (`USE_SSL`, `USE_CLIENT_SSL`) is off by default, there are no default passwords or consistent id, and the image
  no longer contains the sample keystores: set these explicitly.
* REST (8080) and the TCP binary protocol (11211) are off (`REST_ENABLED`), peer assembly loading is off
  (`PEER_ASSEMBLY_LOADING`), and OpenCensus metrics are replaced by `/metrics` on port 9464 (`MANAGEMENT_PORT`).
* Node attributes no longer contain the environment variables and Java system properties (they showed secrets such as
  `IGNITE_USER_PASSWORD` to every node and client): code that reads them, e.g., a node filter, uses `userAttributes`.
* The settings inserted into the Spring configuration (`K8S_*` and, with `USE_CLIENT_SSL`, `SSL_*`) must not contain
  `#{`, which Spring would evaluate as an expression: the server refuses to start with one.
* A password that cannot be applied (none of `IGNITE_USER_PASSWORD`, `IGNITE_USER_PREVIOUS_PASSWORD` and the default
  one is accepted, or the change fails) stops the server with exit code `1`: the node used to log an error and become
  ready with the cluster's current, possibly default, password.
* The server keeps no SQL query history by default (`SQL_QUERY_HISTORY_SIZE=0`), so that a new password does not stay
  readable there; set it (e.g., to `1000`, Ignite's default) to read `SYS.SQL_QUERIES_HISTORY`.
* A missing `CONFIG_FILE` (`-ConfigFile`) is reported with the other invalid settings (exit code `1`).

### Settings and behavior

* A list setting (`CLUSTER_ENDPOINTS`, `SQL_SCHEMAS`) comes from one source, the one of the highest priority: `-Cluster`
  replaces the endpoints of the environment instead of overwriting them index by index.
* Kubernetes discovery (`USE_TCP_DISCOVERY_STATIC_IP_FINDER=false` without `CLUSTER_ENDPOINTS`, `SPI_PORT` or
  `CONFIG_FILE`) needs `K8S_NAMESPACE` and `K8S_SERVICE_NAME`: the server refuses to start without them (the chart sets
  both). It also refuses `SPI_PORT` with `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false` and no `CLUSTER_ENDPOINTS` (or
  `CONFIG_FILE`), which fell back to multicast discovery instead of the Kubernetes one.
* Baseline auto-adjust waits 5 minutes with persistence (it waited 30 seconds, as in-memory clusters still do), so that
  restarted nodes keep their data: set `BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS` for another delay.
* Lost partitions (`AUTO_RESET_LOST_PARTITIONS`) are reset once a node that owns them is back (persistence), or after
  the departed nodes are dropped from the baseline (in-memory); the reset used to fail while their nodes were away.
* SSL restarts are graceful and jittered; the process exits with `1` on failures and with `2` when the node did not
  stop gracefully (it always exited with `0`).
* Logs go to the console only (JSON in the image); the file sink is opt-in.
* `EXTRA_JVM_OPTS` is split as a shell would: quotes keep a value with spaces in one option and are removed (they
  were passed to the JVM as they were).

### Image

* The server image no longer contains the Ignite binary distribution (`IGNITE_HOME`): the jars are in `/app/libs`.

## Client library

* The library targets .NET 10 (`net10.0`) instead of .NET Standard 2.1: applications on earlier .NET versions keep
  using 2.18.x.
* `IIgniteManager` has new `GetClientAsync`, `GetOrCreateCacheClientAsync` and `DestroyCacheAsync` members
  (implementations outside this library must add them), and the library no longer depends on `Apache.Ignite.Linq` (add
  it for LINQ queries).
* `IIgniteManager.GetOrCreateCacheClient` and `DestroyCache`, which block the calling thread while they connect (up to
  about 90 seconds by default), are obsolete (warning `CS0618`) and will be removed in the next major version: use
  `GetOrCreateCacheClientAsync` and `DestroyCacheAsync`.
* The library no longer depends on Polly: it retries on its own, as before. Applications that used Polly only through
  it must reference it themselves.
* The client's true/false settings (`ASPNETCORE_IGNITE_USE_SSL`, `…_ENABLE_CLUSTER_DISCOVERY` and the two
  `…_SSL_*` ones) take only `true` or `false`: another value (e.g., `1` or `yes`) used to be ignored without a word, and
  now fails when the options are first read, naming the setting.
* The client validates the server certificate by default (`ASPNETCORE_IGNITE_SSL_SKIP_SERVER_CERTIFICATE_VALIDATION`
  to opt out).
* `Cache.EnablePlatformCache` is off by default, and `IIgniteManager` (a thin client, which cannot configure a platform
  cache) refuses to create a cache with it: it used to be dropped without a word. It still applies to the caches that
  `CacheFactory.GetOrCreateCache` creates through a thick client or a server node.
* The client retries only transient failures, a lost connection or a cluster that is not active (yet): other errors of
  the server (e.g., an invalid cache configuration) surface at once instead of after the retries.
* The wait between retries grows to 30 seconds at most (2, 4, 8, 16, 30, 30, ... seconds): with the default 6
  connection retries, a client gives up after about 90 seconds instead of about two minutes.
* `GroupByValueType` names the cache groups of generic value types with several type arguments without assembly
  versions: new caches of such types may join another group than the existing ones, which keep theirs.
* `CacheFactory.GetIgniteClientConfiguration`, `CacheFactory.ConnectAsClient` and `CacheFactory.DefaultEndpoint` move
  to `IgniteClientFactory`, with the same parameters; the old members still work, but are obsolete (warning `CS0618`)
  and will be removed in the next major version. `CacheFactory` keeps the methods that create caches.

## Helm chart

### Steps

The StatefulSet has to be recreated, because its pod management policy and volume claims change. The `chart-upgrade`
job of the Tests workflow (`upgrade-test` input) runs these steps with data.

1. Set `authentication.igniteUserPassword`, which is empty by default. A new password applies to the whole cluster as
   soon as the first restarted node sets it, so change the clients' password together with the rollout.
2. Stop the cluster cleanly, so that the WAL is checkpointed, and delete the StatefulSet (its pods are already gone):

   ```
   kubectl scale statefulset <fullname>-cluster --replicas=0
   kubectl delete statefulset <fullname>-cluster --cascade=orphan
   ```

3. Upgrade with `persistence.storageVolume.claimName=persistence`, so that the existing data volumes are reused, and
   `persistence.walVolume.enabled=false`, so that their WAL stays in them (a node whose data volume is mounted without
   its WAL does not recover, even after a clean stop). Use `--reset-then-reuse-values`, not `--reuse-values`, which
   keeps the old defaults and misses the new settings (the chart then fails with a message):

   ```
   helm upgrade <release> <chart> --reset-then-reuse-values \
     --set persistence.storageVolume.claimName=persistence --set persistence.walVolume.enabled=false ...
   ```

### Changed values

* The values follow the ignite chart: `persistence.storageVolume` (`/app/work`) and `persistence.walVolume` (`/wal`),
  `memory.*`, `authentication.*`, `timeouts.*`, `threadPools.*`, `dataStorage.*` and `ssl.*` (Secrets
  `<fullname>-auth` and `<fullname>-ssl`); `secrets.*` and most `env` keys are gone.
* The probes use `/health/startup`, `/health/liveness` and `/health/readiness` on the management port (9464).
* `container.ports`/`service.ports`: `thinClients` (10800) replaces `sql`, `management` is new, `rest` and `restTcp`
  (11211, was `jdbc`) exist only with `rest.enabled`, and `jmx` and 10900 are gone.
* The client Service has the thin client and management ports (and REST); the discovery and communication ports are on
  the headless Service only.
* The root file system is read-only, a PodDisruptionBudget is created for more than one replica, the termination grace
  period is 300 seconds, a node is ready only once it holds its data after starting, and the pods spread across
  Kubernetes nodes (`topologySpreadConstraints`).
* The nodes keep no SQL query history (`sqlQueryHistorySize: 0`): a node that applies a new password would keep it
  there, readable by every SQL user. Set it empty for Ignite's default.
* A NetworkPolicy is created by default (`networkPolicy.create`): the discovery and communication ports admit the
  release's pods only, as Ignite 2 does not authenticate nodes; the thin client and management ports (and REST) admit
  everyone unless `networkPolicy.ingress` narrows them. It restricts egress only with `networkPolicy.restrictEgress`: a
  release that already had `networkPolicy.create` and relies on its egress rules sets `restrictEgress: true`. Thick
  clients (client nodes) outside the release need a rule of their own for the discovery and communication ports
  ([Kubernetes](kubernetes.md)).
* The default `networkPolicy.egress` allows the Kubernetes API server on port 16443 too (MicroK8s, where the nodes did
  not find each other).
* The autoscaler (`autoscaling.create`) only scales up, on CPU only (`autoscaling.targetMemoryUtilizationPercentage` is
  refused), with `autoscaling.minReplicas` not below `replicaCount`.

## Moving to Apache Ignite 2.19.0

Once Apache Ignite 2.19.0 is released, `IgniteVersion` moves to it (with `scripts/update-java-libs.py`), and its upgrade
notes apply. From its `ignite-2.19` branch:

* Ignite 2.19 nodes cannot join a cluster of 2.18 nodes: the discovery protocol header changes (IGNITE-28601), so 2.18
  nodes drop the connections of 2.19 ones, and a 2.19 node of a Kubernetes cluster starts a second cluster beside them.
  Move as a full cluster restart: deactivate the cluster (`control.sh --set-state INACTIVE --yes`), stop every node,
  then start them on the new image. The chart refuses a rolling upgrade across Ignite minor versions (it records the
  Ignite version of its image).
* SQL runs on the Calcite engine by default (IGNITE-29117), with H2 still available (the `QUERY_ENGINE('h2')` hint, or
  `IndexingQueryEngineConfiguration` as the default engine of `SqlConfiguration`); the package has to bring the
  `ignite-calcite` module.
* `IGNITE_USER_PASSWORD` is applied with an `ALTER USER` statement (`IgniteUserPasswordManager`), which then runs on
  Calcite. On Ignite 2.18.0 with Calcite as its only engine (`apacheignite/ignite:2.18.0` with
  `OPTION_LIBS=ignite-calcite`), the statement, sent as the server sends it (a thin client's `SqlFieldsQuery` through a
  temporary cache), changes the password; checked on 2026-11-29. A failure there would stop the server with exit code
  `1` ("IGNITE_USER_PASSWORD was not applied"), as any password that cannot be applied does. The integration tests
  `DefaultUserPassword_IsChangedOnStartup` and `PasswordRotation_ReplacesThePreviousPassword` (`IgniteServerTests`) fail
  in that case.
* The REST API moves to Jetty 12.1, which removes the reason for the REST caveat of the chart's Ingress.
* `MemoryConfiguration` and the OpenCensus tracing are removed (the server uses neither), and the `namespace` and
  `serviceName` properties of the Kubernetes IP finder are deprecated (`KubernetesConnectionConfiguration` replaces
  them in the Spring templates).

