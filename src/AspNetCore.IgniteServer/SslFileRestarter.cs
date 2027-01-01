using Apache.Ignite.Core;
using Apache.Ignite.Core.Ssl;
using AspNetCore.IgniteServer.Utils;
using Serilog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace AspNetCore.IgniteServer;

/// <summary>
///     Restarts the node when its SSL files change (certificate rotation), so that it uses the renewed files; with a
///     debounce and a random delay, so that nodes whose certificates are renewed together do not restart together.
///     <para>
///         A restart waits while it would leave partitions without another copy (
///         <see cref="IgniteServerRunner.GetRestartBlocker" />: e.g., another node is restarting), at most
///         <see cref="MaxRestartDelay" />, so that the restarts of nodes renewed together do not overlap.
///     </para>
///     <para>
///         A node whose renewed files do not open with their passwords is not restarted: it could not start again, and
///         the other nodes, which got the same files, would follow it one by one.
///     </para>
/// </summary>
internal sealed class SslFileRestarter : IDisposable
{
    /// <summary>
    ///     The longest a restart waits for a safe moment. Certificates must still be rotated, e.g., while a node of the
    ///     baseline is gone for good.
    /// </summary>
    internal static readonly TimeSpan MaxRestartDelay = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(10);
    private readonly Lock delayLock = new();

    private readonly Action fail;
    private readonly Func<bool> isStopping;
    private readonly ILogger logger;

    // The files that opened with their passwords when the watch began: only of these does a failure to open tell that they
    // are broken, rather than of a format that only Java reads.
    private readonly List<(string Path, string? Password)> readableFiles;
    private readonly IgniteServerRunner runner;
    private readonly IgniteServerSettings settings;
    private readonly TimeProvider timeProvider;
    private readonly FileChangeWatcher? watcher;

    // When the first restart that had to wait for a safe moment was due; null while none waits.
    private DateTimeOffset? delayedSince;

    /// <param name="settings">The server settings.</param>
    /// <param name="logger">Where the restarts are logged.</param>
    /// <param name="runner">The runner of the node to restart.</param>
    /// <param name="files">
    ///     The files to watch, with their passwords; with none, only <see cref="OnFilesChanged" /> restarts the node.
    /// </param>
    /// <param name="isStopping">Whether the host is stopping: the node is then not restarted.</param>
    /// <param name="fail">Stops the server as failed, when the node cannot be restarted.</param>
    /// <param name="timeProvider">The clock of <see cref="MaxRestartDelay" /> and of the watcher.</param>
    internal SslFileRestarter(
        IgniteServerSettings settings,
        ILogger logger,
        IgniteServerRunner runner,
        IReadOnlyCollection<(string Path, string? Password)> files,
        Func<bool> isStopping,
        Action fail,
        TimeProvider? timeProvider = null
    )
    {
        this.settings = settings;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.logger = logger.ForContext<SslFileRestarter>();
        this.runner = runner;
        this.isStopping = isStopping;
        this.fail = fail;
        readableFiles = [.. files.Where(file => SslStore.Opens(file.Path, file.Password)),];
        if (readableFiles.Count < files.Count)
        {
            this.logger.Warning(
                "{Files:l} cannot be opened by .NET with the configured password (Java may open it): once renewed, " +
                "it is not checked before the Ignite node restarts with it.",
                string.Join(", ", files.Except(readableFiles).Select(file => file.Path).Distinct())
            );
        }

        if (files.Count > 0)
        {
            watcher = new FileChangeWatcher(
                files.Select(file => file.Path).Distinct(),
                OnFilesChanged,
                Debounce,
                TimeSpan.FromSeconds(settings.SslRestartMaxJitterInSeconds),
                this.timeProvider
            );
        }
    }

    public void Dispose() => watcher?.Dispose();

    /// <summary>Watches the SSL files of the node; null when there are none, or RESTART_ON_SSL_FILE_CHANGE is off.</summary>
    public static SslFileRestarter? Create(
        IgniteServerSettings settings,
        ILogger logger,
        IgniteServerRunner runner,
        Func<bool> isStopping,
        Action fail
    )
    {
        var files = GetSslFiles(settings, runner.Configuration);
        if (files.Count == 0)
        {
            return null;
        }

        if (!settings.RestartOnSslFileChange)
        {
            logger.Information(
                "RESTART_ON_SSL_FILE_CHANGE is disabled: renewed SSL files are used after the next restart only."
            );
            return null;
        }

        return new SslFileRestarter(settings, logger, runner, files, isStopping, fail);
    }

