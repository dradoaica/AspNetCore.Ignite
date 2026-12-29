using Apache.Ignite.Core;
using Apache.Ignite.Core.Cache;
using Apache.Ignite.Core.Cluster;
using Apache.Ignite.Core.Common;
using AspNetCore.IgniteServer.Listeners;
using Microsoft.Extensions.Time.Testing;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace AspNetCore.Ignite.UnitTests;

public sealed class LostPartitionsListenerTests
{
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(1);

    [Fact]
    public void Losses_AreResetOnce_AfterTheDebounce()
    {
        FakeCluster cluster = new();
        FakeTimeProvider time = new();
        using LostPartitionsListener listener = new(cluster.Ignite, Logger.None, true, true, time);

        // one event per lost partition
        for (var i = 0; i < 3; i++)
        {
            Lose(cluster, listener, "c");
        }

        Assert.Empty(cluster.Calls);
        time.Advance(Debounce);

        Assert.Equal(["ResetLostPartitions c",], cluster.Calls);
    }

    [Fact]
    public void OnlyTheOldestServerNode_Resets()
    {
        FakeCluster cluster = new()
        {
            LocalIsOldest = false,
        };
        FakeTimeProvider time = new();
        using LostPartitionsListener listener = new(cluster.Ignite, Logger.None, true, true, time);

        Lose(cluster, listener, "c");
        time.Advance(Debounce);
        listener.OnTopologyChanged();
        time.Advance(Debounce);

        Assert.Empty(cluster.Calls);
    }

    [Fact]
    public void TheNextOldestServerNode_ResetsWhatTheOldestOneLeftLost()
    {
        FakeCluster cluster = new()
        {
            LocalIsOldest = false,
        };
        FakeTimeProvider time = new();
        using LostPartitionsListener listener = new(cluster.Ignite, Logger.None, true, true, time);

        Lose(cluster, listener, "c");
        time.Advance(Debounce);
        // the oldest node left before it reset them
        cluster.LocalIsOldest = true;
        listener.OnTopologyChanged();
        time.Advance(Debounce);

        Assert.Equal(["ResetLostPartitions c",], cluster.Calls);
    }

    [Fact]
    public void CachesWithoutLostPartitions_AreNotReset()
    {
        FakeCluster cluster = new()
        {
            LocalIsOldest = false,
        };
        FakeTimeProvider time = new();
        using LostPartitionsListener listener = new(cluster.Ignite, Logger.None, true, true, time);

        Lose(cluster, listener, "c");
        Lose(cluster, listener, "d");
        time.Advance(Debounce);
        // the oldest node reset c before it left
        cluster.Lost.Remove("c");
        cluster.LocalIsOldest = true;
        listener.OnTopologyChanged();
        time.Advance(Debounce);
        listener.OnTopologyChanged();
        time.Advance(Debounce);

        Assert.Equal(["ResetLostPartitions d",], cluster.Calls);
    }

    [Fact]
    public void EveryLoss_IsLoggedOncePerBatch_AlsoWhereAnEarlierOneIsRemembered()
    {
        FakeCluster cluster = new()
        {
            LocalIsOldest = false,
        };
        FakeTimeProvider time = new();
        CollectingSink sink = new();
        using var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        using LostPartitionsListener listener = new(cluster.Ignite, logger, true, true, time);

        Lose(cluster, listener, "c");
        Lose(cluster, listener, "c");
        time.Advance(Debounce);
        // the oldest node resets nothing for this node to see: the cache loses partitions again
        Lose(cluster, listener, "c");
        time.Advance(Debounce);

        Assert.Equal(2, sink.Events.Count(evt => evt.Level == LogEventLevel.Error));
    }

    [Fact]
    public void Persistent_ResetsOnceANodeThatOwnsThemReturns()
    {
        FakeCluster cluster = new()
        {
            ResetFailures = 1,
        };
        FakeTimeProvider time = new();
        using LostPartitionsListener listener = new(cluster.Ignite, Logger.None, true, true, time);

        Lose(cluster, listener, "c");
        time.Advance(Debounce);
        // no node that owns them is online: retried when a node joins
        Assert.Equal(["ResetLostPartitions c (failed)",], cluster.Calls);
        listener.OnTopologyChanged();
        time.Advance(Debounce);
        listener.OnTopologyChanged();
        time.Advance(Debounce);

        // the baseline is left as is: the departed nodes return with their data
        Assert.Equal(["ResetLostPartitions c (failed)", "ResetLostPartitions c",], cluster.Calls);
    }

