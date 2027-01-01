---
id: ADR-0024
status: Proposed
date: 2026-11-30
decides: "Kubernetes workload shape and scaling of the server"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0023, ADR-0008, ADR-0013 ]
supersedes: [ ]
superseded-by: ""
---

# Deploy as a StatefulSet with parallel pods, storage and WAL volumes, a disruption budget, and a scale-up-only autoscaler

## Context and Problem Statement

The chart runs the server as a StatefulSet whose pods start in parallel, each with a stable consistent id (the pod
name), a storage volume at `/app/work` and a WAL volume at `/wal`, a 300 s termination grace period, a
PodDisruptionBudget of one unavailable pod, and pods spread across Kubernetes nodes. It can create a
HorizontalPodAutoscaler (off by default) that scales up only, on CPU only, by one pod per 10 minutes by default, and
refuses a memory target (chart `values.yaml`, `templates/stateful-set.yaml` and
`templates/horizontal-pod-autoscaler.yaml` in the helm-charts repository; `docs/kubernetes.md`).

This records an existing decision (existing-system map, D24 and D25); accepting it makes it binding.

## Considered Options

* StatefulSet, parallel pods, separate storage and WAL volumes, PDB maxUnavailable 1, autoscaling up only, on CPU,
  slowly
* StatefulSet with ordered pod management and one volume (as up to chart 2.18.x, Helm chart in `docs/upgrading.md`): a
  cluster waiting for `ACTIVATION_MIN_SERVER_NODES` never starts its later pods
* A Deployment without stable identities: persistent nodes lose their data and consistent ids
* An autoscaler that also scales down: removing a node can lose data
* No autoscaler in the chart: no way to add nodes under load, even where wanted (it stays off by default)

## Decision Outcome

Chosen option: "StatefulSet, parallel pods, separate storage and WAL volumes, PDB maxUnavailable 1, autoscaling up
only", because persistent nodes need stable identities and volumes, a cluster waiting for `ACTIVATION_MIN_SERVER_NODES`
needs all pods started together, drains must evict one node at a time, every added node triggers rebalancing, and memory
utilization says nothing for a pre-touched heap.

### Consequences

* Good, because data survives pod restarts and rescheduling, and the WAL can sit on its own disk
* Good, because an autoscaler cannot remove data-holding nodes
* Good, because `helm upgrade` keeps the pods that the autoscaler added, and an autoscaled cluster has a
  PodDisruptionBudget whatever `replicaCount` is
* Good, because an upgrade that would remove more than one pod at once is refused (e.g., with the autoscaler turned off,
  or `replicaCount` mistyped), as together they may hold every copy of some partitions; bad, because a cluster without
  data must then also shrink one pod at a time, or be scaled to 0 first
* Bad, because the pods that the autoscaler added are forgotten once the StatefulSet is scaled to 0, as a move to
  another Ignite minor version needs: `replicaCount` has to be raised by hand (the chart's message names the number)
* Good, because `env` refuses what the chart sets itself: a second variable of the same name had won in silence (e.g., a
  password as plain text in the pod, or the same consistent id for every pod). `extraEnvVars` stays unchecked
* Bad, because upgrading from chart 2.18.x recreates the StatefulSet (documented steps)
* Bad, because deleting all pods needs a cluster deactivation first
* Bad, because scale-down is manual, one node at a time
* Bad, because tools that only render the chart (e.g., Argo CD) cannot look up the running replicas, so they reset them
  to `replicaCount` (a comment in `values.yaml` says what to do)
* Neutral, because of `container.ports`, the server gets only the management port: the others describe the ports it
  listens on, and change only together with an `env.CONFIG_FILE` that sets them (`values.yaml`)
* Bad, because `env.ACTIVATION_MIN_SERVER_NODES` stays 1 whatever `replicaCount` is; the notes of the installation
  warn when it is lower (More Information)

### Confirmation

The chart job (two-node persistent cluster, probes, `helm test`, and since 2027-01-01 a rolling restart after which the
500 entries of a cache with one backup are still there), the on-demand `chart-upgrade` job, and the render-time guards
of the chart's templates.

## More Information

Changed within this decision (Tier 3), in chart 2.19.4 on 2026-12-29, authorized by the maintainer before acceptance:
the notes of an installation (`templates/NOTES.txt`) warn about a persistent release whose
`env.ACTIVATION_MIN_SERVER_NODES` is below `replicaCount`. After a full stop, the first pods that are back activate such
a cluster, and data of the others may be unreadable until they return. A default derived from `replicaCount` would also
change running releases, and hold back a cluster that lost a pod for good.

Fixed within this decision (Tier 3), on 2026-12-30, authorized by the maintainer before acceptance; the first four in
chart 2.19.4:

* With `autoscaling.create`, an upgrade keeps the running replicas when there are more than `replicaCount`. Before,
  Helm 3 cut a cluster that had grown from 1 to 5 nodes to 1 at once, and Helm 4 refused the upgrade. Checked on
  MicroK8s (Kubernetes 1.35), with Helm 4.3 and with its client-side apply, as Helm 3 does it.
* `autoscaling.create` also creates the PodDisruptionBudget, which was missing with `replicaCount` 1.
* The pods name `ignite-node` as their default container, so that the documented `kubectl exec <pod> -- control.sh` does
  not run in a sidecar of `extraContainers`.
* `values.yaml` says what `container.ports` means. Removing the ports that the server does not get was rejected: a node
  with its own configuration file may listen on other ones.
* `scripts/test-chart.sh` selects the pods and volume claims of its own release only; it used to delete those of every
  release of the chart in the namespace. Checked on MicroK8s beside another release.

Fixed in the same way on 2027-01-01, checked on MicroK8s:

* The steps from chart 2.18.x in `docs/upgrading.md` deactivate the cluster and wait until the pods are gone before they
  delete the StatefulSet: `--cascade=orphan` would have left pods running that still stop, and the new ones would have
  waited for their volumes. They also set `env.ACTIVATION_MIN_SERVER_NODES`: with its default of 1, one of two migrated
  nodes activated the cluster alone, and the other was not ready after 8 minutes; with 2, both were ready after 22 s.
* The guards above, also in the `ignite` chart where they apply. Further ones of this chart refuse
  `env.GRACEFUL_STOP_TIMEOUT_IN_SECONDS` not below `env.SHUTDOWN_TIMEOUT_IN_SECONDS`, with which the server does not
  start, and `env.MANAGEMENT_ENABLED=false` with probes, which would restart the pods again and again.
* Template lines without an effect are gone from both charts: the `creds/*` annotations (another Secret name changes the
  pod's variables anyway), and the label exclusions of the PodDisruptionBudget (the test and activation pods do not have
  the nodes' labels).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D24, D25)
- `docs/kubernetes.md`
- `docs/upgrading.md` (Helm chart, Changed values)
- `scripts/test-chart.sh`
- ADR-0023
- ADR-0008
- ADR-0013