    /// <summary>
    ///     The stores of the node (USE_SSL, or a -ConfigFile), and with USE_CLIENT_SSL also the client certificate, each
    ///     with its password.
    /// </summary>
    internal static List<(string Path, string? Password)> GetSslFiles(
        IgniteServerSettings settings,
        IgniteConfiguration configuration
    )
    {
        List<(string? Path, string? Password)> files = [];
        if (configuration.SslContextFactory is SslContextFactory nodeSsl)
        {
            files.Add((nodeSsl.KeyStoreFilePath, nodeSsl.KeyStorePassword));
            files.Add((nodeSsl.TrustStoreFilePath, nodeSsl.TrustStorePassword));
        }

        if (settings.UseClientSsl)
        {
            files.Add((settings.SslKeyStoreFilePath, settings.SslKeyStorePassword));
            files.Add((settings.SslTrustStoreFilePath, settings.SslTrustStorePassword));
            files.Add((settings.SslClientCertificatePath, settings.SslClientCertificatePassword));
        }

        return
        [
            .. files.Where(file => !string.IsNullOrWhiteSpace(file.Path))
                .Select(file => (file.Path!, file.Password ?? string.Empty))
                .Distinct(),
        ];
    }

    internal void OnFilesChanged()
    {
        if (isStopping())
        {
            return;
        }

        if (runner.Node == null)
        {
            RestartOnceStarted();
            return;
        }

        var broken = readableFiles.Where(file => !SslStore.Opens(file.Path, file.Password)).ToList();
        if (broken.Count > 0)
        {
            lock (delayLock)
            {
                delayedSince = null;
            }

            logger.Error(
                "SSL files changed, but {Files:l} cannot be opened with the configured password: the Ignite node keeps " +
                "running with the previous ones. It could not start again until they are repaired.",
                string.Join(", ", broken.Select(file => file.Path).Distinct())
            );
            return;
        }

        if (runner.GetRestartBlocker() is { } blocker)
        {
            if (DelayRestart(blocker))
            {
                return;
            }
        }
        else
        {
            lock (delayLock)
            {
                delayedSince = null;
            }
        }

        logger.Information("SSL files changed, restarting the Ignite node...");
        var timeout = TimeSpan.FromSeconds(settings.GracefulStopTimeoutInSeconds);
        IgniteServerRunner.RestartResult result;
        try
        {
            result = runner.Restart(timeout);
        }
        catch (Exception ex)
        {
            // The watcher calls this on a timer thread, where an exception would crash the process.
            logger.Error(ex, "The Ignite node could not restart with the renewed SSL files, stopping the server.");
            fail();
            return;
        }

        switch (result)
        {
            case IgniteServerRunner.RestartResult.NotRunning:
                // The node stopped, or began to, since the check above.
                RestartOnceStarted();
                break;
            case IgniteServerRunner.RestartResult.TimedOut:
                // The graceful stop can take long (e.g., while another node restarts too). The server exits instead,
                // and its container restarts with the renewed files.
                logger.Error(
                    "The Ignite node did not stop gracefully within {Timeout} to restart with the renewed SSL files; " +
                    "the server stops so that its container restarts with them.",
                    timeout
                );
                fail();
                break;
        }
    }

    /// <summary>
    ///     Asks the watcher again, so that <see cref="OnFilesChanged" /> runs once more after the usual delay; false once
    ///     the restart has waited <see cref="MaxRestartDelay" />: it then goes ahead.
    /// </summary>
    private bool DelayRestart(string blocker)
    {
        var now = timeProvider.GetUtcNow();
        lock (delayLock)
        {
            delayedSince ??= now;
            if (now - delayedSince >= MaxRestartDelay)
            {
                delayedSince = null;
                logger.Warning(
                    "The Ignite node restarts with the renewed SSL files although {Blocker}: no safe moment came " +
                    "within {MaxRestartDelay}.",
                    blocker,
                    MaxRestartDelay
                );
                return false;
            }
        }

        logger.Information("SSL files changed; the Ignite node restarts once it is safe: {Blocker}.", blocker);
        watcher?.NotifyChanged();
        return true;
    }

    /// <summary>
    ///     The node is starting and may already have read the previous files. Asking the watcher again makes
    ///     <see cref="OnFilesChanged" /> run once more after the usual delay, when the node can be restarted.
    /// </summary>
    private void RestartOnceStarted()
    {
        // e.g., Restart found no node because the host stopped it in the meantime
        if (isStopping())
        {
            return;
        }

        logger.Information("SSL files changed while the Ignite node starts: it restarts once started.");
        watcher?.NotifyChanged();
    }
}
