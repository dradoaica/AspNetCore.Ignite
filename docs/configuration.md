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

Option names are case-sensitive. Every option has a [setting](#settings) of the same meaning, so it can also be
given as an environment variable.

The default configuration uses the default parameters of the Ignite environment. A configuration file (`-ConfigFile`,
Ignite.NET XML) is applied over it: the properties the file sets override the defaults, the others (JVM options,
timeouts, event types, ...) stay; a nested element (e.g., `dataStorageConfiguration`) replaces the default one as a
whole. Use it for caches, binary, SQL or transaction configuration, etc. The settings are applied after the file, so a
setting with a default replaces what the file sets for the same property; set these as settings, not in the file:
`DEFAULT_ON_HEAP_MEMORY` (`jvmInitialMemoryMb`, `jvmMaxMemoryMb`), `DEFAULT_OFF_HEAP_MEMORY` and `PAGE_EVICTION_MODE`
(the default data region), `ENABLE_OFF_HEAP_METRICS`, the `METRICS_*` frequencies, `SQL_QUERY_HISTORY_SIZE` (empty keeps
the file's value), `ENABLE_AUTHENTICATION` (on by default; it only ever turns authentication, and with it persistence,
on), `PEER_ASSEMBLY_LOADING`, `USE_SSL` (when on), and the static discovery (unless the node uses Kubernetes discovery).
An `ipFinder` in the file is used only with `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false` and no `CLUSTER_ENDPOINTS`: by
default, the node uses its own address instead, so nodes that share the file do not find each other, and the server
warns about it. The discovery port and address the file sets stay (`localPort`, `localAddress`, `localhost`).
The settings that apply only when set (e.g., the timeouts and thread pools below) leave the file's value. The JVM
options and event types the server needs stay even when the file sets `jvmOptions` or `includedEventTypes`: the
`--add-opens` options of Java 17, `-Xrs`, and the events (discovery, rebalancing, stopped caches) that readiness and the
reset of lost partitions depend on. With `USE_CLIENT_SSL`, the file must not set a `clientConnectorConfiguration` (e.g.,
a port): Ignite.NET's has no SSL properties and would turn SSL off on the thin client port, so the server refuses to
start (exit code `1`). There are two predefined configuration files available in `config` folder:

* `default-config.xml` - this is minimal configuration for running memory only Ignite server.
* `persistent-config.xml` - this is minimal configuration for running persistent Ignite server.

The server runs on the .NET Generic Host: SIGTERM/CTRL+C stop the node gracefully. The `GRACEFUL` shutdown policy
waits until other nodes hold copies of the node's partitions, which never happens when the whole cluster stops; after
`GRACEFUL_STOP_TIMEOUT_IN_SECONDS` an error is logged and the node stops with the process (persistent nodes recover
from the WAL on the next start). The cluster's last server node deactivates the cluster first and stops at once (the
next start activates it again); to stop several nodes at once (e.g., `helm uninstall`), deactivate the cluster first
(`control.sh --set-state INACTIVE --yes`).

A persistent cluster that is deactivated and activated again while its nodes keep running needs them restarted
afterward, one after another. Until then, Ignite (up to 2.19 at least) does not slow down writers that are faster than
the disk, and a heavy load, such as a rebalance, can halt a node (exit code `130`).

Docker kills a container that has not stopped within a limit of its own, 10 seconds at most by default: too short for a
node that waits for those copies. For a cluster on Docker, set it above `SHUTDOWN_TIMEOUT_IN_SECONDS`, with
`docker run --stop-timeout` or `stop_grace_period` in Compose.

### Exit codes

| Exit code | Meaning                                                                                                            |
|-----------|--------------------------------------------------------------------------------------------------------------------|
| `0`       | Stopped gracefully (SIGTERM/CTRL+C).                                                                               |
| `1`       | Invalid arguments or settings, failed start, or the Ignite node stopped unexpectedly.                              |
| `2`       | Stopped, but not within `GRACEFUL_STOP_TIMEOUT_IN_SECONDS`, or its stop failed: the node stopped with the process. |
| `3`       | The JVM ran out of memory, usually of heap: raise `DEFAULT_ON_HEAP_MEMORY`.                                        |
| `130`     | Ignite halted the JVM, and so the process, on a critical failure (e.g., a full data region, or a full disk).       |

