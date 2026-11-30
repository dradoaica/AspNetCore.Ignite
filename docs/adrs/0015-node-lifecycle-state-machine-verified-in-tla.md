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

Start, activation, restart (SSL rotation), stop (SIGTERM), dispose and the node stopping on its own
come from different threads. `IgniteServerRunner` moves through the phases of its `Phase` enum, refuses transitions
outside `AllowedTransitions`, guards its state with one lock never held while Ignite is called, and stops each start
of the node once (`src/AspNetCore.IgniteServer/IgniteServerRunner.cs:14-60`, `src/AspNetCore.IgniteServer/NodeRun.cs:9-15`). A TLA+ spec checks every interleaving in CI
(`docs/tlaplus/README.md`).

This record documents a decision the code already embodies (existing-system map, D15); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* An explicit state machine under one lock, model-checked with TLA+ and tested on fake nodes
* Ad-hoc flags and locks, covered by tests only

## Decision Outcome

Chosen option: "An explicit state machine, model-checked with TLA+", because the orderings that break
a lifecycle cannot be timed by integration tests; the model found a real race that tests then reproduced
(`docs/tlaplus/README.md`, Findings).

### Consequences

* Good, because two nodes never run at once, and a requested stop is never undone, in every modeled interleaving
* Good, because the documented state diagram cannot drift from the code
* Bad, because a lifecycle change must update the code, the diagram, the spec and a test together (`CONTRIBUTING.md:98-102`)
* Bad, because TLA+ is a skill few contributors have

### Confirmation

The `tla` job (`scripts/ci/check-tla.sh`); `DocumentationTests.LifecycleSpec_AllowsThePhaseChangesOfTheRunner`;
`IgniteServerLifecycleTests` on `FakeNodeLauncher`.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D15)
- `src/AspNetCore.IgniteServer/IgniteServerRunner.cs`
- `src/AspNetCore.IgniteServer/NodeRun.cs`
- `docs/tlaplus/ServerLifecycle/ServerLifecycle.tla`
- `docs/architecture.md` (Node lifecycle)
