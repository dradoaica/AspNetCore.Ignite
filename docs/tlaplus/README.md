# TLA+ specifications

| Folder                                     | What it models                                                                                | Code                                                              |
|--------------------------------------------|-----------------------------------------------------------------------------------------------|-------------------------------------------------------------------|
| [`ServerLifecycle/`](ServerLifecycle/)     | Starts, restarts and stops of the server node, and the activation and deactivation of its cluster | `IgniteServerRunner.cs`, `NodeRun.cs`, `ClusterActivator.cs` (`src/AspNetCore.IgniteServer`) |

The spec models the code as implemented. The `tla` job of the Tests workflow checks every config below
(`scripts/ci/check-tla.sh`), so a spec that no longer holds fails the build, and the release. A change to how the runner
starts, restarts or stops the node updates the spec too (CONTRIBUTING.md, Node lifecycle).

Running, with TLC from `tla2tools.jar` of the [v1.7.4 release](https://github.com/tlaplus/tlaplus/releases/tag/v1.7.4)
(SHA-256 `936a262061c914694dfd669a543be24573c45d5aa0ff20a8b96b23d01e050e88`; a release, unlike the rebuilt v1.8.0
pre-release, keeps its hash) and Java 11 or later:

```
scripts/ci/check-tla.sh                  # every config; downloads TLC into a temporary directory (or TLC_DIR)
scripts/ci/check-tla.sh MCSafety         # one config
```

or by hand, from `docs/tlaplus/ServerLifecycle`:

```
java -XX:+UseParallelGC -cp tla2tools.jar tlc2.TLC -workers auto -config MCSafety.cfg ServerLifecycle.tla
```

By hand, TLC writes its state directory (`states/`) and the trace of a violation (`*_TTrace_*`) next to the spec; both
are ignored by git. The script writes the states next to the jar instead. The results below are those of v1.7.4 (on
Java 25), after the password failure of `docs/adrs/0010` was added; the spec before it gave the same results on v1.7.4
and on the v1.8.0 pre-release (TLC2 2026.11.27.201609, rev `bfe0877`) that first checked it.

## ServerLifecycle

Each action of `ServerLifecycle.tla` is one `lock (gate)` block of the runner, one call of `NodeRun`, or one call into
Ignite, and names the code it stands for. Every variable is in one group (`phaseVars`, `nodeRunVars`, `runThreadVars`,
...): an action leaves the groups it does not touch `UNCHANGED` as a whole, so a new variable goes into a group and
changes only the actions that use that group.

| Spec                                                              | Code                                                                                                   |
|-------------------------------------------------------------------|--------------------------------------------------------------------------------------------------------|
| `RunCall`, `RunBegin`, `AfterRunOnce`, `RunFinally`               | `IgniteServerRunner.Run` and the first lock of `RunOnce`                                               |
| `JvmUp`, `StartReturns`, `StartFails`                             | `launcher.Start` and the lock after it (`NodeRun.OnStarted`)                                           |
| `RunBeginsStop`                                                   | `RunOnce` when a stop came during the start (`NodeRun.BeginStop`)                                      |
| `TakeReactivate`, `ActivateEnter`, `ActivateExit`, `Configure`    | `deactivatedToRestart`, `ClusterActivator.ActivateAsync` (under `stateLock`, then baseline and password) |
| `NotActivated`, `Listen`, `ToRunning`, `WaitStopped`              | the rest of `RunOnce`: the event listeners, `Running`, the wait for `NodeRun.Stopped`                  |
| `StopCall`, `StopBegins`, `StopEnds`, `StopGivesUp`               | `IgniteServerRunner.Stop` (`RequestStopUnderGate`, `NodeRun.StopWithin`)                               |
| `RestartCall`, `RestartBegins`, `RestartTaskEnds`, `RestartOk`, `RestartLate`, `RestartGivesUp` | `IgniteServerRunner.Restart`                                               |
| `DisposeCall`, `DisposeBegins`                                    | `IgniteServerRunner.Dispose` (`NodeRun.BeginStopIfNoneBegan`)                                          |
| `TaskDeactEnter`, `TaskDeactGivesUp`, `TaskDeactivate`, `TaskFlag`, `TaskStop`, `TaskStopReturns`, `TaskStopThrows` | the stop task: `IgniteServerRunner.StopGracefully` (`ClusterActivator.DeactivateIfLastServerNode`, `launcher.Stop`) |
| `NodeStopsOnItsOwn`, `AfterNodeStop`                              | Ignite: a node that stops on its own; `NodeStopHandler` and `OnNodeStopped`                           |

Abstractions:

- Time is not modelled. A timeout is a `GiveUp` action, possible at any point of its wait (`Timeouts = TRUE`).
- `NodeRun.StopWithin` waits for the start and begins the stop in one step; both only read and set `NodeRun`'s own
  state.
- `LastServer = TRUE` stands for a cluster of this node alone: the GRACEFUL shutdown policy holds the node of an active
  cluster (`Blocked`), the cluster ends with the node, and a persistent one may activate itself when the node starts
  (`JvmUp`). With other server nodes (`LastServer = FALSE`), the stop is never held, and the cluster stays as it is.
- The baseline, the rebalancing and `WaitForServerNodes` are not modelled: the activation may take any time
  (stuttering). The password is modelled only by its failure (`Configure`): a password that cannot be applied fails the
  run with its node still up (`runResult = "failed"`, `docs/adrs/0010`), unless the node is being stopped.
- A stop that throws (`StopThrows = TRUE`, `TaskStopThrows`) ends the stop task as one that did not stop in time:
  `Restart` handles both alike (it throws instead of returning `TimedOut`), `StopAsync` reports both as a stop that was
  not graceful, and `Dispose` logs both. Not in the liveness configs: a stop that throws before the node stopped leaves
  it running, and the process ends without `Run` returning.
- Overlapping `SslFileRestarter` callbacks are two Restart callers (`Restarters`). The host calls `Dispose` after
  `StopAsync`; with timeouts, `StopAsync` may have given up while `Stop` goes on.

| Config                     | Checks                                                                                                    | Result                           |
|----------------------------|-----------------------------------------------------------------------------------------------------------|----------------------------------|
| `MCSafety.cfg`             | the invariants below, two restarters, timeouts, stops that throw, one own stop, other server nodes       | holds (6,045,198 distinct states) |
| `MCSafetyLastServer.cfg`   | the same, for the cluster's only server node                                                               | holds (18,277,238 distinct states) |
| `MCLiveness.cfg`           | `StopEndsTheRun`, `CallsReturn` without timeouts                                                          | holds (174,190 distinct states)   |
| `MCLivenessLastServer.cfg` | the same, for the cluster's only server node                                                              | holds (494,986 distinct states)   |

Invariants: `AtMostOneNode` (two nodes never run at once), `StopWins` (no start after a requested stop),
`FailedRestartStartsNoNode` (no start after a restart that timed out or whose stop threw before `Run` took it),
`OneStopPerNode` (`launcher.Stop` once per start), `PhaseMatchesNode` (`Activating` or `Running` only while the node is
up), `NoBadTransition` (`IgniteServerRunner.AllowedTransitions`), `CallbackForCurrentRun` (`OnNodeStopped` concerns the
current run), `NoActivationUndoesDeactivation`, `RunResultHonest` (what `Run` returns) and `RunThrowsOnlyOnFailure`
(`Run` throws only after a `Dispose`, or for a start of its own that failed or whose node stopped on its own, which
the history variable `ownStop` records per start; a password that cannot be applied ends it as `"failed"`).
Liveness, with fair threads and Ignite delivering `AfterNodeStop`: once `Stop` is called, `Run` returns
(`StopEndsTheRun`), and so do `Stop` and every `Restart` that was called (`CallsReturn`).

Mutation checks: each property catches the bug it is there for (each a one-line change of the spec):

| Mutation                                                                                        | Config                     | Caught by                                  |
|-------------------------------------------------------------------------------------------------|----------------------------|--------------------------------------------|
| A node that stops on its own leaves the phase as it is (an earlier version of the runner)       | `MCSafety.cfg`             | `PhaseMatchesNode` (7-state trace)         |
| `NodeRun.BeginStop` begins a stop on every call                                                 | `MCSafety.cfg`             | `OneStopPerNode` (12)                      |
| `RunOnce` starts a node after a stop was requested                                              | `MCSafety.cfg`             | `StopWins` (4)                             |
| The activation does not check whether the node is being stopped                                 | `MCSafetyLastServer.cfg`   | `NoActivationUndoesDeactivation` (12)      |
| `RunOnce` returns without waiting for its node to stop                                          | `MCSafety.cfg`             | `AtMostOneNode` (16, checked alone)        |
| The node's `Stopped` event, subscribed after `Start` returns, misses a stop during the start (an earlier version of the runner, before the lifecycle handler) | `MCLiveness.cfg` | `StopEndsTheRun` (19)            |
| The last server node stops without deactivating its cluster                                     | `MCLivenessLastServer.cfg` | `StopEndsTheRun`, `CallsReturn` (13)       |
| Nothing catches the listeners' failure on a node stopped or restarted meanwhile (finding 1)     | `MCSafety.cfg`             | `RunThrowsOnlyOnFailure` (14)              |
| A restart that timed out, or whose stop threw, leaves the phase `Restarting` (finding 2)        | `MCSafety.cfg`             | `FailedRestartStartsNoNode` (15)           |

### Findings

1. **A restart right after the activation failed the server.** After `ActivateAsync` returned, `RunOnce` registered the
   event listeners and logged the running node outside any `catch`. A restart (renewed SSL files) or a stop in that
   window stops the node, these calls to it fail, and `Run` threw: the hosted service reported a restart as a failure
   and stopped the server with exit code `1` (a stop was only logged as an error). TLC found it as a 14-state trace of
   `RunThrowsOnlyOnFailure`. Fixed as in the activation: the exception is caught when the node is being stopped, and
   the run waits for the node to stop; `IgniteServerLifecycleTests.RestartBetweenTheActivationAndTheListeners_RestartsTheNode`
   fails without the fix.

2. **A restart whose stop threw started the node again.** `SslFileRestarter` caught an exception from
   `IgniteServerRunner.Restart`, but the runner stayed in `Restarting`: when the node had stopped before the stop threw,
   `Run` started it again while the server stopped. Shown with a fake node (`SslFileRestarterTests`); TLC finds it as a
   15-state trace of `FailedRestartStartsNoNode` once stops may throw (`StopThrows`). Fixed as on a timeout: `Restart`
   moves a run still in `Restarting` to `Stopping` before it rethrows, and returns `Restarting` when `Run` has already
   taken the restart; `RestartThatThrows_FailsTheServer_InsteadOfTheProcess` and
   `RestartThatThrows_OnceRunTookTheRestart_IsARestart` cover both orders.
