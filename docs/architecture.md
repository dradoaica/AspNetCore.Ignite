# Architecture

The repository builds two things:

* **The server** (`src/AspNetCore.IgniteServer`, the `aspnetcore.ignite-server` image): a .NET host that runs one
  Apache Ignite 2 server node in its own process (Ignite.NET embedded mode, which starts a JVM in the process). It adds
  what running Ignite in containers needs: settings from the environment, validation, health and metrics endpoints,
  password and certificate rotation, cluster activation, and a graceful stop.
* **The client library** (`src/AspNetCore.Ignite`, the `AspNetCore.Ignite` package): a thin client for ASP.NET Core
  applications, with dependency injection, retries and a health check.

## Server components

```mermaid
flowchart TB
    subgraph process["Server process (dotnet AspNetCore.IgniteServer.dll)"]
        program["Program<br/>SIGTERM handling, exit code"]
        cmd["ServerCommandLine<br/>-Cluster, -SpiPort, ..."]
        settings["IgniteServerSettings<br/>Load, Validate"]
        exit["ServerExit"]

        subgraph host["Generic host (Kestrel on MANAGEMENT_PORT when MANAGEMENT_ENABLED)"]
            hosted["IgniteServerHostedService"]
            ssl["SslFileRestarter"]
            watcher["FileChangeWatcher<br/>polling, debounce, jitter"]
            state["IgniteNodeState"]
            health["Health checks<br/>/health/startup, /health/readiness, /health/liveness"]
            metrics["IgniteNodeMetrics<br/>/metrics, OTLP"]
        end

        renderer["SpringConfigRenderer<br/>template to private file"]
        runner["IgniteServerRunner<br/>start, restart, stop"]
        activator["ClusterActivator<br/>activation, baseline"]
        factory["IgniteConfigurationFactory"]
        launcher["INodeLauncher<br/>(Ignition, or a fake in tests)"]
        listeners["RebalanceTracker<br/>LostPartitionsListener<br/>DiscoveryEventListener"]
        password["IgniteUserPasswordManager"]

        subgraph jvm["JVM"]
            node["Ignite server node"]
        end
    end

    cmd --> program
    program --> settings
    program --> host
    hosted --> renderer
    hosted --> runner
    hosted --> ssl
    hosted --> exit
    ssl --> watcher
    ssl -->|"Restart"| runner
    runner --> factory
    runner --> launcher
    launcher --> node
    runner --> listeners
    runner --> activator
    activator --> password
    password -->|"thin client, to its own connector"| node
    node -.->|"events"| listeners
    state --> runner
    health --> state
    metrics --> state
    program -->|"returns"| exit
```

* **`Program`** reads and validates the settings (exit code `1` with every error listed), builds the host and returns
  the exit code of `ServerExit`. It cancels the default SIGTERM handling, so that the host stops the node gracefully.
* **`IgniteServerHostedService`** owns the node for the lifetime of the host. Its constructor renders the Spring
  configuration, creates the runner and logs the security warnings, so an invalid configuration fails the host's start.
  It starts the SSL restarts, stops the node with the host, and turns failures into exit codes.
