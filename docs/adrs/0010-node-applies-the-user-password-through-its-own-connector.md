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
`IGNITE_USER_PASSWORD` its password: it connects as a thin client to its own connector only (loopback, or an address of
this machine) and runs `ALTER USER` through a temporary cache. It tries the most likely current password first, with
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
stays on the machine; and "Stop the server with exit code 1" (new in 2.19.0), because it reuses the failure path the
server has: a run that throws fails the hosted service, which exits with 1 (ADR-0012), so the container restarts and
retries, the pod never becomes ready, and a rolling update stops at that pod while the others keep serving
(`ClusterActivator.ActivateAsync`).

### Consequences

* Good, because password rotation is a configuration change, and the password never travels to another host
* Bad, because that depends on Ignite.NET: its clients discover the other nodes through heartbeats, whatever their
  discovery setting says, so this one sends none (`IgniteUserPasswordManager.GetClientConfiguration`); to recheck on an
  Ignite upgrade
* Good, because a misconfigured password can no longer leave a ready cluster on the default password; the failure shows
  as a restarting pod, with the error message
* Bad, because a misconfigured password (e.g., a wrong `IGNITE_USER_PREVIOUS_PASSWORD`) restarts every node that starts
  with it, in a loop, until the secret is fixed (by design: during a rolling update the old pods keep serving)
* Bad, because every way to deploy has to pass `IGNITE_USER_PREVIOUS_PASSWORD` too, or a changed password stops every
  node
* Bad, because a password changed by hand (e.g., with SQL) must be put in the secret before the next start
* Bad, because clients must switch password with the rollout
* Bad, because with a SQL query history (`SQL_QUERY_HISTORY_SIZE` above 0; none by default, ADR-0019) the `ALTER USER`
  statement stays readable in `SYS.SQL_QUERIES_HISTORY` until the node restarts
* Bad, because Ignite writes a statement that it cannot parse to its log, password included. The only password found to
  cause that, one with an emoji, is refused before the node starts (`IgniteServerSettings.Validate`); to recheck on an
  Ignite upgrade
* Bad, because the lifecycle has a failure after activation, which `IgniteServerRunner`, its tests and the TLA+ spec
  (`RunThrowsOnlyOnFailure`) must cover, as `CONTRIBUTING.md` requires for lifecycle changes
* Bad, because on a new cluster the default password is valid from the moment port 10800 opens until the first node has
  run `ALTER USER`: about a second on one node, but without a limit while the cluster waits for
  `ACTIVATION_MIN_SERVER_NODES` server nodes. A client that reaches the port in that window can activate the cluster
  early, and create a user that the password change does not remove. Nothing enforces the documented advice to keep the
  port closed meanwhile
* Bad, because Ignite checks a password at the login only: a client that logged in before the change stays connected,
  with all of its rights, and can create a user that no log names. Only a restart of its node closes the connection,
  which `docs/configuration.md` (Authentication) advises where the port was reachable or the old password has leaked
* Bad, because such a user is only named in one error in the log of the node that changed the password: no metric counts
  it, and a user that an operator created with the default password is reported too

### Confirmation

`IgniteUserPasswordManagerTests` (among them `PasswordClient_ConnectsToTheLocalNodeOnly`);
`IgniteServerSettingsTests.PasswordWithAnEmoji_IsRefused_WithoutRepeatingIt`; the lifecycle unit tests
`PasswordThatCannotBeApplied_FailsTheRun_AndTheNodeIsStopped` and
`WaitingForServerNodes_WarnsAboutTheDefaultPassword_OfANewCluster`; the integration tests
`DefaultUserPassword_IsChangedOnStartup`, `PersistentCluster_IsActivatedOnceTheMinimumServerNodesJoined` (no node's
client logs in to the other one, and a connection made with the default password outlives its change),
`PasswordRotation_ReplacesThePreviousPassword`, and `PasswordThatCannotBeApplied_StopsTheServerWithExitCodeOne` and
`UsersCreatedWithTheDefaultPassword_AreReported_WhenItIsChanged`, which also check that the password is not in the log;
the TLA+ spec, whose `Configure` action fails the run.

## More Information

Options for the window before the first `ALTER USER`. On a node that waited for a second one, a client logged in with
the default password, activated the cluster and created a user; the node then changed the password and named that user
in its log. On one node that did not wait, the password was changed 0.5 s after the activation, in 3 of 3 starts (Ignite
2.18.0, 2026-12-30):

* Keep port 10800 unreachable from outside the cluster's pods until the first password change: documented, no code
  (chosen)
* After a change from the default password, list the users and log an error for any other than `ignite`
  (`IgniteUserPasswordManager.ReportUsersCreatedWithTheDefaultPassword`, chosen as well). Not fatal, because the server
  cannot tell an operator's user from an intruder's, and a failure would repeat at every start. The names come from the
  `user.<name>` keys of `SYS.METASTORAGE`, as Ignite 2 has no users view (Ignite 2.18.0, 2026-12-06)
* Log a warning while a new cluster waits for its nodes (`ClusterActivator.WaitForServerNodes`): it closes nothing, but
  tells the operator that the window is open (chosen as well)
* Have Ignite create the default user with the configured password (no such Ignite 2 setting is known, unverified –
  please confirm)

Fixed within this decision (Tier 3):

* The client that applies the password no longer logs in to the other nodes, over connections whose certificates are not
  validated; where their port 10800 was closed, a start took 61 s longer per node (Ignite 2.18.0, 2026-12-24).
* A password with an emoji is refused, without repeating it. Passwords with quotes, backslashes, comment characters,
  line breaks, accents or 5,000 characters were applied (2026-12-25).
* `src/AspNetCore.IgniteServer/control.sh` accepts a password that ends with a line break, as in a Kubernetes Secret
  made from a file (`ControlUtility_ManagesTheNode`, 2026-12-25).
* The server warns while a new cluster waits for its nodes (2026-12-30).
* The Compose example of `docs/configuration.md` passes `IGNITE_USER_PREVIOUS_PASSWORD`: without it, a new password had
  stopped both nodes (2026-12-30).
* Each candidate password is tried once, with the change itself, rather than logged in with first (2026-12-31).

An error naming the connections that are open at the change (`SYS.CLIENT_CONNECTIONS`) was left out (2026-12-31): they
include every application that waited for the cluster, so it would mostly name those.

Implemented in 2.19.0, authorized by the maintainer before acceptance: the stop on failure on 2026-11-30, the
documentation and the detection on 2026-12-05 and 2026-12-06, the fixes on the dates above.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D10; Risks, 11)
- `docs/initial-product-specs/product-intent.md` (section 8)
- `src/AspNetCore.IgniteServer/IgniteUserPasswordManager.cs`
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `src/AspNetCore.IgniteServer/ClusterActivator.cs`
- `docs/configuration.md` (Authentication)
- `docs/architecture.md` (Cluster maintenance on the node)
- `CONTRIBUTING.md` (Contribution Guidelines, Node lifecycle)
- ADR-0009
- ADR-0012
- ADR-0015
