---
id: ADR-0024
status: Proposed
date: 2026-11-30
decides: "Kubernetes workload shape of the server"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0023, ADR-0008, ADR-0013 ]
supersedes: [ ]
superseded-by: ""
---

# Deploy as a StatefulSet with parallel pods, storage and WAL volumes, and a disruption budget

## Context and Problem Statement

The chart runs the server as a StatefulSet whose pods start in parallel, each with a stable consistent
id (the pod name), a storage volume at `/app/work` and a WAL volume at `/wal`, a 300 s termination grace period, a
PodDisruptionBudget of one unavailable pod, and pods spread across Kubernetes nodes (chart `values.yaml` and
`templates/stateful-set.yaml` in the helm-charts repository; `docs/kubernetes.md`).

This record documents a decision the code already embodies (existing-system map, D24); it changes nothing. Accepting it
makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* StatefulSet, parallel pods, separate storage and WAL volumes, PDB maxUnavailable 1
* StatefulSet with ordered pod management and one volume (as up to chart 2.18.x, Helm chart in `docs/upgrading.md`)
* A Deployment without stable identities

## Decision Outcome

Chosen option: "StatefulSet, parallel pods, separate storage and WAL volumes", because persistent
nodes need stable identities and volumes, a cluster waiting for `ACTIVATION_MIN_SERVER_NODES` needs all pods started
together, and drains must evict one node at a time.

### Consequences

* Good, because data survives pod restarts and rescheduling
* Good, because the WAL can sit on its own disk
* Bad, because upgrading from chart 2.18.x recreates the StatefulSet (documented steps)
* Bad, because deleting all pods needs a cluster deactivation first

### Confirmation

The chart job (two-node persistent cluster, probes, `helm test`) and the on-demand `chart-upgrade`
job.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D24)
- `docs/kubernetes.md`
- `docs/upgrading.md` (Helm chart)
- `scripts/test-chart.sh`
- ADR-0023
- ADR-0008
- ADR-0013
