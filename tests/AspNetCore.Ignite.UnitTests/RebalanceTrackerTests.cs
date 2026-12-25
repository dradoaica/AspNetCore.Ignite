using AspNetCore.IgniteServer.Listeners;
using Microsoft.Extensions.Time.Testing;
using Serilog.Core;
using Xunit;

namespace AspNetCore.Ignite.UnitTests;

public sealed class RebalanceTrackerTests
{
    private static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(10);
    private static readonly Func<bool> InBaseline = () => true;
    private static readonly Func<bool> NotInBaseline = () => false;

    [Fact]
    public void StartedAndStopped_TrackTheRebalancingCaches()
    {
        FakeTimeProvider time = new();
        RebalanceTracker tracker = new(Logger.None, MaxWait, time);
        tracker.OnRunning();

        tracker.OnStarted("a");
        tracker.OnStarted("b");
        Assert.True(tracker.ObserveCatchingUp(InBaseline));
        Assert.Equal(["a", "b",], tracker.RebalancingCaches.Order());

        tracker.OnStopped("a");
        Assert.Equal(["b",], tracker.RebalancingCaches);
        tracker.OnStopped("b");
        time.Advance(RebalanceTracker.CatchUpSettleTime);

        Assert.False(tracker.ObserveCatchingUp(InBaseline));
    }

    [Fact]
    public void ARebalanceThatNeverEnds_StopsBlockingAfterTheMaxWait()
    {
        FakeTimeProvider time = new();
        RebalanceTracker tracker = new(Logger.None, MaxWait, time);
        tracker.OnRunning();
        tracker.OnStarted("a");

        time.Advance(MaxWait - TimeSpan.FromSeconds(1));
        Assert.True(tracker.ObserveCatchingUp(InBaseline));
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(tracker.ObserveCatchingUp(InBaseline));
    }

    [Fact]
    public void Reset_ForgetsThePreviousRun()
    {
        FakeTimeProvider time = new();
        var tracker = CaughtUp(time);

        tracker.Reset();

        Assert.Empty(tracker.RebalancingCaches);
        // the restarted node catches up again
        tracker.OnStarted("b");
        Assert.True(tracker.ObserveCatchingUp(InBaseline));
    }

    [Fact]
    public void Reset_KeepsAProbeThatOverlapsTheRestartUnready()
    {
        FakeTimeProvider time = new();
        var tracker = CaughtUp(time);

        // the probe saw the previous node running, and asks only after the restart has begun
        tracker.Reset();

        Assert.True(tracker.ObserveCatchingUp(InBaseline));
    }

    [Fact]
    public void AStuckCache_DoesNotEndTheWaitForTheOthers()
    {
        FakeTimeProvider time = new();
        RebalanceTracker tracker = new(Logger.None, MaxWait, time);
        tracker.OnStarted("stuck");
        time.Advance(MaxWait);

        tracker.OnRunning();
        tracker.OnStarted("recent");

        // "stuck" exceeded the max wait, "recent" did not: still rebalancing
        Assert.True(tracker.ObserveCatchingUp(InBaseline));
        tracker.OnStopped("recent");
        time.Advance(RebalanceTracker.CatchUpSettleTime);
        Assert.False(tracker.ObserveCatchingUp(InBaseline));
    }

    [Fact]
    public void ACacheDestroyedDuringItsRebalance_IsNotWaitedFor()
    {
        FakeTimeProvider time = new();
        RebalanceTracker tracker = new(Logger.None, MaxWait, time);
        tracker.OnRunning();
        tracker.OnStarted("a");
        Assert.True(tracker.ObserveCatchingUp(InBaseline));

        // Ignite reports no end of its rebalance
        tracker.OnDestroyed("a");

        Assert.Empty(tracker.RebalancingCaches);
        time.Advance(RebalanceTracker.CatchUpSettleTime);
        Assert.False(tracker.ObserveCatchingUp(InBaseline));
    }

