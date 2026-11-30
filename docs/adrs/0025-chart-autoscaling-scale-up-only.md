---
id: ADR-0025
status: Proposed
date: 2026-11-30
decides: "autoscaling policy of the Helm chart"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0024 ]
supersedes: [ ]
superseded-by: ""
---

# Let the chart's autoscaler only scale up, on CPU

## Context and Problem Statement

The chart can create a HorizontalPodAutoscaler (off by default). It scales up only (scale-down disabled),
on CPU only, by one pod per 10 minutes by default, and refuses a memory target, because the JVM pre-touches its heap
(chart `templates/horizontal-pod-autoscaler.yaml` and `values.yaml` in the helm-charts repository).

This record documents a decision the code already embodies (existing-system map, D25); it changes nothing. Accepting it
makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* Scale up only, on CPU, slowly
* Scale up and down
* No autoscaler

## Decision Outcome

Chosen option: "Scale up only, on CPU, slowly", because removing a node can lose data, every added node
triggers rebalancing, and memory utilization says nothing for a pre-touched heap.

### Consequences

* Good, because an autoscaler cannot remove data-holding nodes
* Bad, because scale-down is manual, one node at a time
* Bad, because every `helm upgrade` resets the replicas to `replicaCount`

### Confirmation

Render-time guards of the chart template.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D25)
- `docs/upgrading.md` (Changed values)
- ADR-0024
