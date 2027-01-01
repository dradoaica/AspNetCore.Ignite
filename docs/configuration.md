# Configuration

## Usage

The server can be executed with various options:

```
dotnet AspNetCore.IgniteServer.dll [options]

Options:
  -?, -h, --help, -Help         Show help and usage information
  -ConfigFile <ConfigFile>      XML configuration file. If no file is specified then the default configuration is used.
  -OffHeap <OffHeap>            Size of off-heap memory given in megabytes.
  -OnHeap <OnHeap>              Size of on-heap memory given in megabytes.
  -SpiPort <SpiPort>            Specifies port for Discovery Spi.
  -Cluster <Cluster>            Specifies IP address and port of a cluster node. Multiple nodes can be specified.
  -ConsistentId <ConsistentId>  Specifies as a consistent id of the node. This value is used in topology.
  -PersistenceEnabled           If set, it enables persistence mode; the value false overrides PERSISTENCE_ENABLED=true.
```

Option names are case-sensitive. Every option is also a [setting](#settings), so it can be given as an environment
variable. A mistyped setting is ignored: the log names those that were given ("Settings given: ...", without values;
`OTEL_*` and `Serilog__*` are not listed).

### Configuration file

`-ConfigFile` names an Ignite.NET XML file, e.g., for caches, binary, SQL or transaction configuration. The `config`
folder has two minimal ones: `default-config.xml` (in memory) and `persistent-config.xml`. This one creates a cache:

```xml
<igniteConfiguration xmlns="http://ignite.apache.org/schema/dotnet/IgniteConfigurationSection">
  <cacheConfiguration>
    <cacheConfiguration name="orders" cacheMode="Partitioned" backups="1" />
  </cacheConfiguration>
</igniteConfiguration>
```

* The properties that the file sets override the defaults, and the others stay. A nested element (e.g.,
  `dataStorageConfiguration`) replaces the default one as a whole.
* A relative path, here and in the settings, starts at the directory of the server, not at the current one (an error
  names the full path).
* The settings are applied after the file. Those that apply only when set (e.g., timeouts and thread pools) leave the
  file's value; those with a default replace it, so set these as settings, not in the file: `DEFAULT_ON_HEAP_MEMORY`
  (`jvmInitialMemoryMb`, `jvmMaxMemoryMb`), `DEFAULT_OFF_HEAP_MEMORY` and `PAGE_EVICTION_MODE` (the default data region;
  the server warns when it replaces a `maxSize` or `pageEvictionMode` of the file), `ENABLE_OFF_HEAP_METRICS`, the
  `METRICS_*` frequencies, `SQL_QUERY_HISTORY_SIZE` (empty keeps the file's value), `ENABLE_AUTHENTICATION` (it only
  ever turns authentication, and with it persistence, on), `PEER_ASSEMBLY_LOADING` and `USE_SSL` (when on).
* An `ipFinder` is used only with `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false` and no `CLUSTER_ENDPOINTS`. Otherwise the
  node uses its own address, so nodes that share the file do not find each other; the server warns about it. The
  discovery's port and address (`localPort`, `localAddress`, `localhost`) stay.
* `jvmOptions` and `includedEventTypes` replace the server's lists. It adds back what it cannot do without: its event
  types, the `--add-opens` of Java 17, `-Xrs` and `-XX:+ExitOnOutOfMemoryError` (unless you turn that one off). The
  others are lost (e.g., the garbage collector's, the heap dump and IPv4 only), so prefer `EXTRA_JVM_OPTS`, which adds
  to the list.
* With `USE_CLIENT_SSL`, the server refuses a file that sets a `clientConnectorConfiguration` (e.g., a port):
  Ignite.NET's has no SSL properties and would turn SSL off on the thin client port.

### Stopping

SIGTERM or CTRL+C stops the node gracefully: Ignite's `GRACEFUL` shutdown policy waits until other nodes hold copies of
the node's partitions. After `GRACEFUL_STOP_TIMEOUT_IN_SECONDS`, an error is logged and the node stops with the process
(persistent nodes recover from the WAL at the next start).

* **Stopping a whole cluster:** the nodes would wait for each other, so deactivate it first
  (`control.sh --set-state INACTIVE --yes`). The last server node does this itself. Then stop every node right away: the
  next one that starts, also after a crash or for renewed SSL files, activates the cluster again. To keep a running
  cluster inactive, set `RESTART_ON_SSL_FILE_CHANGE=false`, and start no node.
* **Reactivating a persistent cluster by hand** while its nodes keep running: restart them afterward, one after another.
  Until then, Ignite (up to 2.19 at least) does not slow down writers that are faster than the disk, and a heavy load,
  such as a rebalance, can halt a node (exit code `130`).
* **On Docker**, a container is killed after 10 seconds by default, too short for a node that waits for copies: for a
  cluster, set `docker run --stop-timeout` (Compose: `stop_grace_period`) above `SHUTDOWN_TIMEOUT_IN_SECONDS`. It stays
  down after a crash, unless it has a restart policy (`--restart unless-stopped`).

### Exit codes

| Exit code | Meaning                                                                                                            |
|-----------|--------------------------------------------------------------------------------------------------------------------|
| `0`       | Stopped gracefully (SIGTERM/CTRL+C).                                                                               |
| `1`       | Invalid arguments or settings, failed start (also a [password](#authentication) that cannot be applied), or the Ignite node stopped unexpectedly. |
| `2`       | Stopped, but not within `GRACEFUL_STOP_TIMEOUT_IN_SECONDS`, or its stop failed: the node stopped with the process. |
| `3`       | The JVM ran out of memory, usually of heap: raise `DEFAULT_ON_HEAP_MEMORY`.                                        |
| `130`     | Ignite halted the process on a critical failure, e.g., a full data region, or no disk space for the [WAL](#persistent-mode). |

## Settings

Settings have the defaults below, overridden by `appsettings.json` (empty as shipped), then by environment variables of
the same name, then by the command line. An empty setting (e.g., `SSL_PROTOCOL=`) has its default, unless its
description says otherwise, also when `appsettings.json` sets it; an empty list leaves the one of `appsettings.json`.
Invalid settings are all reported at startup (exit code `1`).

### Node, memory and discovery

- `CONFIG_FILE` (option `-ConfigFile`, default _(empty)_): XML configuration file.
- `DEFAULT_ON_HEAP_MEMORY` / `DEFAULT_OFF_HEAP_MEMORY` (option `-OnHeap` / `-OffHeap`, default `1024` / `2048`): Memory
  (MB; off-heap more than `10`), see [Configuring Memory](#configuring-memory).
- `SPI_PORT` (option `-SpiPort`, default _(Ignite default)_): Discovery port (`1024` to `65435`): the node takes the
  first free one of the 100 from there on.
- `CLUSTER_ENDPOINTS` (option `-Cluster`, default _(empty)_): Static discovery endpoints: comma-separated, in several
  `-Cluster` options, or in `CLUSTER_ENDPOINTS__0`, `CLUSTER_ENDPOINTS__1`, ... The source of the highest priority
  replaces the whole list, as for `SQL_SCHEMAS`.
- `USE_TCP_DISCOVERY_STATIC_IP_FINDER` (default `true`): Use the local address (and `SPI_PORT`) as the static discovery
  endpoint when no cluster endpoints are given. Set it to `false` for Kubernetes discovery (with neither
  `CLUSTER_ENDPOINTS` nor `SPI_PORT`), which needs `K8S_NAMESPACE` and `K8S_SERVICE_NAME`; with `true`, those two have
  no effect, and the server warns about it. With `false`, the server refuses `SPI_PORT` without `CLUSTER_ENDPOINTS`: the
  discovery would fall back to multicast and find no other node.
- `DEFAULT_CONSISTENT_ID` (option `-ConsistentId`, default _(empty)_): Consistent id of the node. Must be **unique per
  node**; leave empty to let Ignite derive one.
- `K8S_NAMESPACE` / `K8S_SERVICE_NAME` (default _(empty)_): Kubernetes IP finder settings, required with
  `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false` unless `CLUSTER_ENDPOINTS` or an `ipFinder` in a `-ConfigFile` configures
  the discovery.

### Persistence, activation and partitions

- `PERSISTENCE_ENABLED` (option `-PersistenceEnabled`, default `false`): Enables persistence. The server treats the
  cluster as persistent (activation, baseline, lost partitions) when any data region is, also one that only a
  `-ConfigFile` makes persistent.
- `PAGE_EVICTION_MODE` (default `Random2Lru`): Eviction of in-memory regions when full (`Disabled`, `RandomLru`,
  `Random2Lru`); ignored with persistence (Ignite then warns "Page eviction mode will have no effect", as expected).
- `ACTIVATION_MIN_SERVER_NODES` (default `1`): An inactive persistent cluster is activated only after this many server
  nodes joined (see [Persistent Mode](#persistent-mode)).
- `BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS` (default `300` / `30`): Seconds the baseline waits for a stable topology
  before following it: `300` with persistence, `30` without (see [Persistent Mode](#persistent-mode)).
- `READY_WHEN_REBALANCED` / `REBALANCE_READINESS_MAX_WAIT_IN_SECONDS` (default `true` / `600`): After its start, the
  node is ready only once it is in the baseline and has received the partitions of its caches (at most this long), so
  that rolling restarts wait for the data. It does not wait for caches with `eventsDisabled` (which only
  `SPRING_EXTRA_PROPERTIES_FILE` or a Java node can create), as Ignite reports no rebalance of them.
- `AUTO_RESET_LOST_PARTITIONS` (default `true`): Reset lost partitions automatically so caches stay usable: an in-memory
  cluster first drops the departed nodes from the baseline (**the lost data is not recovered**); a persistent one waits
  for a node that owns them to return, with the data its disk still has, which may be older than what was written last
  ([Old values after several nodes failed](kubernetes.md#old-values-after-several-nodes-failed)). A loss that Ignite
  reports is logged as an error in any case; one that the server finds later (from before the node joined, or during the
  activation) as a warning.

### Spring configuration, SQL, REST and code loading

- `SPRING_EXTRA_BEANS_FILE` (default _(empty)_): A Spring XML file with beans (e.g., a data source) next to the
  `IgniteConfiguration` bean, as `extraBeans` of the Ignite chart.
- `SPRING_EXTRA_PROPERTIES_FILE` (default _(empty)_): A Spring XML file with `<property>` elements of the
  `IgniteConfiguration` bean, as the configuration sections of the Ignite chart. Verified on a node: `userAttributes`,
  `binaryConfiguration`, `cacheConfiguration` (with its `keyConfiguration`), `executorConfiguration`, `sqlConfiguration`
  (`SQL_SCHEMAS` and `SQL_QUERY_HISTORY_SIZE` apply on top), `transactionConfiguration`, and the collision, deployment,
  failover and load balancing SPIs. The .NET configuration wins for `encryptionSpi` (use `-ConfigFile`, e.g.,
  `<encryptionSpi type="KeystoreEncryptionSpi" .../>`), the communication and discovery SPIs, data storage and the
  client connector.
- `SQL_SCHEMAS` (default _(empty)_): SQL schemas created on start (comma-separated or `SQL_SCHEMAS__0`, ...).
- `SQL_QUERY_HISTORY_SIZE` (default `0`): SQL queries each node keeps in `SYS.SQL_QUERIES_HISTORY` (why none:
  [Authentication](#authentication)); empty for Ignite's default (1000).
- `PEER_CLASS_LOADING_ENABLED` (default `false`): Java peer class loading (Zero Deployment); like peer assembly loading,
  it runs code of other nodes.
- `PEER_ASSEMBLY_LOADING` (default `false`): Load .NET assemblies sent by other nodes (and so run their code); only for
  trusted clusters.
- `REST_ENABLED` (default `false`): Start the REST API (Jetty 12.1, port 8080) and the TCP binary protocol (port 11211);
  both are unencrypted, so keep REST off unless needed.

### Authentication and SSL

- `ENABLE_AUTHENTICATION` (default `true`): Enables authentication (implies persistence). With `false`, whoever reaches
  the thin client port (10800) reads and changes all data.
- `IGNITE_USER_PASSWORD` (default _(empty)_): Password of the default `ignite` user (see
  [Authentication](#authentication)).
- `IGNITE_USER_PREVIOUS_PASSWORD` (default _(empty)_): The current password, when rotating it to `IGNITE_USER_PASSWORD`.
- `USE_SSL` (default `false`): Enables SSL between nodes; requires `SSL_KEY_STORE_FILE_PATH` and
  `SSL_TRUST_STORE_FILE_PATH`. The server refuses to start while one of the SSL files does not exist or cannot be read.
- `USE_CLIENT_SSL` (default `false`): Enables SSL (with client certificates) for thin clients; requires the key and
  trust stores and, with `SSL_CLIENT_AUTH`, `SSL_CLIENT_CERTIFICATE_PATH`.
- `SSL_KEY_STORE_FILE_PATH` / `SSL_KEY_STORE_PASSWORD` (default _(empty)_): The node's key store (its certificate and
  private key) and its password.
- `SSL_TRUST_STORE_FILE_PATH` / `SSL_TRUST_STORE_PASSWORD` (default _(empty)_): The trust store (the certificates the
  node trusts, e.g., the CA of the other nodes and of the thin clients) and its password.
- `SSL_CLIENT_CERTIFICATE_PATH` / `SSL_CLIENT_CERTIFICATE_PASSWORD` (default _(empty)_): A client certificate (PKCS12)
  that the trust store trusts, and its password: the server connects to its own node as a thin client to apply
  `IGNITE_USER_PASSWORD`.
- `SSL_PROTOCOL` (default `TLS`): Java SSL protocol; `TLS` negotiates the highest version both sides support (TLS 1.3 on
  Java 17).
- `RESTART_ON_SSL_FILE_CHANGE` (default `true`): Restart the node when its SSL files change (see [Certificate
  rotation](#certificate-rotation)).
- `SSL_RESTART_MAX_JITTER_IN_SECONDS` (default `60`): Random delay (per node) added to SSL restarts.
- `SSL_KEY_STORE_TYPE` / `SSL_TRUST_STORE_TYPE` (default `JKS`): Store types, e.g., `PKCS12` (as cert-manager creates).
- `SSL_KEY_ALGORITHM` (default `SunX509`): Key manager algorithm.
- `SSL_CLIENT_AUTH` (default `true`): Thin clients must present a trusted certificate (`USE_CLIENT_SSL`); without it,
  `SSL_CLIENT_CERTIFICATE_PATH` is optional.

The keystores in `config/` (`server.jks`, `trust.jks`, `thin-client-cert.pfx`, password `123456`) are **samples for
local development and tests only**, in Debug builds but not in Release builds or the Docker image. Mount your own
certificates; `scripts/ssl/ssl.sh` generates a set (CA, key store, trust store, client certificate) for your host
names ([example](#examples)). The user of the server (1001 in the image) must be able to read them.

### Shutdown, health and metrics

- `GRACEFUL_STOP_TIMEOUT_IN_SECONDS` (default `20`): Time the node may take to stop gracefully; less than
  `SHUTDOWN_TIMEOUT_IN_SECONDS`.
- `SHUTDOWN_TIMEOUT_IN_SECONDS` (default `30`): Time the whole stop may take; keep it below the pod's
  `terminationGracePeriodSeconds`, or Docker's stop limit ([Usage](#usage)).
- `MANAGEMENT_ENABLED` / `MANAGEMENT_PORT` (default `true` / `9464`): Health and metrics endpoints (see
  [Management](#management-health-and-metrics)).
- `ENABLE_OFF_HEAP_METRICS` (default `true`): Data region metrics.
- `METRICS_PER_CACHE` (default `true`): The `ignite_cache_*` metrics (one series per cache; turn off with many caches).
- `METRICS_*` (default 24 h / 5 min / 60 s): Ignite metrics expire time, log and update frequency
  (`METRICS_EXPIRE_TIME_IN_HOURS`, `METRICS_LOG_FREQUENCY_IN_MINUTES`, `METRICS_UPDATE_FREQUENCY_IN_SECONDS`); the
  expire time (at most `256204778`) and the update frequency must be positive.
- `OTEL_EXPORTER_OTLP_ENDPOINT` (default _(empty)_): With `MANAGEMENT_ENABLED`, also pushes the metrics of the meter
  `Ignite` (e.g., `node_ready`) to an OpenTelemetry collector. Other `OTEL_*` settings apply (e.g.,
  `OTEL_EXPORTER_OTLP_PROTOCOL`, or `OTEL_SERVICE_NAME`, by default `aspnetcore-ignite-server`), but not those for
  metrics only (`OTEL_EXPORTER_OTLP_METRICS_*`).

### JVM, timeouts, thread pools and storage paths

These settings apply only when set (otherwise the default configuration, or `-ConfigFile`, decides), as in the
[Ignite chart](https://github.com/dradoaica/helm-charts/tree/main/charts/ignite):

- `JVM_MAX_METASPACE_MB` / `JVM_RESERVED_CODE_CACHE_MB`: JVM metaspace and code cache (defaults 256 / 240).
- `JVM_MAX_DIRECT_MEMORY_MB`: `-XX:MaxDirectMemorySize` (e.g., off-heap + checkpoint buffer + system regions, see
  [Configuring Memory](#configuring-memory)).
- `JVM_G1_HEAP_REGION_MB`: G1 heap region size (power of 2, 1-32).
- `EXTRA_JVM_OPTS`: Extra JVM options, separated by spaces. Double or single quotes keep a value with spaces in one
  option, as in a shell: `-Xss1m "-Dapp.name=my app"`. The server's own options limit the JVM to IPv4: on a network with
  only IPv6, nodes find each other with `-Djava.net.preferIPv4Stack=false` here and `CLUSTER_ENDPOINTS`.
- `EXTRA_CLASSPATH`: Extra Java classpath entries separated by `:` (a directory adds its jars), e.g., extra Ignite
  modules on a volume (Linux paths: `:` and `;` both separate entries).
- `FAILURE_DETECTION_TIMEOUT_MS` / `CLIENT_FAILURE_DETECTION_TIMEOUT_MS` / `NETWORK_TIMEOUT_MS`: Timeouts (defaults
  30000 / 60000 / 10000); the client one must not be less than `METRICS_UPDATE_FREQUENCY_IN_SECONDS`. The first and the
  last reach the discovery only with Kubernetes discovery. With static endpoints (the default, `CLUSTER_ENDPOINTS` or
  `SPI_PORT`), Ignite's own discovery timeouts of 5 seconds apply, as its log says ("Failure detection timeout will be
  ignored"); to change them, use the `discoverySpi` of a `-ConfigFile`.
- `PUBLIC_THREAD_POOL_SIZE`, `SYSTEM_THREAD_POOL_SIZE`, `QUERY_THREAD_POOL_SIZE`, `SERVICE_THREAD_POOL_SIZE`,
  `STRIPED_THREAD_POOL_SIZE`, `DATA_STREAMER_THREAD_POOL_SIZE`: Thread pool sizes.
- `STORAGE_PATH` / `WAL_PATH` / `WAL_ARCHIVE_PATH`: Data and indexes, WAL and WAL archive directories (dedicated volumes
  recommended; for their size, see [Persistent Mode](#persistent-mode)); default under `/app/work`.
- `WAL_COMPACTION_ENABLED` / `WAL_MODE`: WAL archive compaction; WAL mode (`Fsync`, `LogOnly`, `Background`, `None`;
  Ignite's default is `LogOnly`).

### Management (health and metrics)

With `MANAGEMENT_ENABLED` (the default), the server listens on `MANAGEMENT_PORT` (9464):

- `/health/liveness`: `200` while the process runs, also while the node stops.
- `/health/startup`: `200` once the node runs, also while it waits for activation.
- `/health/readiness`: `200` once the node runs, its cluster was activated and it holds its data
  (`READY_WHEN_REBALANCED`); `503` before that, and while restarting or stopping. A later rebalance or deactivation of
  the cluster does not make a ready node unready (`ignite_cluster_active` shows the latter).
- `/metrics`: Prometheus metrics: `ignite_node_*` (heap, CPU, threads, jobs, traffic), `ignite_cluster_*` (active,
  server and baseline nodes, lost partitions), `ignite_node_reported_lost_partitions` (a counter: it still shows a loss
  after the reset), `ignite_data_region_*` (off-heap, RAM, checkpoint buffer, dirty pages,
  fill factor, evictions; by `region`), `ignite_cache_local_entries`, `ignite_cache_lost_partitions` and
  `ignite_cache_rebalancing` (by `cache`), `ignite_node_rebalancing_caches`, the health checks, and the .NET runtime.
  Metrics that end (of a destroyed cache; of all caches and `ignite_cluster_lost_partitions` while the cluster is
  inactive) keep their last values here for 5 minutes, unlike over OTLP, so an alert on them ends that much later.

The endpoints only read, and need no credentials, so that probes and Prometheus reach them: they serve plain HTTP on all
interfaces. `/metrics` shows the cluster's topology and cache names; where that matters, admit only the monitoring to
the port (`networkPolicy.ingress` of the Helm chart, or a NetworkPolicy of your own, see [Kubernetes](kubernetes.md)).

### Control utility

The image contains Ignite's control utility, `control.sh`:

```
control.sh --state
control.sh --baseline
control.sh --cache reset_lost_partitions <cache group>
control.sh --snapshot create <snapshot> --sync
```

It connects to the node of its container with the node's own password and, with `USE_CLIENT_SSL`, its stores, unless you
give `--user` and `--password`, or `--keystore` and `--truststore` (with their `-password` and `-type` options). It
keeps the node's passwords off the command line, which every process can read; the ones that you give there are visible.
It runs in a JVM of its own (heap up to 256 MB): where the node's container is short of memory, run it in another
container of the image (`--host` and `--port` select the node).

`reset_lost_partitions` needs the cache *group*, whatever its help says: with the name of a cache in a group, it resets
nothing and still exits with `0`. `control.sh --cache list '.*'` shows the group of each cache (`grpName`); the
[client library](client.md) names it after the value type.

### Backup and restore

A snapshot is a consistent copy of the persistent caches. Each node writes its own part to
`/app/work/snapshots/<snapshot>`, on the data volume: for a backup, copy that directory of **every** node elsewhere
(`kubectl cp`, `docker cp`), and note which node it came from.

To restore it, also into a new cluster after the volumes were lost:

1. Start the nodes with the consistent ids they had (`DEFAULT_CONSISTENT_ID`), and copy each node's part back to
   `/app/work/snapshots/` of that node. A node without its part fails the restore ("No snapshot metadatas found for the
   baseline nodes with consistent ids").
2. Stop the applications: those that create their caches on first use, as with the [client library](client.md), would
   create them empty, and the restore refuses caches that exist ("directory is not empty").
3. Destroy the caches that exist, data included: `control.sh --cache destroy --caches <cache>,<cache> --yes`.
4. On one node, run `control.sh --snapshot restore <snapshot> --sync --yes`. Without `--yes`, it waits for a
   confirmation, forever in a script.

### Logging

Logs go to the console (Serilog, `serilog.config.json`, level `Information`); the Docker image writes them as JSON
lines. Other sinks can be added with the usual Serilog settings, e.g., a file: `Serilog__WriteTo__1__Name=File`,
`Serilog__WriteTo__1__Args__path=/app/work/logs/log-.log`, `Serilog__WriteTo__1__Args__rollingInterval=Day`. Unhealthy
probes are not logged: `ignite_node_ready` shows the state.

### Network security

Ignite 2 authenticates thin clients, JDBC and REST, **not nodes**: any host that reaches the discovery (47500) and
communication (47100) ports can join the cluster. Enable `USE_SSL` (nodes then need a certificate that the trust store
trusts) and/or restrict these ports to the cluster's nodes, as the Helm chart's NetworkPolicy does by default. At its
start, the server warns about each such gap in its settings: no TLS, no authentication, REST, or peer loading.

- **Client certificates:** with both `USE_SSL` and `USE_CLIENT_SSL`, nodes and thin clients share one trust store, so a
  client certificate, even one limited to client use, also admits a node, which needs no password. Restrict 47500 and
  47100 as well, or set `SSL_CLIENT_AUTH=false` and issue no client certificates: clients then log in with their
  password over TLS.
- **Secrets:** node attributes, which every node and client sees, contain no environment variables or Java system
  properties; put attributes of your own in `userAttributes` (`SPRING_EXTRA_PROPERTIES_FILE`). Up to Ignite 2.18,
  though, every user can read the passwords of the key and trust stores (`SYS.CONFIGURATION`): use passwords that open
  nothing else, and let nobody but the node read the store files.
- **Update check:** each node asks `https://ignite.apache.org/latest` for the newest Ignite version, at its start
  (sending only its own version) and every hour. `EXTRA_JVM_OPTS=-DIGNITE_UPDATE_NOTIFIER=false` turns this off.

### Authentication

At every start, the server makes `IGNITE_USER_PASSWORD` the password of the `ignite` user. If it is not accepted yet, it
replaces `IGNITE_USER_PREVIOUS_PASSWORD` or the default password `ignite`. If none of them is accepted, or the change
fails, the server stops with exit code `1`, so that no node becomes ready with another password. A password with an
emoji is refused as an invalid setting, as Ignite.NET garbles it ([Names and text](client.md#names-and-text)). Without
`IGNITE_USER_PASSWORD`, or with the default password as its value, that well-known password stays, with a warning.

**Rotating the password:** set both settings. The password belongs to the cluster: the first node that starts with the
new one changes it for all nodes, and clients still using the old one can no longer log in, so change theirs together
with the rollout. Connections that are open already stay, with all their rights, as Ignite checks the password at the
login only: if the old password has leaked, restart the nodes one by one afterward, which closes them.

**First start of a cluster:** the default password is accepted until the first node has changed it: about a second on a
single node, but as long as the cluster waits for `ACTIVATION_MIN_SERVER_NODES` nodes. A client could log in as `ignite`
meanwhile, activate the cluster early, and create a user of its own. Keep the thin client port (10800) reachable only
from the cluster's own pods (in the Helm chart, with `networkPolicy.ingress`; see [Kubernetes](kubernetes.md)) until the
server logs the change. It then also logs an error naming any other user: drop those you did not create (`DROP USER`). A
client that logged in before the change stays connected, and can create a user later: if the port was reachable, restart
the nodes one by one first.

**SQL query history:** the server keeps none by default (`SQL_QUERY_HISTORY_SIZE=0`), because the node that applies a
new password would keep its `ALTER USER` statement there (`SYS.SQL_QUERIES_HISTORY`), readable by every user, until it
restarts. With a history, restart that node after the change.

### Certificate rotation

With SSL, the server watches the key store, trust store and client certificate files (by polling, so updates of mounted
Kubernetes Secrets are seen), also the stores that the `sslContextFactory` of a `-ConfigFile` names. Once they have not
changed for 10 seconds, plus a random delay of up to `SSL_RESTART_MAX_JITTER_IN_SECONDS`, the node restarts gracefully
with the renewed files.

* **The restart waits**, for at most 10 minutes (then the node restarts anyway, with a warning), while it would leave
  partitions without a copy elsewhere: while another node of the baseline is offline, or while this node is still
  catching up after its start (not with `READY_WHEN_REBALANCED=false`). The cluster's last server node does not wait: it
  deactivates the cluster, restarts at once, and activates it again.
* **If the node does not stop** within `GRACEFUL_STOP_TIMEOUT_IN_SECONDS` (for the last server node, counted again once
  the cluster is deactivated), the server exits with `1`, and its container restarts with the renewed files.
* **A file that does not open with its configured password** (e.g., it is cut off) does not restart the node, which
  could not start again: it keeps its previous certificates and logs an error, so alert on errors in the log. The
  certificates themselves are not checked, nor is a store that only Java can open: a warning at the start names it.
* **A new store password** is a new setting, so it needs a rolling restart (e.g., `kubectl rollout restart`).
* **A new CA** must be trusted by every node and client before a node uses it, so renew the trust stores first
  (Upgrading Certificates in Ignite's [documentation](https://ignite.apache.org/docs/latest/security/ssl-tls)).
  Otherwise, restarted and other nodes refuse each other, and an in-memory cluster loses its data.
* **In-memory clusters:** nodes whose certificates are renewed together can still overlap, as a node that has returned
  may still be receiving its partitions, and nodes restarting together lose data. Prefer rolling restarts by Kubernetes
  (e.g., [Reloader](https://github.com/stakater/Reloader)) and set `RESTART_ON_SSL_FILE_CHANGE=false`.

Ignite 2.19 also reloads the stores without a restart: on its own, 7 days before a certificate expires, and on every
node at once with `control.sh --ssl reload`. Open connections keep the previous certificates. An earlier renewal, as
cert-manager makes by default, still restarts the node, unless `RESTART_ON_SSL_FILE_CHANGE=false`.

## Examples

Runs a node with 1 GB of heap and 2 GB of off-heap memory (data and indexes) on the first free discovery port from
47500:

```
dotnet AspNetCore.IgniteServer.dll -OnHeap 1024 -OffHeap 2048 -Cluster "127.0.0.1:47500"
```

`scripts/ignite-run-inmem.sh` runs this from the build output directory. Despite its name, it keeps the data on disk
(`work`), as authentication needs persistence; `ENABLE_AUTHENTICATION=false` keeps it in memory only.

A cluster of two nodes with Docker Compose (`IGNITE_USER_PASSWORD='<password>' docker compose up -d`). Every node needs
its own volume and consistent id; the cluster is activated once both have joined:

```yaml
x-node: &node
  image: ghcr.io/dradoaica/aspnetcore.ignite-server:2.19.0
  restart: unless-stopped
  stop_grace_period: 40s # above SHUTDOWN_TIMEOUT_IN_SECONDS (30)
x-environment: &environment
  IGNITE_USER_PASSWORD: ${IGNITE_USER_PASSWORD:?set a password}
  IGNITE_USER_PREVIOUS_PASSWORD: ${IGNITE_USER_PREVIOUS_PASSWORD:-} # only to change the password
  CLUSTER_ENDPOINTS: ignite-0:47500,ignite-1:47500
  ACTIVATION_MIN_SERVER_NODES: 2

services:
  ignite-0:
    <<: *node
    environment: { <<: *environment, DEFAULT_CONSISTENT_ID: ignite-0 }
    ports: [ "10800:10800", "9464:9464" ]
    volumes: [ "ignite-0:/app/work" ]
  ignite-1:
    <<: *node
    environment: { <<: *environment, DEFAULT_CONSISTENT_ID: ignite-1 }
    volumes: [ "ignite-1:/app/work" ]

volumes:
  ignite-0:
  ignite-1:
```

Before `docker compose down`, deactivate the cluster ([Stopping](#stopping)):
`docker compose exec ignite-0 control.sh --set-state INACTIVE --yes`. Clients on the host reach only `ignite-0`, so turn
[cluster discovery](client.md#options) off in them.

To change the password, pass both: `IGNITE_USER_PASSWORD='<new>' IGNITE_USER_PREVIOUS_PASSWORD='<old>' docker compose up
-d`. This restarts both nodes at once, so the cluster is away meanwhile.

A node with TLS for thin clients, with certificates of your own. In `scripts/ssl`, first set the host name that clients
connect to in `server_key.cnf` (e.g., `DNS.1 = localhost`), then:

```
./ssl.sh
mkdir -p certs && cp -f server.jks trust.jks thin-client-cert.pfx certs/
chmod 600 certs/* && sudo chown 1001 certs/*   # on Linux: the image runs as user 1001
docker run -d --name ignite-tls -p 10800:10800 -p 9464:9464 -v ignite-tls-work:/app/work -v "$PWD/certs:/certs:ro" \
  -e IGNITE_USER_PASSWORD='<password>' -e USE_CLIENT_SSL=true \
  -e SSL_KEY_STORE_FILE_PATH=/certs/server.jks -e SSL_KEY_STORE_PASSWORD=123456 \
  -e SSL_TRUST_STORE_FILE_PATH=/certs/trust.jks -e SSL_TRUST_STORE_PASSWORD=123456 \
  -e SSL_CLIENT_CERTIFICATE_PATH=/certs/thin-client-cert.pfx -e SSL_CLIENT_CERTIFICATE_PASSWORD=123456 \
  ghcr.io/dradoaica/aspnetcore.ignite-server:2.19.0
```

The machines of the clients must trust `ca.crt`; the clients need `UseSsl`, a client certificate (here,
`thin-client-cert.pfx`) and `SslCheckCertificateRevocation=false`, as this CA publishes no revocation list
([TLS errors](client.md#tls-errors)). Change the password `123456` in the script for anything but a test.

To renew the certificates, run the three commands before `docker run` again: the script keeps its CA (`ca.key`, so keep
that file), and the server restarts its node with the new files ([Certificate rotation](#certificate-rotation)).

## Persistent Mode

A persistent cluster has to be activated once its nodes have joined, and records them as its baseline. The server does
this automatically:

* An inactive cluster (a new one, or one that was stopped completely) is activated once `ACTIVATION_MIN_SERVER_NODES`
  server nodes have joined. **Set it to the cluster size:** with a lower one, the partitions that only the missing nodes
  hold are lost until those are back. A last server node that only restarts (e.g., for renewed SSL files) activates the
  cluster again at once.
* The baseline then follows the topology `BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS` after it changed (5 minutes by
  default): a node that restarts within that time keeps its data, which is otherwise moved to the other nodes and back.

In containers, mount a volume at `/app/work` (persistence and WAL) and give every node a unique, stable
`DEFAULT_CONSISTENT_ID`.

Besides the data and its snapshots, plan **4 GB of disk per node for the WAL**, however little data there is: 10
segments of 256 MB and an archive of up to 1 GB. A `-ConfigFile` can make them smaller (`walSegments`, `walSegmentSize`
and `maxWalArchiveSize` of `dataStorageConfiguration`, in bytes). A node that runs out of disk halts (exit code `130`),
and halts again at every start until there is space.

## Configuring Memory

```
  DEFAULT_ON_HEAP_MEMORY       JVM heap
+ 256 MB                       JVM metaspace (max)
+ 240 MB                       JVM code cache (max)
+ DEFAULT_OFF_HEAP_MEMORY      default region: data and indexes (typically 30% on top of the data)
+ checkpoint buffer            off-heap below 1 GB: the smaller of 256 MB and off-heap
                               off-heap from 1 to 8 GB: a quarter of it; above 8 GB: 2 GB
+ 400 MB                       system regions: sysMemPlc, metastoreMemPlc, TxLog, volatileDsMemPlc (100 MB each)
+ ~512 MB                      other overheads (thread stacks, GC, symbols, ...)
```

Caches with a platform cache (`Cache.EnablePlatformCache`, created through a thick client or a server node) also keep
their entries in the .NET heap of each server node.

The JVM starts with its whole heap (`-Xms` = `-Xmx`, pre-touched) and G1. When it runs out of memory, the process ends,
so that the container restarts (`ExitOnOutOfMemoryError`), and a heap dump as large as the heap is left in
`/tmp/heapdump.hprof` (a later one does not overwrite it). `JVM_*` and `EXTRA_JVM_OPTS` adjust all this, e.g.,
`-XX:-HeapDumpOnOutOfMemoryError` or `-XX:HeapDumpPath=<path>`.
