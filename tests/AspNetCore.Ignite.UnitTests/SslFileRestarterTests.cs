using AspNetCore.IgniteServer;
using Microsoft.Extensions.Time.Testing;
using Serilog;
using Serilog.Core;
using Xunit;

namespace AspNetCore.Ignite.UnitTests;

/// <summary>How <see cref="SslFileRestarter" /> restarts the node of a <see cref="FakeNodeLauncher" />.</summary>
public sealed class SslFileRestarterTests : IDisposable
{
    private static readonly string SampleKeyStore = Path.Combine(AppContext.BaseDirectory, "stores", "server.jks");

    private readonly FakeNodeLauncher launcher = new();
    private readonly IgniteServerRunner runner;
    private readonly FakeTimeProvider time = new();
    private bool failed;
    private bool stopping;

    public SslFileRestarterTests()
    {
        runner = new IgniteServerRunner(Settings, Logger.None, () => "127.0.0.1", null, launcher);
        _ = runner.Run();
    }

    // Without the catch-up after the start: the fake node is never in a baseline (unless a test sets one).
    private static IgniteServerSettings Settings => new()
    {
        EnableAuthentication = false,
        GracefulStopTimeoutInSeconds = 1,
        ReadyWhenRebalanced = false,
        SslRestartMaxJitterInSeconds = 0,
    };

    public void Dispose() => runner.Dispose();

    [Fact]
    public async Task FilesChange_RestartTheNode()
    {
        using var restarter = CreateRestarter();

        restarter.OnFilesChanged();

        await FakeNodeLauncher.Eventually(() => launcher.Started == 2 && runner.Node != null);
        Assert.False(failed);
    }

    [Fact]
    public void RestartThatTimesOut_FailsTheServer()
    {
        using var restarter = CreateRestarter();
        using ManualResetEventSlim release = new();
        launcher.BeforeStopped = release.Wait;

        restarter.OnFilesChanged();
        release.Set();

        Assert.True(failed);
        Assert.Equal(1, launcher.Started);
    }

    [Fact]
    public async Task RestartThatThrows_FailsTheServer_InsteadOfTheProcess()
    {
        using var restarter = CreateRestarter();
        await FakeNodeLauncher.Eventually(() => runner.Node != null);
        launcher.BeforeStopped = () => throw new InvalidOperationException("The stop failed.");

        // the watcher calls it on a timer thread, where an exception would crash the process
        Assert.Null(Record.Exception(restarter.OnFilesChanged));

        Assert.True(failed);
        Assert.Equal(1, launcher.Started);
        // as after a restart that timed out: once the node stops, it is not started again
        Assert.Equal(IgniteServerRunner.Phase.Stopping, runner.CurrentPhase);
    }

    [Fact]
    public async Task RestartThatThrows_OnceRunTookTheRestart_IsARestart()
    {
        using var restarter = CreateRestarter();
        await FakeNodeLauncher.Eventually(() => runner.Node != null);
        // the node stopped, and Run starts it again, before the stop throws
        launcher.AfterStopped = () =>
        {
            SpinWait.SpinUntil(
                () => runner.CurrentPhase != IgniteServerRunner.Phase.Restarting,
                TimeSpan.FromSeconds(10)
            );
            throw new InvalidOperationException("The stop failed.");
        };

        restarter.OnFilesChanged();

        await FakeNodeLauncher.Eventually(() => launcher.Started == 2 && runner.Node != null);
        Assert.False(failed);
    }

    [Fact]
    public void FilesChange_WhileTheHostStops_DoNothing()
    {
        using var restarter = CreateRestarter();
        stopping = true;

        restarter.OnFilesChanged();

        Assert.Equal(1, launcher.Started);
        Assert.NotNull(runner.Node);
        Assert.False(failed);
    }

    [Fact]
    public async Task OfflineBaselineNode_DelaysTheRestart_AtMostTheMaxDelay()
    {
        using var restarter = CreateRestarter();
        await FakeNodeLauncher.Eventually(() => runner.Node != null);
        // server-1 is online, server-9 (e.g., restarting) is not
        launcher.Baseline = ["node-1", "server-1", "server-9",];
        await FakeNodeLauncher.Eventually(() => runner.GetRestartBlocker() != null);

        restarter.OnFilesChanged();
        time.Advance(SslFileRestarter.MaxRestartDelay - TimeSpan.FromSeconds(1));
        restarter.OnFilesChanged();

        Assert.Equal(1, launcher.Started);
        Assert.Equal(0, launcher.Stops);

        time.Advance(TimeSpan.FromSeconds(1));
        restarter.OnFilesChanged();

        await FakeNodeLauncher.Eventually(() => launcher.Started == 2 && runner.Node != null);
        Assert.False(failed);
    }