    [Fact]
    public void ARebalanceThatItsCacheCutOff_IsNotLoggedAsFinished()
    {
        CollectingSink sink = new();
        using var logger = sink.CreateLogger();
        RebalanceTracker tracker = new(logger, MaxWait);
        tracker.OnStarted("a");
        tracker.OnStarted("b");

        // e.g., the cluster is deactivated: "b" has not received its data
        tracker.OnStopped("a");
        tracker.OnDestroyed("b");

        Assert.True(sink.Logged("Rebalancing of cache \"a\" finished in"));
        Assert.False(sink.Logged("Rebalancing of cache \"b\" finished"));
        Assert.True(sink.Logged("Rebalancing of cache \"b\" was cut off"));
    }

    [Fact]
    public void ADestroyedCacheThatWasNotRebalancing_DoesNotDelayTheEndOfTheCatchUp()
    {
        FakeTimeProvider time = new();
        RebalanceTracker tracker = new(Logger.None, MaxWait, time);
        tracker.OnRunning();
        Assert.True(tracker.ObserveCatchingUp(InBaseline));
        time.Advance(RebalanceTracker.CatchUpSettleTime);

        // e.g., an application that keeps creating and destroying temporary caches
        tracker.OnDestroyed("temporary");

        Assert.False(tracker.ObserveCatchingUp(InBaseline));
    }

    [Fact]
    public void RestartedRebalances_DoNotExtendTheMaxWait()
    {
        FakeTimeProvider time = new();
        RebalanceTracker tracker = new(Logger.None, MaxWait, time);
        tracker.OnStarted("a");

        // topology changes restart the rebalance before it ends
        for (var i = 0; i < 10; i++)
        {
            time.Advance(TimeSpan.FromMinutes(2));
            tracker.OnStarted("a");
        }

        tracker.OnRunning();
        Assert.True(tracker.ObserveCatchingUp(InBaseline));
        time.Advance(RebalanceTracker.CatchUpSettleTime);
        Assert.False(tracker.ObserveCatchingUp(InBaseline));
    }

    [Fact]
    public void RebalancesAfterTheCatchUp_DoNotMakeTheNodeUnready()
    {
        FakeTimeProvider time = new();
        var tracker = CaughtUp(time);

        // e.g., another node left: every node rebalances, and none must become unready
        tracker.OnStarted("a");

        Assert.False(tracker.ObserveCatchingUp(InBaseline));
        Assert.Equal(["a",], tracker.RebalancingCaches);
    }

    [Fact]
    public void ARebalanceRightAfterAnother_IsStillTheCatchUp()
    {
        FakeTimeProvider time = new();
        RebalanceTracker tracker = new(Logger.None, MaxWait, time);
        tracker.OnRunning();
        tracker.OnStarted("a");
        Assert.True(tracker.ObserveCatchingUp(InBaseline));
        // a rebalance longer than the settle time, which counts from its end
        time.Advance(2 * RebalanceTracker.CatchUpSettleTime);
        tracker.OnStopped("a");
        // the pause before the next cache's rebalance is still the catch-up: a probe then must not find it ready
        Assert.True(tracker.ObserveCatchingUp(InBaseline));
        time.Advance(RebalanceTracker.CatchUpSettleTime - TimeSpan.FromSeconds(1));

        // Ignite rebalances the caches one after another
        tracker.OnStarted("b");

        Assert.True(tracker.ObserveCatchingUp(InBaseline));
        tracker.OnStopped("b");
        time.Advance(RebalanceTracker.CatchUpSettleTime);
        Assert.False(tracker.ObserveCatchingUp(InBaseline));
    }

    [Fact]
    public void InTheBaseline_TheNodeIsReadyOnlyAfterTheSettleTime()
    {
        FakeTimeProvider time = new();
        RebalanceTracker tracker = new(Logger.None, MaxWait, time);
        tracker.OnRunning();

        // no rebalance has started yet: it may still start
        Assert.True(tracker.ObserveCatchingUp(InBaseline));
        time.Advance(RebalanceTracker.CatchUpSettleTime);

        Assert.False(tracker.ObserveCatchingUp(InBaseline));
    }

