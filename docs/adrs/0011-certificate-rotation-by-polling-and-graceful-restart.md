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
online, or while this node is still catching up after its start (`IgniteServerRunner.GetRestartBlocker`,
`SslFileRestarter.MaxRestartDelay`); the cluster's last server node does not wait. `RESTART_ON_SSL_FILE_CHANGE` turns it
off.

This record documents a decision the code already embodies (existing-system map, D11); accepting it
makes it binding.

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
  renewal): the jitter alone made overlap the usual case, as three nodes whose files change at the same moment draw
  their delays from 0 to 60 s and all restart at least 20 s apart with a probability of only (1 − 40/60)³ ≈ 4%
* Bad, because overlap stays possible: a node that has returned may still be receiving its partitions, which this node
  cannot see. Its `GRACEFUL` stop then waits, and after `GRACEFUL_STOP_TIMEOUT_IN_SECONDS` (20 s) the server exits with
  `1` while its node holds the only copy of some partitions: a persistent cluster has them back once the pod restarts;
  an in-memory cluster loses them, so the docs recommend Kubernetes-driven rolling restarts there
* Bad, because rotation can be late by up to 10 minutes, and after that a node restarts even while it is unsafe (e.g.,
  a baseline node gone for good), with a warning
* Bad, because a restart is an outage of that node
* Good, because a store that does not open with its password (e.g., cut off, or renewed with another password) no longer
  stops the cluster: every node gets the same files, so all of them would restart, and none could start. The nodes keep
  running with the previous certificates, and log an error
* Bad, because a renewal that also changes the password of a store no longer takes effect on its own: a container of
  Kubernetes that exited would have restarted with the new password of its Secret. It needs a rolling restart
* Neutral, because only the store and its password are checked, not its certificates (e.g., an expired one), and only
  for files that opened when the watch began: in a format that only Java reads, a renewed file restarts the node
  unchecked
* Bad, because files that cannot be watched (e.g., in a missing directory) stop the server before its node starts

### Confirmation

`SslFileRestarterTests` (among them `OfflineBaselineNode_DelaysTheRestart_AtMostTheMaxDelay`,
`BaselineNodesOnline_DoNotDelayTheRestart`, `LastServerNode_IsNotDelayed_ByTheOfflineBaselineNodes`,
`NodeCatchingUp_DelaysTheRestart`, `SslFiles_WithoutAClientCertificate_AreTheStores`,
`SslFiles_OfAConfigurationFile_AreItsStores`, `RestartThatThrows_FailsTheServer_InsteadOfTheProcess`,
`RestartThatThrows_OnceRunTookTheRestart_IsARestart`,
`AStoreThatDoesNotOpen_KeepsTheNodeRunning_UntilItIsRepaired`,
`AStoreThatOnlyJavaReads_DoesNotKeepTheNodeFromItsRestart` and `ALaterRotation_WaitsTheWholeMaxDelayAgain`),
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

* `USE_CLIENT_SSL=true` with `SSL_CLIENT_AUTH=false` and no `SSL_CLIENT_CERTIFICATE_PATH` stopped the server, as
  `SslFileRestarter.GetSslFiles` listed the unset path (2026-12-21).
* A node stop that throws during the restart would have crashed the process from the watcher's timer thread.
  `IgniteServerRunner.Restart` handles it as a stop that timed out, so the server exits with `1`; the TLA+ spec models
  it (`FailedRestartStartsNoNode`) (2026-12-21).
* The stores that the `sslContextFactory` of a `-ConfigFile` names were not watched (2026-12-25).
* A renewed store that no node can open stopped the whole cluster: both nodes of a test cluster restarted, and neither
  started again. `SslFileRestarter.OnFilesChanged` now opens the files with their passwords first (`SslStore.Opens`: JKS
  by its digest, PKCS12 with .NET, without its limit of 200 certificates, which Java does not have) (2026-12-25).

Implemented in 2.19.0, authorized by the maintainer before acceptance, which remains the maintainer's (the
decision-record gate binds from `main` onward): the wait on 2026-12-05, the fixes on the dates above.

Ignite 2.19 reloads SSL contexts without a restart (its 2.19.0 release notes, and SSL/TLS, Upgrading Certificates, in
the documentation of its `ignite-2.19` branch): `control.sh --ssl reload` reloads the stores of every server and
thick-client node, and automatic reload, which Ignite.NET's `SslContextFactory` cannot turn off, does so 7 days before
the earliest certificate expires. Open connections keep their context, and a failed reload keeps the previous one. The
options there:

* Restart on file change (chosen): unchanged; a renewal before the 7 days restarts the node, so automatic reload rarely
  fires
* Reload on file change instead of restarting: no outage and no restart ordering, but the server would run
  `control.sh --ssl reload` (another JVM, the `ignite` user's password, and every node reloaded, not just this one) or
  call a reload API that Ignite.NET does not expose (unverified – please confirm there is none)
* Automatic reload only (`RESTART_ON_SSL_FILE_CHANGE=false`): nothing to run, but renewed certificates wait until 7
  days before expiry, and a renewal that changes the issuer needs the trust stores reloaded first

Open: once the image runs Ignite 2.19, compare a reload on file change with the restart in `SslScenarioTests`, and
revisit the chosen option. `docs/configuration.md` (Certificate rotation) describes both mechanisms meanwhile.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D11)
- `src/AspNetCore.IgniteServer/SslFileRestarter.cs`
- `src/AspNetCore.IgniteServer/Utils/FileChangeWatcher.cs`
- `src/AspNetCore.IgniteServer/Utils/SslStore.cs`
- `docs/configuration.md` (Certificate rotation)
- ADR-0012