    [Fact]
    public async Task ADelayedRestart_IsTriedAgainByTheWatcher()
    {
        using var restarter = CreateRestarter([(SampleKeyStore, "123456"),]);
        await FakeNodeLauncher.Eventually(() => runner.Node != null);
        launcher.Baseline = ["node-1", "server-1", "server-9",];
        await FakeNodeLauncher.Eventually(() => runner.GetRestartBlocker() != null);
        restarter.OnFilesChanged();
        Assert.Equal(1, launcher.Started);

        // server-9 is back; nothing else calls the restarter
        launcher.Baseline = ["node-1", "server-1",];
        time.Advance(TimeSpan.FromSeconds(10));

        await FakeNodeLauncher.Eventually(() => launcher.Started == 2 && runner.Node != null);
        Assert.False(failed);
    }

    [Fact]
    public async Task FilesThatChangeWhileTheNodeStarts_RestartItOnceItRuns()
    {
        using ManualResetEventSlim release = new();
        FakeNodeLauncher starting = new()
        {
            BeforeStarted = release.Wait,
        };
        using IgniteServerRunner startingRunner = new(Settings, Logger.None, () => "127.0.0.1", null, starting);
        // Run starts the node on the calling thread
        _ = Task.Run(startingRunner.Run);
        using SslFileRestarter restarter = new(
            Settings,
            Logger.None,
            startingRunner,
            [(SampleKeyStore, "123456"),],
            () => stopping,
            () => failed = true,
            time
        );

        // the node may have read the old files already
        restarter.OnFilesChanged();
        Assert.Equal(0, starting.Stops);
        release.Set();
        await FakeNodeLauncher.Eventually(() => startingRunner.Node != null);
        await FakeNodeLauncher.Eventually(() =>
            {
                time.Advance(TimeSpan.FromSeconds(10));
                return starting.Started == 2;
            }
        );

        Assert.False(failed);
    }

    [Fact]
    public async Task ALaterRotation_WaitsTheWholeMaxDelayAgain()
    {
        using var restarter = CreateRestarter();
        await FakeNodeLauncher.Eventually(() => runner.Node != null);
        launcher.Baseline = ["node-1", "server-1", "server-9",];
        await FakeNodeLauncher.Eventually(() => runner.GetRestartBlocker() != null);
        restarter.OnFilesChanged();
        // server-9 is back
        launcher.Baseline = ["node-1", "server-1",];
        restarter.OnFilesChanged();
        await FakeNodeLauncher.Eventually(() => launcher.Started == 2 && runner.Node != null);

        // the next certificate, while a node is offline again
        launcher.Baseline = ["node-2", "server-1", "server-9",];
        await FakeNodeLauncher.Eventually(() => runner.GetRestartBlocker() != null);
        time.Advance(SslFileRestarter.MaxRestartDelay);
        restarter.OnFilesChanged();

        Assert.Equal(1, launcher.Stops);
        Assert.False(failed);
    }

    [Fact]
    public async Task AStoreThatDoesNotOpen_KeepsTheNodeRunning_UntilItIsRepaired()
    {
        var store = Path.GetTempFileName();
        try
        {
            File.Copy(SampleKeyStore, store, true);
            CollectingSink logs = new();
            await using var logger = logs.CreateLogger();
            using var restarter = CreateRestarter([(store, "123456"),], logger);
            await FakeNodeLauncher.Eventually(() => runner.Node != null);

            // e.g., not written completely, or renewed with another password
            File.WriteAllBytes(store, [1, 2, 3,]);
            restarter.OnFilesChanged();

            Assert.Equal(0, launcher.Stops);
            Assert.False(failed);
            Assert.True(logs.Logged("cannot be opened with the configured password"));

            File.Copy(SampleKeyStore, store, true);
            restarter.OnFilesChanged();

            await FakeNodeLauncher.Eventually(() => launcher.Started == 2 && runner.Node != null);
        }
        finally
        {
            File.Delete(store);
        }
    }