    /// <summary>
    ///     The listener gets no event for the partitions lost before it listens, e.g., when the first node of a
    ///     persistent cluster that is back activates it alone (ACTIVATION_MIN_SERVER_NODES).
    /// </summary>
    [Fact]
    public void LossesWithoutAnEvent_AreResetOnceANodeThatOwnsThemReturns()
    {
        FakeCluster cluster = new()
        {
            Lost = ["c",],
            ResetFailures = 1,
        };
        FakeTimeProvider time = new();
        using LostPartitionsListener listener = new(cluster.Ignite, Logger.None, true, true, time);

        time.Advance(Debounce);
        Assert.Equal(["ResetLostPartitions c (failed)",], cluster.Calls);
        listener.OnTopologyChanged();
        time.Advance(Debounce);

        Assert.Equal(["ResetLostPartitions c (failed)", "ResetLostPartitions c",], cluster.Calls);
    }

    /// <summary>Ignite refuses the reset of all caches while a partition of one of them has no owner online.</summary>
    [Fact]
    public void ACacheThatWaitsForItsNode_DoesNotHoldUpTheOthers()
    {
        FakeCluster cluster = new()
        {
            WithoutOwner = ["c",],
        };
        FakeTimeProvider time = new();
        CollectingSink sink = new();
        using var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        using LostPartitionsListener listener = new(cluster.Ignite, logger, true, true, time);

        Lose(cluster, listener, "c");
        Lose(cluster, listener, "d");
        time.Advance(Debounce);

        Assert.Equal(
            ["ResetLostPartitions c,d (failed)", "ResetLostPartitions c (failed)", "ResetLostPartitions d",],
            cluster.Calls
        );
        // d was reset, and only c still waits
        Assert.Collection(
            sink.Events.Where(evt => evt.Level == LogEventLevel.Warning).Select(evt => evt.RenderMessage()),
            message => Assert.StartsWith("The 1 lost partitions of cache \"d\" were reset", message),
            message => Assert.StartsWith("The lost partitions of caches \"c\" are reset once", message)
        );

        cluster.WithoutOwner.Clear();
        listener.OnTopologyChanged();
        time.Advance(Debounce);
        Assert.Equal("ResetLostPartitions c", cluster.Calls[^1]);
    }

    [Fact]
    public void AnInactiveCluster_IsNotReset()
    {
        FakeCluster cluster = new()
        {
            Active = false,
            Lost = ["c",],
        };
        FakeTimeProvider time = new();
        using LostPartitionsListener listener = new(cluster.Ignite, Logger.None, true, true, time);

        listener.OnTopologyChanged();
        time.Advance(Debounce);

        Assert.Empty(cluster.Calls);
    }

    [Fact]
    public void InMemory_DropsTheDepartedNodesFromTheBaseline_ThenResets()
    {
        FakeCluster cluster = new()
        {
            Baseline = ["n1", "n2",],
            Online = ["n1",],
        };
        FakeTimeProvider time = new();
        using LostPartitionsListener listener = new(cluster.Ignite, Logger.None, true, false, time);

        Lose(cluster, listener, "c");
        time.Advance(Debounce);

        Assert.Equal(
            [
                "SetBaselineAutoAdjustEnabledFlag False", "SetBaselineTopology 7",
                "SetBaselineAutoAdjustEnabledFlag True", "ResetLostPartitions c",
            ],
            cluster.Calls
        );
    }

    [Fact]
    public void DestroyedCaches_AreForgotten()
    {
        FakeCluster cluster = new();
        FakeTimeProvider time = new();
        using LostPartitionsListener listener = new(cluster.Ignite, Logger.None, true, true, time);

        Lose(cluster, listener, "c");
        Lose(cluster, listener, "d");
        cluster.CacheNames.Remove("c");
        time.Advance(Debounce);

        Assert.Equal(["ResetLostPartitions d",], cluster.Calls);
    }

    [Fact]
    public void AFailureToCount_KeepsTheLossForTheNextTopologyChange()
    {
        FakeCluster cluster = new()
        {
            CountFailures = 1,
        };
        FakeTimeProvider time = new();
        using LostPartitionsListener listener = new(cluster.Ignite, Logger.None, true, true, time);

        Lose(cluster, listener, "c");
        time.Advance(Debounce);
        Assert.Empty(cluster.Calls);

        listener.OnTopologyChanged();
        time.Advance(Debounce);
        Assert.Equal(["ResetLostPartitions c",], cluster.Calls);
    }

    [Fact]
    public async Task AResetInProgress_DefersTheNextOne()
    {
        var timeout = TimeSpan.FromSeconds(10);
        using ManualResetEventSlim release = new();
        var resets = 0;
        FakeCluster cluster = new()
        {
            BeforeReset = () =>
            {
                Interlocked.Increment(ref resets);
                release.Wait();
            },
        };
        FakeTimeProvider time = new();
        using LostPartitionsListener listener = new(cluster.Ignite, Logger.None, true, true, time);
        Lose(cluster, listener, "c");
        var first = Task.Run(listener.OnBatchEnded);
        await FakeNodeLauncher.Eventually(() => Volatile.Read(ref resets) == 1);

        // the cache loses partitions again while the first reset runs: that batch does not reset at the same time
        Lose(cluster, listener, "c");
        // it returns at once rather than waiting for the first reset
        await Task.Run(listener.OnBatchEnded).WaitAsync(timeout);
        Assert.Equal(1, Volatile.Read(ref resets));

        release.Set();
        await first.WaitAsync(timeout);
        time.Advance(Debounce);
        Assert.Equal(["ResetLostPartitions c", "ResetLostPartitions c",], cluster.Calls);
    }

