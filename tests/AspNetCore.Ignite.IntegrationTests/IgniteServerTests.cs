using Apache.Ignite.Core.Cache.Query;
using Apache.Ignite.Core.Client;
using AspNetCore.Ignite.Abstractions;
using AspNetCore.Ignite.Options;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Volumes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Xunit;

namespace AspNetCore.Ignite.IntegrationTests;

[Collection(IgniteServerCollection.Name)]
public sealed class IgniteServerTests(IgniteServerFixture fixture)
{
    private const string DockerUnavailable = "Docker is not available.";

    [SkippableFact]
    public void DefaultUserPassword_IsChangedOnStartup()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);

        using (var igniteClient = IgniteClientFactory.ConnectAsClient(
                   IgniteServerFixture.ClientConfiguration(
                       fixture.Endpoint,
                       IgniteServerFixture.UserName,
                       IgniteServerFixture.Password
                   )
               ))
        {
            Assert.NotNull(igniteClient.GetCacheNames());
        }

        var ex = Assert.Throws<IgniteClientException>(() => IgniteClientFactory.ConnectAsClient(
                IgniteServerFixture.ClientConfiguration(
                    fixture.Endpoint,
                    IgniteServerFixture.UserName,
                    IgniteServerFixture.DefaultPassword
                )
            )
        );
        Assert.Equal(ClientStatusCode.AuthenticationFailed, ex.StatusCode);
    }

    [SkippableFact]
    public async Task IgniteManager_CreatesUsesAndDestroysCaches()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ASPNETCORE_IGNITE_ENDPOINT"] = fixture.Endpoint,
                    ["ASPNETCORE_IGNITE_USER_NAME"] = IgniteServerFixture.UserName,
                    ["ASPNETCORE_IGNITE_PASSWORD"] = IgniteServerFixture.Password,
                    ["ASPNETCORE_IGNITE_ENABLE_CLUSTER_DISCOVERY"] = "false",
                }
            )
            .Build();
        var cacheName = $"cache-{Guid.NewGuid():N}";
        using IgniteManager igniteManager = new(configuration);

        var cache = await igniteManager.GetOrCreateCacheClientAsync<int, string>(cacheName);
        cache.Put(1, "one");

        Assert.Equal("one", cache.Get(1));
        await igniteManager.DestroyCacheAsync(cacheName);
        // destroying a cache that does not exist is a no-op
        await igniteManager.DestroyCacheAsync(cacheName);
    }

    /// <summary>
    ///     Ignite makes a directory of the name of a persistent cache, or of its group, which the library names after
    ///     the value type, and halts the node when it cannot: a name outside ASCII needs the UTF-8 locale of the image
    ///     (docs/adrs/0004), a long type name a shorter one for the group (docs/adrs/0021). In a group, a cache whose
    ///     name Java cannot write is lost at the next restart instead.
    /// </summary>
    [SkippableFact]
    public async Task NamesThatAreNoPlainFileNames_DoNotHaltTheNode()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        using IgniteManager igniteManager = new(
            new IgniteClientOptions
            {
                Endpoints = [fixture.Endpoint,],
                UserName = IgniteServerFixture.UserName,
                Password = IgniteServerFixture.Password,
                EnableClusterDiscovery = false,
            }
        );

        var accents = await igniteManager.GetOrCreateCacheClientAsync<int, string>(
            "bücher",
            configuration => configuration.GroupName = null
        );
        accents.Put(1, "one");
        Assert.Equal("one", accents.Get(1));

        // the longest name that the library accepts for a cache without a group
        var longest = await igniteManager.GetOrCreateCacheClientAsync<int, string>(
            new string('n', 249),
            configuration => configuration.GroupName = null
        );
        longest.Put(1, "one");
        Assert.Equal("one", longest.Get(1));

        var nested =
            await igniteManager.GetOrCreateCacheClientAsync<int, Dictionary<string, List<Dictionary<string, int>>>>(
                "nested"
            );
        nested.Put(
            1,
            new Dictionary<string, List<Dictionary<string, int>>>
            {
                ["a"] = [],
            }
        );
        Assert.Equal(["a",], nested.Get(1).Keys);
    }

    /// <summary>
    ///     Caches that earlier versions of the library created read from backups. They keep doing so, and new caches of
    ///     the same value type still join their group.
    /// </summary>
    [SkippableFact]
    public async Task ANewCache_ReadsFromThePrimaryCopy_InAGroupWhoseCachesReadFromBackups()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        using IgniteManager igniteManager = new(
            new IgniteClientOptions
            {
                Endpoints = [fixture.Endpoint,],
                UserName = IgniteServerFixture.UserName,
                Password = IgniteServerFixture.Password,
                EnableClusterDiscovery = false,
            }
        );
        await igniteManager.GetOrCreateCacheClientAsync<int, Version>("old", cache => cache.ReadFromBackup = true);

        var added = await igniteManager.GetOrCreateCacheClientAsync<int, Version>("added");
        var old = await igniteManager.GetOrCreateCacheClientAsync<int, Version>("old");

        Assert.False(added.GetConfiguration().ReadFromBackup);
        Assert.True(old.GetConfiguration().ReadFromBackup);
        Assert.Equal(old.GetConfiguration().GroupName, added.GetConfiguration().GroupName);
    }

    [SkippableFact]
    public async Task HealthCheck_ReportsHealthyCluster()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        ServiceCollection services = new();
        // with logging, the Ignite client logs through Microsoft.Extensions.Logging (IgniteLoggerAdapter)
        services.AddLogging();
        services.AddIgnite(options =>
            {
                options.Endpoints = [fixture.Endpoint,];
                options.UserName = IgniteServerFixture.UserName;
                options.Password = IgniteServerFixture.Password;
                options.EnableClusterDiscovery = false;
            }
        );
        services.AddHealthChecks().AddIgnite();
        await using var provider = services.BuildServiceProvider();

        var report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();

        Assert.Equal(HealthStatus.Healthy, report.Status);
        Assert.True((await provider.GetRequiredService<IIgniteManager>().GetClientAsync()).GetCluster().IsActive());
    }

    [SkippableFact]
    public void NodeAttributes_ShowNoSecrets()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        using var igniteClient = Connect(fixture.Endpoint, IgniteServerFixture.Password);

        var attributes = igniteClient.GetCluster().ForServers().GetNodes().Single().Attributes;

        // environment variables (IGNITE_USER_PASSWORD, SSL_*_PASSWORD) and system properties are not published
        Assert.DoesNotContain(attributes.Keys, name => name.Contains("PASSWORD", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            attributes.Values,
            value => value is string text && text.Contains(IgniteServerFixture.Password, StringComparison.Ordinal)
        );
    }

    [SkippableFact]
    public async Task PasswordRotation_ReplacesThePreviousPassword()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        await using var volume = new VolumeBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await volume.CreateAsync();
        await using (var node = PersistentNode(volume, "first-password", null))
        {
            await node.StartAsync();
        }

        // restarted on the same data, with the new password and the one to replace
        await using var rotated = PersistentNode(volume, "second-password", "first-password");
        await rotated.StartAsync();

        using (Connect(IgniteServerFixture.GetEndpoint(rotated), "second-password"))
        {
        }

        var ex = Assert.Throws<IgniteClientException>(() => Connect(
                IgniteServerFixture.GetEndpoint(rotated),
                "first-password"
            )
        );
        Assert.Equal(ClientStatusCode.AuthenticationFailed, ex.StatusCode);
    }

    /// <summary>
    ///     A node whose IGNITE_USER_PASSWORD, IGNITE_USER_PREVIOUS_PASSWORD and the default password are all refused
    ///     stops with exit code 1 instead of becoming ready with the cluster's current password (docs/adrs/0010).
    /// </summary>
    [SkippableFact]
    public async Task PasswordThatCannotBeApplied_StopsTheServerWithExitCodeOne()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        await using var volume = new VolumeBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await volume.CreateAsync();
        await using (var node = PersistentNode(volume, "first-password", null))
        {
            await node.StartAsync();
        }

        // restarted on the same data with a previous password that is not the cluster's
        await using var refused = fixture.CreateNodeBuilder()
            .WithVolumeMount(volume, "/app/work")
            .WithEnvironment("DEFAULT_CONSISTENT_ID", "rotation")
            .WithEnvironment("IGNITE_USER_PASSWORD", "second-password")
            .WithEnvironment("IGNITE_USER_PREVIOUS_PASSWORD", "wrong-password")
            .Build();
        await refused.StartAsync();
        using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(2));

        Assert.Equal(1, await refused.GetExitCodeAsync(timeout.Token));
        var (stdout, _) = await refused.GetLogsAsync();
        Assert.Contains(ServerLog.PasswordNotApplied, stdout);
        Assert.DoesNotContain(ServerLog.Running, stdout);
        Assert.DoesNotContain("second-password", stdout);
    }

    /// <summary>
    ///     A user created while the cluster accepted the default password is reported once the server changes that
    ///     password, as anyone who reached the thin client port could have created it (docs/adrs/0010).
    /// </summary>
    [SkippableFact]
    public async Task UsersCreatedWithTheDefaultPassword_AreReported_WhenItIsChanged()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        await using var volume = new VolumeBuilder().WithName($"ignite-{Guid.NewGuid():N}").Build();
        await volume.CreateAsync();
        // without IGNITE_USER_PASSWORD, the default password stays
        await using (var open = fixture.CreateNodeBuilder()
                         .WithVolumeMount(volume, "/app/work")
                         .WithEnvironment("DEFAULT_CONSISTENT_ID", "rotation")
                         .WithEnvironment("IGNITE_USER_PASSWORD", "")
                         .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.Running))
                         .Build())
        {
            await open.StartAsync();
            using var igniteClient = Connect(
                IgniteServerFixture.GetEndpoint(open),
                IgniteServerFixture.DefaultPassword
            );
            igniteClient.GetOrCreateCache<int, int>("users")
                .Query(
                    new SqlFieldsQuery("CREATE USER \"intruder\" WITH PASSWORD 'intruder-password'")
                    {
                        Schema = "PUBLIC",
                    }
                )
                .GetAll();
        }

        // restarted on the same data with a password: the change from the default one reports the user
        await using var secured = PersistentNode(volume, "first-password", null);
        await secured.StartAsync();

        var (stdout, _) = await secured.GetLogsAsync();
        Assert.Contains(ServerLog.UsersCreatedWithTheDefaultPassword, stdout);
        Assert.Contains("intruder", stdout);
        // the ALTER USER statement, password included, stays out of the log
        Assert.DoesNotContain("first-password", stdout);
    }

    [SkippableFact]
    public async Task SqlQueryHistorySize_Zero_KeepsNoHistory()
    {
        Skip.IfNot(fixture.IsDockerAvailable, DockerUnavailable);
        await using var node = fixture.CreateNodeBuilder()
            .WithEnvironment("SQL_QUERY_HISTORY_SIZE", "0")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.Running))
            .Build();
        await node.StartAsync();
        using var igniteClient = Connect(IgniteServerFixture.GetEndpoint(node), IgniteServerFixture.Password);
        var cache = igniteClient.GetOrCreateCache<int, int>("history");

        // neither the ALTER USER of the password change (with the password) nor this query are kept
        cache.Query(
                new SqlFieldsQuery("SELECT 1")
                {
                    Schema = "PUBLIC",
                }
            )
            .GetAll();
        var history = cache.Query(
                new SqlFieldsQuery("SELECT SQL FROM SYS.SQL_QUERIES_HISTORY")
                {
                    Schema = "PUBLIC",
                }
            )
            .GetAll();

        Assert.Empty(history);
    }

    private static IIgniteClient Connect(string endpoint, string password) => IgniteClientFactory.ConnectAsClient(
        IgniteServerFixture.ClientConfiguration(endpoint, IgniteServerFixture.UserName, password)
    );

    private IContainer PersistentNode(IVolume volume, string password, string? previousPassword)
    {
        var builder = fixture.CreateNodeBuilder()
            .WithVolumeMount(volume, "/app/work")
            // the same data directory for both starts
            .WithEnvironment("DEFAULT_CONSISTENT_ID", "rotation")
            .WithEnvironment("IGNITE_USER_PASSWORD", password)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged(ServerLog.Running));
        return previousPassword == null ? builder.Build()
            : builder.WithEnvironment("IGNITE_USER_PREVIOUS_PASSWORD", previousPassword).Build();
    }
}
