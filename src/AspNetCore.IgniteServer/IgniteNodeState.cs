using Apache.Ignite.Core;
using System.Collections.Generic;

namespace AspNetCore.IgniteServer;

/// <summary>The state of the node run by <see cref="IgniteServerHostedService" />, for health checks and metrics.</summary>
internal sealed class IgniteNodeState
{
    private volatile IgniteServerRunner? runner;

    /// <summary>The running node, or null while it is starting, restarting or stopped.</summary>
    public IIgnite? Node => runner?.Node;

    /// <summary>True while the node is running (joined the topology), also before its cluster is activated.</summary>
    public bool IsStarted => runner?.Node != null;

    /// <summary>The caches the node is rebalancing (receiving partitions of).</summary>
    public IReadOnlyCollection<string> RebalancingCaches => runner?.RebalanceTracker.RebalancingCaches ?? [];

    /// <summary>The partitions Ignite reported to the node as lost since the server started.</summary>
    public long ReportedLostPartitions => runner?.LostPartitionsCounter.Count ?? 0;

    /// <summary>
    ///     True once the node is running, its cluster was activated and it has caught up after its start. Each call
    ///     advances the catch-up (<see cref="IgniteServerRunner.CheckReady" />).
    /// </summary>
    public bool CheckReady() => runner?.CheckReady() == true;

    internal void SetRunner(IgniteServerRunner? value) => runner = value;
}