    [Fact]
    public void WithoutAutoReset_TheLossIsOnlyLogged()
    {
        FakeCluster cluster = new();
        FakeTimeProvider time = new();
        using LostPartitionsListener listener = new(cluster.Ignite, Logger.None, false, false, time);

        Lose(cluster, listener, "c");
        listener.OnTopologyChanged();
        time.Advance(Debounce);

        Assert.Empty(cluster.Calls);
    }

    private static void Lose(FakeCluster cluster, LostPartitionsListener listener, string cacheName)
    {
        cluster.Lost.Add(cacheName);
        listener.OnPartitionLost(cacheName, "NODE_LEFT", ["10.0.0.2",], ["ignite-1",]);
    }

    /// <summary>The cluster of the listener's node (n1), recording the changes made to it.</summary>
    private sealed class FakeCluster
    {
        public FakeCluster()
        {
            var cluster = Fake.Of<ICluster>((name, args) => name switch
                {
                    nameof(ICluster.IsActive) => Active,
                    nameof(ICluster.ForServers) => Group(Online),
                    nameof(ICluster.GetBaselineTopology) => Baseline.Select(id => Fake.Of<IBaselineNode>((_, _) => id))
                        .ToList(),
                    nameof(ICluster.TopologyVersion) => 7L,
                    nameof(ICluster.SetBaselineAutoAdjustEnabledFlag) or nameof(ICluster.SetBaselineTopology) => Record(
                        $"{name} {args[0]}"
                    ),
                    _ => throw new NotSupportedException(name),
                }
            );
            Ignite = Fake.Of<IIgnite>((name, args) => name switch
                {
                    nameof(IIgnite.GetCluster) => cluster,
                    nameof(IIgnite.GetCacheNames) => CacheNames.ToList(),
                    nameof(IIgnite.GetCache) => Cache((string)args[0]!),
                    nameof(IIgnite.ResetLostPartitions) => Reset(string.Join(",", (string[])args[0]!)),
                    _ => throw new NotSupportedException(name),
                }
            );
        }

        public IIgnite Ignite { get; }
        public List<string> Calls { get; } = [];
        public bool LocalIsOldest { get; set; } = true;
        public bool Active { get; init; } = true;
        public HashSet<string> Lost { get; init; } = [];
        public string[] Baseline { get; init; } = ["n1",];
        public string[] Online { get; init; } = ["n1",];
        public int ResetFailures { get; set; }
        public HashSet<string> WithoutOwner { get; init; } = [];
        public int CountFailures { get; set; }
        public Action BeforeReset { get; init; } = () => { };
        public HashSet<string> CacheNames { get; } = ["c", "d",];

        private IClusterGroup Group(IEnumerable<string> consistentIds) => Fake.Of<IClusterGroup>((name, _) =>
            name switch
            {
                nameof(IClusterGroup.ForOldest) => Group([LocalIsOldest ? "n1" : "n0",]),
                nameof(IClusterGroup.GetNodes) => consistentIds.Select(Node).ToList(),
                _ => throw new NotSupportedException(name),
            }
        );

        private static IClusterNode Node(string consistentId) => Fake.Of<IClusterNode>((name, _) => name switch
            {
                nameof(IClusterNode.ConsistentId) => consistentId,
                nameof(IClusterNode.IsLocal) => consistentId == "n1",
                _ => throw new NotSupportedException(name),
            }
        );

        private ICache<object, object> Cache(string cacheName) => Fake.Of<ICache<object, object>>((name, _) =>
            name switch
            {
                nameof(ICache<,>.GetLostPartitions) => CountFailures-- > 0
                    ? throw new IgniteException("Topology changed") : Lost.Contains(cacheName) ? new List<int>
                    {
                        0,
                    } : [],
                _ => throw new NotSupportedException(name),
            }
        );

        private object? Record(string call)
        {
            Calls.Add(call);
            return null;
        }

        private object? Reset(string caches)
        {
            if (ResetFailures-- <= 0 && !WithoutOwner.Overlaps(caches.Split(',')))
            {
                Lost.ExceptWith(caches.Split(','));
                BeforeReset();
                return Record($"ResetLostPartitions {caches}");
            }

            Record($"ResetLostPartitions {caches} (failed)");
            throw new ClusterTopologyException("Cannot reset lost partitions because no baseline nodes are online");
        }
    }
}
