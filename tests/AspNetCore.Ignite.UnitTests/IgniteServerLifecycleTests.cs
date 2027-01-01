using Apache.Ignite.Core.Configuration;
using Apache.Ignite.Core.Events;
using Apache.Ignite.Core.Lifecycle;
using AspNetCore.IgniteServer;
using AspNetCore.IgniteServer.Listeners;
using Serilog;
using Serilog.Core;
using Xunit;
using Phase = AspNetCore.IgniteServer.IgniteServerRunner.Phase;
using RestartResult = AspNetCore.IgniteServer.IgniteServerRunner.RestartResult;

namespace AspNetCore.Ignite.UnitTests;

/// <summary>
///     The orderings of starts, restarts and stops of <see cref="IgniteServerRunner" />, on nodes of a fake launcher
///     whose stops can be held back (the integration tests cannot time them).
/// </summary>
public sealed class IgniteServerLifecycleTests
{
    // what ClusterActivator logs when it skips an activation, or when a stop waits for one
    private const string ActivationSkipped = "The cluster is not activated: the node is being stopped.";
    private const string StopWaitsForTheActivation = "waiting for the activation to end";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Restart_StartsTheNodeAgain_AndStopEndsTheRun()
    {
        FakeNodeLauncher launcher = new();
        using var runner = CreateRunner(launcher);
        var run = runner.Run();
        runner.RebalanceTracker.OnStarted("a");

        Assert.Equal(RestartResult.Restarting, runner.Restart(Timeout));
        await FakeNodeLauncher.Eventually(() => launcher.Started == 2 && runner.Node != null);
        // the restarted node catches up from the beginning
        Assert.Empty(runner.RebalanceTracker.RebalancingCaches);
        Assert.True(runner.Stop(Timeout));

        // true: the run ended with the stop that was requested
        Assert.True(await run.WaitAsync(Timeout));
        Assert.Equal(2, launcher.Started);
        // the cluster has another server node, which goes on serving
        Assert.Equal(0, launcher.Deactivations);
    }

    [Fact]
    public async Task NodeThatStopsOnItsOwn_EndsTheRun()
    {
        FakeNodeLauncher launcher = new();
        using var runner = CreateRunner(launcher);
        var run = runner.Run();

        launcher.Stop(runner.Node!.Name, false);

        // false: nobody asked for that stop
        Assert.False(await run.WaitAsync(Timeout));
        Assert.Equal(1, launcher.Started);
        Assert.Equal(Phase.Stopped, runner.CurrentPhase);
    }

    [Fact]
    public async Task NodeThatStopsOnItsOwn_IsNoLongerRunning_AtOnce()
    {
        FakeNodeLauncher launcher = new();
        using var runner = CreateRunner(launcher);
        // Notified right after the runner's own handler, as Ignite notifies them in order: what the runner says
        // between the node's stop and the end of the run.
        (Phase Phase, bool HasNode, bool IsReady, RestartResult Restart)? seen = null;
        runner.Configuration.LifecycleHandlers =
        [
            .. runner.Configuration.LifecycleHandlers,
            new LifecycleProbe(() => seen = (runner.CurrentPhase, runner.Node != null, runner.CheckReady(),
                runner.Restart(Timeout))
            ),
        ];
        var run = runner.Run();

        launcher.Stop(runner.Node!.Name, false);

        Assert.False(await run.WaitAsync(Timeout));
        // Stopped when the run already ended on another thread; never a phase of a running node
        Assert.NotNull(seen);
        Assert.Contains(seen.Value.Phase, (Phase[])[Phase.Stopping, Phase.Stopped,]);
        Assert.False(seen.Value.HasNode);
        Assert.False(seen.Value.IsReady);
        Assert.Equal(RestartResult.NotRunning, seen.Value.Restart);
    }

