using Apache.Ignite.Core.Client;
using Apache.Ignite.Core.Client.Cache;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using Xunit;

namespace AspNetCore.Ignite.IntegrationTests;

[Collection(IgniteClusterCollection.Name)]
public sealed class SslScenarioTests(IgniteClusterFixture fixture)
{
    private const string CertificatesDirectory = "/certs";
    private const string SamplePassword = "123456";

    // the keystores belong to the server's user (1001), so the tests can "rotate" them as that user
    private const uint ServerUserId = 1001;

    [SkippableFact]
    public async Task ClientCertificate_IsRequired_ServerCertificateIsValidated_AndRotationRestartsTheNode()
    {
        Skip.IfNot(fixture.IsDockerAvailable, "Docker is not available.");
        await using var node = SslNode()
            .WithEnvironment("USE_CLIENT_SSL", "true")
            .WithEnvironment("SSL_CLIENT_CERTIFICATE_PATH", $"{CertificatesDirectory}/thin-client-cert.pfx")
            .WithEnvironment("SSL_CLIENT_CERTIFICATE_PASSWORD", SamplePassword)
            .Build();
        await node.StartAsync();
        var endpoint = IgniteServerFixture.GetEndpoint(node);
        var clientCertificate = Path.Combine(IgniteServerFixture.SampleCertificatesDirectory, "thin-client-cert.pfx");

        // the sample server certificate is issued by a private CA for server.dradoaica.com: rejected by default
        Assert.ThrowsAny<Exception>(() => Connect(endpoint, clientCertificate, false).Dispose());
        // without a client certificate the server rejects the connection
        Assert.ThrowsAny<Exception>(() => Connect(endpoint, null, true).Dispose());
        using (var igniteClient = Connect(endpoint, clientCertificate, true))
        {
            Assert.True(igniteClient.GetCluster().IsActive());
        }

        // the control utility connects with the node's key and trust stores (and credentials)
        var state = await node.ExecAsync(["control.sh", "--state",]);
        Assert.True(state.ExitCode == 0, state.Stdout + state.Stderr);

        // a keystore that does not open (here, cut off) leaves the node running
        const string keyStore = $"{CertificatesDirectory}/server.jks";
        var cutOff = await node.ExecAsync(
            ["sh", "-c", $"cp {keyStore} /tmp/server.jks && head -c 1000 /tmp/server.jks > {keyStore}",]
        );
        Assert.True(cutOff.ExitCode == 0, cutOff.Stderr);
        await TestContainerLogs.WaitForMessageAsync(node, ServerLog.SslFilesDoNotOpen, 1, TimeSpan.FromSeconds(60));
        using (var igniteClient = Connect(endpoint, clientCertificate, true))
        {
            Assert.True(igniteClient.GetCluster().IsActive());
        }

        // rotating a keystore restarts the node (after the 10 s debounce), which then serves clients again
        var rotated = await node.ExecAsync(["cp", "/tmp/server.jks", keyStore,]);
        Assert.True(rotated.ExitCode == 0, rotated.Stderr);
        await TestContainerLogs.WaitForMessageAsync(node, ServerLog.SslFilesChanged, 1, TimeSpan.FromSeconds(60));
        await TestContainerLogs.WaitForMessageAsync(node, ServerLog.Running, 2, TimeSpan.FromSeconds(120));
        using (var igniteClient = Connect(endpoint, clientCertificate, true))
        {
            Assert.True(igniteClient.GetCluster().IsActive());
        }
    }

    [SkippableFact]
    public async Task RotationOfTheLastServerNode_DeactivatesTheCluster_AndRestartsAtOnce()
    {
        Skip.IfNot(fixture.IsDockerAvailable, "Docker is not available.");
        // the restart would time out (and the server exit) if the node waited for the backups below
        await using var node = SslNode()
            .WithEnvironment("GRACEFUL_STOP_TIMEOUT_IN_SECONDS", "3")
            .WithEnvironment("SHUTDOWN_TIMEOUT_IN_SECONDS", "10")
            .Build();
        await node.StartAsync();
        var clientConfiguration = IgniteServerFixture.ClientConfiguration(
            IgniteServerFixture.GetEndpoint(node),
            IgniteServerFixture.UserName,
            IgniteServerFixture.Password
        );
        using (var igniteClient = IgniteClientFactory.ConnectAsClient(clientConfiguration))
        {
            // alone, the node would wait forever for the backups of this cache before it stops gracefully
            igniteClient.GetOrCreateCache<int, int>(
                    new CacheClientConfiguration("backed-up")
                    {
                        Backups = 1,
                    }
                )
                .Put(1, 1);
        }

        var touched = await node.ExecAsync(["touch", $"{CertificatesDirectory}/server.jks",]);
        Assert.True(touched.ExitCode == 0, touched.Stderr);

        await TestContainerLogs.WaitForMessageAsync(
            node,
            ServerLog.DeactivatingAsLastServerNode,
            1,
            TimeSpan.FromSeconds(60)
        );
        await TestContainerLogs.WaitForMessageAsync(node, ServerLog.Running, 2, TimeSpan.FromSeconds(120));

        // restarted in the process (which still runs), active again and with its (persistent) data
        Assert.False(node.State == TestcontainersStates.Exited);
        using (var igniteClient = IgniteClientFactory.ConnectAsClient(clientConfiguration))
        {
            Assert.True(igniteClient.GetCluster().IsActive());
            Assert.Equal(1, igniteClient.GetCache<int, int>("backed-up").Get(1));
        }

        var (stdout, _) = await node.GetLogsAsync();
        Assert.DoesNotContain("to restart with the renewed SSL files", stdout);
    }