    [Fact]
    public void InTheBaseline_ContinualRebalances_DelayReadinessAtMostTheMaxWait()
    {
        FakeTimeProvider time = new();
        RebalanceTracker tracker = new(Logger.None, MaxWait, time);
        tracker.OnRunning();

        // e.g., nodes keep joining: a rebalance every 5 seconds, so the node never settles
        var elapsed = TimeSpan.Zero;
        for (; elapsed < MaxWait; elapsed += TimeSpan.FromSeconds(5))
        {
            Assert.True(tracker.ObserveCatchingUp(InBaseline));
            tracker.OnStarted("a");
            tracker.OnStopped("a");
            time.Advance(TimeSpan.FromSeconds(5));
        }

        Assert.False(tracker.ObserveCatchingUp(InBaseline));
    }

    [Fact]
    public void BeforeTheNodeRuns_TheCatchUpCannotEnd()
    {
        FakeTimeProvider time = new();
        RebalanceTracker tracker = new(Logger.None, MaxWait, time);
        tracker.OnStarted("a");
        tracker.OnStopped("a");
        time.Advance(TimeSpan.FromHours(1));

        tracker.OnStarted("b");

        Assert.True(tracker.ObserveCatchingUp(InBaseline));
    }

    [Fact]
    public void AStuckCache_DoesNotPreventTheEndOfTheCatchUp()
    {
        FakeTimeProvider time = new();
        RebalanceTracker tracker = new(Logger.None, MaxWait, time);
        tracker.OnRunning();
        tracker.OnStarted("stuck");
        Assert.True(tracker.ObserveCatchingUp(InBaseline));
        time.Advance(MaxWait + RebalanceTracker.CatchUpSettleTime);

        tracker.OnStarted("later");

        Assert.False(tracker.ObserveCatchingUp(InBaseline));
    }

    [Fact]
    public void OutsideTheBaseline_TheRunningNodeWaits_AtMostTheMaxWait()
    {
        FakeTimeProvider time = new();
        RebalanceTracker tracker = new(Logger.None, MaxWait, time);
        tracker.OnRunning();

        // a joining node holds no data until the baseline auto-adjust adds it
        Assert.True(tracker.ObserveCatchingUp(NotInBaseline));
        time.Advance(MaxWait);
        Assert.False(tracker.ObserveCatchingUp(NotInBaseline));
    }

    [Fact]
    public void TheRebalanceOnceInTheBaseline_IsTheCatchUp()
    {
        FakeTimeProvider time = new();
        RebalanceTracker tracker = new(Logger.None, MaxWait, time);
        tracker.OnRunning();
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.True(tracker.ObserveCatchingUp(NotInBaseline));

        // the baseline auto-adjust adds the node, which then receives its partitions
        tracker.OnStarted("a");
        Assert.True(tracker.ObserveCatchingUp(InBaseline));
        tracker.OnStopped("a");
        Assert.True(tracker.ObserveCatchingUp(InBaseline));
        time.Advance(RebalanceTracker.CatchUpSettleTime);
        tracker.OnStarted("b");

        Assert.False(tracker.ObserveCatchingUp(InBaseline));
    }

    /// <summary>A running node, in the baseline, that rebalanced after its start and has been quiet since.</summary>
    private static RebalanceTracker CaughtUp(FakeTimeProvider time)
    {
        RebalanceTracker tracker = new(Logger.None, MaxWait, time);
        tracker.OnStarted("a");
        tracker.OnRunning();
        tracker.OnStopped("a");
        Assert.True(tracker.ObserveCatchingUp(InBaseline));
        time.Advance(RebalanceTracker.CatchUpSettleTime);
        Assert.False(tracker.ObserveCatchingUp(InBaseline));
        return tracker;
    }
}