    [Fact]
    public async Task NodeThatStopsBeforeItsStartReturns_EndsTheRun()
    {
        // The stop is seen through the lifecycle handler of the configuration, which is in place before the start.
        FakeNodeLauncher launcher = new()
        {
            StopsWhileStarting = true,
        };
        using var runner = CreateRunner(launcher);

        Assert.False(await runner.Run().WaitAsync(Timeout));
        Assert.Null(runner.Node);
        Assert.Equal(Phase.Stopped, runner.CurrentPhase);
    }

    [Fact]
    public async Task StartThatFails_EndsTheRunInStopped()
    {
        FakeNodeLauncher launcher = new()
        {
            BeforeStarted = () => throw new InvalidOperationException("The JVM failed to start."),
        };
        using var runner = CreateRunner(launcher);

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.Run().WaitAsync(Timeout));
        Assert.Equal(Phase.Stopped, runner.CurrentPhase);
        // nothing to stop
        Assert.True(runner.Stop(Timeout));
    }

    [Fact]
    public void Restart_WithoutRunningNode_DoesNothing()
    {
        FakeNodeLauncher launcher = new();
        using var runner = CreateRunner(launcher);

        Assert.Equal(RestartResult.NotRunning, runner.Restart(Timeout));
        Assert.Equal(0, launcher.Started);
    }

    [Fact]
    public async Task RestartThatTimesOut_IsNotStartedAgain_AndStopWaitsForThatStop()
    {
        FakeNodeLauncher launcher = new();
        using var runner = CreateRunner(launcher);
        var run = runner.Run();
        using ManualResetEventSlim release = new();
        launcher.BeforeStopped = release.Wait;

        Assert.Equal(RestartResult.TimedOut, runner.Restart(TimeSpan.FromMilliseconds(100)));
        // the node is still stopping: the stop that follows waits for it rather than reporting it stopped
        Assert.False(runner.Stop(TimeSpan.FromMilliseconds(100)));
        release.Set();

        await run.WaitAsync(Timeout);
        Assert.True(runner.Stop(Timeout));
        Assert.Equal(1, launcher.Started);
    }

    [Fact]
    public async Task RestartWhoseStopEndsJustAfterTheTimeout_IsReportedAsRestarting()
    {
        FakeNodeLauncher launcher = new();
        using var runner = CreateRunner(launcher);
        var run = runner.Run();
        using ManualResetEventSlim release = new();
        // The node reports its stop (the run starts it again), but Ignition.Stop returns only after the timeout.
        launcher.AfterStopped = release.Wait;

        var result = runner.Restart(TimeSpan.FromSeconds(1));
        release.Set();

        Assert.Equal(RestartResult.Restarting, result);
        await FakeNodeLauncher.Eventually(() => launcher.Started == 2);
        Assert.True(runner.Stop(Timeout));
        await run.WaitAsync(Timeout);
    }

    [Fact]
    public async Task Dispose_DoesNotWaitForAStopThatTimedOut()
    {
        FakeNodeLauncher launcher = new();
        var runner = CreateRunner(launcher);
        _ = runner.Run();
        using ManualResetEventSlim release = new();
        launcher.BeforeStopped = release.Wait;
        Assert.False(runner.Stop(TimeSpan.FromMilliseconds(100)));

        await Task.Run(runner.Dispose).WaitAsync(Timeout);
        release.Set();
    }

    [Fact]
    public async Task Dispose_WaitsForTheStopOfARunningNode_AtMostTheGracefulStopTimeout()
    {
        FakeNodeLauncher launcher = new();
        var runner = CreateRunner(launcher, 1);
        _ = runner.Run();
        await FakeNodeLauncher.Eventually(() => runner.Node != null);
        using ManualResetEventSlim release = new();
        launcher.BeforeStopped = release.Wait;

        await Task.Run(runner.Dispose).WaitAsync(Timeout);
        Assert.Equal(1, launcher.Stops);
        release.Set();
    }

    [Fact]
    public async Task Dispose_DoesNotThrow_WhenTheStopFails()
    {
        FakeNodeLauncher launcher = new();
        var runner = CreateRunner(launcher);
        _ = runner.Run();
        await FakeNodeLauncher.Eventually(() => runner.Node != null);
        launcher.BeforeStopped = () => throw new InvalidOperationException("The JVM is gone.");

        runner.Dispose();

        Assert.Equal(1, launcher.Stops);
    }

    [Fact]
    public async Task Stop_WhileTheNodeStarts_WaitsForTheStart_AndStopsTheNode()
    {
        FakeNodeLauncher launcher = new();
        using var runner = CreateRunner(launcher);
        using ManualResetEventSlim starting = new(), release = new();
        launcher.BeforeStarted = () =>
        {
            starting.Set();
            release.Wait();
        };
        var run = Task.Run(runner.Run);
        Assert.True(starting.Wait(Timeout));

        var stop = Task.Run(() => runner.Stop(Timeout));
        await FakeNodeLauncher.Eventually(() => runner.CurrentPhase == Phase.Stopping);
        // Once the stop has begun, time for it to report a stop while the node still starts, which it must not do.
        // (Only a broken stop could pass in that time; a working one cannot fail.)
        await Task.Delay(200);
        Assert.False(stop.IsCompleted);
        release.Set();

        Assert.True(await stop.WaitAsync(Timeout));
        await run.WaitAsync(Timeout);
        Assert.Equal(1, launcher.Stops);
    }

    [Fact]
    public async Task Stop_WhileTheNodeStartsLongerThanTheTimeout_IsNotGraceful_AndTheNodeStopsOnceStarted()
    {
        FakeNodeLauncher launcher = new();
        using var runner = CreateRunner(launcher);
        using ManualResetEventSlim starting = new(), release = new();
        launcher.BeforeStarted = () =>
        {
            starting.Set();
            release.Wait();
        };
        var run = Task.Run(runner.Run);
        Assert.True(starting.Wait(Timeout));

        Assert.False(runner.Stop(TimeSpan.FromMilliseconds(100)));
        release.Set();

        await run.WaitAsync(Timeout);
        Assert.Equal(1, launcher.Stops);
        Assert.Null(runner.Node);
    }

    [Fact]
    public async Task Stop_BeforeTheRun_StartsNoNode()
    {
        FakeNodeLauncher launcher = new();
        using var runner = CreateRunner(launcher);

        Assert.True(runner.Stop(Timeout));
        Assert.True(await runner.Run().WaitAsync(Timeout));

        Assert.Equal(0, launcher.Started);
    }

    [Fact]
    public async Task Phases_FollowTheStateDiagram()
    {
        FakeNodeLauncher launcher = new();
        using var runner = CreateRunner(launcher);
        Assert.Equal(Phase.Idle, runner.CurrentPhase);
        // in memory, the run gets as far as Running before it returns its task
        var run = runner.Run();
        Assert.Equal(Phase.Running, runner.CurrentPhase);

        using (ManualResetEventSlim stopping = new(), releaseStop = new())
        {
            HoldTheStops(launcher, stopping, releaseStop);
            var restart = Task.Run(() => runner.Restart(Timeout));
            Assert.True(stopping.Wait(Timeout));
            Assert.Equal(Phase.Restarting, runner.CurrentPhase);
            releaseStop.Set();
            Assert.Equal(RestartResult.Restarting, await restart.WaitAsync(Timeout));
        }

        await FakeNodeLauncher.Eventually(() => launcher.Started == 2 && runner.CurrentPhase == Phase.Running);
        using (ManualResetEventSlim stopping = new(), releaseStop = new())
        {
            HoldTheStops(launcher, stopping, releaseStop);
            var stop = Task.Run(() => runner.Stop(Timeout));
            Assert.True(stopping.Wait(Timeout));
            Assert.Equal(Phase.Stopping, runner.CurrentPhase);
            releaseStop.Set();
            Assert.True(await stop.WaitAsync(Timeout));
        }

        await run.WaitAsync(Timeout);
        Assert.Equal(Phase.Stopped, runner.CurrentPhase);
    }

    [Fact]
    public async Task Stop_DuringTheActivation_LeavesTheClusterInactive()
    {
        FakeNodeLauncher launcher = new();
        CollectingSink logs = new();
        await using var logger = logs.CreateLogger();
        using var runner = CreateRunner(launcher, logger: logger);
        using ManualResetEventSlim activating = new(), releaseActivation = new(), stopping = new(), releaseStop = new();
        HoldTheActivation(launcher, activating, releaseActivation);
        HoldTheStops(launcher, stopping, releaseStop);
        var run = Task.Run(runner.Run);
        Assert.True(activating.Wait(Timeout));

        // the activation goes on while the node is still stopping
        var stop = Task.Run(() => runner.Stop(Timeout));
        Assert.True(stopping.Wait(Timeout));
        releaseActivation.Set();
        await FakeNodeLauncher.Eventually(() => logs.Logged(ActivationSkipped) || launcher.ActivatedNodes.Count > 0);
        releaseStop.Set();

        Assert.True(await stop.WaitAsync(Timeout));
        await run.WaitAsync(Timeout);
        Assert.Empty(launcher.ActivatedNodes);
    }

    [Fact]
    public async Task Restart_DuringTheActivation_ActivatesOnlyTheRestartedNode()
    {
        FakeNodeLauncher launcher = new();
        using var runner = CreateRunner(launcher);
        using ManualResetEventSlim activating = new(), releaseActivation = new(), stopping = new(), releaseStop = new();
        HoldTheActivation(launcher, activating, releaseActivation);
        HoldTheStops(launcher, stopping, releaseStop);
        var run = Task.Run(runner.Run);
        Assert.True(activating.Wait(Timeout));

        var restart = Task.Run(() => runner.Restart(Timeout));
        Assert.True(stopping.Wait(Timeout));
        releaseActivation.Set();
        releaseStop.Set();

        Assert.Equal(RestartResult.Restarting, await restart.WaitAsync(Timeout));
        await FakeNodeLauncher.Eventually(() => launcher.ActivatedNodes.Count > 0);
        Assert.True(runner.Stop(Timeout));
        await run.WaitAsync(Timeout);
        // the first node was being restarted when its activation went on
        Assert.Equal(["node-2",], launcher.ActivatedNodes);
    }

    /// <summary>
    ///     A new cluster accepts the default password until its first activation, however long it waits for its nodes
    ///     (docs/adrs/0010); one that has a baseline was activated before, and has its own password.
    /// </summary>
    [Theory]
    [InlineData("new-password", false, true)]
    [InlineData("new-password", true, false)]
    // without a password to set, the warning at the start says that the default one stays
    [InlineData(null, false, false)]
    public async Task WaitingForServerNodes_WarnsAboutTheDefaultPassword_OfANewCluster(
        string? password,
        bool hasBaseline,
        bool warns
    )
    {
        FakeNodeLauncher launcher = new()
        {
            Baseline = hasBaseline ? ["node-1", "server-1", "server-2",] : null,
        };
        CollectingSink logs = new();
        await using var logger = logs.CreateLogger();
        using IgniteServerRunner runner = new(
            new IgniteServerSettings
            {
                ActivationMinServerNodes = 3,
                IgniteUserPassword = password,
            },
            logger,
            () => "127.0.0.1",
            null,
            launcher
        );
        var run = Task.Run(runner.Run);

        // logged after the warning
        await FakeNodeLauncher.Eventually(() => logs.Logged("server nodes before activating the cluster"));

        Assert.Equal(warns, logs.Logged("accepts the default password"));
        Assert.True(runner.Stop(Timeout));
        await run.WaitAsync(Timeout);
        Assert.Empty(launcher.ActivatedNodes);
    }

    /// <summary>
    ///     A node must not become ready with another password than IGNITE_USER_PASSWORD (docs/adrs/0010): the run fails,
    ///     so the hosted service stops the server with exit code 1, and the stop that follows stops the node.
    /// </summary>
    [Fact]
    public async Task PasswordThatCannotBeApplied_FailsTheRun_AndTheNodeIsStopped()
    {
        FakeNodeLauncher launcher = new();
        using IgniteServerRunner runner = new(
            new IgniteServerSettings
            {
                // authentication, and so persistence and a password to apply
                IgniteUserPassword = "new-password",
            },
            Logger.None,
            () => "127.0.0.1",
            null,
            launcher
        );
        // nothing listens there, so the password manager cannot connect to the node
        runner.Configuration.ClientConnectorConfiguration = new ClientConnectorConfiguration
        {
            Port = 1,
        };

        await Assert.ThrowsAnyAsync<Exception>(() => runner.Run().WaitAsync(Timeout));
        Assert.Equal(["node-1",], launcher.ActivatedNodes);
        Assert.Null(runner.Node);
        Assert.True(runner.Stop(Timeout));
        Assert.Equal(1, launcher.Stops);
    }

    [Fact]
    public async Task ActivationThatFailsBecauseTheNodeStops_EndsTheRunWithoutError()
    {
        FakeNodeLauncher launcher = new();
        using var runner = CreateRunner(launcher);
        using ManualResetEventSlim activating = new(), releaseActivation = new(), stopping = new(), releaseStop = new();
        HoldTheActivation(launcher, activating, releaseActivation);
        HoldTheStops(launcher, stopping, releaseStop);
        var run = Task.Run(runner.Run);
        Assert.True(activating.Wait(Timeout));

        var stop = Task.Run(() => runner.Stop(Timeout));
        Assert.True(stopping.Wait(Timeout));
        // the stopping node can no longer be read, so the activation fails
        launcher.FailClusterReads = true;
        releaseActivation.Set();
        await FakeNodeLauncher.Eventually(() => launcher.FailedClusterReads > 0);
        releaseStop.Set();

        Assert.True(await stop.WaitAsync(Timeout));
        await run.WaitAsync(Timeout);
    }

    /// <summary>
    ///     Found by the TLA+ spec (docs/tlaplus, RunThrowsOnlyOnFailure): a restart after the activation, before the
    ///     event listeners are registered, fails those calls to the stopped node. It must restart the node, not fail the run
    ///     (the hosted service would stop the server with exit code 1).
    /// </summary>
    [Fact]
    public async Task RestartBetweenTheActivationAndTheListeners_RestartsTheNode()
    {
        FakeNodeLauncher launcher = new();
        using var runner = CreateRunner(launcher);
        RestartResult? restart = null;
        var held = 0;
        launcher.BeforeLocalListen = () =>
        {
            if (Interlocked.Exchange(ref held, 1) == 0)
            {
                // on the Run thread: the stop does not need it
                restart = runner.Restart(Timeout);
                throw new InvalidOperationException("The node is stopped.");
            }
        };

        var run = Task.Run(runner.Run);
        await FakeNodeLauncher.Eventually(() => launcher.Started == 2 && runner.CurrentPhase == Phase.Running);
        Assert.Equal(RestartResult.Restarting, restart);
        Assert.True(runner.Stop(Timeout));
        Assert.True(await run.WaitAsync(Timeout));
    }

    [Fact]
    public async Task StopOfTheLastServerNode_WaitsForTheActivationInProgress_ThenDeactivatesTheCluster()
    {
        FakeNodeLauncher launcher = new()
        {
            ServerNodes = 1,
        };
        CollectingSink logs = new();
        await using var logger = logs.CreateLogger();
        using var runner = CreateRunner(launcher, logger: logger);
        using ManualResetEventSlim activating = new(), releaseActivation = new();
        launcher.BeforeActivated = () =>
        {
            activating.Set();
            releaseActivation.Wait();
        };
        var run = Task.Run(runner.Run);
        Assert.True(activating.Wait(Timeout));

        var stop = Task.Run(() => runner.Stop(Timeout));
        // its deactivation waits for the activation, so that the activation does not undo it
        await FakeNodeLauncher.Eventually(() => logs.Logged(StopWaitsForTheActivation));
        Assert.False(stop.IsCompleted);
        releaseActivation.Set();

        Assert.True(await stop.WaitAsync(Timeout));
        await run.WaitAsync(Timeout);
        Assert.Equal(["node-1",], launcher.ActivatedNodes);
        Assert.Equal(1, launcher.Deactivations);
    }

    [Fact]
    public async Task RestartOfTheLastServerNode_GivesItsStopTheWholeTimeout_AfterTheDeactivation()
    {
        // both within the timeout, but not together
        FakeNodeLauncher launcher = new()
        {
            ServerNodes = 1,
            BeforeDeactivated = () => Thread.Sleep(1000),
            BeforeStopped = () => Thread.Sleep(2000),
        };
        using var runner = CreateRunner(launcher);
        var run = runner.Run();
        await FakeNodeLauncher.Eventually(() => launcher.ActivatedNodes.Count == 1 && runner.Node != null);

        Assert.Equal(RestartResult.Restarting, runner.Restart(TimeSpan.FromSeconds(2.5)));

        // the cluster is activated again
        await FakeNodeLauncher.Eventually(() => launcher.ActivatedNodes.Count == 2);
        Assert.Equal(1, launcher.Deactivations);
        launcher.BeforeDeactivated = launcher.BeforeStopped = () => { };
        Assert.True(runner.Stop(Timeout));
        Assert.True(await run.WaitAsync(Timeout));
    }

    [Fact]
    public void DiscoveryEvents_AreListenedToBeforeTheNodeStarts()
    {
        // so that the nodes that join while a new cluster waits for its server nodes are logged too
        using var runner = CreateRunner(new FakeNodeLauncher());

        Assert.Contains(
            runner.Configuration.LocalEventListeners,
            listener => listener is LocalEventListener<DiscoveryEvent> { Listener: DiscoveryEventListener, } joins &&
                        joins.EventTypes.Contains(EventType.NodeJoined)
        );
    }

    /// <summary>
    ///     Holds back the first read of the cluster, which is the activation's: <paramref name="reached" /> is set when
    ///     it waits, and <paramref name="release" /> lets it go on.
    /// </summary>
    private static void HoldTheActivation(
        FakeNodeLauncher launcher,
        ManualResetEventSlim reached,
        ManualResetEventSlim release
    )
    {
        var held = 0;
        launcher.BeforeClusterRead = () =>
        {
            if (Interlocked.Exchange(ref held, 1) == 0)
            {
                reached.Set();
                release.Wait();
            }
        };
    }

    /// <summary>
    ///     Holds back the stops of the nodes until <paramref name="release" /> is set; the first one sets
    ///     <paramref name="reached" />.
    /// </summary>
    private static void HoldTheStops(
        FakeNodeLauncher launcher,
        ManualResetEventSlim reached,
        ManualResetEventSlim release
    ) =>
        launcher.BeforeStopped = () =>
        {
            reached.Set();
            release.Wait();
        };

    private static IgniteServerRunner CreateRunner(
        FakeNodeLauncher launcher,
        int stopTimeoutInSeconds = 20,
        ILogger? logger = null
    ) => new(
        new IgniteServerSettings
        {
            // in memory, so that the cluster is activated at once
            EnableAuthentication = false,
            GracefulStopTimeoutInSeconds = stopTimeoutInSeconds,
        },
        logger ?? Logger.None,
        () => "127.0.0.1",
        null,
        launcher
    );

    private sealed class LifecycleProbe(Action onStopped) : ILifecycleHandler
    {
        public void OnLifecycleEvent(LifecycleEventType evt)
        {
            if (evt == LifecycleEventType.AfterNodeStop)
            {
                onStopped();
            }
        }
    }
}