    [SkippableFact]
    public async Task RotationOfTheLastServerNode_ActivatesTheClusterAgain_WithoutWaitingForTheMinimumServerNodes()
    {
        Skip.IfNot(fixture.IsDockerAvailable, "Docker is not available.");
        await using var network = new NetworkBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await network.CreateAsync();
        const string clusterEndpoints = "ssl-1:47500,ssl-2:47500";
        await using var node1 = SslNode(ServerLog.WaitingForServerNodes)
            .WithNetwork(network)
            .WithNetworkAliases("ssl-1")
            .WithEnvironment("DEFAULT_CONSISTENT_ID", "ssl-1")
            .WithEnvironment("CLUSTER_ENDPOINTS", clusterEndpoints)
            .WithEnvironment("ACTIVATION_MIN_SERVER_NODES", "2")
            .WithEnvironment("GRACEFUL_STOP_TIMEOUT_IN_SECONDS", "3")
            .WithEnvironment("SHUTDOWN_TIMEOUT_IN_SECONDS", "10")
            .Build();
        await using var node2 = SslNode()
            .WithNetwork(network)
            .WithNetworkAliases("ssl-2")
            .WithEnvironment("DEFAULT_CONSISTENT_ID", "ssl-2")
            .WithEnvironment("CLUSTER_ENDPOINTS", clusterEndpoints)
            .WithEnvironment("ACTIVATION_MIN_SERVER_NODES", "2")
            .Build();
        await node1.StartAsync();
        await node2.StartAsync();
        await TestContainerLogs.WaitForMessageAsync(node1, ServerLog.Running, 1, TimeSpan.FromSeconds(60));
        var clientConfiguration = IgniteServerFixture.ClientConfiguration(
            IgniteServerFixture.GetEndpoint(node1),
            IgniteServerFixture.UserName,
            IgniteServerFixture.Password
        );
        using (var igniteClient = IgniteClientFactory.ConnectAsClient(clientConfiguration))
        {
            igniteClient.GetOrCreateCache<int, int>(
                    new CacheClientConfiguration("backed-up")
                    {
                        Backups = 1,
                    }
                )
                .Put(1, 1);
        }

        // the other node is down: the first one is the cluster's last server node when its keystore is rotated
        await node2.StopAsync();
        var touched = await node1.ExecAsync(["touch", $"{CertificatesDirectory}/server.jks",]);
        Assert.True(touched.ExitCode == 0, touched.Stderr);

        await TestContainerLogs.WaitForMessageAsync(
            node1,
            ServerLog.ActivatedAgainAfterRestart,
            1,
            TimeSpan.FromSeconds(120)
        );
        await TestContainerLogs.WaitForMessageAsync(node1, ServerLog.Running, 2, TimeSpan.FromSeconds(60));
        using (var igniteClient = IgniteClientFactory.ConnectAsClient(clientConfiguration))
        {
            Assert.True(igniteClient.GetCluster().IsActive());
            Assert.Equal(1, igniteClient.GetCache<int, int>("backed-up").Get(1));
        }
    }

    /// <summary>
    ///     A node with SSL between nodes, from the sample keystores, started once it logs
    ///     <paramref name="startedMessage" />.
    /// </summary>
    private ContainerBuilder SslNode(string startedMessage = ServerLog.Running)
    {
        const UnixFileModes ownerReadWrite = UnixFileModes.UserRead | UnixFileModes.UserWrite;
        var builder = fixture.CreateNodeBuilder()
            .WithEnvironment("USE_SSL", "true")
            .WithEnvironment("SSL_KEY_STORE_FILE_PATH", $"{CertificatesDirectory}/server.jks")
            .WithEnvironment("SSL_KEY_STORE_PASSWORD", SamplePassword)
            .WithEnvironment("SSL_TRUST_STORE_FILE_PATH", $"{CertificatesDirectory}/trust.jks")
            .WithEnvironment("SSL_TRUST_STORE_PASSWORD", SamplePassword)
            .WithEnvironment("SSL_RESTART_MAX_JITTER_IN_SECONDS", "0")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(startedMessage));
        foreach (var file in new[]
                 {
                     "server.jks", "trust.jks", "thin-client-cert.pfx",
                 })
        {
            builder = builder.WithResourceMapping(
                new FileInfo(Path.Combine(IgniteServerFixture.SampleCertificatesDirectory, file)),
                new FileInfo($"{CertificatesDirectory}/{file}"),
                ServerUserId,
                0,
                ownerReadWrite
            );
        }

        return builder;
    }

    private static IIgniteClient Connect(
        string endpoint,
        string? clientCertificate,
        bool skipServerCertificateValidation
    )
    {
        var configuration = IgniteClientFactory.GetIgniteClientConfiguration(
            endpoint,
            IgniteServerFixture.UserName,
            IgniteServerFixture.Password,
            true,
            clientCertificate,
            SamplePassword,
            skipServerCertificateValidation,
            // the private sample CA publishes no revocation lists
            false
        );
        // only the given endpoint (see IgniteServerFixture.ClientConfiguration)
        configuration.EnableClusterDiscovery = false;
        return IgniteClientFactory.ConnectAsClient(configuration);
    }
}