    [Fact]
    public async Task AStoreThatOnlyJavaReads_DoesNotKeepTheNodeFromItsRestart()
    {
        // e.g., a JCEKS store: it did not open before the change either
        var store = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(store, [1, 2, 3,]);
            CollectingSink logs = new();
            await using var logger = logs.CreateLogger();
            using var restarter = CreateRestarter([(store, "123456"), (SampleKeyStore, "123456"),], logger);
            Assert.True(logs.Logged($"{store} cannot be opened by .NET"));
            await FakeNodeLauncher.Eventually(() => runner.Node != null);

            restarter.OnFilesChanged();

            await FakeNodeLauncher.Eventually(() => launcher.Started == 2 && runner.Node != null);
        }
        finally
        {
            File.Delete(store);
        }
    }

    [Fact]
    public async Task LastServerNode_IsNotDelayed_ByItsCatchUp()
    {
        // no other node is left that could send it partitions
        launcher.ServerNodes = 1;
        using IgniteServerRunner catchingUp = new(
            new IgniteServerSettings
            {
                EnableAuthentication = false,
                GracefulStopTimeoutInSeconds = 1,
            },
            Logger.None,
            () => "127.0.0.1",
            null,
            launcher
        );
        _ = catchingUp.Run();
        await FakeNodeLauncher.Eventually(() => catchingUp.CurrentPhase == IgniteServerRunner.Phase.Running);
        // not in the baseline yet, and nobody of it is offline
        launcher.Baseline = [];

        Assert.Null(catchingUp.GetRestartBlocker());
    }

    [Fact]
    public async Task LastServerNode_IsNotDelayed_ByTheOfflineBaselineNodes()
    {
        // the other server node is gone: this one deactivates the cluster and restarts at once
        launcher.ServerNodes = 1;
        using var restarter = CreateRestarter();
        await FakeNodeLauncher.Eventually(() => runner.Node != null);
        launcher.Baseline = ["node-1", "server-1",];

        Assert.Null(runner.GetRestartBlocker());
        restarter.OnFilesChanged();

        await FakeNodeLauncher.Eventually(() => launcher.Started == 2 && runner.Node != null);
        Assert.Equal(1, launcher.Deactivations);
        Assert.False(failed);
    }

    [Fact]
    public async Task BaselineNodesOnline_DoNotDelayTheRestart()
    {
        using var restarter = CreateRestarter();
        launcher.Baseline = ["node-1", "server-1",];
        await FakeNodeLauncher.Eventually(() => runner.Node != null);

        Assert.Null(runner.GetRestartBlocker());
        restarter.OnFilesChanged();

        await FakeNodeLauncher.Eventually(() => launcher.Started == 2 && runner.Node != null);
    }

    [Fact]
    public async Task NodeCatchingUp_DelaysTheRestart()
    {
        using IgniteServerRunner catchingUp = new(
            new IgniteServerSettings
            {
                EnableAuthentication = false,
                GracefulStopTimeoutInSeconds = 1,
            },
            Logger.None,
            () => "127.0.0.1",
            null,
            launcher
        );
        _ = catchingUp.Run();
        // running, but not in the (missing) baseline: it catches up for REBALANCE_READINESS_MAX_WAIT_IN_SECONDS
        await FakeNodeLauncher.Eventually(() => catchingUp.CurrentPhase == IgniteServerRunner.Phase.Running);

        Assert.Equal("this node is still catching up after its start", catchingUp.GetRestartBlocker());
    }

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 2)]
    [InlineData(false, true, 3)]
    [InlineData(true, true, 3)]
    public void SslFiles_AreTheStoresAndTheClientCertificate(bool useSsl, bool useClientSsl, int files) => Assert.Equal(
        files,
        GetSslFiles(
                new IgniteServerSettings
                {
                    UseSsl = useSsl,
                    UseClientSsl = useClientSsl,
                    SslKeyStoreFilePath = "/ssl/server.jks",
                    SslTrustStoreFilePath = "/ssl/trust.jks",
                    SslClientCertificatePath = "/ssl/client.pfx",
                }
            )
            .Count
    );

    [Fact]
    public void SslFiles_OfAConfigurationFile_AreItsStores()
    {
        var configFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(
                configFile,
                "<igniteConfiguration><sslContextFactory type=\"SslContextFactory\" " +
                "keyStoreFilePath=\"/ssl/server.jks\" keyStorePassword=\"k\" " +
                "trustStoreFilePath=\"/ssl/trust.jks\" trustStorePassword=\"t\" /></igniteConfiguration>"
            );

            // without USE_SSL: the settings name no files
            Assert.Equal(
                [("/ssl/server.jks", "k"), ("/ssl/trust.jks", "t"),],
                GetSslFiles(
                    new IgniteServerSettings
                    {
                        ConfigFile = configFile,
                    }
                )
            );
        }
        finally
        {
            File.Delete(configFile);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void SslFiles_WithoutAClientCertificate_AreTheStores(string? clientCertificate) => Assert.Equal(
        [("/ssl/server.jks", "k"), ("/ssl/trust.jks", "t"),],
        GetSslFiles(
            new IgniteServerSettings
            {
                UseClientSsl = true,
                SslClientAuth = false,
                SslKeyStoreFilePath = "/ssl/server.jks",
                SslKeyStorePassword = "k",
                SslTrustStoreFilePath = "/ssl/trust.jks",
                SslTrustStorePassword = "t",
                SslClientCertificatePath = clientCertificate,
            }
        )
    );

    [Fact]
    public void WithoutRestartOnSslFileChange_NothingIsWatched() => Assert.Null(
        SslFileRestarter.Create(
            new IgniteServerSettings
            {
                UseSsl = true,
                SslKeyStoreFilePath = "/ssl/server.jks",
                SslTrustStoreFilePath = "/ssl/trust.jks",
                RestartOnSslFileChange = false,
            },
            Logger.None,
            runner,
            () => false,
            () => { }
        )
    );

    /// <summary>The files that are watched for the node that these settings configure.</summary>
    private static List<(string Path, string? Password)> GetSslFiles(IgniteServerSettings settings) =>
        SslFileRestarter.GetSslFiles(
            settings,
            IgniteConfigurationFactory.Create(settings, Logger.None, () => "127.0.0.1")
        );

    // The tests call OnFilesChanged themselves: without files, and with them long before the watcher does (after 10 s).
    private SslFileRestarter CreateRestarter(
        IReadOnlyCollection<(string Path, string? Password)>? files = null,
        ILogger? logger = null
    ) => new(Settings, logger ?? Logger.None, runner, files ?? [], () => stopping, () => failed = true, time);
}
