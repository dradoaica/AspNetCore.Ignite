using Apache.Ignite.Core;
using Apache.Ignite.Core.Cluster;
using Apache.Ignite.Core.Events;
using Serilog;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace AspNetCore.IgniteServer.Listeners;

/// <summary>
///     Logs partition data loss and, when <c>autoReset</c> is set, resets the lost partitions so that the caches become
///     usable again.
///     <para>
///         Ignite raises one event per lost partition. The events of one second form a batch: each cache is logged once
///         per batch, and the reset runs once at the end of the batch, off the Ignite thread that raised the events.
///     </para>
///     <para>
///         Only the oldest server node resets. It asks Ignite which partitions are lost, instead of remembering the
///         events, because it gets none for the losses before it listens: those found while it activated the cluster
///         (whose other nodes were not back yet), and those from before it joined. It asks after its start and whenever
///         a node joins or leaves: a node that owns the partitions may be back, or this node may now be the oldest.
///     </para>
///     <para>
///         Ignite resets partitions only while a baseline node that owns them is online. A persistent cluster therefore
///         waits for its nodes to return with their data, but no cache waits for the nodes of another one. The departed
///         nodes of an in-memory cluster took their data with them, so they are dropped from the baseline first; that
///         data is NOT recovered.
///     </para>
/// </summary>
internal sealed class LostPartitionsListener : IEventListener<CacheRebalancingEvent>, IEventListener<DiscoveryEvent>,
    IDisposable
{
    private const string ResetWithReturnedData =
        "The {Partitions} lost partitions of cache {CacheName} were reset, with the data of the nodes that returned: " +
        "what their disks no longer have is gone. If the nodes failed one after another, their copies may differ: " +
        "once all are back, check them (Old values after several nodes failed, in docs/kubernetes.md).";

    private const string ResetWithoutData =
        "The {Partitions} lost partitions of cache {CacheName} were reset; their data is gone.";

    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(1);

    private readonly bool autoReset;
    private readonly IIgnite ignite;
    private readonly ILogger logger;
    private readonly bool persistent;

    // the caches whose loss was logged in the current batch of losses
    private readonly ConcurrentDictionary<string, byte> reported = new(StringComparer.Ordinal);

    // Timer callbacks can overlap: a reset that takes longer than the debounce would otherwise run twice at once.
    private readonly Lock resetLock = new();
    private readonly ITimer timer;
    private int disposed;

    public LostPartitionsListener(
        IIgnite ignite,
        ILogger logger,
        bool autoReset,
        bool persistent,
        TimeProvider? timeProvider = null
    )
    {
        this.ignite = ignite;
        this.logger = logger.ForContext<LostPartitionsListener>();
        this.autoReset = autoReset;
        this.persistent = persistent;
        timer = (timeProvider ?? TimeProvider.System).CreateTimer(
            _ => OnBatchEnded(),
            null,
            Debounce,
            Timeout.InfiniteTimeSpan
        );
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            timer.Dispose();
        }
    }

    public bool Invoke(CacheRebalancingEvent evt)
    {
        if (evt.Type == EventType.CacheRebalancePartDataLost)
        {
            OnPartitionLost(
                evt.CacheName ?? string.Empty,
                evt.DiscoveryEventName,
                evt.DiscoveryNode.Addresses,
                evt.DiscoveryNode.HostNames
            );
        }

        return true;
    }

    public bool Invoke(DiscoveryEvent evt)
    {
        OnTopologyChanged();
        return true;
    }

    internal void OnPartitionLost(
        string cacheName,
        string? discoveryEventName,
        IEnumerable<string> addresses,
        IEnumerable<string> hostNames
    )
    {
        // Ignite raises one event per lost partition: only the first event of each cache in a batch is logged.
        if (reported.TryAdd(cacheName, 0))
        {
            logger.Error(
                "Partition data lost: CacheName: {CacheName}; DiscoveryEventName: {DiscoveryEventName}; " +
                "DiscoveryNodeAddresses: {DiscoveryNodeAddresses}; DiscoveryHostNames: {DiscoveryHostNames}",
                cacheName,
                discoveryEventName,
                string.Join(",", addresses),
                string.Join(",", hostNames)
            );
        }

        ScheduleBatchEnd();
    }

    // A node that owns lost partitions may be back, or the oldest node (which resets them) may have left.
    internal void OnTopologyChanged() => ScheduleBatchEnd();

    private void ScheduleBatchEnd()
    {
        if (Volatile.Read(ref disposed) == 0)
        {
            timer.Change(Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    internal void OnBatchEnded()
    {
        if (!resetLock.TryEnter())
        {
            // The reset in progress may have missed the losses of this batch: they are handled after it.
            ScheduleBatchEnd();
            return;
        }

        try
        {
            reported.Clear();
            if (autoReset)
            {
                Reset();
            }
        }
        finally
        {
            resetLock.Exit();
        }
    }

    private void Reset()
    {
        if (Volatile.Read(ref disposed) == 1)
        {
            return;
        }

        Dictionary<string, int> partitions = [];
        try
        {
            var cluster = ignite.GetCluster();
            if (!cluster.IsActive() || !cluster.ForServers().ForOldest().GetNodes().Any(node => node.IsLocal))
            {
                return;
            }

            foreach (var cacheName in ignite.GetCacheNames())
            {
                try
                {
                    var count = ignite.GetCache<object, object>(cacheName).GetLostPartitions().Count;
                    if (count > 0)
                    {
                        partitions[cacheName] = count;
                    }
                }
                catch (Exception ex)
                {
                    // E.g., the cache was destroyed meanwhile. The others are still reset.
                    logger.Debug(ex, "The lost partitions of cache {CacheName} were not read.", cacheName);
                }
            }

            if (partitions.Count == 0)
            {
                return;
            }

            if (!persistent)
            {
                DropDepartedBaselineNodes(cluster);
            }

            ResetWhatHasAnOwner(partitions);
        }
        catch (Exception ex) when (partitions.Count == 0)
        {
            // No loss is known: e.g., the node is stopping, just after another one left.
            logger.Debug(ex, "The lost partitions were not read.");
        }
        catch (ClusterTopologyException ex)
        {
            logger.Warning(
                "The lost partitions of caches {CacheNames} are reset once a node that owns them returns (if none " +
                "does, remove them from the baseline and reset the cache groups with control.sh): {Reason}",
                string.Join(", ", partitions.Keys),
                ex.Message
            );
        }
        catch (Exception ex)
        {
            logger.Warning(
                ex,
                "Failed to reset the lost partitions of caches {CacheNames}.",
                string.Join(", ", partitions.Keys)
            );
        }
    }

    /// <summary>
    ///     Resets the caches and removes them from <paramref name="partitions" />. Those that wait for a node stay
    ///     in it, and make this throw.
    /// </summary>
    private void ResetWhatHasAnOwner(Dictionary<string, int> partitions)
    {
        try
        {
            ResetAndLog(partitions, [.. partitions.Keys,]);
        }
        catch (ClusterTopologyException) when (partitions.Count > 1)
        {
            // Ignite resets none of them while one partition has no owner online: the others are reset one by one.
            ClusterTopologyException? refused = null;
            foreach (var cacheName in partitions.Keys.ToArray())
            {
                try
                {
                    ResetAndLog(partitions, cacheName);
                }
                catch (ClusterTopologyException ex)
                {
                    refused = ex;
                }
            }

            if (refused is not null)
            {
                throw refused;
            }
        }
    }

    private void ResetAndLog(Dictionary<string, int> partitions, params string[] cacheNames)
    {
        ignite.ResetLostPartitions(cacheNames);
        foreach (var cacheName in cacheNames)
        {
            partitions.Remove(cacheName, out var count);
            // Two calls rather than one with ?:, so that each message template is a constant (CA2254).
            if (persistent)
            {
                logger.Warning(ResetWithReturnedData, count, cacheName);
            }
            else
            {
                logger.Warning(ResetWithoutData, count, cacheName);
            }
        }
    }

    /// <summary>
    ///     Sets the baseline to the current topology now. The auto-adjust would not do it while partitions are lost, and
    ///     waiting is pointless here: the departed in-memory nodes have no data to come back with.
    /// </summary>
    private void DropDepartedBaselineNodes(ICluster cluster)
    {
        var online = cluster.ForServers().GetNodes().Select(node => node.ConsistentId).ToHashSet();
        if (ClusterActivator.GetBaselineTopology(cluster) is not { } baseline ||
            baseline.All(node => online.Contains(node.ConsistentId)))
        {
            return;
        }

        // Ignite accepts a manual baseline change only while auto-adjust is off.
        cluster.SetBaselineAutoAdjustEnabledFlag(false);
        try
        {
            cluster.SetBaselineTopology(cluster.TopologyVersion);
        }
        finally
        {
            cluster.SetBaselineAutoAdjustEnabledFlag(true);
        }

        logger.Warning("The nodes that left were removed from the baseline, so that the lost partitions can be reset.");
    }
}
