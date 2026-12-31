--------------------------- MODULE ServerLifecycle ---------------------------
(***************************************************************************)
(* The node lifecycle of the server, as implemented by IgniteServerRunner,  *)
(* NodeRun and ClusterActivator (src/AspNetCore.IgniteServer).              *)
(*                                                                         *)
(* Threads: the Run thread, the Stop caller (the hosted service's          *)
(* StoppingAsync), Restart callers (SslFileRestarter, whose timer callbacks*)
(* can overlap), the Dispose caller, one stop task per start of the node   *)
(* (NodeRun.BeginStop), and Ignite (the node stopping on its own, and the  *)
(* AfterNodeStop callback). Each action is one lock(gate) block of the     *)
(* runner, one NodeRun call, or one call into Ignite; docs/tlaplus/README  *)
(* maps the actions to the code.                                           *)
(*                                                                         *)
(* Time is not modelled: a caller's timeout is GiveUp, which can happen at *)
(* any point of its wait.                                                  *)
(***************************************************************************)
EXTENDS Integers, FiniteSets

CONSTANTS
    Restarters,     \* the Restart callers (SslFileRestarter callbacks)
    LastServer,     \* TRUE: the node is its cluster's only server node
    MaxEnvEvents,   \* how many times a node may stop on its own
    Timeouts,       \* FALSE: no caller's timeout runs out (and the host waits for StoppingAsync before Dispose)
    StopThrows      \* TRUE: Ignition.Stop may throw, before the node stopped or after its stop began

MaxRuns == 1 + Cardinality(Restarters)
Runs == 1..MaxRuns
Phases == {"Idle", "Starting", "Activating", "Running", "Restarting", "Stopping", "Stopped"}

\* IgniteServerRunner.AllowedTransitions
Allowed == [Idle |-> {"Starting", "Stopping"},
            Starting |-> {"Activating", "Stopping", "Stopped"},
            Activating |-> {"Running", "Restarting", "Stopping", "Stopped"},
            Running |-> {"Restarting", "Stopping", "Stopped"},
            Restarting |-> {"Idle", "Stopping", "Stopped"},
            Stopping |-> {"Stopped"},
            Stopped |-> {}]

VARIABLES
    phase, disposed, deactToRestart,      \* IgniteServerRunner, under gate
    current, nruns,                       \* currentRun (0: null), starts so far
    jvm,          \* per start: "none", "up", "cb" (stopped, AfterNodeStop not yet delivered), "down"
    rnode,        \* NodeRun.Node: "pending" (starting), "started", "failed"
    rstop,        \* NodeRun's stop: "none", "graceful", "restart", "cancel"
    tpc, tres,    \* the stop task: "none", "deact", "deactIn", "flag", "stop", "waitCb", "done"; its result
    tdeact,       \* the stop task deactivated the cluster
    rstopping, rstopped, rown,            \* NodeRun.Stopping, .Stopped, .StoppedOnItsOwn
    stopCalls,    \* calls of launcher.Stop per start
    active, stateLock,                    \* the cluster; ClusterActivator.stateLock: "free", "act", "deact"
    runPc, runI, runResult,
    stopPc, stopRun, stopResult,
    rsPc, rsRun, rsResult,
    dPc, dRun,
    ownStop,      \* per start: the node stopped on its own (a history variable, bounded by MaxEnvEvents)
    stopReqRuns,  \* nruns when Stop or Dispose first requested a stop; -1 before
    timedOut,     \* a Restart returned TimedOut (or threw: a stop that throws is handled as one that timed out)
    failRuns,     \* nruns when a Restart timed out (or threw) before Run took the restart; -1 before
    badTransition, wrongRun, undoneDeactivation   \* what the invariants rule out

\* Each variable is in one group. An action leaves the groups it does not touch UNCHANGED as a whole, and names the
\* variables it leaves unchanged only in the groups it touches.
phaseVars == <<phase, badTransition>>                       \* changed together by Transition
runnerVars == <<disposed, deactToRestart, current, nruns>>  \* the rest of IgniteServerRunner's state
nodeRunVars == <<rnode, rstopping, rstopped, rown>>         \* NodeRun's node and signals
stopTaskVars == <<rstop, tpc, tres>>                        \* NodeRun's stop (what BeginStop changes)
taskVars == <<tdeact, stopCalls>>                           \* what the stop task did
clusterVars == <<active, stateLock>>
igniteVars == <<jvm, ownStop>>
runThreadVars == <<runPc, runI, runResult>>
stopVars == <<stopPc, stopRun, stopResult>>
restartVars == <<rsPc, rsRun, rsResult>>
disposeVars == <<dPc, dRun>>
ghostVars == <<stopReqRuns, timedOut, failRuns, wrongRun, undoneDeactivation>>
callerVars == <<stopVars, restartVars, disposeVars>>

vars == <<phaseVars, runnerVars, nodeRunVars, stopTaskVars, taskVars, clusterVars, igniteVars, runThreadVars,
          callerVars, ghostVars>>

\* everything but the Run thread's own variables
exceptRunThread == <<phaseVars, runnerVars, nodeRunVars, stopTaskVars, taskVars, clusterVars, igniteVars, callerVars,
                     ghostVars>>

TypeOK ==
    /\ phase \in Phases
    /\ current \in 0..MaxRuns /\ nruns \in 0..MaxRuns
    /\ jvm \in [Runs -> {"none", "up", "cb", "down"}]
    /\ rnode \in [Runs -> {"pending", "started", "failed"}]
    /\ rstop \in [Runs -> {"none", "graceful", "restart", "cancel"}]
    /\ tpc \in [Runs -> {"none", "deact", "deactIn", "flag", "stop", "waitCb", "done"}]
    /\ stateLock \in {"free", "act", "deact"}
    /\ ownStop \in [Runs -> BOOLEAN]

\* IgniteServerRunner.Transition: a refused change is recorded (the code throws)
Transition(to) ==
    /\ phase' = to
    /\ badTransition' = (badTransition \/ (to # phase /\ to \notin Allowed[phase]))

\* RequestStopUnderGate (Stop, Dispose)
RequestStop ==
    /\ IF phase # "Stopped" THEN Transition("Stopping") ELSE UNCHANGED <<phase, badTransition>>
    /\ rstopping' = IF current # 0 THEN [rstopping EXCEPT ![current] = TRUE] ELSE rstopping
    /\ stopReqRuns' = IF stopReqRuns = -1 THEN nruns ELSE stopReqRuns

\* NodeRun.BeginStop: the first call begins the stop task; null (no change) while starting or after a failed start
BeginStop(i, kind) ==
    IF rnode[i] = "started" /\ rstop[i] = "none"
    THEN /\ rstop' = [rstop EXCEPT ![i] = kind]
         /\ tpc' = [tpc EXCEPT ![i] = IF rstopped[i] THEN "done" ELSE IF kind = "cancel" THEN "stop" ELSE "deact"]
         /\ tres' = [tres EXCEPT ![i] = IF rstopped[i] THEN TRUE ELSE tres[i]]
    ELSE UNCHANGED <<rstop, tpc, tres>>

Init ==
    /\ phase = "Idle" /\ disposed = FALSE /\ deactToRestart = FALSE
    /\ current = 0 /\ nruns = 0
    /\ jvm = [i \in Runs |-> "none"] /\ rnode = [i \in Runs |-> "pending"]
    /\ rstop = [i \in Runs |-> "none"] /\ tpc = [i \in Runs |-> "none"] /\ tres = [i \in Runs |-> FALSE]
    /\ tdeact = [i \in Runs |-> FALSE]
    /\ rstopping = [i \in Runs |-> FALSE] /\ rstopped = [i \in Runs |-> FALSE] /\ rown = [i \in Runs |-> FALSE]
    /\ stopCalls = [i \in Runs |-> 0]
    /\ active = FALSE /\ stateLock = "free"
    /\ runPc = "init" /\ runI = 0 /\ runResult = "none"
    /\ stopPc = "init" /\ stopRun = 0 /\ stopResult = "none"
    /\ rsPc = [r \in Restarters |-> "init"] /\ rsRun = [r \in Restarters |-> 0]
    /\ rsResult = [r \in Restarters |-> "none"]
    /\ dPc = "init" /\ dRun = 0
    /\ ownStop = [i \in Runs |-> FALSE] /\ stopReqRuns = -1 /\ timedOut = FALSE /\ failRuns = -1
    /\ badTransition = FALSE /\ wrongRun = FALSE /\ undoneDeactivation = FALSE

-----------------------------------------------------------------------------
(* The Run thread: Run and RunOnce *)

RunCall ==
    /\ runPc = "init"
    /\ IF disposed
       THEN runPc' = "done" /\ runResult' = "threw"   \* ObjectDisposedException, before the try
       ELSE runPc' = "o1" /\ UNCHANGED runResult
    /\ UNCHANGED <<exceptRunThread, runI>>

\* RunOnce, first lock: no start after a stop; otherwise Starting and a new NodeRun
RunBegin ==
    /\ runPc = "o1"
    /\ IF phase \in {"Stopping", "Stopped"}
       THEN /\ runPc' = "after"
            /\ UNCHANGED <<phase, badTransition, current, nruns, runI>>
       ELSE /\ nruns < MaxRuns
            /\ Transition("Starting")
            /\ nruns' = nruns + 1 /\ current' = nruns + 1 /\ runI' = nruns + 1
            /\ runPc' = "start"
    /\ UNCHANGED <<disposed, deactToRestart, nodeRunVars, stopTaskVars, taskVars, clusterVars, igniteVars,
                   runResult, callerVars, ghostVars>>

\* Ignition.Start brings the node up (its AfterNodeStart); Start has not returned yet
\* Without other server nodes, the cluster is this node's: a persistent one may activate itself (its baseline is
\* complete), so the node may start in an active cluster.
JvmUp ==
    /\ runPc = "start" /\ jvm[runI] = "none"
    /\ jvm' = [jvm EXCEPT ![runI] = "up"]
    /\ IF LastServer THEN active' \in BOOLEAN ELSE UNCHANGED active
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, stopTaskVars, taskVars, stateLock, ownStop, runThreadVars,
                   callerVars, ghostVars>>

\* Ignition.Start throws before the node is up: OnStarted(null), and Run throws
StartFails ==
    /\ runPc = "start" /\ jvm[runI] = "none"
    /\ rnode' = [rnode EXCEPT ![runI] = "failed"]
    /\ runPc' = "finally" /\ runResult' = "threw"
    /\ UNCHANGED <<phaseVars, runnerVars, rstopping, rstopped, rown, stopTaskVars, taskVars, clusterVars,
                   igniteVars, runI, callerVars, ghostVars>>

\* Start returns (also when the node already stopped on its own); second lock: OnStarted, Activating unless Stopping
StartReturns ==
    /\ runPc = "start" /\ jvm[runI] # "none"
    /\ rnode' = [rnode EXCEPT ![runI] = "started"]
    /\ IF phase = "Stopping"
       THEN runPc' = "beginStop" /\ UNCHANGED <<phase, badTransition>>
       ELSE Transition("Activating") /\ runPc' = "o5"
    /\ UNCHANGED <<runnerVars, rstopping, rstopped, rown, stopTaskVars, taskVars, clusterVars, igniteVars, runI,
                   runResult, callerVars, ghostVars>>

\* A stop came during the start: RunOnce begins the same graceful stop (in case Stop gave up)
RunBeginsStop ==
    /\ runPc = "beginStop"
    /\ BeginStop(runI, "graceful")
    /\ runPc' = "waitStopped"
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, taskVars, clusterVars, igniteVars, runI, runResult,
                   callerVars, ghostVars>>

\* Third lock: the run takes deactivatedToRestart
TakeReactivate ==
    /\ runPc = "o5"
    /\ deactToRestart' = FALSE
    /\ runPc' = "activate"
    /\ UNCHANGED <<phaseVars, disposed, current, nruns, nodeRunVars, stopTaskVars, taskVars, clusterVars,
                   igniteVars, runI, runResult, callerVars, ghostVars>>

\* ClusterActivator.ActivateAsync takes stateLock; no activation once the node is being stopped
ActivateEnter ==
    /\ runPc = "activate" /\ stateLock = "free"
    /\ IF rstopping[runI]
       THEN runPc' = "notActivated" /\ UNCHANGED stateLock
       ELSE runPc' = "activating" /\ stateLock' = "act"
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, stopTaskVars, taskVars, active, igniteVars, runI, runResult,
                   callerVars, ghostVars>>

\* Under stateLock: IsActive, SetActive(true). A stopped node throws: caught by RunOnce when the node is stopping
ActivateExit ==
    /\ runPc = "activating"
    /\ stateLock' = "free"
    /\ IF jvm[runI] = "up"
       THEN /\ active' = TRUE
            /\ undoneDeactivation' = (undoneDeactivation \/ tdeact[runI])
            /\ runPc' = "configure"
            /\ UNCHANGED runResult
       ELSE /\ IF rstopping[runI] THEN runPc' = "notActivated" /\ UNCHANGED runResult
               ELSE runPc' = "finally" /\ runResult' = "threw"
            /\ UNCHANGED <<active, undoneDeactivation>>
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, stopTaskVars, taskVars, igniteVars, runI, callerVars,
                   stopReqRuns, timedOut, failRuns, wrongRun>>

\* The rest of ActivateAsync (baseline, password): a stopped node throws, caught when stopping. A password that cannot
\* be applied throws on a running node too, unless it is being stopped (which skips the password): the run fails with
\* its node still up, as a failed activation does, and the stop that follows stops the node (docs/adrs/0010).
Configure ==
    /\ runPc = "configure"
    /\ IF jvm[runI] = "up"
       THEN \/ runPc' = "listen" /\ UNCHANGED runResult
            \/ ~rstopping[runI] /\ runPc' = "finally" /\ runResult' = "failed"
       ELSE IF rstopping[runI] THEN runPc' = "notActivated" /\ UNCHANGED runResult
       ELSE runPc' = "finally" /\ runResult' = "threw"
    /\ UNCHANGED <<exceptRunThread, runI>>

NotActivated ==
    /\ runPc = "notActivated" /\ rstopped[runI]
    /\ runPc' = "after"
    /\ UNCHANGED <<exceptRunThread, runI, runResult>>

\* The event listeners (LocalListen) and the log of the running node: a stopped node may throw, caught when the node
\* is being stopped or restarted (as in the activation)
Listen ==
    /\ runPc = "listen"
    /\ \/ runPc' = "toRunning" /\ UNCHANGED runResult
       \/ /\ jvm[runI] # "up"
          /\ IF rstopping[runI] THEN runPc' = "waitStopped" /\ UNCHANGED runResult
             ELSE runPc' = "finally" /\ runResult' = "threw"
    /\ UNCHANGED <<exceptRunThread, runI>>

\* Fourth lock: Running, unless a stop or restart began, or the node stopped on its own
ToRunning ==
    /\ runPc = "toRunning"
    /\ IF phase = "Activating" THEN Transition("Running") ELSE UNCHANGED <<phase, badTransition>>
    /\ runPc' = "waitStopped"
    /\ UNCHANGED <<runnerVars, nodeRunVars, stopTaskVars, taskVars, clusterVars, igniteVars, runI, runResult,
                   callerVars, ghostVars>>

WaitStopped ==
    /\ runPc = "waitStopped" /\ rstopped[runI]
    /\ runPc' = "after"
    /\ UNCHANGED <<exceptRunThread, runI, runResult>>

\* Run, after RunOnce: start again after a restart, otherwise return whether the stop was requested
AfterRunOnce ==
    /\ runPc = "after"
    /\ IF phase # "Restarting"
       THEN /\ runResult' = IF current # 0 /\ rown[current] THEN "false" ELSE "true"
            /\ runPc' = "finally"
            /\ UNCHANGED <<phase, badTransition>>
       ELSE Transition("Idle") /\ runPc' = "o1" /\ UNCHANGED runResult
    /\ UNCHANGED <<runnerVars, nodeRunVars, stopTaskVars, taskVars, clusterVars, igniteVars, runI, callerVars,
                   ghostVars>>

\* Run's finally, its own lock
RunFinally ==
    /\ runPc = "finally"
    /\ Transition("Stopped")
    /\ runPc' = "done"
    /\ UNCHANGED <<runnerVars, nodeRunVars, stopTaskVars, taskVars, clusterVars, igniteVars, runI, runResult,
                   callerVars, ghostVars>>

-----------------------------------------------------------------------------
(* Stop(timeout), from the hosted service's StoppingAsync *)

StopCall ==
    /\ stopPc = "init"
    /\ RequestStop
    /\ stopRun' = current
    /\ IF current = 0 THEN stopPc' = "done" /\ stopResult' = "true" ELSE stopPc' = "waitStarted" /\ UNCHANGED stopResult
    /\ UNCHANGED <<runnerVars, rnode, rstopped, rown, stopTaskVars, taskVars, clusterVars, igniteVars,
                   runThreadVars, restartVars, disposeVars, timedOut, failRuns, wrongRun, undoneDeactivation>>

\* NodeRun.StopWithin: once started, begin (or join) the graceful stop
StopBegins ==
    /\ stopPc = "waitStarted" /\ rnode[stopRun] # "pending"
    /\ BeginStop(stopRun, "graceful")
    /\ IF rnode[stopRun] = "failed" THEN stopPc' = "done" /\ stopResult' = "true"
       ELSE stopPc' = "waitTask" /\ UNCHANGED stopResult
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, taskVars, clusterVars, igniteVars, runThreadVars, stopRun,
                   restartVars, disposeVars, ghostVars>>

StopEnds ==
    /\ stopPc = "waitTask" /\ tpc[stopRun] = "done"
    /\ stopPc' = "done" /\ stopResult' = IF tres[stopRun] THEN "true" ELSE "false"
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, stopTaskVars, taskVars, clusterVars, igniteVars,
                   runThreadVars, stopRun, restartVars, disposeVars, ghostVars>>

\* The timeout runs out while waiting for the start or the stop
StopGivesUp ==
    /\ Timeouts /\ stopPc \in {"waitStarted", "waitTask"}
    /\ stopPc' = "done" /\ stopResult' = "false"
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, stopTaskVars, taskVars, clusterVars, igniteVars,
                   runThreadVars, stopRun, restartVars, disposeVars, ghostVars>>

-----------------------------------------------------------------------------
(* Restart(timeout), from SslFileRestarter *)

RestartCall(r) ==
    /\ rsPc[r] = "init"
    /\ IF phase \notin {"Activating", "Running"} \/ current = 0
       THEN /\ rsPc' = [rsPc EXCEPT ![r] = "done"] /\ rsResult' = [rsResult EXCEPT ![r] = "NotRunning"]
            /\ UNCHANGED <<phase, badTransition, rstopping, rsRun>>
       ELSE /\ Transition("Restarting")
            /\ rsRun' = [rsRun EXCEPT ![r] = current]
            /\ rstopping' = [rstopping EXCEPT ![current] = TRUE]
            /\ rsPc' = [rsPc EXCEPT ![r] = "waitStarted"]
            /\ UNCHANGED rsResult
    /\ UNCHANGED <<runnerVars, rnode, rstopped, rown, stopTaskVars, taskVars, clusterVars, igniteVars,
                   runThreadVars, stopVars, disposeVars, ghostVars>>

RestartBegins(r) ==
    /\ rsPc[r] = "waitStarted" /\ rnode[rsRun[r]] # "pending"
    /\ BeginStop(rsRun[r], "restart")
    /\ rsPc' = [rsPc EXCEPT ![r] = IF rnode[rsRun[r]] = "failed" THEN "ok" ELSE "waitTask"]
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, taskVars, clusterVars, igniteVars, runThreadVars,
                   stopVars, rsRun, rsResult, disposeVars, ghostVars>>

RestartTaskEnds(r) ==
    /\ rsPc[r] = "waitTask" /\ tpc[rsRun[r]] = "done"
    /\ rsPc' = [rsPc EXCEPT ![r] = IF tres[rsRun[r]] THEN "ok" ELSE "late"]
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, stopTaskVars, taskVars, clusterVars, igniteVars,
                   runThreadVars, stopVars, rsRun, rsResult, disposeVars, ghostVars>>

RestartGivesUp(r) ==
    /\ Timeouts /\ rsPc[r] \in {"waitStarted", "waitTask"}
    /\ rsPc' = [rsPc EXCEPT ![r] = "late"]
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, stopTaskVars, taskVars, clusterVars, igniteVars,
                   runThreadVars, stopVars, rsRun, rsResult, disposeVars, ghostVars>>

RestartOk(r) ==
    /\ rsPc[r] = "ok"
    /\ rsPc' = [rsPc EXCEPT ![r] = "done"] /\ rsResult' = [rsResult EXCEPT ![r] = "Restarting"]
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, stopTaskVars, taskVars, clusterVars, igniteVars,
                   runThreadVars, stopVars, rsRun, disposeVars, ghostVars>>

\* The stop did not end in time, or threw (the catch of Restart); second lock: TimedOut, or the exception, (then
\* Stopping) only if Run has not taken the restart
RestartLate(r) ==
    /\ rsPc[r] = "late"
    /\ CASE phase = "Restarting" ->
              /\ Transition("Stopping") /\ rsResult' = [rsResult EXCEPT ![r] = "TimedOut"] /\ timedOut' = TRUE
              /\ failRuns' = IF failRuns = -1 THEN nruns ELSE failRuns
         [] phase \in {"Stopping", "Stopped"} ->
              /\ rsResult' = [rsResult EXCEPT ![r] = "NotRunning"]
              /\ UNCHANGED <<phase, badTransition, timedOut, failRuns>>
         [] OTHER ->
              /\ rsResult' = [rsResult EXCEPT ![r] = "Restarting"]
              /\ UNCHANGED <<phase, badTransition, timedOut, failRuns>>
    /\ rsPc' = [rsPc EXCEPT ![r] = "done"]
    /\ UNCHANGED <<runnerVars, nodeRunVars, stopTaskVars, taskVars, clusterVars, igniteVars, runThreadVars,
                   stopVars, rsRun, disposeVars, stopReqRuns, wrongRun, undoneDeactivation>>

-----------------------------------------------------------------------------
(* Dispose, which the host calls after StoppingAsync; with a timeout, StoppingAsync may have given up while Stop goes on *)

DisposeCall ==
    /\ dPc = "init" /\ (stopPc = "done" \/ (Timeouts /\ stopPc # "init"))
    /\ disposed' = TRUE
    /\ RequestStop
    /\ dRun' = current
    /\ dPc' = "begin"
    /\ UNCHANGED <<deactToRestart, current, nruns, rnode, rstopped, rown, stopTaskVars, taskVars, clusterVars,
                   igniteVars, runThreadVars, stopVars, restartVars, timedOut, failRuns, wrongRun, undoneDeactivation>>

\* NodeRun.BeginStopIfNoneBegan: a stop with the jobs cancelled, only if no stop began; then a bounded wait
DisposeBegins ==
    /\ dPc = "begin"
    /\ IF dRun # 0 THEN BeginStop(dRun, "cancel") ELSE UNCHANGED <<rstop, tpc, tres>>
    /\ dPc' = "done"
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, taskVars, clusterVars, igniteVars, runThreadVars,
                   stopVars, restartVars, dRun, ghostVars>>

-----------------------------------------------------------------------------
(* The stop task of start i (NodeRun.BeginStop runs it on the thread pool) *)

\* DeactivateIfLastServerNode: TryEnter stateLock, or wait for the activation (GiveUp below)
TaskDeactEnter(i) ==
    /\ tpc[i] = "deact" /\ stateLock = "free"
    /\ stateLock' = "deact" /\ tpc' = [tpc EXCEPT ![i] = "deactIn"]
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, rstop, tres, taskVars, active, igniteVars,
                   runThreadVars, callerVars, ghostVars>>

TaskDeactGivesUp(i) ==
    /\ Timeouts /\ tpc[i] = "deact"
    /\ tpc' = [tpc EXCEPT ![i] = "stop"]
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, rstop, tres, taskVars, clusterVars, igniteVars,
                   runThreadVars, callerVars, ghostVars>>

\* Under stateLock: an active cluster whose last server node this is is deactivated (a stopped node cannot)
TaskDeactivate(i) ==
    /\ tpc[i] = "deactIn"
    /\ LET deact == active /\ LastServer /\ jvm[i] = "up" IN
         /\ active' = (active /\ ~deact)
         /\ tdeact' = [tdeact EXCEPT ![i] = deact]
         /\ tpc' = [tpc EXCEPT ![i] = IF deact /\ rstop[i] = "restart" THEN "flag" ELSE "stop"]
    /\ stateLock' = "free"
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, rstop, tres, stopCalls, igniteVars, runThreadVars,
                   callerVars, ghostVars>>

\* The runner's lock: the next run activates the cluster again
TaskFlag(i) ==
    /\ tpc[i] = "flag"
    /\ deactToRestart' = TRUE /\ tpc' = [tpc EXCEPT ![i] = "stop"]
    /\ UNCHANGED <<phaseVars, disposed, current, nruns, nodeRunVars, rstop, tres, taskVars, clusterVars,
                   igniteVars, runThreadVars, callerVars, ghostVars>>

\* launcher.Stop: the GRACEFUL policy holds the last server node of an active cluster. Nothing happens when the node
\* is down already (it stopped on its own): the task ends as one whose node stopped
Blocked(i) == LastServer /\ active

\* The cluster of the only server node ends with it
ClusterGoesWith(i) == IF LastServer THEN active' = FALSE ELSE UNCHANGED active

TaskStop(i) ==
    /\ tpc[i] = "stop"
    /\ stopCalls' = [stopCalls EXCEPT ![i] = @ + 1]
    /\ IF jvm[i] = "up"
       THEN /\ ~Blocked(i)
            /\ jvm' = [jvm EXCEPT ![i] = "cb"]
            /\ tpc' = [tpc EXCEPT ![i] = "waitCb"]
            /\ ClusterGoesWith(i)
            /\ UNCHANGED tres
       ELSE /\ tpc' = [tpc EXCEPT ![i] = "done"]
            /\ tres' = [tres EXCEPT ![i] = TRUE]
            /\ UNCHANGED <<jvm, active>>
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, rstop, tdeact, stateLock, ownStop, runThreadVars,
                   callerVars, ghostVars>>

\* Ignition.Stop throws (StopThrows): before the node stopped, or once its stop began. The stop task fails, which its
\* callers handle as a stop that did not end in time: Restart as a timeout, Stop as a stop that was not graceful
\* (StoppingAsync catches it), Dispose by logging it
TaskStopThrows(i) ==
    /\ StopThrows /\ tpc[i] \in {"stop", "waitCb"}
    /\ stopCalls' = IF tpc[i] = "stop" THEN [stopCalls EXCEPT ![i] = @ + 1] ELSE stopCalls
    /\ tpc' = [tpc EXCEPT ![i] = "done"] /\ tres' = [tres EXCEPT ![i] = FALSE]
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, rstop, tdeact, clusterVars, igniteVars, runThreadVars,
                   callerVars, ghostVars>>

\* Ignition.Stop returns once the node's AfterNodeStop has been delivered
TaskStopReturns(i) ==
    /\ tpc[i] = "waitCb" /\ jvm[i] = "down"
    /\ tpc' = [tpc EXCEPT ![i] = "done"] /\ tres' = [tres EXCEPT ![i] = TRUE]
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, rstop, taskVars, clusterVars, igniteVars,
                   runThreadVars, callerVars, ghostVars>>

-----------------------------------------------------------------------------
(* Ignite *)

\* The node stops on its own (e.g., segmented)
NodeStopsOnItsOwn(i) ==
    /\ jvm[i] = "up" /\ Cardinality({j \in Runs : ownStop[j]}) < MaxEnvEvents
    /\ jvm' = [jvm EXCEPT ![i] = "cb"] /\ ownStop' = [ownStop EXCEPT ![i] = TRUE]
    /\ ClusterGoesWith(i)
    /\ UNCHANGED <<phaseVars, runnerVars, nodeRunVars, stopTaskVars, taskVars, stateLock, runThreadVars,
                   callerVars, ghostVars>>

\* AfterNodeStop reaches NodeStopHandler: OnNodeStopped signals the current run
AfterNodeStop(i) ==
    /\ jvm[i] = "cb"
    /\ jvm' = [jvm EXCEPT ![i] = "down"]
    /\ IF current = 0
       THEN UNCHANGED <<phase, badTransition, rstopping, rstopped, rown, wrongRun>>
       ELSE LET own == phase \in {"Starting", "Activating", "Running"} IN
              /\ wrongRun' = (wrongRun \/ i # current)
              /\ IF own THEN Transition("Stopping") ELSE UNCHANGED <<phase, badTransition>>
              /\ rown' = [rown EXCEPT ![current] = own]
              /\ rstopping' = [rstopping EXCEPT ![current] = TRUE]
              /\ rstopped' = [rstopped EXCEPT ![current] = TRUE]
    /\ UNCHANGED <<runnerVars, rnode, stopTaskVars, taskVars, clusterVars, ownStop, runThreadVars, callerVars,
                   stopReqRuns, timedOut, failRuns, undoneDeactivation>>

-----------------------------------------------------------------------------

RunStep == RunCall \/ RunBegin \/ JvmUp \/ StartReturns \/ RunBeginsStop \/ TakeReactivate \/ ActivateEnter
           \/ ActivateExit \/ Configure \/ NotActivated \/ Listen \/ ToRunning \/ WaitStopped \/ AfterRunOnce
           \/ RunFinally

TaskStep(i) == TaskDeactEnter(i) \/ TaskDeactivate(i) \/ TaskFlag(i) \/ TaskStop(i) \/ TaskStopReturns(i)

Next ==
    \/ RunStep \/ StartFails
    \/ StopCall \/ StopBegins \/ StopEnds \/ StopGivesUp
    \/ \E r \in Restarters : RestartCall(r) \/ RestartBegins(r) \/ RestartTaskEnds(r) \/ RestartGivesUp(r)
                             \/ RestartOk(r) \/ RestartLate(r)
    \/ DisposeCall \/ DisposeBegins
    \/ \E i \in Runs : TaskStep(i) \/ TaskDeactGivesUp(i) \/ TaskStopThrows(i) \/ NodeStopsOnItsOwn(i)
                      \/ AfterNodeStop(i)

Spec == Init /\ [][Next]_vars

\* Liveness: the threads make progress, Ignite delivers AfterNodeStop and Stop is called. Timeouts (GiveUp), failed
\* starts, own stops, restarts and Dispose are possible but not forced. Stops that throw are not (StopThrows = FALSE):
\* one that throws before the node stopped leaves it running, and the process ends without Run returning.
FairSpec ==
    /\ Spec
    /\ WF_vars(RunStep)
    /\ WF_vars(StopCall \/ StopBegins \/ StopEnds)
    /\ \A r \in Restarters : WF_vars(RestartBegins(r) \/ RestartTaskEnds(r) \/ RestartOk(r) \/ RestartLate(r))
    /\ WF_vars(DisposeBegins)
    /\ \A i \in Runs : WF_vars(TaskStep(i)) /\ WF_vars(AfterNodeStop(i))

-----------------------------------------------------------------------------
(* Properties *)

\* Two nodes never run at once (ports, the work directory)
AtMostOneNode == Cardinality({i \in Runs : jvm[i] \in {"up", "cb"}}) <= 1

\* A stop requested by Stop or Dispose is never undone: no start of the node after it
StopWins == stopReqRuns # -1 => nruns = stopReqRuns

\* A restart that timed out or threw before Run took it is never followed by a start: SslFileRestarter stops the server
FailedRestartStartsNoNode == failRuns # -1 => nruns = failRuns

\* Ignite stops a node once: launcher.Stop is called at most once per start
OneStopPerNode == \A i \in Runs : stopCalls[i] <= 1

\* Activating or Running only while the current node is up (or its AfterNodeStop is on its way)
PhaseMatchesNode == phase \in {"Activating", "Running"} => current # 0 /\ jvm[current] \in {"up", "cb"}

\* Only the changes of AllowedTransitions; AfterNodeStop always concerns the current run; an activation never
\* undoes the deactivation of its own stopping node
NoBadTransition == ~badTransition
CallbackForCurrentRun == ~wrongRun
NoActivationUndoesDeactivation == ~undoneDeactivation

\* Run returns false only after its node stopped on its own, and true only after a requested stop (or a restart
\* that timed out, which SslFileRestarter reports by stopping the server)
RunResultHonest ==
    /\ runResult = "false" => \E i \in Runs : rown[i]
    /\ runResult = "true" => stopReqRuns # -1 \/ timedOut

\* Run throws only when it must: a Run called after Dispose, or a start of its own that failed or whose node stopped
\* on its own. A requested stop or restart never makes it throw (the hosted service would report a restart as a
\* failure). A password that cannot be applied is a failure of its own: its result is "failed", not "threw".
RunThrowsOnlyOnFailure ==
    runResult = "threw" => \/ runI = 0 /\ disposed
                           \/ runI # 0 /\ (rnode[runI] = "failed" \/ ownStop[runI])

\* Liveness: once Stop is called, Run returns, and so do Stop and every Restart that was called
StopEndsTheRun == stopPc # "init" ~> runPc = "done"
CallsReturn == /\ stopPc # "init" ~> stopPc = "done"
               /\ \A r \in Restarters : rsPc[r] # "init" ~> rsPc[r] = "done"
=============================================================================
