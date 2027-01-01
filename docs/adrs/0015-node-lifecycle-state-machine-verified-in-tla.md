---
id: ADR-0015
status: Proposed
date: 2026-11-30
decides: "concurrency model of the node lifecycle and how it is verified"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ]
supersedes: [ ]
superseded-by: ""
---

# Model the node lifecycle as a state machine under one lock, verified with TLA+

## Context and Problem Statement

Start, activation, restart (SSL rotation), stop (SIGTERM), dispose and the node stopping on its own come from different
threads. `IgniteServerRunner` moves through the phases of its `Phase` enum, refuses transitions outside
`AllowedTransitions`, guards its state with one lock never held while Ignite is called, and stops each start of the node
once (`IgniteServerRunner`, `IgniteServerRunner.AllowedTransitions`, `NodeRun`). Two other locks guard no phase:
`NodeRun` protects its own node and stop with a lock that may be taken under the runner's, never the other way round,
and `ClusterActivator` makes activation and deactivation take turns with one that is held while Ignite is called and is
never taken under either. A TLA+ spec checks every interleaving in CI (`docs/tlaplus/README.md`).

This records an existing decision (existing-system map, D15); accepting it makes it binding.

## Considered Options

* An explicit state machine under one lock, model-checked with TLA+ and tested on fake nodes
* Ad-hoc flags and locks, covered by tests only

## Decision Outcome

Chosen option: "An explicit state machine, model-checked with TLA+", because the orderings that break
a lifecycle cannot be timed by integration tests; the model found a real race that tests then reproduced
(`docs/tlaplus/README.md`, Findings).

### Consequences

* Good, because in every modeled interleaving two nodes never run at once, a requested stop is never undone, and a
  restart that timed out or whose stop threw starts no node (`FailedRestartStartsNoNode`)
* Good, because the documented state diagram cannot drift from the code; bad, because the table of calls beside it can,
  as no test reads it: until 2027-01-01, it left out that `Stop` in `Stopped` stops a node that a failed `Run` left up
* Bad, because a lifecycle change must update the code, the diagram, the spec and a test together (Node lifecycle in
  `CONTRIBUTING.md`)
* Bad, because TLA+ is a skill few contributors have
* Bad, because the spec proves only what it models: time, the baseline and the rebalancing are abstracted
  (`docs/tlaplus/README.md`, Abstractions), and a behavior left out is not checked. A stop that throws was left out
  until a unit test on `FakeNodeLauncher` showed a restart whose stop threw starting the node again (Findings 2 there);
  the spec now models it. It had also modeled a stop of a node that is down already as a late one, which the code never
  did (`launcher.Stop` returned a value that nobody read; removed on 2026-12-31): a wrong detail like this keeps every
  invariant true, so only reading the spec beside the code finds it

### Confirmation

The `tla` job (`scripts/ci/check-tla.sh`); `DocumentationTests.LifecycleSpec_AllowsThePhaseChangesOfTheRunner`;
`IgniteServerLifecycleTests` on `FakeNodeLauncher`.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D15)
- `src/AspNetCore.IgniteServer/IgniteServerRunner.cs`
- `src/AspNetCore.IgniteServer/NodeRun.cs`
- `docs/tlaplus/ServerLifecycle/ServerLifecycle.tla`
- `docs/architecture.md` (Node lifecycle)
