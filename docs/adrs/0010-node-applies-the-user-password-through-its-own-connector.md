---
id: ADR-0010
status: Proposed
date: 2026-11-30
decides: "how the password of the ignite user is set and rotated, and what the server does when it cannot be applied"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0009, ADR-0012, ADR-0015 ]
supersedes: [ ]
superseded-by: ""
---

# Let each node apply IGNITE_USER_PASSWORD through its own connector, and stop the server when it cannot

## Context and Problem Statement

With authentication, Ignite's `ignite` user starts with the password `ignite`. After activation, the server makes
`IGNITE_USER_PASSWORD` its password: it connects as a thin client to its own connector (loopback, or an address of this
machine) and runs `ALTER USER` through a temporary cache. It tries the most likely current password first, with
`IGNITE_USER_PREVIOUS_PASSWORD` for rotation, and a password another node applied first counts as applied
(`IgniteUserPasswordManager.Apply`, `IgniteUserPasswordManager.GetThinClientEndpoint`).

Who should apply the password, and what should happen when it cannot be applied: none of the configured, previous or
default passwords is accepted, or the connection or the `ALTER USER` fails? Until 2.19.0 the server logged that failure
and became ready anyway, possibly with the well-known default password (existing-system map, D10 and Risk 11).

## Decision Drivers

* Rotation follows the deployment's secret, with no extra step.
* The password never reaches another host: the connection to the node itself does not validate certificates.
* A ready cluster uses the configured password, never silently the default one, and a rollout stops at the first
  failing node.
* The least new code and state in the node lifecycle (ADR-0015).

## Considered Options

Who applies it:

* The node, through its own connector
* An operator, with the control utility or SQL: a manual step at every rotation
* A separate job or init container (unverified – please confirm): one more component that must reach a running node

What happens when it cannot be applied:

* Log only (until 2.19.0): the cluster can serve with the default password, noticed only in the logs
* Stop the server with exit code 1
* Stay up but unready, and retry periodically: a retry loop and a new readiness condition, and an unready node of a
  persistent cluster holds data that clients cannot reach

## Decision Outcome

Chosen options: "The node, through its own connector", because rotation is then a configuration change and the password
need not leave the machine; and "Stop the server with exit code 1" (new in 2.19.0), because it reuses the failure path
the server has: a run that throws fails the hosted service, which exits with 1 (ADR-0012), so the container restarts and
retries, the pod never becomes ready, and a rolling update stops at that pod while the others keep serving
(`ClusterActivator.ActivateAsync`).

### Consequences

* Good, because password rotation is a configuration change, and no other host needs the password
* Bad, because the password still reaches the other nodes: Ignite.NET ignores that the client must not discover them
  (open, see More Information)
* Good, because a misconfigured password can no longer leave a ready cluster on the default password; the failure shows
  as a restarting pod, with the error message
* Good, because a user created while the default password was accepted is named in an error when the server changes
  that password (`IgniteUserPasswordManager.ReportUsersCreatedWithTheDefaultPassword`)
* Bad, because a misconfigured password (e.g., a wrong `IGNITE_USER_PREVIOUS_PASSWORD`) restarts every node that starts
  with it, in a loop, until the secret is fixed (by design: during a rolling update the old pods keep serving)
* Bad, because a password changed by hand (e.g., with SQL) must be put in the secret before the next start
* Bad, because clients must switch password with the rollout
* Bad, because with a SQL query history (`SQL_QUERY_HISTORY_SIZE` above 0; none by default, ADR-0019) the `ALTER USER`
  statement stays readable in `SYS.SQL_QUERIES_HISTORY` until the node restarts
* Bad, because the lifecycle has a failure after activation, which `IgniteServerRunner`, its tests and the TLA+ spec
  (`RunThrowsOnlyOnFailure`) must cover, as `CONTRIBUTING.md` requires for lifecycle changes
* Bad, because on a new cluster the default password is valid from the activation until the first node has run
  `ALTER USER` (a thin client connection, a cache creation and one statement later), while the thin-client connector
  already listens on every interface (`IgniteUserPasswordManager.GetThinClientEndpoint`): a client that reaches port
  10800 in that window can log in as `ignite`, as the server itself does, and create a user of its own, which the
  password change does not remove. The documentation tells operators to keep 10800 reachable only from the cluster's
  pods for a cluster's first start (Authentication in `docs/configuration.md`, `SECURITY.md`), which nothing enforces;
  the server detects such a user afterward, without preventing it (below)
