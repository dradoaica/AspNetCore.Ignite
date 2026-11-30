---
id: ADR-0028
status: Proposed
date: 2026-11-30
decides: "what the server does when IGNITE_USER_PASSWORD cannot be applied"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0010, ADR-0012, ADR-0015 ]
supersedes: [ ]
superseded-by: ""
---

# Stop the server with exit code 1 when IGNITE_USER_PASSWORD cannot be applied

## Context and Problem Statement

ADR-0010 records how each node makes `IGNITE_USER_PASSWORD` the password of the `ignite` user. When that fails, the
server logs an error and goes on, and the node becomes ready:

* none of the configured, previous or default passwords is accepted, a misconfiguration (the end of
  `IgniteUserPasswordManager.Apply`, `src/AspNetCore.IgniteServer/IgniteUserPasswordManager.cs`);
* the change throws, e.g., the connection or the `ALTER USER` statement fails, which `ClusterActivator.ActivateAsync`
  caught and logged (`src/AspNetCore.IgniteServer/ClusterActivator.cs`).

Example: a rotation with a wrong `IGNITE_USER_PREVIOUS_PASSWORD`, or a first start whose `ALTER USER` fails, leaves the
cluster ready with its old password, which can be the well-known default `ignite`. Only a log line tells. What should
the server do instead? (Found by the repository audit, finding 2; existing-system map, Risk 11.)

## Decision Drivers

* A ready cluster must use the configured password, never silently the default one.
* The failure must reach the orchestrator, so that a rollout stops at the first failing node.
* A transient failure must recover without an operator.
* The least new code and state in the lifecycle (ADR-0015).

## Considered Options

* Log only (today)
* Stop the server with exit code 1
* Stay up but unready, and retry the change periodically

## Decision Outcome

Chosen option (proposed): "Stop the server with exit code 1", because it reuses the failure path the server already
has (a run that throws fails the hosted service, which stops with exit code 1, ADR-0012), so the container restarts and
retries, the pod never becomes ready, and a rolling update stops at that pod while the others keep serving.

### Consequences

* Good, because a misconfigured password can no longer leave a ready cluster on the default password.
* Good, because the failure is visible as a restarting pod, with the existing error message.
* Bad, because a persistent misconfiguration makes the pod restart in a loop until the secret is fixed (by design: the
  old pods keep serving during a rolling update).
* Bad, because a cluster whose password was changed by hand (e.g., with SQL) must have its secret updated before the next
  start.
* Bad, because the lifecycle gains a failure after activation: `IgniteServerRunner`, its tests and the TLA+ spec
  (`RunThrowsOnlyOnFailure`) must cover it, as `CONTRIBUTING.md` requires for lifecycle changes.

### Confirmation

A lifecycle unit test (a password change that fails ends the run with a failure), and an integration test that starts
a node with a wrong `IGNITE_USER_PREVIOUS_PASSWORD` on a cluster with another password and expects exit code 1. The
existing `DefaultUserPassword_IsChangedOnStartup` and `PasswordRotation_ReplacesThePreviousPassword` keep passing.

## Pros and Cons of the Options

### Log only (today)

* Good, because a node always comes up.
* Bad, because the cluster can serve with the default password, noticed only in logs.

### Stop the server with exit code 1

* Good, because it adds no state: the existing failure path does the rest.
* Bad, because it restarts the pod in a loop while the cause lasts.

### Stay up but unready, and retry the change periodically

* Good, because the node keeps its partitions online for the rest of the cluster.
* Bad, because it adds a retry loop and a new readiness condition, and an unready node of a persistent cluster still
  holds data that clients cannot reach through the Service.

## More Information

This changes the behavior that ADR-0010 records ("a failure logged only"). If this record is accepted, ADR-0010 should
be superseded by a record that keeps the rest of it and points here. Applies to the server and, through it, to the
chart; it is independent of the Apache Ignite version.

Implemented on `release/2.19.0` while this record is `Proposed`: the maintainer authorized implementation before acceptance on 2026-11-30, as the decision-record gate binds from the move to `main` onward. Acceptance remains the maintainer's.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (Risks, 11)
- `docs/initial-product-specs/product-intent.md` (section 8)
- `src/AspNetCore.IgniteServer/ClusterActivator.cs`
- `src/AspNetCore.IgniteServer/IgniteUserPasswordManager.cs`
- `CONTRIBUTING.md` (Contribution Guidelines, Node lifecycle)
- ADR-0010
- ADR-0012
- ADR-0015
