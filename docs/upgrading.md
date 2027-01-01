# Upgrading to 2.19.0

2.19.0 changes defaults, settings and the image layout (below), so it is a minor version rather than a patch. It targets
Apache Ignite 2.19.0 (`IgniteVersion` in `Directory.Packages.props`).

## Server

### Security and defaults

* SSL (`USE_SSL`, `USE_CLIENT_SSL`) is off by default, there are no default passwords or consistent id, and the image
  no longer contains the sample keystores: set these explicitly.
* REST (8080) and the TCP binary protocol (11211) are off (`REST_ENABLED`), peer assembly loading is off
  (`PEER_ASSEMBLY_LOADING`), and OpenCensus metrics are replaced by `/metrics` on port 9464 (`MANAGEMENT_PORT`).
* Node attributes no longer contain environment variables and Java system properties, which showed secrets such as
  `IGNITE_USER_PASSWORD` to every node and client: code that reads them, e.g., a node filter, uses `userAttributes`.
* A password that cannot be applied stops the server with exit code `1`
  ([Authentication](configuration.md#authentication)): the node used to become ready with the cluster's current,
  possibly default, password.
* The server keeps no SQL query history by default (`SQL_QUERY_HISTORY_SIZE=0`), so that a new password does not stay
  readable there; set it (e.g., to `1000`, Ignite's default) to read `SYS.SQL_QUERIES_HISTORY`.

### Settings that are now refused

The server stops with exit code `1` on:

* a missing or unreadable `CONFIG_FILE` (`-ConfigFile`), `SPRING_EXTRA_*` or SSL file, a value of the wrong type (e.g.,
  `USE_SSL=1`), and an `IGNITE_USER_PASSWORD` with an emoji. An empty setting (e.g., `WAL_MODE=`) is not an error: its
  default applies;
* `#{` in the settings inserted into the Spring configuration (`K8S_*` and, with `USE_CLIENT_SSL`, `SSL_*`), which
  Spring would evaluate as an expression;
* `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false` without `CLUSTER_ENDPOINTS` and without a discovery to use instead: set
  `K8S_NAMESPACE` and `K8S_SERVICE_NAME` (as the chart does), or a `-ConfigFile` whose `discoverySpi` has an `ipFinder`.
  `SPI_PORT` is refused with it too, unless a `-ConfigFile` is given. The node used to fall back to multicast discovery
  or to fail in Java;
* values that Ignite refuses, or that did not work: an `SPI_PORT` outside `1024` to `65435`, a `DEFAULT_OFF_HEAP_MEMORY`
  of `10` or less, a `SHUTDOWN_TIMEOUT_IN_SECONDS` above `2147483`, a `METRICS_EXPIRE_TIME_IN_HOURS` above `256204778`,
  and a `CLUSTER_ENDPOINTS` or `SQL_SCHEMAS` of separators only (e.g., `$A,$B` without these variables);
* `USE_CLIENT_SSL` with a `-ConfigFile` that sets a `clientConnectorConfiguration`, which replaced the connector with
  SSL, so that the thin client port served plaintext: remove the element from the file.

### Settings and behavior

* A list setting (`CLUSTER_ENDPOINTS`, `SQL_SCHEMAS`) comes from one source, the one of the highest priority: `-Cluster`
  replaces the endpoints of the environment instead of overwriting them index by index.
* Baseline auto-adjust waits 5 minutes with persistence instead of 30 seconds, so that restarted nodes keep their data
  (`BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS`).
* Lost partitions (`AUTO_RESET_LOST_PARTITIONS`) are reset once a node that owns them is back (persistence), or after
  the departed nodes are dropped from the baseline (in-memory), also those already lost when the cluster was activated;
  the reset used to fail while their nodes were away. A cache no longer waits for the nodes of another one.
* Reads and writes no longer wait 40 seconds or more after a node vanishes (its pod or machine is gone): the other nodes
  stop connecting to it after 2 attempts of 5 seconds, not 10 ever longer ones. To set other limits, use the
  `communicationSpi` of a `-ConfigFile`.
* SSL restarts are graceful and jittered, and wait while they would be unsafe; the stores that a `-ConfigFile` names are
  watched too ([Certificate rotation](configuration.md#certificate-rotation)).
* The process exits with `1` on failures and with `2` when the node did not stop gracefully, instead of always with `0`.
* A cluster counts as persistent when any data region is: with a `-ConfigFile` that keeps the default region in memory
  and makes another one persistent, the cluster now waits for `ACTIVATION_MIN_SERVER_NODES` before it is activated
  (set it to the cluster's size), its baseline waits 300 seconds, and its lost partitions are waited for instead of
  being reset at once without their data.
* The server warns about what it replaces in a `-ConfigFile`, as it always did: `springConfigUrl` (use
  `SPRING_EXTRA_BEANS_FILE` and `SPRING_EXTRA_PROPERTIES_FILE`), and `ipFinder` (set
  `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false`).
* It also warns when `DEFAULT_OFF_HEAP_MEMORY` or `PAGE_EVICTION_MODE` replaces the `maxSize` or `pageEvictionMode` of
  the default data region.
* A `-ConfigFile` with `jvmOptions` keeps `-XX:+ExitOnOutOfMemoryError`; `-XX:-ExitOnOutOfMemoryError` turns it off.
* Logs go to the console only (JSON in the image); the file sink is opt-in.
* `EXTRA_JVM_OPTS` is split as a shell would: quotes are removed
  ([rules](configuration.md#jvm-timeouts-thread-pools-and-storage-paths)).

### Image

* The server image no longer contains the Ignite binary distribution (`IGNITE_HOME`): the jars are in `/app/libs`.
* A mounted `config/spring-config-client-with-ssl.xml` is no longer read, and an older `config/spring-config.xml` is
  refused: extend the shipped one with `SPRING_EXTRA_BEANS_FILE` and `SPRING_EXTRA_PROPERTIES_FILE` instead.

## Client library

* The library targets .NET 10 (`net10.0`) instead of .NET Standard 2.1: applications on earlier .NET versions keep
  using 2.18.x.
* `IIgniteManager` has new `GetClientAsync`, `GetOrCreateCacheClientAsync` and `DestroyCacheAsync` members:
  implementations outside this library must add them.
* Obsolete (warning `CS0618`), to be removed in the next major version: the blocking
  `IIgniteManager.GetOrCreateCacheClient` and `DestroyCache` (use the `Async` members), and
  `CacheFactory.GetIgniteClientConfiguration`, `CacheFactory.ConnectAsClient` and `CacheFactory.DefaultEndpoint` (moved
  to `IgniteClientFactory`, with the same parameters).
* The library no longer depends on `Apache.Ignite.Linq` (add it for LINQ queries) and Polly: applications that used them
  only through it must reference them themselves.
* The client's true/false settings (e.g., `ASPNETCORE_IGNITE_USE_SSL`) take only `true` or `false`: another value (e.g.,
  `1`) used to be ignored, and now fails when the options are first read.
* The client validates the server certificate by default (`ASPNETCORE_IGNITE_SSL_SKIP_SERVER_CERTIFICATE_VALIDATION`
  to opt out).
* `Cache.EnablePlatformCache` is off by default, and `IIgniteManager` refuses to create a cache with it: a thin client
  cannot configure a platform cache, and used to drop the option.
* New caches read from the primary copy only (`ReadFromBackup = false`): a read right after a write could return the
  previous value from a backup. A thick client or server node no longer reads a backup copy that it holds itself; set
  `ReadFromBackup = true` in the `extendConfigurationAction` where that matters more. Existing caches keep reading from
  backups until they are created anew; new ones still join their group.
* The client retries only transient failures: other errors of the server (e.g., an invalid cache configuration) surface
  at once. Destroying a cache is retried too. The wait between retries grows to 30 seconds at most, so a client gives up
  connecting after about 90 seconds by default instead of about two minutes.
* `GroupByValueType` names the cache groups of generic value types with several type arguments without assembly
  versions, and shortens names over 227 bytes, with which persistent servers halted or could not restore a snapshot:
  new caches of such types may join another group than the existing ones, which keep theirs.
* `IIgniteManager` and `CacheFactory` refuse names of caches and groups on which persistent servers halted ([Names and
  text](client.md#names-and-text)). In-memory clusters accepted the long ones: rename such a cache, or create it through
  Ignite's own API (`GetClientAsync`).

## Helm chart

### Steps

The StatefulSet has to be recreated, because its pod management policy and volume claims change. The `chart-upgrade`
job of the Tests workflow (`upgrade-test` input) runs these steps with data.

1. Set `authentication.igniteUserPassword`, which is empty by default. A new password applies to the whole cluster as
   soon as the first restarted node sets it, so change the clients' password together with the rollout.
2. Stop the cluster cleanly, so that the WAL is checkpointed: deactivate it (so that no node waits for the others), and
   wait until the pods are gone. Only then delete the StatefulSet: pods that still run would stay, and keep the volumes.

   ```
   kubectl exec <fullname>-cluster-0 -- sh -c 'IGNITE_WORK_DIR=/tmp $IGNITE_HOME/bin/control.sh --user ignite --password <password> --set-state INACTIVE --yes'
   kubectl scale statefulset <fullname>-cluster --replicas=0
   kubectl wait --for=delete pod -l app.kubernetes.io/instance=<release>,app.kubernetes.io/name=aspnetcore-ignite-server --timeout=10m
   kubectl delete statefulset <fullname>-cluster --cascade=orphan
   ```

3. Upgrade with `persistence.storageVolume.claimName=persistence`, so that the existing data volumes are reused, and
   `persistence.walVolume.enabled=false`, so that their WAL stays in them (a node whose data volume is mounted without
   its WAL does not recover, even after a clean stop). Use `--reset-then-reuse-values`, not `--reuse-values`, which
   keeps the old defaults and misses the new settings (the chart then fails with a message). Set
   `env.ACTIVATION_MIN_SERVER_NODES` to the number of nodes (`replicaCount`; with the autoscaler, also those it added):
   the pods now start together, and the first one would otherwise activate the cluster without the data of the others.
   If your values set `image.tag`, which this keeps too, clear it with `--set image.tag=`: the new chart would run the
   old image:

   ```
   helm upgrade <release> <chart> --reset-then-reuse-values \
     --set replicaCount=<nodes> --set env.ACTIVATION_MIN_SERVER_NODES=<nodes> \
     --set persistence.storageVolume.claimName=persistence --set persistence.walVolume.enabled=false ...
   ```

### Changed values

* The values follow the ignite chart: `persistence.storageVolume` (`/app/work`) and `persistence.walVolume` (`/wal`),
  `memory.*`, `authentication.*`, `timeouts.*`, `threadPools.*`, `dataStorage.*` and `ssl.*` (Secrets
  `<fullname>-auth` and `<fullname>-ssl`); `secrets.*` and most `env` keys are gone. With
  `authentication.manageSecret=false`, the pods wait until a Secret `<fullname>-auth` with the password exists.
* The probes use `/health/startup`, `/health/liveness` and `/health/readiness` on the management port (9464).
* `container.ports`/`service.ports`: `management` is new, `rest` and `jdbc` (11211) exist only with `rest.enabled`, and
  `jmx` and `thinClients` (10900) are gone. Charts 2.19.0 to 2.19.3 named `sql` (10800) `thinClients`, and `jdbc`
  `restTcp`: the chart refuses these names with a message.
* The client Service has the thin client and management ports (and REST); the discovery and communication ports are on
  the headless Service only.
* The root file system is read-only, a PodDisruptionBudget is created for more than one replica or with the
  autoscaler, the termination grace period is 300 seconds, a node is ready only once it holds its data after starting,
  and the pods spread across Kubernetes nodes (`topologySpreadConstraints`).
* The nodes keep no SQL query history (`sqlQueryHistorySize: 0`; empty for Ignite's default).
* A NetworkPolicy is created by default (`networkPolicy.create`): the discovery and communication ports admit the
  release's pods only; the thin client and management ports (and REST) admit everyone unless `networkPolicy.ingress`
  narrows them. Thick clients outside the release need a rule of their own ([Kubernetes](kubernetes.md)). It restricts
  egress only with `networkPolicy.restrictEgress`: a release that already had `networkPolicy.create` and relies on its
  egress rules sets `restrictEgress: true`.
* The default `networkPolicy.egress` allows the Kubernetes API server on port 16443 too (MicroK8s).
* The autoscaler (`autoscaling.create`) only scales up, on CPU only (`autoscaling.targetMemoryUtilizationPercentage` is
  refused), with `autoscaling.minReplicas` not below `replicaCount`. `helm upgrade` keeps the pods that it added, but
  not after a stop (scaled to 0): set `replicaCount` to the number of nodes before it. An upgrade that would remove more
  than one pod at once is refused.
* `env` no longer takes what the chart sets itself: the passwords (use `authentication` and `ssl`),
  `DEFAULT_CONSISTENT_ID` and the discovery settings. The chart also refuses `env.GRACEFUL_STOP_TIMEOUT_IN_SECONDS` not
  below `env.SHUTDOWN_TIMEOUT_IN_SECONDS`, and `env.MANAGEMENT_ENABLED=false` while a probe is enabled.

## Moving to Apache Ignite 2.19.0

**Plan for these** (from Ignite's `ignite-2.19` branch, and tests on 2.19.0-rc1 and 2.19.0-rc2):

* **A full cluster restart.** Ignite 2.19 nodes cannot join a cluster of 2.18 nodes (IGNITE-28601; on Kubernetes, they
  start a second cluster beside it): deactivate the cluster (`control.sh --set-state INACTIVE --yes`), stop every node,
  then start them on the new image. The chart refuses a rolling upgrade across Ignite minor versions. As after any full
  restart, caches in a group whose names have a `/` or more than 237 bytes are missing until an application creates them
  again ([Names and text](client.md#names-and-text)).
* **SQL runs on the Calcite engine by default** (IGNITE-29117). Test the SQL of your applications, or
  [keep H2 as the default engine](#keeping-h2-as-the-default-sql-engine) until you have. On Calcite:
    * **SQL that only H2 knows fails** with a parsing or validation error, such as Ignite's usual upsert,
      `MERGE INTO ... VALUES` ([list below](#sql-that-calcite-refuses)).
    * **Fractions in `DECIMAL` columns declared without a scale are rounded**, without an error:
      `INSERT ... VALUES (3.5)` stores `4` and `SET D = 2.25` stores `2`, also in tables created on 2.18, and
      `CAST(3.57 AS DECIMAL)` is `4`. Data already stored, query parameters and columns with a scale (`DECIMAL(10, 2)`)
      keep their fractions. Declare the scale in new tables; keep H2 where statements write fractions to such columns as
      literals.
    * **Rows of tables without backups are left out while a node is down**, without an error: with one of two nodes
      stopped, `SELECT COUNT(*)` counted about half of the rows, and a row looked up by its key was missing. H2 fails
      such a query ("cache partition has been lost"). Create tables with backups (`WITH "backups=1"`; Ignite's default
      is 0), or keep H2.
    * **SQL through the REST API** (`cmd=qryfldexe`, with `REST_ENABLED`) fails with a `ClassCastException`, **also for
      statements that were applied**, such as an `INSERT`: do not repeat them because of this error.
    * Fractional `FETCH`, `OFFSET` and `LIMIT` values are rounded half up: `LIMIT 1.5` returns two rows.
* **Java 17 and Calcite's jars for nodes that applications start** (thick clients, or server nodes, e.g., for
  `CacheFactory.GetOrCreateCache`): they need `ignite-calcite` and its dependencies in their `libs/` folder, as in
  `libs/ignite-calcite` of Ignite's binary release. Without them, such a node stops at once with a
  `NoClassDefFoundError` of an `org.apache.calcite` class. The image has both.
* **Beans of your own** (`SPRING_EXTRA_BEANS_FILE`, `-ConfigFile`) must work with Spring 6.2 (was 5.3; `javax.*` classes
  become `jakarta.*`) and slf4j 2.0 (was 1.7). `MemoryConfiguration` is removed.

**Security gaps that it closes:**

* Up to Ignite 2.18, a JDBC client of a protocol version before 2.5.0 connects to the thin client port (10800) without
  credentials, even with authentication enabled. Until a cluster runs 2.19.0, admit only trusted hosts to that port
  (`networkPolicy.ingress` in the chart).
* Up to Ignite 2.18, every user can read the passwords of the key and trust stores (`SYS.CONFIGURATION`). Change them
  after the upgrade if such a user could also reach the files.
* The REST API moves to Jetty 12.1, which removes the reason for the REST caveat of the chart's Ingress.

**Also new:**

* With SSL, nodes can reload their stores without a restart ([Certificate
  rotation](configuration.md#certificate-rotation)).
* In-memory regions start evicting pages when they are 95% full instead of 90%.
* The control utility has new commands, among them `--snapshot list`, `--snapshot delete` and `--kill lock`.

### SQL that Calcite refuses

These worked on Ignite 2.18 and fail on Calcite (tried on 2.19.0-rc2; not a complete list):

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
