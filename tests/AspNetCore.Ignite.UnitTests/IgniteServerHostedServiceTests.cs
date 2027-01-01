using AspNetCore.IgniteServer;
using AspNetCore.IgniteServer.Utils;
using Microsoft.Extensions.Hosting;
using Serilog.Core;
using Serilog.Events;
using System.Diagnostics;
using Xunit;

namespace AspNetCore.Ignite.UnitTests;

/// <summary>
///     How <see cref="IgniteServerHostedService" /> runs and stops the node, and the exit code it sets, on nodes of a
///     <see cref="FakeNodeLauncher" />.
/// </summary>
public sealed class IgniteServerHostedServiceTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly ServerExit exit = new();
    private readonly FakeNodeLauncher launcher = new();
    private readonly FakeLifetime lifetime = new();
    private readonly IgniteNodeState nodeState = new();

    [Fact]
    public async Task GracefulStop_StopsTheNode_WithExitCodeZero()
    {
        using var service = await StartAsync();

        await StopAsync(service).WaitAsync(Timeout);

        Assert.False(nodeState.IsStarted);
        Assert.False(lifetime.StopRequested);
        Assert.Equal(0, exit.Code);
        // it may contain keystore passwords
        Assert.False(File.Exists(Path.Combine(SpringConfigRenderer.DefaultOutputDirectory, "spring-config.xml")));
    }

    [Fact]
    public async Task StopThatIsNotGraceful_HasExitCodeTwo()
    {
        using var service = await StartAsync();
        using ManualResetEventSlim release = new();
        launcher.BeforeStopped = release.Wait;

        // GRACEFUL_STOP_TIMEOUT_IN_SECONDS is 1
        await StopAsync(service).WaitAsync(Timeout);
        release.Set();

        Assert.Equal(ServerExit.NotGraceful, exit.Code);
    }

    [Fact]
    public async Task StopThatThrows_HasExitCodeTwo()
    {
        using var service = await StartAsync();
        launcher.BeforeStopped = () => throw new InvalidOperationException("The stop failed.");

        // the host would report the exception as a failed start
        await StopAsync(service).WaitAsync(Timeout);

        Assert.Equal(ServerExit.NotGraceful, exit.Code);
    }

    [Fact]
    public async Task NodeThatStopsOnItsOwn_StopsTheServerWithExitCodeOne()
    {
        using var service = await StartAsync();

        launcher.Stop(nodeState.Node!.Name, false);

        await FakeNodeLauncher.Eventually(() => lifetime.StopRequested);
        Assert.Equal(ServerExit.Failure, exit.Code);
        // the failure is the cause: the stop that follows does not change the exit code
        await StopAsync(service).WaitAsync(Timeout);
        Assert.Equal(ServerExit.Failure, exit.Code);
    }

    [Fact]
    public async Task SslFilesThatCannotBeWatched_StopTheServerWithExitCodeOne()
    {
        // e.g., a secret that is not mounted
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        using IgniteServerHostedService service = new(
            new IgniteServerSettings
            {
                EnableAuthentication = false,
                ClusterEndpoints = ["127.0.0.1:47500",],
                UseSsl = true,
                SslKeyStoreFilePath = Path.Combine(missing, "server.jks"),
                SslTrustStoreFilePath = Path.Combine(missing, "trust.jks"),
            },
            Logger.None,
            lifetime,
            nodeState,
            launcher,
            exit
        );

        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!.WaitAsync(Timeout);

        Assert.Equal(0, launcher.Started);
        Assert.True(lifetime.StopRequested);
        Assert.Equal(ServerExit.Failure, exit.Code);
    }

    [Fact]
    public async Task StopBeforeTheStart_StartsNoNode()
    {
        using var service = CreateService();

        await StopAsync(service);
        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!.WaitAsync(Timeout);

        Assert.Equal(0, launcher.Started);
        Assert.False(lifetime.StopRequested);
        Assert.Equal(0, exit.Code);
    }

    [Fact]
    public void BrokenSpringFragment_FailsTheConstruction_AndLeavesNoRenderedFile()
    {
        var fragment = Path.GetTempFileName();
        try
        {
            File.WriteAllText(fragment, "<property name=\"unclosed\">");

            var ex = Assert.Throws<InvalidOperationException>(() => new IgniteServerHostedService(
                    new IgniteServerSettings
                    {
                        EnableAuthentication = false,
                        ClusterEndpoints = ["127.0.0.1:47500",],
                        SpringExtraPropertiesFile = fragment,
                    },
                    Logger.None,
                    lifetime,
                    nodeState,
                    launcher,
                    exit
                )
            );

            Assert.Contains("SPRING_EXTRA_PROPERTIES_FILE", ex.Message, StringComparison.Ordinal);
            // it may contain keystore passwords
            Assert.False(File.Exists(Path.Combine(SpringConfigRenderer.DefaultOutputDirectory, "spring-config.xml")));
            Assert.Null(nodeState.Node);
        }
        finally
        {
            File.Delete(fragment);
        }
    }

    [Fact]
    public async Task Stop_StopsWaitingForTheNode_AtTheHostsTimeout()
    {
        // Declared first, so disposed last: the stop that the host stopped waiting for goes on, and the service's
        // Dispose may begin it instead when it has not taken the node yet.
        using ManualResetEventSlim release = new();
        using var service = await StartAsync(60);
        launcher.BeforeStopped = release.Wait;
        using CancellationTokenSource hostTimeout = new(TimeSpan.FromMilliseconds(200));
        var stopwatch = Stopwatch.StartNew();

        await StopAsync(service, hostTimeout.Token).WaitAsync(Timeout);

        // far below the graceful stop timeout, which it would otherwise wait for
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
        Assert.Equal(ServerExit.NotGraceful, exit.Code);
        release.Set();
    }

    [Fact]
    public async Task StopWhileTheNodeStarts_WaitsNoLongerThanTheGracefulStopTimeout()
    {
        // Declared first, so disposed last: the start goes on after the stop.
        using ManualResetEventSlim release = new();
        using ManualResetEventSlim starting = new();
        launcher.BeforeStarted = () =>
        {
            starting.Set();
            release.Wait();
        };
        using var service = CreateService();
        await service.StartAsync(CancellationToken.None);
        Assert.True(starting.Wait(Timeout));
        // SHUTDOWN_TIMEOUT_IN_SECONDS, far above GRACEFUL_STOP_TIMEOUT_IN_SECONDS (1)
        using CancellationTokenSource hostTimeout = new(TimeSpan.FromSeconds(30));
        var stopwatch = Stopwatch.StartNew();

        await StopAsync(service, hostTimeout.Token).WaitAsync(Timeout);

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
        Assert.Equal(ServerExit.NotGraceful, exit.Code);
        release.Set();
    }

    [Theory]
    [InlineData("<igniteConfiguration authenticationEnabled=\"true\" />", "IGNITE_USER_PASSWORD is not set", true)]
    [InlineData("<igniteConfiguration />", "IGNITE_USER_PASSWORD is not set", false)]
    [InlineData("<igniteConfiguration />", "USE_SSL is disabled", true)]
    [InlineData(
        "<igniteConfiguration><sslContextFactory type=\"SslContextFactory\" keyStoreFilePath=\"k\" " +
        "keyStorePassword=\"p\" trustStoreFilePath=\"t\" trustStorePassword=\"p\" /></igniteConfiguration>",
        "USE_SSL is disabled",
        false
    )]
    public void SecurityWarnings_FollowTheConfigurationFileToo(string xml, string warning, bool expected)
    {
        var configFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(configFile, xml);

            var warnings = WarningsOf(new IgniteServerSettings { ConfigFile = configFile, });

            Assert.Equal(expected, warnings.Any(text => text.Contains(warning, StringComparison.Ordinal)));
        }
        finally
        {
            File.Delete(configFile);
        }
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("ignite", true)]
    [InlineData("secret", false)]
    public void DefaultPassword_IsWarnedAbout_AlsoWhenItIsSet(string? password, bool expected)
    {
        var warnings = WarningsOf(
            new IgniteServerSettings
            {
                IgniteUserPassword = password,
            },
            true
        );

        Assert.Equal(
            expected,
            warnings.Any(text => text.Contains("keeps its well-known password", StringComparison.Ordinal))
        );
    }

    [Fact]
    public void PeerAssemblyLoading_IsWarnedAbout() => Assert.Contains(
        WarningsOf(new IgniteServerSettings { PeerAssemblyLoading = true, }),
        text => text.Contains("PEER_ASSEMBLY_LOADING", StringComparison.Ordinal)
    );

    [Fact]
    public void JavaPeerClassLoading_IsWarnedAbout()
    {
        Assert.Contains(
            WarningsOf(new IgniteServerSettings { PeerClassLoadingEnabled = true, }),
            text => text.Contains("PEER_CLASS_LOADING_ENABLED", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(
            WarningsOf(new IgniteServerSettings()),
            text => text.Contains("PEER_", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void JavaPeerClassLoading_OfTheExtraProperties_IsWarnedAbout()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "<property name=\"peerClassLoadingEnabled\" value=\"true\"/>");

            Assert.Contains(
                WarningsOf(new IgniteServerSettings { SpringExtraPropertiesFile = file, }),
                text => text.Contains("PEER_CLASS_LOADING_ENABLED", StringComparison.Ordinal)
            );

            File.WriteAllText(file, "<property name=\"peerClassLoadingEnabled\" value=\"false\"/>");
            Assert.DoesNotContain(
                WarningsOf(new IgniteServerSettings { SpringExtraPropertiesFile = file, }),
                text => text.Contains("PEER_CLASS_LOADING_ENABLED", StringComparison.Ordinal)
            );
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void ThinClientPasswordsInPlaintext_AreWarnedAbout(bool authentication, bool clientSsl, bool expected)
    {
        var warnings = WarningsOf(new IgniteServerSettings { UseClientSsl = clientSsl, }, authentication);

        Assert.Equal(expected, warnings.Any(text => text.Contains("USE_CLIENT_SSL", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    public void DisabledAuthentication_IsWarnedAbout_UnlessClientsNeedACertificate(
        bool authentication,
        bool clientSsl,
        bool clientAuth,
        bool expected
    )
    {
        var warnings = WarningsOf(
            new IgniteServerSettings
            {
                UseClientSsl = clientSsl,
                SslClientAuth = clientAuth,
            },
            authentication
        );

        Assert.Equal(
            expected,
            warnings.Any(text => text.Contains("Authentication is disabled", StringComparison.Ordinal))
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rest_IsWarnedAbout_WhenEnabled(bool enabled)
    {
        var warnings = WarningsOf(new IgniteServerSettings { RestEnabled = enabled, });

        Assert.Equal(enabled, warnings.Any(text => text.Contains("REST_ENABLED", StringComparison.Ordinal)));
    }

    /// <summary>The warnings that the service logs for these settings when it is created.</summary>
    private List<string> WarningsOf(IgniteServerSettings settings, bool authentication = false)
    {
        settings.EnableAuthentication = authentication;
        settings.ClusterEndpoints = ["127.0.0.1:47500",];
        CollectingSink logs = new();
        using var logger = logs.CreateLogger();
        using IgniteServerHostedService service = new(settings, logger, lifetime, nodeState, launcher, exit);
        return logs.Events.Where(logEvent => logEvent.Level == LogEventLevel.Warning)
            .Select(logEvent => logEvent.RenderMessage())
            .ToList();
    }

    private IgniteServerHostedService CreateService(int gracefulStopTimeoutInSeconds = 1) => new(
        new IgniteServerSettings
        {
            // in memory, so that the cluster is activated at once, and no local address lookup
            EnableAuthentication = false,
            ClusterEndpoints = ["127.0.0.1:47500",],
            GracefulStopTimeoutInSeconds = gracefulStopTimeoutInSeconds,
        },
        Logger.None,
        lifetime,
        nodeState,
        launcher,
        exit
    );

    private async Task<IgniteServerHostedService> StartAsync(int gracefulStopTimeoutInSeconds = 1)
    {
        var service = CreateService(gracefulStopTimeoutInSeconds);
        await service.StartAsync(CancellationToken.None);
        await FakeNodeLauncher.Eventually(() => nodeState.IsStarted);
        return service;
    }

    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        private readonly CancellationTokenSource stopping = new();

        public bool StopRequested { get; private set; }
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => stopping.Token;
        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
            StopRequested = true;
            stopping.Cancel();
        }
    }

    // as the host does
    private static async Task StopAsync(
        IgniteServerHostedService service,
        CancellationToken cancellationToken = default
    )
    {
        await service.StoppingAsync(cancellationToken);
        await service.StopAsync(cancellationToken);
    }
}