* **`IgniteServerRunner`** starts the node, has its cluster activated, registers the event listeners, and restarts or
  stops the node on request. One lock guards its lifecycle state (see [Node lifecycle](#node-lifecycle)) and is never
  held while Ignite is called. It starts and stops nodes through `INodeLauncher`, so that tests need no JVM.
* **`ClusterActivator`** activates the cluster of a started node, turns on the baseline auto-adjust, applies
  `IGNITE_USER_PASSWORD`, and deactivates the cluster before its last server node stops. Activation and deactivation
  take turns under a lock of its own, and no activation begins once a stop or restart of the node has begun, so an
  activation never undoes the deactivation of a stopping node. It keeps nothing between runs.
* **`IgniteNodeState`** is what health checks and metrics read: the running node, whether it is started and ready, and
  the caches it rebalances.

## Configuration

```mermaid
flowchart LR
    defaults["Defaults<br/>(IgniteServerSettings)"] --> json["appsettings.json"]
    json --> env["Environment"]
    env --> cmdline["Command line"]
    cmdline --> settings["IgniteServerSettings.Load"]
    settings --> validate{"Validate"}
    validate -->|"errors"| exit1["exit 1"]
    validate -->|"valid"| netconfig["IgniteConfiguration<br/>(IgniteConfigurationFactory)"]
    validate -->|"valid"| spring["Spring XML<br/>(SpringConfigRenderer)"]
    netconfig --> start(["Ignition.Start"])
    spring --> start
```

* Each source overrides the previous one. A list setting (`CLUSTER_ENDPOINTS`, `SQL_SCHEMAS`) comes from one source, the
  one of the highest priority: .NET would otherwise merge the lists of several sources index by index.
* The node is configured twice, and Ignite merges both:
    * **.NET** (`IgniteConfigurationFactory`): the defaults, then a `-ConfigFile`, then the settings
      ([precedence](configuration.md#configuration-file)). It wins for the properties it sets.
    * **Spring XML** (`config/spring-config.xml`, rendered into a private file): what .NET cannot set, i.e., the
      GRACEFUL shutdown policy, no environment variables as node attributes, the Kubernetes IP finder, thin client SSL,
      and the `SPRING_EXTRA_*` fragments. Values are inserted at `{{NAME}}` tokens, XML-escaped; Spring expressions
      (`#{`) are refused.
* Discovery is static (`CLUSTER_ENDPOINTS`, or the node itself) unless `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false`
  without endpoints or `SPI_PORT`: the nodes then find each other through the Kubernetes API.

## Node lifecycle

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Starting: Run
    Idle --> Stopping: Stop before the start
    Starting --> Activating: started
    state Activating {
        [*] --> WaitingForServerNodes: persistent, first activation
        [*] --> Activation: in memory, or reactivation
        WaitingForServerNodes --> Activation: ACTIVATION_MIN_SERVER_NODES joined
    }
    Activating --> Running: cluster active, password applied
    state Running {
        [*] --> CatchingUp
        CatchingUp --> Ready: caught up, or REBALANCE_READINESS_MAX_WAIT_IN_SECONDS passed
    }
    Activating --> Restarting: Restart (no activation)
    Running --> Restarting: Restart (SSL files changed)
    Restarting --> Idle: the node stopped
    Starting --> Stopping: Stop (the node is stopped once started)
    Activating --> Stopping: Stop (no activation)
    Running --> Stopping: Stop (SIGTERM)
    Restarting --> Stopping: Stop, or the restart timed out or its stop threw
    Starting --> Stopping: the node stopped on its own
    Activating --> Stopping: the node stopped on its own
    Running --> Stopping: the node stopped on its own
    Stopping --> Stopped: the node stopped
    Stopped --> [*]
```

The states are the values of `IgniteServerRunner.Phase`; those inside `Activating` and `Running` belong to
`ClusterActivator` and `RebalanceTracker`. `IgniteServerRunner.Transition` refuses any change that the diagram does not
show, except that a `Run` that throws ends in `Stopped` from the phase it is in. When it throws after the node started
(e.g., its activation failed), that node is still up: the hosted service fails the server, and its `Stop` stops the
node. Each start of the node is a `NodeRun`: its node, the signals of its start and stop, and its one stop.

* **Started** (`/health/startup`) once the node has joined the topology, also while its cluster waits for
  `ACTIVATION_MIN_SERVER_NODES`, so that a startup probe does not restart nodes waiting for each other.
* **Ready** (`/health/readiness`) once the cluster was activated and, with `READY_WHEN_REBALANCED`, the node caught up:
  it is in the baseline and has not rebalanced for 10 seconds (`RebalanceTracker`; a cache destroyed meanwhile no longer
  counts). The catch-up advances when readiness is read (the probe, the `node_ready` gauge), because the baseline is
  read from Ignite then. A node is ready anyway `REBALANCE_READINESS_MAX_WAIT_IN_SECONDS` after it runs, and a rebalance
  that started longer ago than that does not delay the end of its catch-up.
* **Restart and stop requests:** a stop always wins over a restart, and a restart is taken by the next start. A request
  during the activation means the cluster is not activated. A stop that throws is handled as one that timed out, but
  `Restart` then throws instead of returning `TimedOut` (`SslFileRestarter` stops the server either way).
* **The graceful stop** (Ignite's GRACEFUL shutdown policy) waits until the node's partitions have copies on other
  nodes, within `GRACEFUL_STOP_TIMEOUT_IN_SECONDS`, which includes the start of a node that is still starting. No node
  can take over from the cluster's last server node, so that node deactivates the cluster first and stops at once; after
  a restart, it activates the cluster again without waiting for others.
* **A node that stops on its own** (e.g., segmented from the cluster) stops the server with exit code `1`, and its
  container restarts.

What each call does in each phase. Every node is stopped once: a later stop or restart waits for the stop that already
began. `Run` returns only once its node has stopped, so two nodes never run at once.

| Phase        | `Restart(timeout)`                                                                                                                                    | `Stop(timeout)`                                                                                                                            | The node stops on its own                    |
|--------------|-------------------------------------------------------------------------------------------------------------------------------------------------------|--------------------------------------------------------------------------------------------------------------------------------------------|----------------------------------------------|
| `Idle`       | `NotRunning`                                                                                                                                          | Goes to `Stopping`; `Run` starts no node. Returns true.                                                                                    | –                                            |
| `Starting`   | `NotRunning`: the node may have read the old files, so `SslFileRestarter` asks again later                                                            | Goes to `Stopping`, waits for the start, then stops the node. False if the start outlasts the timeout; `Run` still stops the node once started. | Goes to `Stopping`, seen even before the start returns; `Run` returns false |
| `Activating` | Goes to `Restarting`: the cluster is not activated, the node stops, and `Run` starts it again                                                          | Goes to `Stopping`: an activation not yet begun is skipped, one in progress ends first; then the graceful stop    | Goes to `Stopping`; `Run` returns false (exit code `1`) |
| `Running`    | Goes to `Restarting`: the node stops (the last server node deactivates the cluster first) and `Run` starts it again. `TimedOut`, or a stop that throws, goes to `Stopping` instead | Goes to `Stopping`: the graceful stop (the last server node deactivates the cluster first)                                                | Goes to `Stopping`; `Run` returns false (exit code `1`) |
| `Restarting` | `NotRunning`                                                                                                                                          | Goes to `Stopping`: waits for the restart's stop, and `Run` starts no node again                                                          | Part of the restart: `Run` starts it again   |
| `Stopping`   | `NotRunning`                                                                                                                                          | Waits for the stop in progress                                                                                                             | –                                            |
| `Stopped`    | `NotRunning`                                                                                                                                          | Returns true at once                                                                                                                       | –                                            |

[`docs/tlaplus/ServerLifecycle`](tlaplus/README.md) models this table as a TLA+ spec: TLC checks every interleaving of
these calls, the node's own stop and the stop tasks (two nodes never run at once, a requested stop is never undone, a
node is stopped once, and a stop always ends the run).

`Dispose` requests a stop like `Stop`, and stops a node that is still running with its jobs cancelled, waiting at most
`GRACEFUL_STOP_TIMEOUT_IN_SECONDS`. It does not wait for a stop that began earlier: that node stops with the process.

### Certificate rotation

```mermaid
sequenceDiagram
    participant files as SSL files (e.g., a Secret)
    participant watcher as FileChangeWatcher
    participant restarter as SslFileRestarter
    participant runner as IgniteServerRunner
    participant node as Ignite node

    files->>watcher: change (polling)
    Note over watcher: debounce 10 s,<br/>then a random delay up to SSL_RESTART_MAX_JITTER_IN_SECONDS
    watcher->>restarter: OnFilesChanged
    alt node starting
        restarter->>watcher: ask again after the delay
    else a file does not open with its password
        restarter->>restarter: log an error: the node keeps running with the previous files
    else a baseline node offline (not for the last server node), or this node catching up (for at most 10 minutes)
        restarter->>watcher: ask again after the delay
    else node running
        restarter->>runner: Restart(GRACEFUL_STOP_TIMEOUT_IN_SECONDS)
        runner->>node: graceful stop (the last server node deactivates the cluster first)
        alt stopped within the timeout
            node-->>runner: Stopped
            runner->>node: start again, with the renewed files
        else the stop timed out
            runner-->>restarter: TimedOut
            restarter->>restarter: fail (exit 1): the container restarts with the renewed files
        end
    end
```

### Exit codes

See [Configuration](configuration.md#exit-codes) for their meaning. `ServerExit` keeps the first cause: a failure stops
the server, and that stop is then not graceful either.

## Cluster maintenance on the node

* **Activation and baseline** (`ClusterActivator`): see [Persistent Mode](configuration.md#persistent-mode). A
  persistent cluster records its baseline on its first activation, so it waits for `ACTIVATION_MIN_SERVER_NODES`.
* **Password** (`IgniteUserPasswordManager`): the node connects as a thin client to its own connector, at the address
  and port it bound (loopback, unless a `-ConfigFile` binds the connector to one address; a host name only when it
  resolves to an address of this machine), never to other nodes, which would receive the password too. It runs `ALTER
  USER` through a temporary cache of its own, trying the most likely current password first (the default one on a new
  cluster, `IGNITE_USER_PREVIOUS_PASSWORD` otherwise); a password another node applied first counts as applied. A
  password that cannot be applied fails the run
  ([ADR-0010](adrs/0010-node-applies-the-user-password-through-its-own-connector.md)).
* **Lost partitions** (`LostPartitionsListener`): every node logs the losses that Ignite reports to it. The oldest
  server node asks Ignite which partitions are lost (after its start, each batch of reported losses and each topology
  change), as Ignite reports none to a node that was not listening yet, and resets them: in a persistent cluster once a
  node that owns them returns (cache by cache, when Ignite refuses them together), in an in-memory one after dropping
  the departed nodes from the baseline, so that data is gone.

## Client library

```mermaid
flowchart LR
    app["ASP.NET Core application"] -->|"AddIgnite()"| manager["IgniteManager<br/>(IIgniteManager)"]
    hc["IgniteHealthCheck"] --> manager
    manager -->|"one shared connection attempt,<br/>ConnectRetryCount"| client["Ignite thin client"]
    client -->|"RetryLimit, partition awareness,<br/>cluster discovery"| cluster["Ignite cluster<br/>(port 10800)"]
```

* `IgniteManager` connects on first use, not when it is resolved. Concurrent callers share one connection attempt, and
  the next call retries a failed one.
* Retries happen at three levels, each for its own failures: the connection (`ConnectRetryCount`), the operations of
  `IgniteManager` once connected (`OperationRetryCount`, transient failures only), and the reads of the thin client
  itself (`RetryLimit`).

## Where to change what

| To change                                    | Look at                                                         |
|----------------------------------------------|-----------------------------------------------------------------|
| A setting (name, default, validation)        | `IgniteServerSettings*.cs`, then `docs/configuration.md`        |
| How a setting configures the node            | `IgniteConfigurationFactory.cs`, or `config/spring-config.xml`  |
| Start, restart and stop                      | `IgniteServerRunner.cs`, `NodeRun.cs` (tests: `IgniteServerLifecycleTests`, `NodeRunTests`; spec: `ServerLifecycle.tla`) |
| Cluster activation and the baseline          | `ClusterActivator.cs`                                           |
| Host integration, exit codes                 | `IgniteServerHostedService.cs`, `ServerExit.cs`, `Program.cs`   |
| Certificate rotation                         | `SslFileRestarter.cs`, `Utils/FileChangeWatcher.cs`, `Utils/SslStore.cs` |
| Health and metrics                           | `Management/`                                                   |
| A log message the integration tests wait for | the message, and `ServerLog.cs` of the integration tests        |
| The client library                           | `src/AspNetCore.Ignite`, then `docs/client.md`                  |
