# Upgrading to 2.19.0

2.19.0 changes defaults, settings and the image layout (below), so it is a minor version rather than a patch. It targets
Apache Ignite 2.19.0 (`IgniteVersion` in `Directory.Packages.props`).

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
* A missing `CONFIG_FILE` (`-ConfigFile`) or SSL file is reported with the other invalid settings (exit code `1`), and
  so is an `IGNITE_USER_PASSWORD` with an emoji, which cannot be applied.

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
  the departed nodes are dropped from the baseline (in-memory); the reset used to fail while their nodes were away. The
  partitions that were already lost when the cluster was activated are reset too: they used to stay lost.
* SSL restarts are graceful and jittered; the process exits with `1` on failures and with `2` when the node did not
  stop gracefully (it always exited with `0`). The stores that a `-ConfigFile` names are now watched too.
* An SSL restart also waits, up to 10 minutes, while a node of the baseline is offline and other server nodes are
  online, or while the node is still catching up after its start, so that nodes renewed together do not restart on top
  of each other; the cluster's last server node does not wait.
* A node does not restart for a renewed SSL file that cannot be opened with its configured password: it logs an error and
  keeps running, where it used to stop and not start again. Restart the nodes after changing a store's password.
* A cluster counts as persistent when any data region is: with a `-ConfigFile` that keeps the default region in memory
  and makes another one persistent, the cluster now waits for `ACTIVATION_MIN_SERVER_NODES` before it is activated
  (set it to the cluster's size), its baseline waits 300 seconds, and its lost partitions are waited for instead of
  being reset at once without their data.
* A `-ConfigFile` that sets `springConfigUrl` gets a warning: the server's own Spring configuration replaces it (as it
  always did), so put those beans in `SPRING_EXTRA_BEANS_FILE` and `SPRING_EXTRA_PROPERTIES_FILE`.
* A `-ConfigFile` that sets an `ipFinder` gets a warning when the node's own address replaces it (as it always did with
  `USE_TCP_DISCOVERY_STATIC_IP_FINDER=true`, the default, and no `CLUSTER_ENDPOINTS`): set
  `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false` to use the file's.
* `USE_CLIENT_SSL` with a `-ConfigFile` that sets a `clientConnectorConfiguration` stops the server (exit code `1`):
  that connector replaced the one with SSL, and the thin client port served plaintext without a word. Remove the element
  from the file.
* An empty setting (e.g., `WAL_MODE=` or `MANAGEMENT_PORT=`) is not set, so its default applies. A value of the wrong
  type (e.g., `USE_SSL=1`) is reported with the other invalid settings.
* With `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false` and no `CLUSTER_ENDPOINTS`, a `-ConfigFile` must configure a discovery
  with an `ipFinder` (or, without a `discoverySpi`, `K8S_NAMESPACE` and `K8S_SERVICE_NAME` must be set): the server
  refuses to start otherwise, where it fell back to multicast or failed in Java.
* Logs go to the console only (JSON in the image); the file sink is opt-in.
* `EXTRA_JVM_OPTS` is split as a shell would: quotes keep a value with spaces in one option and are removed (they
  were passed to the JVM as they were).

### Image

* The server image no longer contains the Ignite binary distribution (`IGNITE_HOME`): the jars are in `/app/libs`.
* A mounted `config/spring-config-client-with-ssl.xml` is no longer read, and an older `config/spring-config.xml` is
  refused: extend the shipped one with `SPRING_EXTRA_BEANS_FILE` and `SPRING_EXTRA_PROPERTIES_FILE` instead.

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
  the server (e.g., an invalid cache configuration) surface at once instead of after the retries. Destroying a cache is
  retried too: it used to fail at once.
* The wait between retries grows to 30 seconds at most (2, 4, 8, 16, 30, 30, ... seconds): with the default 6
  connection retries, a client gives up after about 90 seconds instead of about two minutes.
* `GroupByValueType` names the cache groups of generic value types with several type arguments without assembly
  versions, and shortens names over 227 bytes, with which persistent servers halted or could not restore a snapshot:
  new caches of such types may join another group than the existing ones, which keep theirs.
