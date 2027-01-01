---
id: ADR-0011
status: Proposed
date: 2026-11-30
decides: "how renewed SSL key stores, trust stores and client certificates take effect"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0012 ]
supersedes: [ ]
superseded-by: ""
---

# Rotate certificates by watching the SSL files and restarting the node gracefully

## Context and Problem Statement

Up to Ignite 2.18, Ignite reads its SSL stores at start only (2.19 can reload them: More Information). With SSL on, the
server polls the store and client-certificate files (polling sees Kubernetes Secret updates), waits 10 seconds without
changes plus a random delay of up to `SSL_RESTART_MAX_JITTER_IN_SECONDS`, and restarts the node gracefully; if the stop
times out, it exits with `1` so the container restarts (`SslFileRestarter.OnFilesChanged`, `FileChangeWatcher`). Since
2.19.0 a restart first waits, for at most 10 minutes, while a node of the baseline is offline and other server nodes are
online, or while this node is still catching up after its start (not with `READY_WHEN_REBALANCED=false`, which turns
that check off; `IgniteServerRunner.GetRestartBlocker`, `SslFileRestarter.MaxRestartDelay`); the cluster's last server
node does not wait. `RESTART_ON_SSL_FILE_CHANGE` turns it off.

This records an existing decision (existing-system map, D11); accepting it makes it binding.

## Considered Options

* Poll the files and restart the node gracefully in the process, with jitter
* Leave restarts to Kubernetes (e.g., a reloader) (Certificate rotation in `docs/configuration.md`)
* Reload SSL contexts without a restart (Ignite 2.19 and later: `control.sh --ssl reload`, or Ignite's automatic
  reload before expiry; More Information)

## Decision Outcome

Chosen option: "Poll the files and restart the node gracefully in the process", because renewed
certificates (e.g., from cert-manager) then take effect without external tooling, and the jitter, with the wait while
a restart is unsafe, spreads the restarts of nodes renewed together.

### Consequences

* Good, because no extra component for rotation
* Good, because the last server node deactivates and reactivates its cluster around the restart, so it does not wait
  for itself
* Good, because a node does not restart while another one of the baseline is away (e.g., restarting for the same
  renewal): with the jitter alone, three nodes whose files change at the same moment restart at least 20 s apart with a
  probability of only (1 − 40/60)³ ≈ 4%
* Bad, because overlap stays possible: a node that has returned may still be receiving its partitions, which this node
  cannot see. Its `GRACEFUL` stop then waits, and after `GRACEFUL_STOP_TIMEOUT_IN_SECONDS` (20 s) the server exits with
  `1` while its node holds the only copy of some partitions: a persistent cluster has them back once the pod restarts;
  an in-memory cluster loses them, so the docs recommend Kubernetes-driven rolling restarts there
* Bad, because a restart is an outage of that node. It can be late by up to 10 minutes, and then happens even while it
  is unsafe (e.g., a baseline node gone for good), with a warning
* Good, because a store that does not open with its password (e.g., cut off) does not stop the cluster: every node gets
  the same files, so all of them would restart, and none could start. They keep the previous certificates, and log an
  error
* Bad, because a renewal that also changes the password of a store needs a rolling restart
* Neutral, because only the store and its password are checked, not its certificates (e.g., an expired one), and only
  for files that opened when the watch began: in a format that only Java reads, a renewed file restarts the node
  unchecked. A warning at the start names such files
* Bad, because a renewal that also changes the CA breaks up a cluster with `USE_SSL`: the restarted node trusts only the
  new CA, so the others and it refuse each other until they have restarted too (More Information)
* Bad, because files that cannot be watched (e.g., in a missing directory) stop the server before its node starts

### Confirmation

`SslFileRestarterTests` (among them `OfflineBaselineNode_DelaysTheRestart_AtMostTheMaxDelay`,
`LastServerNode_IsNotDelayed_ByTheOfflineBaselineNodes`, `LastServerNode_IsNotDelayed_ByItsCatchUp`,
`NodeCatchingUp_DelaysTheRestart`, `ADelayedRestart_IsTriedAgainByTheWatcher`,
`FilesThatChangeWhileTheNodeStarts_RestartItOnceItRuns`, `AStoreThatDoesNotOpen_KeepsTheNodeRunning_UntilItIsRepaired`
and `AStoreThatOnlyJavaReads_DoesNotKeepTheNodeFromItsRestart`),
`IgniteServerLifecycleTests.RestartOfTheLastServerNode_GivesItsStopTheWholeTimeout_AfterTheDeactivation`,
`SslStoreTests`, `FileChangeWatcherTests` (including Kubernetes symlink swaps); the integration tests of
`SslScenarioTests` (a key store that is cut off, among them).

## More Information

Options for the wait for a safe restart:

