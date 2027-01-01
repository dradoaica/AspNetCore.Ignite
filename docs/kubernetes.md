# Kubernetes

The [Helm chart](https://github.com/dradoaica/helm-charts/tree/main/charts/aspnetcore-ignite-server) runs the server as
a StatefulSet and follows this page by default, but leaves `ACTIVATION_MIN_SERVER_NODES`, the `helm` timeout and the
alerts to you. In any deployment:

**Discovery and identity**

* Set `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false`, `K8S_NAMESPACE` and `K8S_SERVICE_NAME` (a headless Service of the
  pods), so that the pods find each other through the Kubernetes API. By default, each node only knows itself, so every
  pod would form a cluster of its own.
* Give each pod a unique, stable `DEFAULT_CONSISTENT_ID` (e.g., the pod name) and, with persistence, a volume at
  `/app/work`, with [4 GB for the WAL](configuration.md#persistent-mode) besides the data.

**Start**

* With persistence, set `ACTIVATION_MIN_SERVER_NODES` to the number of replicas (`env.ACTIVATION_MIN_SERVER_NODES` in
  the chart), so that a cluster does not start without the partitions of nodes still starting. Until they have joined,
  no pod is ready, and thin clients cannot connect through the Service.
* Then also start the pods in parallel (`podManagementPolicy: Parallel`): with `OrderedReady`, the first pod waits for
  the others, which never start.
* Probe `/health/startup`, `/health/liveness` and `/health/readiness` on port 9464 (and scrape `/metrics`).

**Stop and rolling restarts**

* A graceful stop waits until the node's partitions have copies on other nodes: set `GRACEFUL_STOP_TIMEOUT_IN_SECONDS`
  (e.g., 240) below `SHUTDOWN_TIMEOUT_IN_SECONDS` (e.g., 270) below `terminationGracePeriodSeconds` (e.g., 300).
* Set the `--timeout` of `helm upgrade --wait` above its 5 minute default (e.g., `60m` for 5 nodes): a rolling restart
  waits for each node to receive its data, up to `REBALANCE_READINESS_MAX_WAIT_IN_SECONDS` (10 minutes) per node.
* A pod that is away longer than `BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS` (300 s with persistence) leaves the baseline,
  and its data is moved to the others and back. A new pod (scale-out) is ready once it has joined the baseline, after
  the same time, and received its data.
* Before stopping all pods at once (`helm uninstall`, scaling to 0), deactivate the cluster:
  `kubectl exec <pod> -- control.sh --set-state INACTIVE --yes`. Otherwise its last nodes wait for each other until the
  timeout and stop uncleanly (a single node deactivates it by itself). Scale to 0 right away: a pod that restarts
  activates the cluster again. If you activate it again instead, run `kubectl rollout restart` afterward
  ([why](configuration.md#stopping)).

**Failures and security**

* Spread the pods across Kubernetes nodes (a soft `topologySpreadConstraints` by `kubernetes.io/hostname`), and add a
  PodDisruptionBudget (`maxUnavailable: 1`), so that a failure takes few copies of the same partitions, and drains evict
  one node at a time.
* Set up [alerts](#alerts) on data loss and missing nodes, and know what to do when
  [a persistent node never returns](#a-persistent-node-that-never-returns).
* Enable `USE_SSL` and/or restrict the cluster ports with a NetworkPolicy, as the chart does by default
  (`networkPolicy.create`, narrowed with `networkPolicy.ingress`), for example:

```yaml
apiVersion: networking.k8s.io/v1
kind: NetworkPolicy
metadata:
  name: aspnetcore-ignite-server
spec:
  podSelector:
    matchLabels:
      app.kubernetes.io/name: aspnetcore-ignite-server
  policyTypes: [Ingress]
  ingress:
    # discovery and communication: the cluster's own pods only
    - from:
        - podSelector:
            matchLabels:
              app.kubernetes.io/name: aspnetcore-ignite-server
      ports:
        - port: 47500
        - port: 47100
    # thin clients and management (narrow "from" to the client and monitoring namespaces)
    - ports:
        - port: 10800
        - port: 9464
```

Thick clients (client nodes) join through the discovery and communication ports too, so such a policy blocks them. With
the chart, admit them in `networkPolicy.ingress`, which replaces the default opening of the thin client and management
ports, so repeat it (what else they need to join: [Thick clients](client.md#thick-clients)):

```yaml
networkPolicy:
  ingress:
    # thin clients and monitoring, as by default
    - ports:
        - port: 10800
        - port: 9464
    # thick clients of the application's pods
    - from:
        - podSelector:
            matchLabels:
              app.kubernetes.io/name: my-application
      ports:
        - port: 47500
        - port: 47100
```

## Alerts

Prometheus rules for the metrics of `/metrics`, for one cluster per namespace. With several, group by a label that tells
them apart too (e.g., the release, if your scrape configuration adds it): the highest value of one hides the other's.

```yaml
groups:
  - name: ignite
    rules:
      - alert: IgnitePartitionsLost
        # the second part reports a loss that was reset between two scrapes, as in an in-memory cluster
        expr: >-
          max by (namespace) (ignite_cluster_lost_partitions) > 0
          or max by (namespace) (increase(ignite_node_reported_lost_partitions[15m])) > 0
        annotations:
          summary: Partitions were lost (persistent data is back once its nodes are; in-memory data is gone).
      # shorter than BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS (300 s with persistence): after it, the node has left the
      # baseline; in memory (30 s), IgniteServerNodesMissing reports it instead
      - alert: IgniteBaselineNodeOffline
        expr: max by (namespace) (ignite_cluster_baseline_nodes) > max by (namespace) (ignite_cluster_server_nodes)
        for: 4m
        annotations:
          summary: A baseline node is offline, so some partitions have fewer copies until it returns.
      # 3: the replicas (replicaCount); reports a node gone for good, also once it has left the baseline
      - alert: IgniteServerNodesMissing
        expr: max by (namespace) (ignite_cluster_server_nodes) < 3
        for: 15m
        annotations:
          summary: The cluster has fewer server nodes than replicas.
      - alert: IgniteClusterInactive
        expr: max by (namespace) (ignite_cluster_active) == 0
        for: 15m
        annotations:
          summary: The cluster is inactive (waiting for ACTIVATION_MIN_SERVER_NODES, or deactivated).
      - alert: IgniteNodeNotReady
        expr: ignite_node_ready == 0
        for: 15m
        annotations:
          summary: A node is not ready (starting, joining the baseline, or receiving its data).
      # The rules above need a node that stays up: this one also reports nodes that crash again and again, or are all
      # gone. Set the namespace: without it, the two parts have different labels, and each change restarts the 10 minutes.
      - alert: IgniteNoNodeReady
        expr: >-
          sum by (namespace) (ignite_node_ready{namespace="ignite"}) == 0
          or absent(ignite_node_ready{namespace="ignite"})
        for: 10m
        annotations:
          summary: No node of the cluster is ready, or none runs.
      - alert: IgniteEvictingEntries
        expr: ignite_data_region_eviction_rate > 0
        for: 5m
        annotations:
          summary: An in-memory data region is full and evicts entries.
```

## A persistent node that never returns

The auto-adjust removes a node that stays away from the baseline, unless it held the only copy of some partitions: those
stay lost, and the baseline as it is, until the node is back with its data. If it will not be back, give that data up
with these commands, in one of the remaining pods:

```
control.sh --baseline auto_adjust disable --yes
control.sh --baseline remove <consistent id> --yes
control.sh --cache reset_lost_partitions <cache group>,<cache group>
control.sh --baseline auto_adjust enable timeout 300000 --yes
```

The first is needed because Ignite refuses to change the baseline by hand while the auto-adjust is on; the last turns it
on again, with its timeout in milliseconds. `control.sh --baseline` lists the consistent ids (the pod names, with the
Helm chart), `ignite_cache_lost_partitions` the caches, and `control.sh --cache list '.*'` the group of each cache
(`grpName`), which the third command needs ([why](configuration.md#control-utility)).

## Old values after several nodes failed

When the nodes that hold the copies of a partition fail one after another, the one that failed first misses the writes
that came after it, and maybe the last ones before it (`Cache.Backups` in the [client library](client.md)). If it is the
first to return, its older values are served, and the copies stay different once the other node is back too: a read
returns either value. Ignite reports none of this, whether the server resets the lost partitions or you do. After such a
failure, once every node is back, compare the copies while nothing writes:

```
control.sh --cache idle_verify
```

If it finds conflicts, bring back the newest value of each entry, for each cache of the groups that it names
(`grpName`):

```
control.sh --consistency repair --cache <cache> --partitions $(seq -s, 0 1023) --strategy LWW --yes --enable-experimental
```

`LWW` means that the last write wins; Ignite marks the command as experimental, so take a snapshot first. A cache has
1024 partitions unless it was configured otherwise. Changes made to the old values meanwhile count as the newest.

## Endpoints API

The Kubernetes IP finder of Ignite 2.18 reads the `endpoints` of the headless Service (the chart's role allows it).
Kubernetes deprecates that API in favor of EndpointSlices (warnings from 1.33), but it still works; to be revisited with
Ignite upgrades.