* `IIgniteManager` and `CacheFactory` refuse (`ArgumentException`) an emoji in the name of a cache or group, and a name
  over 249 bytes for a cache without a group or over 244 for a group: persistent servers halted on them. In-memory
  clusters accepted the long ones: rename such a cache, or create it through Ignite's own API (`GetClientAsync`).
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
   keeps the old defaults and misses the new settings (the chart then fails with a message). If your values set
   `image.tag`, which this keeps too, clear it with `--set image.tag=`: the new chart would run the old image:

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

Apache Ignite 2.19.0 brings these changes (from its `ignite-2.19` branch):

* Ignite 2.19 nodes cannot join a cluster of 2.18 nodes: the discovery protocol header changes (IGNITE-28601), so 2.18
  nodes drop the connections of 2.19 ones, and a 2.19 node of a Kubernetes cluster starts a second cluster beside them.
  Move as a full cluster restart: deactivate the cluster (`control.sh --set-state INACTIVE --yes`), stop every node,
  then start them on the new image. The chart refuses a rolling upgrade across Ignite minor versions (it records the
  Ignite version of its image). As after any full restart, caches in a group whose names have a `/` or more than 237
  bytes are missing until an application creates them again ([Names and text](client.md#names-and-text)).
* SQL runs on the Calcite engine by default (IGNITE-29117), with H2 still available (the `QUERY_ENGINE('h2')` hint, or
  `IndexingQueryEngineConfiguration` as the default engine of `SqlConfiguration`); the image brings the `ignite-calcite`
  module with its dependencies. On Calcite, fractional `FETCH`, `OFFSET` and `LIMIT` values are rounded down, and
  errors name a missing table, column, index or schema instead of reporting a parsing error.
* **SQL that only H2 knows fails on Calcite** with a parsing or validation error (2.19.0-rc1), such as Ignite's usual
  upsert, `MERGE INTO ... VALUES`. Test the SQL of your applications against the
  [list below](#sql-that-calcite-refuses), or [keep H2 as the default engine](#keeping-h2-as-the-default-sql-engine)
  until you have.
* **Calcite rounds fractions in `DECIMAL` columns declared without a scale**, without an error: `INSERT ... VALUES (3.5)`
  stores `4` and `SET D = 2.25` stores `2`, also in tables created on 2.18, and `CAST(3.57 AS DECIMAL)` is `4`
  (2.19.0-rc1). Data already stored, query parameters and columns with a scale (`DECIMAL(10, 2)`) keep their fractions.
  Declare the scale in new tables, and before the upgrade look for `DECIMAL` columns without one: where statements write
  fractions to them as literals, [keep H2 as the default engine](#keeping-h2-as-the-default-sql-engine).
* **Calcite leaves out rows of tables without backups while a node is down**, without an error (2.19.0-rc1): with one of
  two nodes stopped, `SELECT COUNT(*)` counted about half of the rows, and a row looked up by its key was missing. H2
  fails such a query ("cache partition has been lost"). Create tables with backups (`WITH "backups=1"`; Ignite's default
  is 0), or [keep H2 as the default engine](#keeping-h2-as-the-default-sql-engine).
* SQL through the REST API (`cmd=qryfldexe`, with `REST_ENABLED`) fails on Calcite with a `ClassCastException`
  (2.19.0-rc1), **also for statements that were applied**, such as an `INSERT`: do not repeat them because of this error.
  Statements that run on H2 are answered as before.
* `IGNITE_USER_PASSWORD` is applied with an `ALTER USER` statement (`IgniteUserPasswordManager`), which then runs on
  Calcite. A failure there stops the server with exit code `1` ("IGNITE_USER_PASSWORD was not applied"), as any
  password that cannot be applied does.
* Authentication no longer has a gap for JDBC: up to Ignite 2.18, a JDBC client of a protocol version before 2.5.0
  connected to the thin client port (10800) without credentials, even with authentication enabled. Until a cluster
  runs 2.19.0, admit only trusted hosts to that port (`networkPolicy.ingress` in the chart).
* The passwords of the key and trust stores are no longer in the system view `SYS.CONFIGURATION`, where every user who
  can log in reads them up to Ignite 2.18. Change them after the upgrade if such a user could also reach the files.
* The REST API moves to Jetty 12.1, which removes the reason for the REST caveat of the chart's Ingress.
* With SSL, nodes reload their key and trust stores on their own, 7 days before a certificate expires (Ignite's
  automatic reload, on by default; the SSL settings of the server cannot turn it off), and `control.sh --ssl reload`
  reloads them on every node at once. The server still restarts the node when its SSL files change
  (`RESTART_ON_SSL_FILE_CHANGE`); see [Certificate rotation](configuration.md#certificate-rotation).
* Spring moves from 5.3 to 6.2 (`javax.*` classes become `jakarta.*`) and slf4j from 1.7 to 2.0: beans of your own
  (`SPRING_EXTRA_BEANS_FILE`, `-ConfigFile`) must work with them.
* Ignite needs Java 17 or later: the image already has it, but applications that start a thick client or server node
  themselves (e.g., for `CacheFactory.GetOrCreateCache`) must run on Java 17 or later, and need Calcite's jars in their
  `libs/` folder (`ignite-calcite` and its dependencies, as in `libs/ignite-calcite` of Ignite's binary release):
  without them, such a node stops at once with a `NoClassDefFoundError` of an `org.apache.calcite` class.
* In-memory regions start evicting pages when they are 95% full instead of 90% (Ignite's new default eviction
  threshold).
* `MemoryConfiguration` is removed and Ignite tracing is deprecated (its API calls have no effect; the server uses
  neither), and the `namespace` and `serviceName` properties of the Kubernetes IP finder are deprecated
  (`KubernetesConnectionConfiguration` replaces them in the Spring configuration).
* The control utility has new commands, among them `--ssl reload`, `--snapshot list`, `--snapshot delete` and
  `--kill lock` (`control.sh --help` lists them).

### SQL that Calcite refuses

These worked on Ignite 2.18 and fail on Calcite (tried on 2.19.0-rc1; not a complete list):

| Worked on 2.18, fails on Calcite                            | Works on Calcite                                             |
|-------------------------------------------------------------|--------------------------------------------------------------|
| `MERGE INTO t (...) VALUES (...)`                           | `MERGE INTO t USING ... ON ... WHEN MATCHED ...`             |
| `EXPLAIN SELECT ...`                                        | `EXPLAIN PLAN FOR SELECT ...`                                |
| `SELECT TOP 2 ...`                                          | `SELECT ... LIMIT 2`                                         |
| `USE INDEX (i)`                                             | `/*+ FORCE_INDEX(i) */`                                      |
| `UPDATE` or `DELETE ... LIMIT n`, `SET STREAMING`, `REGEXP` | -                                                            |
| `NOW()`, `IFNULL`, `CASEWHEN`, `LCASE`, `TRUNC`             | `CURRENT_TIMESTAMP`, `COALESCE`, `CASE`, `LOWER`, `TRUNCATE` |
| `DATEADD`, `DATEDIFF`, `FORMATDATETIME`                     | `TIMESTAMPADD`, `TIMESTAMPDIFF`, `TO_CHAR`                   |
| `INSTR`, `LOCATE`, `DAY_OF_WEEK`                            | `POSITION(... IN ...)`, `DAYOFWEEK`                          |
| `PARSEDATETIME`, `RANDOM_UUID`, `HASH`                      | -                                                            |
| Column types `DATETIME`, `LONG`, `INT8`, `TEXT`, `VARCHAR2` | `TIMESTAMP`, `BIGINT`, `VARCHAR`                             |

A statement with the hint `/*+ QUERY_ENGINE('h2') */` still runs on H2, e.g.,
`MERGE /*+ QUERY_ENGINE('h2') */ INTO t (...) VALUES (...)`.

### Keeping H2 as the default SQL engine

Set `sqlConfiguration` in the values of the Helm chart to this bean:

```xml
<bean class="org.apache.ignite.configuration.SqlConfiguration">
    <property name="queryEnginesConfiguration">
        <list>
            <bean class="org.apache.ignite.indexing.IndexingQueryEngineConfiguration">
                <property name="default" value="true"/>
            </bean>
            <bean class="org.apache.ignite.calcite.CalciteQueryEngineConfiguration"/>
        </list>
    </property>
</bean>
```

Without the chart, put the bean in a `<property name="sqlConfiguration">` element of the file that
`SPRING_EXTRA_PROPERTIES_FILE` names. Use it from 2.19.0 only: the image of Ignite 2.18 has no Calcite engine. Single
statements can still choose Calcite (`/*+ QUERY_ENGINE('calcite') */`), e.g., to try it.