* Bad, because that detection is one error in the log of the node that changed the password: it reaches operators only
  if they alert on error logs, as no metric counts it, and a user that an operator created with the default password
  is reported too

### Confirmation

`IgniteUserPasswordManagerTests` (among them `OtherUsers_AreTheUsersButIgnite_FromTheirMetastorageKeys`); the lifecycle
unit test `PasswordThatCannotBeApplied_FailsTheRun_AndTheNodeIsStopped`; the integration tests
`DefaultUserPassword_IsChangedOnStartup`, `PasswordRotation_ReplacesThePreviousPassword`,
`PasswordThatCannotBeApplied_StopsTheServerWithExitCodeOne` (a wrong `IGNITE_USER_PREVIOUS_PASSWORD`: exit code 1) and
`UsersCreatedWithTheDefaultPassword_AreReported_WhenItIsChanged`; the TLA+ spec, whose `Configure` action fails the run
(all four configurations hold).

## More Information

The window between activation and the first `ALTER USER` follows from `ClusterActivator.ActivateAsync` and
`IgniteUserPasswordManager.Apply`; its length was not measured. Options:

* Keep port 10800 unreachable from outside the cluster's pods until the first password change: an install-time network
  rule, documented in `docs/configuration.md` (Authentication) and `SECURITY.md`; no code (chosen)
* After a change from the default password, list the users and log an error for any other than `ignite`: detects the
  intrusion, does not prevent it (chosen as well). Not only on a new cluster: the default password is also accepted
  while a cluster runs without `IGNITE_USER_PASSWORD`. Not fatal, because the server cannot tell an operator's user
  from an intruder's, and a failure would repeat at every start while the user exists
  (`IgniteUserPasswordManager.ReportUsersCreatedWithTheDefaultPassword`)
* Have Ignite create the default user with the configured password (no such Ignite 2 setting is known, unverified –
  please confirm)

Verified on an Ignite 2.18.0 node of the image (2026-12-06): Ignite 2 has no users view, but keeps each user in its
metastorage as `user.<name>`, and `SELECT NAME FROM SYS.METASTORAGE WHERE NAME LIKE 'user.%'` through the thin client
lists a user created with `CREATE USER` (names only, no password hashes).

Implemented in 2.19.0, authorized by the maintainer before acceptance, which remains the maintainer's (the
decision-record gate binds from `main` onward): the stop on failure on 2026-11-30 (independent of the Apache Ignite
version), the documentation and the detection on 2026-12-05 and 2026-12-06.

Open (Tier 3): the client that applies the password also logs in to the other nodes. `GetClientConfiguration` of
`IgniteUserPasswordManager` turns the cluster discovery off for that reason, but Ignite.NET ignores it while heartbeats
are on, which `IgniteClientFactory.GetIgniteClientConfiguration` always sets. Shown on Ignite 2.18.0 (2026-12-24):

* While one node of two restarted, the other accepted a session of the user `ignite` from it: the password reaches
  other hosts, whose certificates this client does not validate, which the decision was to rule out.
* Where a node cannot reach port 10800 of the others (e.g., with a NetworkPolicy that admits only the applications
  there), its start took 61 s longer with one such node and 121 s longer with two.

Fix: no heartbeats in a client whose discovery is off. No session reached the other node then, and the step took 0.13 s
with the ports closed. An integration test with two nodes counts the sessions on the other one. To recheck on an Ignite
upgrade.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D10; Risks, 11)
- `docs/initial-product-specs/product-intent.md` (section 8)
- `src/AspNetCore.IgniteServer/IgniteUserPasswordManager.cs`
- `src/AspNetCore.IgniteServer/ClusterActivator.cs`
- `docs/configuration.md` (Authentication)
- `docs/architecture.md` (Cluster maintenance on the node)
- `CONTRIBUTING.md` (Contribution Guidelines, Node lifecycle)
- ADR-0009
- ADR-0012
- ADR-0015