* Ask again, as after a change of the files, while a baseline node is offline or this node is still catching up, for at
  most 10 minutes: no new setting; it covers a peer that has not returned yet, not one that is still receiving its
  partitions (chosen). A node that activates its cluster is not held back by the catch-up: it holds no data yet, and may
  need its renewed certificates to let the others join
* The same, also waiting while any server node rebalances, read from cluster-wide cache metrics (unverified – please
  confirm that Ignite.NET reports them without cache statistics enabled)
* A larger default `SSL_RESTART_MAX_JITTER_IN_SECONDS`: a changed default of the configuration contract, and overlap
  stays possible

Fixed within this decision (Tier 3):

* `USE_CLIENT_SSL=true` with `SSL_CLIENT_AUTH=false` needs no `SSL_CLIENT_CERTIFICATE_PATH` (2026-12-21).
* A node stop that throws during the restart is handled as one that timed out: the server exits with `1`
  (`FailedRestartStartsNoNode` in the TLA+ spec, 2026-12-21).
* The stores that the `sslContextFactory` of a `-ConfigFile` names are watched too (2026-12-25).
* The renewed files are opened with their passwords first (`SslStore.Opens`: JKS by its digest, PKCS12 with .NET): a
  store that no node could open had stopped a whole test cluster (2026-12-25).
* The last server node does not wait for its catch-up either: no other node could send it partitions, so it had only
  waited for the time limit (2026-12-31).
* The stop of the last server node gets the whole `GRACEFUL_STOP_TIMEOUT_IN_SECONDS` once the cluster is deactivated
  (`IgniteServerRunner.Restart`, 2027-01-01). Both had shared it: after a slow deactivation (its checkpoint), the server
  gave up and exited with `1`, and the new process, which does not know that the cluster was active, waited for
  `ACTIVATION_MIN_SERVER_NODES` nodes. The TLA+ spec stays as it is: its timeouts may come at any point of a wait.
* A store that .NET cannot open at the start is named in a warning; its renewals had gone unchecked without a word
  (2027-01-01).

Implemented in 2.19.0, authorized by the maintainer before acceptance: the wait on 2026-12-05, the fixes on the dates
above.

Measured on 2026-12-30 (Ignite 2.18.0, the Helm chart on MicroK8s, three persistent nodes with both kinds of TLS, new
files in the Secret of the stores):

* With the same CA, the three nodes restarted within a minute, without a restart of their pods. Repeated with 200 MB of
  data and a client that wrote and read about 1,300 times a second: no acknowledged write of 532,542 was lost and no
  read was wrong; 11 calls failed, which the application has to retry, and the longest pause was 2.8 s.
* With another CA, the first node could not rejoin, and its container restarted again and again while the others waited
  for it, up to the 10 minutes. Then the second one failed in the same way, and the last one deactivated the cluster to
  restart. All three were ready after 12 minutes, by themselves; an in-memory cluster would have lost its data.
  Meanwhile, `control.sh`, which reads the new files, failed in the pods whose node had not restarted.

Ignite 2.19 reloads SSL contexts without a restart (its 2.19.0 release notes, and SSL/TLS, Upgrading Certificates, in
its documentation): `control.sh --ssl reload` does it on every server and thick-client node, and automatic reload, which
Ignite.NET cannot turn off, 7 days before the earliest certificate expires. A failed reload keeps the previous context.
The options there:

* Restart on file change (chosen): unchanged; a renewal before the 7 days restarts the node, so automatic reload rarely
  fires
* Reload on file change instead of restarting: no outage and no restart ordering, but the server would run
  `control.sh --ssl reload` (another JVM, the `ignite` user's password, and every node reloaded, not just this one) or
  call a reload API that Ignite.NET does not expose (unverified – please confirm there is none)
* Automatic reload only (`RESTART_ON_SSL_FILE_CHANGE=false`): nothing to run, but renewed certificates wait until 7
  days before expiry, and a renewal that changes the issuer needs the trust stores reloaded first

Open: once the image runs Ignite 2.19, compare a reload on file change with the restart in `SslScenarioTests`, and
revisit the chosen option. What the restart costs to maintain weighs in: 411 lines that only serve it
(`SslFileRestarter`, `SslStore`, `FileChangeWatcher`) with 566 lines of tests, and the restart phases of
`IgniteServerRunner` and of the TLA+ spec (counted on 2026-12-30). `docs/configuration.md` (Certificate rotation)
describes both mechanisms meanwhile.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D11)
- `src/AspNetCore.IgniteServer/SslFileRestarter.cs`
- `src/AspNetCore.IgniteServer/Utils/FileChangeWatcher.cs`
- `src/AspNetCore.IgniteServer/Utils/SslStore.cs`
- `docs/configuration.md` (Certificate rotation)
- ADR-0012