A password that cannot be applied (see [Authentication](#authentication)) is a failed start. The exit codes `3` and
`130` end the process before the server can set its own code: `3` comes from the JVM (`ExitOnOutOfMemoryError`), `130`
from Ignite, whose failure handler halts the JVM on a critical error (e.g., `IgniteOutOfMemoryException` of a data
region, or no space left for the [WAL](#persistent-mode)).

## Settings

Settings have the defaults below, overridden by `appsettings.json` (empty as shipped), by environment variables of the
same name, and by the command line options. An empty setting (e.g., `SSL_PROTOCOL=`) is not set: its default applies,
unless its description says otherwise.

### Node, memory and discovery

- `CONFIG_FILE` (option `-ConfigFile`, default _(empty)_): XML configuration file.
- `DEFAULT_ON_HEAP_MEMORY` / `DEFAULT_OFF_HEAP_MEMORY` (option `-OnHeap` / `-OffHeap`, default `1024` / `2048`): Memory
  (MB), see [Configuring Memory](#configuring-memory).
- `SPI_PORT` (option `-SpiPort`, default _(Ignite default)_): Discovery port.
- `CLUSTER_ENDPOINTS` (option `-Cluster`, default _(empty)_): Static discovery endpoints: comma-separated, in several
  `-Cluster` options, or in `CLUSTER_ENDPOINTS__0`, `CLUSTER_ENDPOINTS__1`, ... The list of the source of the highest
  priority replaces the others (e.g., `-Cluster` the whole list of the environment), as for `SQL_SCHEMAS`.
- `USE_TCP_DISCOVERY_STATIC_IP_FINDER` (default `true`): Use the local address (and `SPI_PORT`) as the static discovery
  endpoint when no cluster endpoints are given. Set it to `false` for Kubernetes discovery (with neither
  `CLUSTER_ENDPOINTS` nor `SPI_PORT`), which needs `K8S_NAMESPACE` and `K8S_SERVICE_NAME`. With `false`, the server
  refuses `SPI_PORT` without `CLUSTER_ENDPOINTS`: the discovery would fall back to multicast and find no other node.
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
  before following it: `300` with persistence (a restarted node returns with its data, which is then not moved away and
  back), `30` without.
- `READY_WHEN_REBALANCED` / `REBALANCE_READINESS_MAX_WAIT_IN_SECONDS` (default `true` / `600`): After its start, the
  node is ready only once it holds its data: it is in the baseline and has received the partitions of its caches (at
  most this long), so rolling restarts wait for the data before stopping the next node. Later rebalances (e.g., after
  another node left) do not make it unready. It does not wait for caches with `eventsDisabled`, which only
  `SPRING_EXTRA_PROPERTIES_FILE` or a Java node can create: Ignite reports no rebalance of them.
- `AUTO_RESET_LOST_PARTITIONS` (default `true`): Reset lost partitions automatically so caches stay usable: an in-memory
  cluster first drops the departed nodes from the baseline (**the lost data is not recovered**); a persistent one resets
  them once a node that owns them returns, with the data its disk still has. This includes the partitions that were lost
  when the cluster was activated, before all its nodes were back. A loss while the node runs is logged as an error,
  whatever this setting.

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
- `SQL_QUERY_HISTORY_SIZE` (default `0`): SQL queries each node keeps in `SYS.SQL_QUERIES_HISTORY`; none by default,
  so that no password stays there (see [Authentication](#authentication)); empty for Ignite's default (1000).
- `PEER_CLASS_LOADING_ENABLED` (default `false`): Java peer class loading (Zero Deployment); like peer assembly loading,
  it runs code of other nodes.
- `PEER_ASSEMBLY_LOADING` (default `false`): Load .NET assemblies sent by other nodes (and so run their code); only for
  trusted clusters.
- `REST_ENABLED` (default `false`): Start the REST API (Jetty 12.1, port 8080) and the TCP binary protocol (port 11211);
  both are unencrypted, so keep REST off unless needed.

### Authentication and SSL

- `ENABLE_AUTHENTICATION` (default `true`): Enables authentication (implies persistence).
- `IGNITE_USER_PASSWORD` (default _(empty)_): Password of the default `ignite` user (see
  [Authentication](#authentication)).
- `IGNITE_USER_PREVIOUS_PASSWORD` (default _(empty)_): The current password, when rotating it to `IGNITE_USER_PASSWORD`.
- `USE_SSL` (default `false`): Enables SSL between nodes; requires `SSL_KEY_STORE_FILE_PATH` and
  `SSL_TRUST_STORE_FILE_PATH`. The server refuses to start while one of the SSL files does not exist.
- `USE_CLIENT_SSL` (default `false`): Enables SSL (with client certificates) for thin clients; requires the key and
  trust stores and, with `SSL_CLIENT_AUTH`, `SSL_CLIENT_CERTIFICATE_PATH`.
- `SSL_KEY_STORE_FILE_PATH` / `SSL_KEY_STORE_PASSWORD` (default _(empty)_): The node's key store (its certificate and
  private key) and its password (empty when not set).
- `SSL_TRUST_STORE_FILE_PATH` / `SSL_TRUST_STORE_PASSWORD` (default _(empty)_): The trust store (the certificates the
  node trusts, e.g., the CA of the other nodes and of the thin clients) and its password (empty when not set).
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
  expire time and the update frequency must be positive.
- `OTEL_EXPORTER_OTLP_ENDPOINT` (default _(empty)_): With the management endpoints (`MANAGEMENT_ENABLED`), pushes the
  instruments of `/metrics` (meter `Ignite`, e.g., `node_ready`) to an OpenTelemetry collector too, as the other
  `OTEL_*` settings say (e.g., `OTEL_EXPORTER_OTLP_PROTOCOL`, or `OTEL_SERVICE_NAME`, by default
  `aspnetcore-ignite-server`). Those for metrics only (`OTEL_EXPORTER_OTLP_METRICS_*`) have no effect.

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
  30000 / 60000 / 10000); the client one must not be less than `METRICS_UPDATE_FREQUENCY_IN_SECONDS`.
- `PUBLIC_THREAD_POOL_SIZE`, `SYSTEM_THREAD_POOL_SIZE`, `QUERY_THREAD_POOL_SIZE`, `SERVICE_THREAD_POOL_SIZE`,
  `STRIPED_THREAD_POOL_SIZE`, `DATA_STREAMER_THREAD_POOL_SIZE`: Thread pool sizes.
- `STORAGE_PATH` / `WAL_PATH` / `WAL_ARCHIVE_PATH`: Data and indexes, WAL and WAL archive directories (dedicated volumes
  recommended; for their size, see [Persistent Mode](#persistent-mode)); default under `/app/work`.
- `WAL_COMPACTION_ENABLED` / `WAL_MODE`: WAL archive compaction; WAL mode (`Fsync`, `LogOnly`, `Background`, `None`).

Invalid settings are reported at startup (exit code `1`).

The keystores in `config/` (`server.jks`, `trust.jks`, `thin-client-cert.pfx`, password `123456`) are **samples for
local development and tests only**: they are copied to the output of Debug builds (and used by `launchSettings.json`),
but are not part of Release builds or the Docker image. Mount your own certificates and point the `SSL_*` settings at
them; `scripts/ssl/ssl.ps1` generates such a set (CA, key store, trust store, client certificate) for your host names.

### Management (health and metrics)

With `MANAGEMENT_ENABLED` (the default), the server listens on `MANAGEMENT_PORT` (9464):

- `/health/liveness`: `200` while the process runs (liveness probe).
- `/health/startup`: `200` once the node runs, also while it waits for activation (startup probe).
- `/health/readiness`: `200` when the node is running, its cluster was activated and, after its start, it holds its
  data (`READY_WHEN_REBALANCED`); `503` while starting, waiting for activation, joining the baseline, receiving its
  data, restarting or stopping (readiness probe). Later rebalances do not make a ready node unready, so the cluster
  stays reachable while it rebalances. Neither does a later deactivation of the cluster: `ignite_cluster_active` shows
  it.
- `/metrics`: Prometheus metrics: `ignite_node_*` (heap, CPU, threads, jobs, traffic), `ignite_cluster_*` (active,
  server and baseline nodes, lost partitions), `ignite_data_region_*` (off-heap, RAM, checkpoint buffer, dirty pages,
  fill factor, evictions; by `region`), `ignite_cache_local_entries`, `ignite_cache_lost_partitions` and
  `ignite_cache_rebalancing` (by `cache`), `ignite_node_rebalancing_caches`, the health checks, and the .NET runtime.
  The node is read once per scrape. It has no metrics for a destroyed cache nor, while its cluster is inactive, for any
  cache or for `ignite_cluster_lost_partitions`. `/metrics` still repeats the last values of such metrics for 5 minutes
  (OTLP does not), so an alert on them ends that much later.

The endpoints only read, and need no credentials, so that probes and Prometheus reach them: they serve plain HTTP on
all interfaces. `/metrics` shows the cluster's topology and cache names (label `cache`); where that matters, admit
only the monitoring to the port (the Helm chart's `networkPolicy.ingress`, or a NetworkPolicy of your own, see
[Kubernetes](kubernetes.md)).

### Control utility

The image contains Ignite's control utility (`control.sh`, on the path). It connects to the node of its container with
the node's own credentials (`IGNITE_USER_PASSWORD`) and, with `USE_CLIENT_SSL`, its key and trust stores, unless
`--user` and `--password`, or `--keystore` and `--truststore` (with their `-password` and `-type` options), are given.
It passes the node's passwords to the JVM in an argument file (in `TMPDIR` or `/tmp`, else `/dev/shm`; readable by its
user only, removed afterward), not on the command line, which every process can read; the ones given on its own command
line stay there:

```
control.sh --state
control.sh --baseline
control.sh --cache reset_lost_partitions <cache>
control.sh --snapshot create <snapshot> --sync
```

A snapshot is a consistent copy of the persistent caches, taken on every node into `/app/work/snapshots` (the data
volume): copy it elsewhere for backups (e.g., `kubectl cp`), and restore it with `control.sh --snapshot restore
<snapshot>` (into caches that do not exist). The control utility runs in a JVM of its own (heap up to 256 MB); where the
memory of the node's container is tight, run it in another container of the image (`--host` and `--port` select the
node).

### Logging

Logs go to the console (Serilog, `serilog.config.json`, level `Information`); the Docker image writes them as JSON
lines (`RenderedCompactJsonFormatter`). Other sinks can be added with the usual Serilog settings, e.g., a file:
`Serilog__WriteTo__1__Name=File`, `Serilog__WriteTo__1__Args__path=/app/work/logs/log-.log`,
`Serilog__WriteTo__1__Args__rollingInterval=Day`. Unhealthy probes are not logged, as every node is unhealthy until it
is ready: `ignite_node_ready` shows the state.

### Network security

Ignite 2 authenticates thin clients, JDBC and REST, not nodes: any host that reaches the discovery (47500) and
communication (47100) ports can join the cluster. Enable `USE_SSL` (nodes then need a certificate trusted by the trust
store) and/or restrict these ports to the cluster's nodes, as the Helm chart's NetworkPolicy does by default; the
server warns when `USE_SSL` is off. Without `USE_CLIENT_SSL`, thin clients send their passwords unencrypted; the server
warns about that too when authentication is on. Peer assembly loading (`PEER_ASSEMBLY_LOADING`) and Java peer class
loading (`PEER_CLASS_LOADING_ENABLED`) let any node run code on the others, so they are off by default, and the server
warns when one is on.

The node attributes, which every node and client sees, contain no environment variables or Java system properties
(Ignite's `includeProperties` is empty), so secrets passed as environment variables (e.g., `IGNITE_USER_PASSWORD`) do
not leave the node that way; attributes of your own go in `userAttributes` (`SPRING_EXTRA_PROPERTIES_FILE`). Up to
Ignite 2.18, though, every user who can log in reads the passwords of the key and trust stores with SQL, in the system
view `SYS.CONFIGURATION` (with `USE_SSL` or `USE_CLIENT_SSL`; Ignite 2.19 hides them): use a password that opens
nothing else, and let nobody but the node read the store files.

Each node asks `https://ignite.apache.org/latest` for the newest Ignite version, at its start (sending only its own
version) and every hour. `EXTRA_JVM_OPTS=-DIGNITE_UPDATE_NOTIFIER=false` turns this off, e.g., in a cluster without
internet access.

### Authentication

With authentication enabled, every start makes `IGNITE_USER_PASSWORD` the password of the `ignite` user: nothing
happens when it is already accepted; otherwise it replaces `IGNITE_USER_PREVIOUS_PASSWORD` (to rotate the password,
set both) or the default password `ignite` (first start). If none of them is accepted, or the change fails, the
server stops with exit code `1`, so that no node becomes ready with another password, such as the default one. A
password with an emoji is refused as an invalid setting: Ignite.NET garbles it, so it could not be applied ([Names and
text](client.md#names-and-text)). Without `IGNITE_USER_PASSWORD`, or with the default password as its value, that
well-known password is kept and a warning is logged.

The password belongs to the cluster: the first node that starts with a new `IGNITE_USER_PASSWORD` changes it for all
nodes, and clients still using the old one fail from then on. Change the clients' password together with the rollout
(the nodes accept the new one as soon as the first restarted node applied it). Nodes that start together apply it at
the same time; a password another node applied first counts as applied.

On a new cluster, the default password is accepted from the activation until the first node has changed it, a moment
later, while the thin client port (10800) is already open: a client that reaches it then could log in as `ignite` and
create a user of its own. For the first start of a cluster, keep port 10800 reachable only from the cluster's own pods
(in the Helm chart, a `networkPolicy.ingress` rule for 10800; see [Kubernetes](kubernetes.md)), and open it once the
password has been changed (the server logs it). Whenever the server changes the password from the default one, it also
lists the cluster's users and logs an error naming any other than `ignite`: they were created while the default
password was accepted, so drop those you did not create (`DROP USER`).

The node that applies a new password would keep its `ALTER USER` statement, password included, in its SQL query
history (`SYS.SQL_QUERIES_HISTORY`) until it restarts, and Ignite lets every authenticated user read that view: the
server keeps no SQL history by default (`SQL_QUERY_HISTORY_SIZE=0`). With a history, restart that node after the
change.

### Certificate rotation

When SSL is enabled, the key store, trust store and client certificate files are watched, also the stores that the
`sslContextFactory` of a `-ConfigFile` names (by polling, so changes of mounted Kubernetes secrets are seen too). Once
they have not changed for 10 seconds, plus a random delay of up to `SSL_RESTART_MAX_JITTER_IN_SECONDS`, the node
restarts gracefully and picks up the renewed certificates (a node that is still starting may have read the previous
files: the change is handled again after the same delay, once it has started). The cluster's last server node
deactivates the cluster first, so it restarts at once, and activates it again. A node that cannot stop gracefully within
`GRACEFUL_STOP_TIMEOUT_IN_SECONDS` (the `GRACEFUL` shutdown policy waits until its partitions have copies on other
nodes, e.g., while another node restarts) makes the server exit with `1` instead, and its container restarts with the
renewed files.

A restart also waits while it would leave some partitions without a copy elsewhere: while a node of the baseline is
offline (e.g., another node restarting for its renewed files) and other server nodes are online, or while this node is
still catching up after its start (`READY_WHEN_REBALANCED`). The cluster's last server node does not wait. The change
is then handled again after the same delay, for at most 10 minutes; after that, the node restarts anyway, with a
warning, so that certificates are rotated even while a node is gone for good.

A node does not restart when a renewed file cannot be opened with its configured password (e.g., it is cut off, or has
another password): it could not start again, and neither could the other nodes with the same file. It logs an error
("SSL files changed, but … cannot be opened with the configured password") and keeps its previous certificates until the
file is repaired: alert on errors in the log. A new password for a store is a new setting, so it needs a rolling
restart (e.g., `kubectl rollout restart`). The certificates themselves are not checked.

The jitter and this wait spread the restarts of nodes whose certificates are renewed at the same time (e.g., by
cert-manager), but they do not guarantee that they do not overlap: a node that has returned may still be receiving its
partitions. For in-memory clusters, where nodes restarting together lose data,
prefer rolling restarts by Kubernetes (e.g., [Reloader](https://github.com/stakater/Reloader)) and set
`RESTART_ON_SSL_FILE_CHANGE=false`.

Ignite 2.19 also reloads the key and trust stores without a restart: on its own, 7 days before a certificate expires
(automatic reload, on by default; the server's settings cannot turn it off), and on every node at once with
`control.sh --ssl reload`. Connections already open keep the previous certificates. A renewal that arrives earlier
(cert-manager renews at two thirds of a certificate's lifetime by default) still restarts the node, unless
`RESTART_ON_SSL_FILE_CHANGE=false`; then the nodes load it once it is due, or when `control.sh --ssl reload` runs.
Either way, every peer must trust a new certificate before a node uses it: renew the trust stores first when the
issuer changes (Ignite's [SSL/TLS documentation](https://ignite.apache.org/docs/latest/security/ssl-tls), Upgrading
Certificates).

## Examples

* Runs the server locally with the specified amount of memory. It uses 1G of on-heap memory (for computation and
  queries) and 2G of off-heap memory (data and indexes). It uses default settings, e.g., the Spi port will be the first
  available port starting from 47500.

```
dotnet AspNetCore.IgniteServer.dll -OnHeap 1024 -OffHeap 2048 -Cluster "127.0.0.1:47500"
```

`scripts/ignite-run-inmem.cmd` runs this from the build output directory on Windows. Despite the script's name, the
node keeps its data on disk (`work`, next to the server), as authentication needs persistence:
`ENABLE_AUTHENTICATION=false` keeps the data in memory only.

## Persistent Mode

If the server is run in persistent mode, the situation is slightly more complicated and depends on whether the cluster
is run for the first time or it is resumed. It is because, for running a cluster with persistence enabled, Ignite needs
to form a topology before the cluster is activated.
If the cluster is created for the first time, the cluster has to be activated when it reaches the required topology. The
cluster records the topology information, which is used when the cluster is resumed.

The server does this automatically: an inactive persistent cluster, a new one or one that was stopped completely (its
last server node deactivates it when it stops), is activated once `ACTIVATION_MIN_SERVER_NODES` server nodes have
joined (set it to the cluster size: with a lower one, the partitions that only the missing nodes hold are lost until
those are back), while a resumed cluster that is already active is left as is. The last server node of a cluster that
restarts (e.g., for renewed SSL files) activates it again at once, whatever the number of server nodes.
Afterward, baseline auto-adjust (`BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS`) keeps the baseline in sync with the
topology, 5 minutes after it changed by default: a node that restarts within that time keeps its place in the baseline
and its data, which is otherwise moved to the other nodes (and back once the node returns).

In containers, mount a volume at `/app/work` (persistence and WAL) and give every node a unique, stable
`DEFAULT_CONSISTENT_ID`.

Besides the data and its snapshots, plan 4 GB of disk per node for the WAL, however little data there is: 10 segments of
256 MB and an archive of up to 1 GB. A `-ConfigFile` can make them smaller (`walSegments`, `walSegmentSize` and
`maxWalArchiveSize` of `dataStorageConfiguration`, in bytes). A node that runs out of disk halts (exit code `130`), and
halts again at every start until there is space.

## Configuring Memory

```
memory calculation: ON_HEAP_MEMORY (JVM Heap max size)
    + 256MB (JVM Metaspace max size)
    + 240MB (JVM ReservedCodeCache size)
    + OFF_HEAP_MEMORY (default region max size; data + indexes (basic use cases will add a 30% increase on top of data))
    + MIN(256MB, OFF_HEAP_MEMORY) (OFF_HEAP_MEMORY < 1 GB)
        || OFF_HEAP_MEMORY/4 (OFF_HEAP_MEMORY between 1 GB and 8 GB)
        || 2GB (OFF_HEAP_MEMORY > 8 GB) 
            (default region checkpointing buffer size)
    + 100MB (sysMemPlc region max size) 
    + 100MB (metastoreMemPlc region max size) 
    + 100MB (TxLog region max size) 
    + 100MB (volatileDsMemPlc region max size)
    + ~512MB (other overheads; e.g., thread stacks, GC, symbols, etc.)
```

Caches with a platform cache (`Cache.EnablePlatformCache`, created through a thick client or a server node) also keep
their entries in the .NET heap of each server node.

The JVM starts with its whole heap (`-Xms` = `-Xmx`, pre-touched) and the options of the Ignite chart: G1
(`MaxGCPauseMillis=200`, string deduplication), `ExitOnOutOfMemoryError` (an out-of-memory JVM ends the process, so the
container restarts instead of running half-dead) and a heap dump in `/tmp/heapdump.hprof` (as large as the heap; the
first one stays, as the JVM does not overwrite it). `JVM_*` and `EXTRA_JVM_OPTS` adjust them, e.g.,
`-XX:-HeapDumpOnOutOfMemoryError` or `-XX:HeapDumpPath=<path>`.
