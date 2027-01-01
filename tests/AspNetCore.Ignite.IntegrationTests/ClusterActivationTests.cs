using Apache.Ignite.Core.Cache.Configuration;
using Apache.Ignite.Core.Cache.Query;
using Apache.Ignite.Core.Client;
using Apache.Ignite.Core.Client.Cache;
using AspNetCore.Ignite.Options;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using DotNet.Testcontainers.Volumes;
using System.Diagnostics;
using System.Net;
using Xunit;

namespace AspNetCore.Ignite.IntegrationTests;

[Collection(IgniteClusterCollection.Name)]
public sealed class ClusterActivationTests(IgniteClusterFixture fixture)
{
    [SkippableFact]
    public async Task PersistentCluster_IsActivatedOnceTheMinimumServerNodesJoined()
    {
        Skip.IfNot(fixture.IsDockerAvailable, "Docker is not available.");
        await using var network = new NetworkBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await network.CreateAsync();
        const string clusterEndpoints = "ignite-1:47500,ignite-2:47500";
        await using var node1 = fixture.CreateNodeBuilder()
            .WithNetwork(network)
            .WithNetworkAliases("ignite-1")
            .WithEnvironment("DEFAULT_CONSISTENT_ID", "ignite-1")
            .WithEnvironment("CLUSTER_ENDPOINTS", clusterEndpoints)
            .WithEnvironment("ACTIVATION_MIN_SERVER_NODES", "2")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.WaitingForServerNodes))
            .Build();
        await using var node2 = fixture.CreateNodeBuilder()
            .WithNetwork(network)
            .WithNetworkAliases("ignite-2")
            .WithEnvironment("DEFAULT_CONSISTENT_ID", "ignite-2")
            .WithEnvironment("CLUSTER_ENDPOINTS", clusterEndpoints)
            .WithEnvironment("ACTIVATION_MIN_SERVER_NODES", "2")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.Running))
            .Build();

        // alone, the first node waits instead of activating a one-node baseline
        await node1.StartAsync();
        // a client that asks for a cache meanwhile waits for the activation (docs/adrs/0020); the default password is the
        // valid one until then
        using (IgniteManager igniteManager = new(
                   new IgniteClientOptions
                   {
                       Endpoints = [IgniteServerFixture.GetEndpoint(node1),],
                       UserName = IgniteServerFixture.UserName,
                       Password = IgniteServerFixture.DefaultPassword,
                       EnableClusterDiscovery = false,
                       OperationRetryCount = 6,
                   }
               ))
        {
            Assert.False((await igniteManager.GetClientAsync()).GetCluster().IsActive());
            var creation = igniteManager.GetOrCreateCacheClientAsync<int, string>("waits-for-activation");
            await node2.StartAsync();
            Assert.Equal("waits-for-activation", (await creation).Name);
            await TestContainerLogs.WaitForMessageAsync(node1, ServerLog.Running, 1, TimeSpan.FromSeconds(60));

            // Ignite checks the password at the login only: a connection made with the default one outlives its change,
            // with all of its rights (docs/adrs/0010)
            var openClient = await igniteManager.GetClientAsync();
            foreach (var sql in new[] { "CREATE USER \"late\" WITH PASSWORD 'late'", "DROP USER \"late\"", })
            {
                openClient.GetCache<int, string>("waits-for-activation")
                    .Query(
                        new SqlFieldsQuery(sql)
                        {
                            Schema = "PUBLIC",
                        }
                    )
                    .GetAll();
            }
        }

        using var igniteClient = IgniteClientFactory.ConnectAsClient(
            IgniteServerFixture.ClientConfiguration(
                IgniteServerFixture.GetEndpoint(node1),
                IgniteServerFixture.UserName,
                IgniteServerFixture.Password
            )
        );
        var cluster = igniteClient.GetCluster();
        Assert.True(cluster.IsActive());
        Assert.Equal(2, cluster.ForServers().GetNodes().Count);
        // each node applied the password through its own connector (docs/adrs/0010): its client did not log in to the
        // other node, so the client of this test is the only one
        await WaitUntilAsync(() => CountClients(igniteClient) == 1, TimeSpan.FromSeconds(10));
        using var otherClient = IgniteClientFactory.ConnectAsClient(
            IgniteServerFixture.ClientConfiguration(
                IgniteServerFixture.GetEndpoint(node2),
                IgniteServerFixture.UserName,
                IgniteServerFixture.Password
            )
        );
        await WaitUntilAsync(() => CountClients(otherClient) == 1, TimeSpan.FromSeconds(10));
    }

    [SkippableFact]
    public async Task JoiningNode_RebalancesBeforeItIsReady()
    {
        Skip.IfNot(fixture.IsDockerAvailable, "Docker is not available.");
        await using var network = new NetworkBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await network.CreateAsync();
        const string clusterEndpoints = "ignite-a:47500,ignite-b:47500";
        await using var nodeA = InMemoryNode(network, "ignite-a", clusterEndpoints);
        await nodeA.StartAsync();
        using (var igniteClient = IgniteClientFactory.ConnectAsClient(
                   IgniteServerFixture.ClientConfiguration(IgniteServerFixture.GetEndpoint(nodeA))
               ))
        {
            var cache = CacheFactory.GetOrCreateCacheClient<int, string>(igniteClient, "rebalanced");
            cache.PutAll(
                Enumerable.Range(0, 20_000).Select(i => new KeyValuePair<int, string>(i, new string('x', 100)))
            );
        }

        await using var nodeB = InMemoryNode(network, "ignite-b", clusterEndpoints);
        await nodeB.StartAsync();

        // the new node receives its partitions (and their backups) and reports when it is done
        await TestContainerLogs.WaitForMessageAsync(nodeB, ServerLog.RebalancingOfCache, 1, TimeSpan.FromSeconds(60));
        await TestContainerLogs.WaitForMessageAsync(nodeB, ServerLog.RebalancingFinished, 1, TimeSpan.FromSeconds(120));
        Assert.Equal(HttpStatusCode.OK, await IgniteServerFixture.WaitUntilReadyAsync(nodeB, TimeSpan.FromSeconds(60)));
        using HttpClient http = new();
        var metrics = await http.GetStringAsync(IgniteServerFixture.GetManagementUri(nodeB, "/metrics"));
        Assert.Matches(@"ignite_cache_local_entries\{cache=""rebalanced""\} [1-9]", metrics);
        Assert.Contains("ignite_node_rebalancing_caches 0", metrics);
    }

    [SkippableFact]
    public async Task ACacheDestroyedDuringItsRebalance_DoesNotHoldTheJoiningNodeBack()
    {
        Skip.IfNot(fixture.IsDockerAvailable, "Docker is not available.");
        await using var network = new NetworkBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await network.CreateAsync();
        const string clusterEndpoints = "ignite-c:47500,ignite-d:47500";
        await using var nodeC = InMemoryNode(network, "ignite-c", clusterEndpoints, "1");
        await nodeC.StartAsync();
        using var igniteClient = IgniteClientFactory.ConnectAsClient(
            IgniteServerFixture.ClientConfiguration(IgniteServerFixture.GetEndpoint(nodeC))
        );
        // moves for minutes: small batches, one second apart
        igniteClient.GetOrCreateCache<int, string>(
                new CacheClientConfiguration("destroyed")
                {
                    Backups = 1,
                    RebalanceBatchSize = 4096,
                    RebalanceThrottle = TimeSpan.FromSeconds(1),
                }
            )
            .PutAll(Enumerable.Range(0, 20_000).Select(i => new KeyValuePair<int, string>(i, new string('x', 100))));
        await using var nodeD = InMemoryNode(network, "ignite-d", clusterEndpoints, "1");
        await nodeD.StartAsync();
        using HttpClient http = new();
        var metrics = IgniteServerFixture.GetManagementUri(nodeD, "/metrics");
        await WaitUntilAsync(
            () => http.GetStringAsync(metrics)
                .Result.Contains("ignite_cache_rebalancing{cache=\"destroyed\"} 1", StringComparison.Ordinal),
            TimeSpan.FromSeconds(60)
        );

        igniteClient.DestroyCache("destroyed");

        // Ignite does not report the end of its rebalance, but that the cache was stopped
        Assert.Equal(HttpStatusCode.OK, await IgniteServerFixture.WaitUntilReadyAsync(nodeD, TimeSpan.FromSeconds(60)));
        Assert.Contains("ignite_node_rebalancing_caches 0", await http.GetStringAsync(metrics));
    }

    [SkippableFact]
    public async Task LostPartitions_AreReset_AndTheCacheIsUsableAgain()
    {
        Skip.IfNot(fixture.IsDockerAvailable, "Docker is not available.");
        await using var network = new NetworkBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await network.CreateAsync();
        const string clusterEndpoints = "ignite-x:47500,ignite-y:47500";
        await using var nodeX = InMemoryNode(network, "ignite-x", clusterEndpoints);
        await using var nodeY = InMemoryNode(network, "ignite-y", clusterEndpoints);
        await nodeX.StartAsync();
        await nodeY.StartAsync();
        // ready once the baseline auto-adjust added it: it then holds a share of the partitions
        Assert.Equal(HttpStatusCode.OK, await IgniteServerFixture.WaitUntilReadyAsync(nodeY, TimeSpan.FromSeconds(90)));
        using var igniteClient = IgniteClientFactory.ConnectAsClient(
            IgniteServerFixture.ClientConfiguration(IgniteServerFixture.GetEndpoint(nodeX))
        );
        // without backups, the partitions of a node that leaves are lost; the safe policy blocks them until reset
        var cache = igniteClient.GetOrCreateCache<int, int>(
            new CacheClientConfiguration("lossy")
            {
                Backups = 0,
                PartitionLossPolicy = PartitionLossPolicy.ReadWriteSafe,
            }
        );
        var entries = Enumerable.Range(0, 1000).Select(i => new KeyValuePair<int, int>(i, i)).ToList();
        cache.PutAll(entries);

        await nodeY.StopAsync();

        // the departed in-memory node is dropped from the baseline, so the partitions can be reset (empty)
        await TestContainerLogs.WaitForMessageAsync(nodeX, ServerLog.PartitionDataLost, 1, TimeSpan.FromSeconds(60));
        await TestContainerLogs.WaitForMessageAsync(
            nodeX,
            ServerLog.LostPartitionsResetWithoutData,
            1,
            TimeSpan.FromSeconds(60)
        );
        await WaitUntilAsync(() => Succeeds(() => cache.PutAll(entries)), TimeSpan.FromSeconds(30));
        Assert.Equal(entries.Count, cache.GetSize());
        // the loss stays visible to the alert of docs/kubernetes.md
        using HttpClient http = new();
        Assert.Matches(
            "(?m)^ignite_node_reported_lost_partitions [1-9]",
            await http.GetStringAsync(IgniteServerFixture.GetManagementUri(nodeX, "/metrics"))
        );
        // under the same name in the OpenMetrics format, which Prometheus asks for (it could add _total to a counter)
        http.DefaultRequestHeaders.Accept.ParseAdd("application/openmetrics-text; version=1.0.0");
        var openMetrics = await http.GetStringAsync(IgniteServerFixture.GetManagementUri(nodeX, "/metrics"));
        Assert.EndsWith("# EOF", openMetrics.TrimEnd(), StringComparison.Ordinal);
        Assert.Matches("(?m)^ignite_node_reported_lost_partitions [1-9]", openMetrics);
    }

    /// <summary>
    ///     A node whose address is gone (a deleted pod, a lost machine) does not hold up the others, which may still be
    ///     answering its last write.
    /// </summary>
    [SkippableFact]
    public async Task ANodeThatVanishesAfterAWrite_DoesNotStallTheOthers()
    {
        Skip.IfNot(fixture.IsDockerAvailable, "Docker is not available.");
        await using var network = new NetworkBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await network.CreateAsync();
        const string clusterEndpoints = "ignite-e:47500,ignite-f:47500,ignite-g:47500";
        await using var nodeE = InMemoryNode(network, "ignite-e", clusterEndpoints, "1");
        await nodeE.StartAsync();
        await using var nodeF = InMemoryNode(network, "ignite-f", clusterEndpoints, "1");
        await nodeF.StartAsync();
        await using var nodeG = InMemoryNode(network, "ignite-g", clusterEndpoints, "1");
        await nodeG.StartAsync();
        Assert.Equal(HttpStatusCode.OK, await IgniteServerFixture.WaitUntilReadyAsync(nodeF, TimeSpan.FromSeconds(90)));
        Assert.Equal(HttpStatusCode.OK, await IgniteServerFixture.WaitUntilReadyAsync(nodeG, TimeSpan.FromSeconds(90)));
        using var igniteClient = IgniteClientFactory.ConnectAsClient(
            IgniteServerFixture.ClientConfiguration(IgniteServerFixture.GetEndpoint(nodeE))
        );
        var cache = igniteClient.GetOrCreateCache<int, int>(
            new CacheClientConfiguration("backed")
            {
                Backups = 1,
            }
        );
        var entries = Enumerable.Range(0, 1000).Select(i => new KeyValuePair<int, int>(i, i)).ToList();
        cache.PutAll(entries);

        // removes the container by force
        await nodeG.DisposeAsync();

        // 7 seconds here; over 40 with Ignite's default limits, longer than the client waits
        var stopwatch = Stopwatch.StartNew();
        cache.PutAll(entries);
        Assert.Equal(entries.Count, cache.GetAll(entries.Select(entry => entry.Key)).Count);
        Assert.InRange(stopwatch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(20));
    }

    [SkippableFact]
    public async Task AStoppingNodeThatWaitsForItsPartitions_AnswersThatItIsNotReady()
    {
        Skip.IfNot(fixture.IsDockerAvailable, "Docker is not available.");
        await using var network = new NetworkBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await network.CreateAsync();
        const string clusterEndpoints = "ignite-1:47500,ignite-2:47500,ignite-3:47500";
        await using var node1 = InMemoryNode(network, "ignite-1", clusterEndpoints, "300");
        await node1.StartAsync();
        await using var node2 = InMemoryNode(network, "ignite-2", clusterEndpoints, "300");
        await node2.StartAsync();
        await using var node3 = InMemoryNode(network, "ignite-3", clusterEndpoints, "300");
        await node3.StartAsync();
        var baseline = await node1.ExecAsync(
            ["sh", "-c", "control.sh --baseline auto_adjust disable --yes && control.sh --baseline version 3 --yes",]
        );
        Assert.True(baseline.ExitCode == 0, baseline.Stdout + baseline.Stderr);
        using (var igniteClient = IgniteClientFactory.ConnectAsClient(
                   IgniteServerFixture.ClientConfiguration(IgniteServerFixture.GetEndpoint(node1))
               ))
        {
            CacheFactory.GetOrCreateCacheClient<int, int>(igniteClient, "backed")
                .PutAll(Enumerable.Range(0, 1000).Select(i => new KeyValuePair<int, int>(i, i)));
        }

        // node 1 now holds the only copy of some partitions, which stays so while node 3 is in the baseline
        await node3.DisposeAsync();
        var stopping = await node1.ExecAsync(["kill", "-TERM", "1",]);
        Assert.True(stopping.ExitCode == 0, stopping.Stderr);
        await Task.Delay(TimeSpan.FromSeconds(5));

        using HttpClient http = new();
        using var readiness = await http.GetAsync(IgniteServerFixture.GetManagementUri(node1, "/health/readiness"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, readiness.StatusCode);
        Assert.Contains(
            "ignite_node_ready 0",
            await http.GetStringAsync(IgniteServerFixture.GetManagementUri(node1, "/metrics"))
        );
    }

    [SkippableFact]
    public async Task LostPersistentPartitions_AreResetOnceTheirNodeReturns_WithTheirData()
    {
        Skip.IfNot(fixture.IsDockerAvailable, "Docker is not available.");
        await using var network = new NetworkBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await network.CreateAsync();
        await using var volume = new VolumeBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await volume.CreateAsync();
        const string clusterEndpoints = "ignite-p:47500,ignite-q:47500";
        await using var nodeP = PersistentNode(network, "ignite-p", clusterEndpoints, null)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.WaitingForServerNodes))
            .Build();
        await nodeP.StartAsync();
        List<KeyValuePair<int, int>> entries =
            [.. Enumerable.Range(0, 1000).Select(i => new KeyValuePair<int, int>(i, i)),];
        await using (var nodeQ = PersistentNode(network, "ignite-q", clusterEndpoints, volume).Build())
        {
            await nodeQ.StartAsync();
            await TestContainerLogs.WaitForMessageAsync(nodeP, ServerLog.Running, 1, TimeSpan.FromSeconds(60));
            using var igniteClient = IgniteClientFactory.ConnectAsClient(
                IgniteServerFixture.ClientConfiguration(IgniteServerFixture.GetEndpoint(nodeP))
            );
            igniteClient.GetOrCreateCache<int, int>(
                    new CacheClientConfiguration("durable")
                    {
                        Backups = 0,
                        PartitionLossPolicy = PartitionLossPolicy.ReadWriteSafe,
                    }
                )
                .PutAll(entries);
        }

        // the partitions of the departed node stay lost (its data is on its volume), and are not reset meanwhile
        await TestContainerLogs.WaitForMessageAsync(nodeP, ServerLog.PartitionDataLost, 1, TimeSpan.FromSeconds(60));
        await TestContainerLogs.WaitForMessageAsync(
            nodeP,
            ServerLog.LostPartitionsWaitForOwner,
            1,
            TimeSpan.FromSeconds(30)
        );
        using HttpClient http = new();
        var lost = await http.GetStringAsync(IgniteServerFixture.GetManagementUri(nodeP, "/metrics"));
        Assert.Matches("ignite_cluster_lost_partitions [1-9]", lost);
        Assert.Matches(@"ignite_cache_lost_partitions\{cache=""durable""\} [1-9]", lost);
        await using var returned = PersistentNode(network, "ignite-q", clusterEndpoints, volume).Build();
        await returned.StartAsync();

        await TestContainerLogs.WaitForMessageAsync(
            nodeP,
            ServerLog.LostPartitionsResetWithReturnedData,
            1,
            TimeSpan.FromSeconds(60)
        );
        using var client = IgniteClientFactory.ConnectAsClient(
            IgniteServerFixture.ClientConfiguration(IgniteServerFixture.GetEndpoint(nodeP))
        );
        var cache = client.GetCache<int, int>("durable");
        await WaitUntilAsync(() => Succeeds(() => cache.GetSize()), TimeSpan.FromSeconds(30));
        Assert.Equal(entries.Count, cache.GetSize());
        // a scrape may still see the snapshot of the second before
        await WaitUntilAsync(
            () => http.GetStringAsync(IgniteServerFixture.GetManagementUri(nodeP, "/metrics"))
                .Result.Contains("ignite_cluster_lost_partitions 0", StringComparison.Ordinal),
            TimeSpan.FromSeconds(10)
        );
    }

    [SkippableFact]
    public async Task PartitionsLostAtTheActivation_AreResetOnceTheirNodeReturns_WithTheirData()
    {
        Skip.IfNot(fixture.IsDockerAvailable, "Docker is not available.");
        await using var network = new NetworkBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await network.CreateAsync();
        await using var volumeR = new VolumeBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await volumeR.CreateAsync();
        await using var volumeS = new VolumeBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await volumeS.CreateAsync();
        const string clusterEndpoints = "ignite-r:47500,ignite-s:47500";
        List<KeyValuePair<int, int>> entries =
            [.. Enumerable.Range(0, 1000).Select(i => new KeyValuePair<int, int>(i, i)),];
        await using (var nodeR = PersistentNode(network, "ignite-r", clusterEndpoints, volumeR)
                         .WithWaitStrategy(
                             Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.WaitingForServerNodes)
                         )
                         .Build())
        await using (var nodeS = PersistentNode(network, "ignite-s", clusterEndpoints, volumeS).Build())
        {
            await nodeR.StartAsync();
            await nodeS.StartAsync();
            using var igniteClient = IgniteClientFactory.ConnectAsClient(
                IgniteServerFixture.ClientConfiguration(IgniteServerFixture.GetEndpoint(nodeS))
            );
            igniteClient.GetOrCreateCache<int, int>(
                    new CacheClientConfiguration("durable")
                    {
                        Backups = 0,
                        PartitionLossPolicy = PartitionLossPolicy.ReadWriteSafe,
                    }
                )
                .PutAll(entries);
        }

        // the first node back activates the cluster alone: it finds the partitions of the other one lost, and gets no
        // events for them, as it listens only after the activation
        await using var first = PersistentNode(network, "ignite-r", clusterEndpoints, volumeR)
            .WithEnvironment("ACTIVATION_MIN_SERVER_NODES", "1")
            .Build();
        await first.StartAsync();
        await TestContainerLogs.WaitForMessageAsync(
            first,
            ServerLog.LostPartitionsWaitForOwner,
            1,
            TimeSpan.FromSeconds(30)
        );
        await using var second = PersistentNode(network, "ignite-s", clusterEndpoints, volumeS).Build();
        await second.StartAsync();

        await TestContainerLogs.WaitForMessageAsync(
            first,
            ServerLog.LostPartitionsResetWithReturnedData,
            1,
            TimeSpan.FromSeconds(60)
        );
        using var client = IgniteClientFactory.ConnectAsClient(
            IgniteServerFixture.ClientConfiguration(IgniteServerFixture.GetEndpoint(first))
        );
        // a lost partition fails the read of its entries
        Assert.Equal(entries.Count, client.GetCache<int, int>("durable").GetAll(entries.Select(e => e.Key)).Count);
    }

    /// <summary>
    ///     Two nodes fail one after the other, with writes in between: the first one back has older values. Its return
    ///     makes the cache with a backup usable although another cache still waits for the other node. Once every node
    ///     is back, Ignite's repair brings the newest values back (docs/kubernetes.md, Old values after several nodes
    ///     failed).
    /// </summary>
    [SkippableFact]
    public async Task NodesThatFailedOneAfterAnother_LeaveCopiesThatTheRepairMakesEqual()
    {
        Skip.IfNot(fixture.IsDockerAvailable, "Docker is not available.");
        await using var network = new NetworkBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await network.CreateAsync();
        await using var volumeU = new VolumeBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await volumeU.CreateAsync();
        await using var volumeV = new VolumeBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await volumeV.CreateAsync();
        const string clusterEndpoints = "ignite-t:47500,ignite-u:47500,ignite-v:47500";
        // the oldest node, which stays
        await using var nodeT = PersistentNode(network, "ignite-t", clusterEndpoints, null)
            .WithEnvironment("ACTIVATION_MIN_SERVER_NODES", "3")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.WaitingForServerNodes))
            .Build();
        await nodeT.StartAsync();
        await using (var nodeV = PersistentNode(network, "ignite-v", clusterEndpoints, volumeV)
                         .WithEnvironment("ACTIVATION_MIN_SERVER_NODES", "3")
                         .WithWaitStrategy(
                             Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.WaitingForServerNodes)
                         )
                         .Build())
        {
            await nodeV.StartAsync();
            await using (var nodeU = PersistentNode(network, "ignite-u", clusterEndpoints, volumeU)
                             .WithEnvironment("ACTIVATION_MIN_SERVER_NODES", "3")
                             .Build())
            {
                await nodeU.StartAsync();
                await TestContainerLogs.WaitForMessageAsync(nodeT, ServerLog.Running, 1, TimeSpan.FromSeconds(60));
                await TestContainerLogs.WaitForMessageAsync(nodeV, ServerLog.Running, 1, TimeSpan.FromSeconds(60));
                using var before = Connect();
                Cache(before, "single", 0).PutAll(Entries(1));
                Cache(before, "backed", 1).PutAll(Entries(1));
            }

            using var between = Connect();
            await WaitForServerNodesAsync(between, 2);
            Cache(between, "backed", 1).PutAll(Entries(2));
        }

        using var client = Connect();
        await WaitForServerNodesAsync(client, 1);
        await using var returnedU = PersistentNode(network, "ignite-u", clusterEndpoints, volumeU).Build();
        await returnedU.StartAsync();
        await WaitForResetsAsync(1);
        // all of them are readable, but some are old
        var values = Cache(client, "backed", 1).GetAll(Entries(2).Select(e => e.Key));
        Assert.Equal(1000, values.Count);
        Assert.Contains(values, entry => entry.Value == 1);

        await using var returnedV = PersistentNode(network, "ignite-v", clusterEndpoints, volumeV).Build();
        await returnedV.StartAsync();
        await WaitForResetsAsync(2);
        var verified = await nodeT.ExecAsync(["control.sh", "--cache", "idle_verify",]);
        Assert.Contains("conflict partitions has been found", verified.Stdout, StringComparison.Ordinal);

        // the command of docs/kubernetes.md
        var repaired = await nodeT.ExecAsync(
            [
                "sh", "-c",
                "control.sh --consistency repair --cache backed --partitions $(seq -s, 0 1023) --strategy LWW --yes " +
                "--enable-experimental",
            ]
        );
        Assert.True(repaired.ExitCode == 0, repaired.Stdout + repaired.Stderr);
        Assert.All(
            Cache(client, "backed", 1).GetAll(Entries(2).Select(e => e.Key)),
            entry => Assert.Equal(2, entry.Value)
        );
        verified = await nodeT.ExecAsync(["control.sh", "--cache", "idle_verify",]);
        Assert.Contains("no conflicts have been found", verified.Stdout, StringComparison.Ordinal);
        return;

        IIgniteClient Connect() => IgniteClientFactory.ConnectAsClient(
            IgniteServerFixture.ClientConfiguration(IgniteServerFixture.GetEndpoint(nodeT))
        );

        Task WaitForResetsAsync(int count) => TestContainerLogs.WaitForMessageAsync(
            nodeT,
            ServerLog.LostPartitionsResetWithReturnedData,
            count,
            TimeSpan.FromSeconds(60)
        );

        static ICacheClient<int, int> Cache(IIgniteClient client, string name, int backups) =>
            client.GetOrCreateCache<int, int>(
                new CacheClientConfiguration(name)
                {
                    Backups = backups,
                    PartitionLossPolicy = PartitionLossPolicy.ReadWriteSafe,
                    // By default, a write returns before the backups have it: a node killed right after it would miss
                    // entries, rather than have old ones.
                    WriteSynchronizationMode = CacheWriteSynchronizationMode.FullSync,
                }
            );

        static List<KeyValuePair<int, int>> Entries(int value) =>
            [.. Enumerable.Range(0, 1000).Select(i => new KeyValuePair<int, int>(i, value)),];

        static Task WaitForServerNodesAsync(IIgniteClient client, int count) => WaitUntilAsync(
            () => client.GetCluster().ForServers().GetNodes().Count == count,
            TimeSpan.FromSeconds(60)
        );
    }

    /// <summary>The thin clients connected to the node of <paramref name="client" />, itself included.</summary>
    private static int CountClients(IIgniteClient client) => client.GetOrCreateCache<int, int>("clients")
        .Query(
            new SqlFieldsQuery("SELECT REMOTE_ADDRESS FROM SYS.CLIENT_CONNECTIONS")
            {
                Schema = "PUBLIC",
            }
        )
        .GetAll()
        .Count;

    private static bool Succeeds(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (IgniteClientException)
        {
            return false;
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"The condition was not met within {timeout}.");
            }

            await Task.Delay(TimeSpan.FromSeconds(1));
        }
    }

    private ContainerBuilder PersistentNode(INetwork network, string alias, string clusterEndpoints, IVolume? volume)
    {
        var builder = fixture.CreateNodeBuilder()
            .WithNetwork(network)
            .WithNetworkAliases(alias)
            .WithEnvironment("ENABLE_AUTHENTICATION", "false")
            .WithEnvironment("PERSISTENCE_ENABLED", "true")
            .WithEnvironment("ACTIVATION_MIN_SERVER_NODES", "2")
            .WithEnvironment("DEFAULT_CONSISTENT_ID", alias)
            .WithEnvironment("CLUSTER_ENDPOINTS", clusterEndpoints)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.Running));
        return volume == null ? builder : builder.WithVolumeMount(volume, "/app/work");
    }

    private IContainer InMemoryNode(
        INetwork network,
        string alias,
        string clusterEndpoints,
        string baselineTimeoutInSeconds = ""
    ) => fixture.CreateNodeBuilder()
        .WithNetwork(network)
        .WithNetworkAliases(alias)
        .WithEnvironment("ENABLE_AUTHENTICATION", "false")
        .WithEnvironment("DEFAULT_CONSISTENT_ID", alias)
        .WithEnvironment("CLUSTER_ENDPOINTS", clusterEndpoints)
        .WithEnvironment("BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS", baselineTimeoutInSeconds)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.Running))
        .Build();
}
