using Apache.Ignite.Core.Events;
using System.Threading;

namespace AspNetCore.IgniteServer.Listeners;

/// <summary>
///     Counts the partitions that Ignite reported to this node as lost, for a metric that still shows a loss after its
///     reset. It is registered in the configuration, so it also sees the losses found while the node activates the
///     cluster, and it keeps its count when the node restarts in the process.
/// </summary>
internal sealed class LostPartitionsCounter : IEventListener<CacheRebalancingEvent>
{
    private long count;

    public long Count => Interlocked.Read(ref count);

    public bool Invoke(CacheRebalancingEvent evt)
    {
        OnPartitionLost();
        return true;
    }

    // Ignite raises one event per lost partition.
    internal void OnPartitionLost() => Interlocked.Increment(ref count);
}
