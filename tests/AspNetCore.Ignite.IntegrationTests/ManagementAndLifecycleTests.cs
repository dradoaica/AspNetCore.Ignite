using Apache.Ignite.Core.Cache.Query;
using Apache.Ignite.Core.Client.Cache;
using DotNet.Testcontainers.Builders;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit;

namespace AspNetCore.Ignite.IntegrationTests;

[Collection(IgniteServerCollection.Name)]
public sealed class ManagementAndLifecycleTests(IgniteServerFixture fixture)
{
    private const string DockerUnavailable = "Docker is not available.";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(10),
    };

    [SkippableFact]
    public async Task ManagementEndpoints_ReportHealthAndMetrics()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);

        var live = await Http.GetAsync(IgniteServerFixture.GetManagementUri(fixture.Node, "/health/liveness"));
        var started = await Http.GetAsync(IgniteServerFixture.GetManagementUri(fixture.Node, "/health/startup"));
        var ready = await IgniteServerFixture.WaitUntilReadyAsync(fixture.Node, TimeSpan.FromSeconds(60));
        var metrics = await Http.GetStringAsync(IgniteServerFixture.GetManagementUri(fixture.Node, "/metrics"));

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready);
        Assert.Contains("ignite_node_ready 1", metrics);
        Assert.Contains("ignite_cluster_active 1", metrics);
        Assert.Contains("ignite_cluster_server_nodes 1", metrics);
        Assert.Contains("ignite_cluster_lost_partitions 0", metrics);
        Assert.Matches("ignite_node_heap_used_bytes [1-9]", metrics);
        Assert.Contains("ignite_data_region_off_heap_size_bytes{region=\"default\"}", metrics);
    }

    [SkippableFact]
    public async Task Rest_IsOffByDefault_AndServesRequestsWhenEnabled()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        await using var restNode = fixture.CreateNodeBuilder()
            .WithPortBinding(IgniteServerFixture.RestPort, true)
            .WithEnvironment("REST_ENABLED", "true")
            .WithEnvironment("ENABLE_AUTHENTICATION", "false")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.Running))
            .Build();
        await restNode.StartAsync();

        // the REST API (Jetty and the ignite-rest-http module) answers when enabled...
        var version = await Http.GetStringAsync(
            $"http://{restNode.Hostname}:{restNode.GetMappedPublicPort(IgniteServerFixture.RestPort)}/ignite?cmd=version"
        );
        Assert.Contains("\"successStatus\":0", version);

        // ...and nothing listens on its port by default
        var connection = await fixture.Node.ExecAsync(
            ["bash", "-c", $"exec 3<>/dev/tcp/127.0.0.1/{IgniteServerFixture.RestPort}",]
        );
        Assert.NotEqual(0, connection.ExitCode);
    }

    [SkippableTheory]
    [InlineData("config/default-config.xml")]
    [InlineData("config/persistent-config.xml")]
    public async Task ShippedConfigurationFiles_Start(string configFile)
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        await using var node = fixture.CreateNodeBuilder()
            .WithEnvironment("CONFIG_FILE", configFile)
            .WithEnvironment("ENABLE_AUTHENTICATION", "false")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.Running))
            .Build();

        await node.StartAsync();

        Assert.Equal(HttpStatusCode.OK, await IgniteServerFixture.WaitUntilReadyAsync(node, TimeSpan.FromSeconds(60)));
    }

    /// <summary>
    ///     The configuration sections of the Ignite chart that the chart renders (SPRING_EXTRA_PROPERTIES_FILE), checked
    ///     on the node through what it reports to clients (attributes, metrics, caches), with SQL_SCHEMAS and Java peer class
    ///     loading.
    /// </summary>
    [SkippableFact]
    public async Task SpringConfigurationSections_ConfigureTheNode()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        const string properties = """
                                  <property name="userAttributes">
                                      <map><entry key="stage" value="spring-test"/></map>
                                  </property>
                                  <property name="binaryConfiguration">
                                      <bean class="org.apache.ignite.configuration.BinaryConfiguration">
                                          <property name="compactFooter" value="false"/>
                                      </bean>
                                  </property>
                                  <property name="cacheConfiguration">
                                      <list>
                                          <bean class="org.apache.ignite.configuration.CacheConfiguration">
                                              <property name="name" value="fromSpring"/>
                                          </bean>
                                      </list>
                                  </property>
                                  <property name="executorConfiguration">
                                      <list>
                                          <bean class="org.apache.ignite.configuration.ExecutorConfiguration">
                                              <property name="name" value="myPool"/>
                                              <property name="size" value="3"/>
                                          </bean>
                                      </list>
                                  </property>
                                  <property name="sqlConfiguration">
                                      <bean class="org.apache.ignite.configuration.SqlConfiguration">
                                          <property name="queryEnginesConfiguration">
                                              <bean class="org.apache.ignite.indexing.IndexingQueryEngineConfiguration">
                                                  <property name="default" value="true"/>
                                              </bean>
                                          </property>
                                      </bean>
                                  </property>
                                  <property name="transactionConfiguration">
                                      <bean class="org.apache.ignite.configuration.TransactionConfiguration">
                                          <property name="txSerializableEnabled" value="true"/>
                                      </bean>
                                  </property>
                                  <property name="collisionSpi"><bean class="org.apache.ignite.spi.collision.fifoqueue.FifoQueueCollisionSpi"/></property>
                                  <property name="deploymentSpi"><bean class="org.apache.ignite.spi.deployment.local.LocalDeploymentSpi"/></property>
                                  <property name="failoverSpi">
                                      <bean class="org.apache.ignite.spi.failover.always.AlwaysFailoverSpi">
                                          <property name="maximumFailoverAttempts" value="7"/>
                                      </bean>
                                  </property>
                                  <property name="loadBalancingSpi"><bean class="org.apache.ignite.spi.loadbalancing.roundrobin.RoundRobinLoadBalancingSpi"/></property>
                                  """;
        await using var node = fixture.CreateNodeBuilder()
            .WithEnvironment("ENABLE_AUTHENTICATION", "false")
            .WithEnvironment("SPRING_EXTRA_PROPERTIES_FILE", "/app/work/spring-extra-properties.xml")
            .WithEnvironment("SQL_SCHEMAS", "MY_SCHEMA, OTHER_SCHEMA")
            .WithEnvironment("PEER_CLASS_LOADING_ENABLED", "true")
            .WithResourceMapping(
                Encoding.UTF8.GetBytes(properties),
                FilePath.Of("/app/work/spring-extra-properties.xml"),
                1001
            )
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.Running))
            .Build();
        await node.StartAsync();

        using var igniteClient = IgniteClientFactory.ConnectAsClient(
            IgniteServerFixture.ClientConfiguration(IgniteServerFixture.GetEndpoint(node))
        );
        var attributes = igniteClient.GetCluster().ForServers().GetNodes().Single().Attributes;
        var sql = igniteClient.GetCache<int, int>("fromSpring");

        IList<IList<object>> Query(string text)
        {
            return sql.Query(
                    new SqlFieldsQuery(text)
                    {
                        Schema = "PUBLIC",
                    }
                )
                .GetAll();
        }

        Assert.Contains("fromSpring", igniteClient.GetCacheNames());
        Assert.Equal("spring-test", attributes["stage"]);
        Assert.Equal(false, attributes["org.apache.ignite.marshaller.compactFooter"]);
        Assert.Equal(true, attributes["org.apache.ignite.tx.serializable.enabled"]);
        // the query engines of the sqlConfiguration survive the SQL settings of .NET: Ignite 2.18 refuses this hint
        // without them, and Calcite (the default engine since 2.19) rounds to 4 here
        Assert.Equal(3.57m, Query("SELECT /*+ QUERY_ENGINE('h2') */ CAST(3.57 AS DECIMAL)").Single().Single());
        Assert.Equal(3.57m, Query("SELECT CAST(3.57 AS DECIMAL)").Single().Single());
        Assert.Equal(true, attributes["org.apache.ignite.peer.classloading.enabled"]);
        Assert.Equal(7, Convert.ToInt32(attributes["AlwaysFailoverSpi.gg:failover:maxattempts"]));
        foreach (var spi in new[]
                 {
                     "fifoqueue.FifoQueueCollisionSpi", "deployment.local.LocalDeploymentSpi",
                     "loadbalancing.roundrobin.RoundRobinLoadBalancingSpi",
                 })
        {
            Assert.Contains(
                attributes.Values,
                value => value is string text && text.EndsWith(spi, StringComparison.Ordinal)
            );
        }

        Assert.Contains(
            Query("SELECT NAME, VALUE FROM SYS.METRICS WHERE NAME = 'threadPools.myPool.CorePoolSize'"),
            row => Convert.ToInt32(row[1]) == 3
        );
        var schemas = Query("SELECT SCHEMA_NAME FROM SYS.SCHEMAS").Select(row => (string)row[0]).ToList();
        Assert.Contains("MY_SCHEMA", schemas);
        Assert.Contains("OTHER_SCHEMA", schemas);
    }

    [SkippableFact]
    public async Task ControlUtility_ManagesTheNode()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);

        // with the node's own credentials (IGNITE_USER_PASSWORD, quotes and all)
        var result = await fixture.Node.ExecAsync(["control.sh", "--baseline",]);
        // the given ones win
        var wrong = await fixture.Node.ExecAsync(
            ["control.sh", "--user", IgniteServerFixture.UserName, "--password", "wrong", "--state",]
        );

        Assert.True(result.ExitCode == 0, result.Stdout + result.Stderr);
        Assert.Contains("Cluster state: ACTIVE", result.Stdout);
        Assert.Contains("State=ONLINE", result.Stdout);
        Assert.NotEqual(0, wrong.ExitCode);
    }

    /// <summary>The commands of Backup and restore in docs/configuration.md.</summary>
    [SkippableFact]
    public async Task Snapshot_RestoresADestroyedCache()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        using var client = IgniteClientFactory.ConnectAsClient(
            IgniteServerFixture.ClientConfiguration(
                fixture.Endpoint,
                IgniteServerFixture.UserName,
                IgniteServerFixture.Password
            )
        );
        const string cacheName = "backed-up";
        var cache = client.GetOrCreateCache<int, string>(cacheName);
        await cache.PutAsync(1, "kept");

        await Control("--snapshot", "create", "backup", "--sync");
        await cache.PutAsync(1, "later");
        // a cache that exists is not overwritten
        var refused = await fixture.Node.ExecAsync(
            ["control.sh", "--snapshot", "restore", "backup", "--groups", cacheName, "--sync", "--yes",]
        );
        await Control("--cache", "destroy", "--caches", cacheName, "--yes");
        await Control("--snapshot", "restore", "backup", "--groups", cacheName, "--sync", "--yes");

        Assert.NotEqual(0, refused.ExitCode);
        Assert.Equal("kept", await client.GetCache<int, string>(cacheName).GetAsync(1));

        async Task Control(params string[] arguments)
        {
            var result = await fixture.Node.ExecAsync(["control.sh", .. arguments,]);
            Assert.True(result.ExitCode == 0, result.Stdout + result.Stderr);
        }
    }

    [SkippableFact]
    public async Task Metrics_ArePushedToAnOpenTelemetryCollector()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        // a collector of the test, which the node reaches through the Docker host
        var port = FreePort();
        using HttpListener collector = new();
        collector.Prefixes.Add($"http://*:{port}/");
        collector.Start();
        await using var node = fixture.CreateNodeBuilder()
            .WithEnvironment("ENABLE_AUTHENTICATION", "false")
            .WithExtraHost("collector", "host-gateway")
            .WithEnvironment("OTEL_EXPORTER_OTLP_ENDPOINT", $"http://collector:{port}")
            .WithEnvironment("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf")
            .WithEnvironment("OTEL_METRIC_EXPORT_INTERVAL", "1000")
            // an empty setting is not set
            .WithEnvironment("OTEL_SERVICE_NAME", "")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.Running))
            .Build();
        await node.StartAsync();

        var context = await collector.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(60));
        using MemoryStream body = new();
        await context.Request.InputStream.CopyToAsync(body);
        context.Response.Close();

        Assert.Equal("/v1/metrics", context.Request.Url!.AbsolutePath);
        // the names of the protobuf message are UTF-8
        var text = Encoding.UTF8.GetString(body.ToArray());
        Assert.Contains("node_ready", text);
        Assert.Contains("aspnetcore-ignite-server", text);
    }

    [SkippableFact]
    public void PeerClassLoading_IsOffByDefault()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        using var igniteClient = IgniteClientFactory.ConnectAsClient(
            IgniteServerFixture.ClientConfiguration(
                fixture.Endpoint,
                IgniteServerFixture.UserName,
                IgniteServerFixture.Password
            )
        );

        Assert.Equal(
            false,
            igniteClient.GetCluster()
                .ForServers()
                .GetNodes()
                .Single()
                .Attributes["org.apache.ignite.peer.classloading.enabled"]
        );
    }

    [SkippableFact]
    public async Task GracefulStop_ExitsWithZero()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        await using var node = fixture.CreateNodeBuilder()
            .WithEnvironment("ENABLE_AUTHENTICATION", "false")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.Running))
            .Build();
        await node.StartAsync();

        // docker stop: SIGTERM, then the host stops the node gracefully
        await node.StopAsync();

        Assert.Equal(0, await node.GetExitCodeAsync());
        var (stdout, _) = await node.GetLogsAsync();
        Assert.Contains(ServerLog.Stopped, stdout);
    }

    [SkippableFact]
    public async Task LastServerNode_DeactivatesTheCluster_AndStopsAtOnce()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        await using var node = fixture.CreateNodeBuilder()
            .WithEnvironment("GRACEFUL_STOP_TIMEOUT_IN_SECONDS", "60")
            .WithEnvironment("SHUTDOWN_TIMEOUT_IN_SECONDS", "70")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.Running))
            .Build();
        await node.StartAsync();
        using (var igniteClient = IgniteClientFactory.ConnectAsClient(
                   IgniteServerFixture.ClientConfiguration(
                       IgniteServerFixture.GetEndpoint(node),
                       IgniteServerFixture.UserName,
                       IgniteServerFixture.Password
                   )
               ))
        {
            // alone, the GRACEFUL shutdown policy would wait for the backups of this cache until the timeout
            igniteClient.GetOrCreateCache<int, int>(
                    new CacheClientConfiguration("backed-up")
                    {
                        Backups = 1,
                    }
                )
                .Put(1, 1);
        }

        var stopping = Stopwatch.StartNew();
        await node.StopAsync();

        Assert.Equal(0, await node.GetExitCodeAsync());
        Assert.True(stopping.Elapsed < TimeSpan.FromSeconds(30), $"The node took {stopping.Elapsed} to stop.");
        var (stdout, _) = await node.GetLogsAsync();
        Assert.Contains(ServerLog.DeactivatingAsLastServerNode, stdout);
        Assert.Contains(ServerLog.Stopped, stdout);
    }

    [SkippableFact]
    public async Task InvalidSettings_ExitWithOne()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        await using var node = fixture.CreateNodeBuilder()
            .WithEnvironment("DEFAULT_OFF_HEAP_MEMORY", "-5")
            .WithWaitStrategy(Wait.ForUnixContainer())
            .Build();

        await node.StartAsync();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(60));

        // waits until the container exits
        Assert.Equal(1, await node.GetExitCodeAsync(timeout.Token));
        var (_, stderr) = await node.GetLogsAsync();
        Assert.Contains("DEFAULT_OFF_HEAP_MEMORY (-OffHeap) must be more than 10", stderr);
    }

    private static int FreePort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
