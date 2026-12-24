# Kubernetes

The [Helm chart](https://github.com/dradoaica/helm-charts/tree/main/charts/aspnetcore-ignite-server) runs the server as
a StatefulSet. A deployment should:

* find the other pods through the Kubernetes API, as the chart does: set `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false`,
  `K8S_NAMESPACE` and `K8S_SERVICE_NAME` (a headless Service of the pods). By default, each node is its own static
  discovery endpoint, so pods without these settings form clusters of one node each. With
  `USE_TCP_DISCOVERY_STATIC_IP_FINDER=false` but without the `K8S_*` values, the server refuses to start,
* probe `/health/startup` (startup), `/health/liveness` and `/health/readiness` on port 9464 (and scrape `/metrics`),
* start the pods in parallel (`podManagementPolicy: Parallel`) when `ACTIVATION_MIN_SERVER_NODES` is above 1: with
  `OrderedReady`, the first pod is never ready (its cluster waits for the others) and the others never start,
* size the stop for real data: a node's graceful stop waits until its partitions have copies on other nodes, so set
  `GRACEFUL_STOP_TIMEOUT_IN_SECONDS` (e.g., 240) below `SHUTDOWN_TIMEOUT_IN_SECONDS` (e.g., 270) below
  `terminationGracePeriodSeconds` (e.g., 300); together with `READY_WHEN_REBALANCED`, a rolling restart moves on only
  once the restarted node holds its data again,
* deactivate the cluster before stopping all its pods at once (`helm uninstall`, scaling to 0):
  `kubectl exec <pod> -- control.sh --set-state INACTIVE --yes`; otherwise its last nodes wait for each other until
  `GRACEFUL_STOP_TIMEOUT_IN_SECONDS` and stop uncleanly (a single node deactivates it by itself). If you activate it
  again instead, run `kubectl rollout restart` afterward ([why](configuration.md#usage)),
* restart a pod within `BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS` (300 s with persistence): a node away longer leaves
  the baseline, and its data is moved to the others and back once it returns; a new pod (scale-out) is ready once the
  auto-adjust added it to the baseline and it received its data,
* spread the pods across Kubernetes nodes (a soft `topologySpreadConstraints` by `kubernetes.io/hostname`), so that a
  Kubernetes node failure takes as few Ignite nodes, and copies of the same partitions, as possible,
* add a PodDisruptionBudget (`maxUnavailable: 1`) so that drains evict one node at a time,
* alert on data loss and missing nodes ([Alerts](#alerts)), and use the image's control utility for the baseline, lost
  partitions and snapshots (`kubectl exec <pod> -- control.sh --baseline`), also when
  [a persistent node never returns](#a-persistent-node-that-never-returns),
* give `helm upgrade --wait` a `--timeout` above its 5 minute default: a rolling restart waits for each node to
  rebalance, up to `REBALANCE_READINESS_MAX_WAIT_IN_SECONDS` per node (e.g., `--timeout 60m` for 5 nodes and the
  default 10 minutes; less with little data),
* give each pod a unique, stable `DEFAULT_CONSISTENT_ID` (e.g., the pod name) and, with persistence, a volume at
  `/app/work`, with [4 GB for the WAL](configuration.md#persistent-mode) besides the data,
* set `ACTIVATION_MIN_SERVER_NODES` to the number of replicas (persistence; `env.ACTIVATION_MIN_SERVER_NODES` in the
  chart): a new cluster, or one stopped completely, waits for them before it is activated, so that it does not start
  without the partitions of the nodes still starting; until then, no pod is ready, so the Service has no endpoints and
  thin clients cannot connect yet (by design),
* enable `USE_SSL` and/or restrict the cluster ports with a NetworkPolicy, as the chart does by default
  (`networkPolicy.create`, narrowed with `networkPolicy.ingress`); with manifests of your own, for example:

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

Thick clients (client nodes, e.g., `IgniteClientFactory.ConnectAsClient` with an `IgniteConfiguration`) join through
the discovery and communication ports too, so a policy that admits only the cluster's pods there blocks them. With the
chart, admit them in `networkPolicy.ingress`, which then replaces the default opening of the thin client and
management ports, so repeat it (what else they need to join: [Thick clients](client.md#thick-clients)):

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

Prometheus rules for the metrics of `/metrics`:

```yaml
groups:
  - name: ignite
    rules:
      - alert: IgnitePartitionsLost
        expr: max by (namespace) (ignite_cluster_lost_partitions) > 0
        annotations:
          summary: Partitions lost their data (reset once their nodes return, or by hand).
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
      - alert: IgniteEvictingEntries
        expr: ignite_data_region_eviction_rate > 0
        for: 5m
        annotations:
          summary: An in-memory data region is full and evicts entries.
```

## A persistent node that never returns

The auto-adjust removes a node from the baseline once it has been away for `BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS`,
unless that node held the only copy of some partitions: those stay lost, and the baseline as it is, until the node is
back with its data. If it will not be back, give that data up with these commands, in one of the remaining pods:

```
control.sh --baseline auto_adjust disable --yes
control.sh --baseline remove <consistent id> --yes
control.sh --cache reset_lost_partitions <cache>,<cache>
control.sh --baseline auto_adjust enable timeout 300000 --yes
```

The first one is needed because Ignite refuses to change the baseline by hand while the auto-adjust is on, and the last
one turns it on again, with its timeout in milliseconds (it otherwise stays off until a node starts).
`control.sh --baseline` lists the consistent ids (the pod names, with the Helm chart), and
`ignite_cache_lost_partitions` the caches.

## Endpoints API

The Kubernetes IP finder of Ignite 2.18 reads the `endpoints` of the headless service (the chart's role allows it).
Kubernetes deprecates the Endpoints API in favor of EndpointSlices (warnings from 1.33); it still works, and is to be
revisited with Ignite upgrades.
