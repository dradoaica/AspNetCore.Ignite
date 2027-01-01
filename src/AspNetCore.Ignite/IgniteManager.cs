using Apache.Ignite.Core.Client;
using Apache.Ignite.Core.Client.Cache;
using AspNetCore.Ignite.Abstractions;
using AspNetCore.Ignite.Logging;
using AspNetCore.Ignite.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace AspNetCore.Ignite;

/// <summary>The thin client connection (connected on first use, with retries) and its caches.</summary>
public partial class IgniteManager : IIgniteManager, IDisposable
{
    // The blocking members tie up a thread for the whole connection retry (docs/adrs/0020); removed in the next major
    // version, as the obsolete members of CacheFactory.
    internal const string BlockingGetOrCreateCacheClientObsolete =
        "Blocks the calling thread while it connects or waits between retries; use GetOrCreateCacheClientAsync.";

    internal const string BlockingDestroyCacheObsolete =
        "Blocks the calling thread while it connects or waits between retries; use DestroyCacheAsync.";

    /// <summary>The longest wait between two retries.</summary>
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     How long the failure of a connection attempt is returned to later calls too, before one connects again: a
    ///     refused login fails at once, and every request of a busy application would try another.
    /// </summary>
    private static readonly TimeSpan FailurePause = TimeSpan.FromSeconds(2);

    // Cancelled by Dispose: ends the connection retries in progress.
    private readonly CancellationTokenSource disposeCancellation = new();
    private readonly IgniteClientConfiguration igniteClientConfiguration;
    private readonly ILogger? logger;
    private readonly IgniteClientOptions options;
    private readonly Lock syncRoot = new();
    private Task<IIgniteClient>? connecting;
    private bool disposed;
    private long failedAt;
    private IIgniteClient? igniteClient;

    /// <summary>Configured by the flat <c>ASPNETCORE_IGNITE_*</c> keys.</summary>
    public IgniteManager(IConfiguration configuration)
        : this(CreateOptions(configuration))
    {
    }

    /// <summary>Configured by <paramref name="options" />.</summary>
    /// <param name="options">The options.</param>
    /// <param name="loggerFactory">Where the client logs (category <c>Apache.Ignite</c>); none when null.</param>
    public IgniteManager(IOptions<IgniteClientOptions> options, ILoggerFactory? loggerFactory = null)
        : this(options.Value, loggerFactory)
    {
    }

    /// <summary>Configured by <paramref name="options" />.</summary>
    /// <param name="options">The options.</param>
    /// <param name="loggerFactory">Where the client logs (category <c>Apache.Ignite</c>); none when null.</param>
    public IgniteManager(IgniteClientOptions options, ILoggerFactory? loggerFactory = null)
    {
        this.options = options;
        logger = loggerFactory?.CreateLogger(IgniteLoggerAdapter.CategoryName);
        igniteClientConfiguration = IgniteClientFactory.GetIgniteClientConfiguration(
            options,
            loggerFactory == null ? null : new IgniteLoggerAdapter(loggerFactory)
        );
        if (logger != null && options is { UseSsl: false, } &&
            (!string.IsNullOrWhiteSpace(options.SslCertificatePath) ||
             !string.IsNullOrWhiteSpace(options.SslCertificatePassword) || options.SslSkipServerCertificateValidation))
        {
            LogUnusedSslOptions(logger);
        }
    }

    /// <summary>The clock of <see cref="FailurePause" />; the unit tests replace it.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>Connects the client; the unit tests replace it.</summary>
    internal Func<IgniteClientConfiguration, IIgniteClient> Connect { get; init; } =
        IgniteClientFactory.ConnectAsClient;

    /// <summary>Closes the connection.</summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    // Cancelling stops only this caller's wait; the shared connection attempt goes on.
    public Task<IIgniteClient> GetClientAsync(CancellationToken cancellationToken = default) =>
        GetOrStartConnecting().WaitAsync(cancellationToken);

    /// <inheritdoc />
    [Obsolete(BlockingGetOrCreateCacheClientObsolete)]
    public ICacheClient<TKey, TData> GetOrCreateCacheClient<TKey, TData>(
        string cacheName,
        Action<CacheClientConfiguration>? extendConfigurationAction = null
    ) => GetOrCreateCacheClientAsync<TKey, TData>(cacheName, extendConfigurationAction).GetAwaiter().GetResult();

    /// <inheritdoc />
    public async Task<ICacheClient<TKey, TData>> GetOrCreateCacheClientAsync<TKey, TData>(
        string cacheName,
        Action<CacheClientConfiguration>? extendConfigurationAction = null,
        CancellationToken cancellationToken = default
    )
    {
        // Connected first, outside the operation retries: a connection that failed after its own retries is not
        // retried again by each of them.
        var client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
        // The thin client creates a cache with one short synchronous request; the waits between retries are the
        // part that must not block a thread.
        return await RetryAsync(
                options.OperationRetryCount,
                () => CreateCacheClient<TKey, TData>(client, cacheName, extendConfigurationAction),
                RetryDelay,
                cancellationToken,
                LogRetry($"create the cache {cacheName}")
            )
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    [Obsolete(BlockingDestroyCacheObsolete)]
    public void DestroyCache(string cacheName) => DestroyCacheAsync(cacheName).GetAwaiter().GetResult();

    /// <inheritdoc />
    public async Task DestroyCacheAsync(string cacheName, CancellationToken cancellationToken = default)
    {
        var client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
        _ = await RetryAsync(
                options.OperationRetryCount,
                () => DestroyCache(client, cacheName),
                RetryDelay,
                cancellationToken,
                LogRetry($"destroy the cache {cacheName}")
            )
            .ConfigureAwait(false);
    }

    /// <summary>Closes the connection (when <paramref name="disposing" />).</summary>
    /// <param name="disposing">True when called by <see cref="Dispose()" />.</param>
    protected virtual void Dispose(bool disposing)
    {
        lock (syncRoot)
        {
            if (disposed)
            {
                return;
            }

            if (disposing)
            {
                igniteClient?.Dispose();
                igniteClient = null;
                connecting = null;
            }

            disposed = true;
        }

        if (disposing)
        {
            // Outside the lock: the cancellation may run the end of the connection attempt, which takes it.
            disposeCancellation.Cancel();
            disposeCancellation.Dispose();
        }
    }

    /// <returns>False when the cache did not exist (e.g., destroyed by an attempt whose answer was lost).</returns>
    private static bool DestroyCache(IIgniteClient client, string cacheName)
    {
        try
        {
            client.DestroyCache(cacheName);
            return true;
        }
        catch (IgniteClientException icex) when (icex.StatusCode == ClientStatusCode.CacheDoesNotExist)
        {
            return false;
        }
    }

    /// <summary>
    ///     Connects on first use (not during DI resolution); concurrent callers share one connection attempt, and a
    ///     failed attempt is retried by the next call after <see cref="FailurePause" />.
    /// </summary>
    private Task<IIgniteClient> GetOrStartConnecting()
    {
        lock (syncRoot)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (igniteClient != null)
            {
                return Task.FromResult(igniteClient);
            }

            // no attempt yet, or one that failed a while ago (it has set failedAt under this lock before it ended)
            if (connecting == null || (connecting.IsCompleted && Clock.GetElapsedTime(failedAt) >= FailurePause))
            {
                // One attempt runs the connection retries, however many callers wait for the result; no thread
                // waits between the retries.
                connecting = Task.Run(ConnectAsync);
            }

            return connecting;
        }
    }

    private async Task<IIgniteClient> ConnectAsync()
    {
        IIgniteClient client;
        try
        {
            client = await RetryAsync(
                    options.ConnectRetryCount,
                    () => Connect(igniteClientConfiguration),
                    RetryDelay,
                    disposeCancellation.Token,
                    LogRetry("connect to Ignite")
                )
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            // only Dispose cancels the retries
            throw new ObjectDisposedException(nameof(IgniteManager), ex);
        }
        catch
        {
            lock (syncRoot)
            {
                failedAt = Clock.GetTimestamp();
            }

            throw;
        }

        lock (syncRoot)
        {
            if (disposed)
            {
                client.Dispose();
                throw new ObjectDisposedException(nameof(IgniteManager));
            }

            igniteClient = client;
        }

        return client;
    }

    private static IgniteClientOptions CreateOptions(IConfiguration configuration)
    {
        IgniteClientOptions options = new();
        options.ApplyConfigurationKeys(configuration);
        return options;
    }

    private ICacheClient<TKey, TData> CreateCacheClient<TKey, TData>(
        IIgniteClient client,
        string cacheName,
        Action<CacheClientConfiguration>? extendConfigurationAction
    ) => CacheFactory.GetOrCreateCacheClient<TKey, TData>(client, cacheName, extendConfigurationAction, options.Cache);

    // Without it, a wrong address looks like a hang until the last retry has failed.
    private Action<Exception, int, TimeSpan>? LogRetry(string action) => logger == null
        ? null
        : (ex, retriesLeft, wait) => LogRetry(
            logger,
            action,
            wait.TotalSeconds,
            retriesLeft,
            ex.GetBaseException().Message
        );

    [LoggerMessage(
        LogLevel.Warning,
        "UseSsl (ASPNETCORE_IGNITE_USE_SSL) is off: the client connects without TLS and ignores its other Ssl options."
    )]
    private static partial void LogUnusedSslOptions(ILogger logger);

    [LoggerMessage(
        LogLevel.Warning,
        "Could not {Action}; trying again in {Seconds} s (retries left: {RetriesLeft}): {Reason}"
    )]
    private static partial void LogRetry(
        ILogger logger,
        string action,
        double seconds,
        int retriesLeft,
        string reason
    );

    /// <summary>
    ///     Runs <paramref name="action" />, and again after each transient failure (<see cref="IsTransient" />), at most
    ///     <paramref name="retryCount" /> more times, waiting <paramref name="delay" />(n) before the n-th retry. The last
    ///     failure, or one that is not transient, is thrown. <paramref name="onRetry" /> gets each other failure, with the
    ///     retries left and the wait before the next one. No thread is blocked while it waits; cancelling ends the waits.
    /// </summary>
    internal static async Task<T> RetryAsync<T>(
        int retryCount,
        Func<T> action,
        Func<int, TimeSpan> delay,
        CancellationToken cancellationToken,
        Action<Exception, int, TimeSpan>? onRetry = null
    )
    {
        for (var retry = 1; ; retry++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return action();
            }
            catch (Exception ex) when (retry <= retryCount && IsTransient(ex))
            {
                var wait = delay(retry);
                onRetry?.Invoke(ex, retryCount - retry + 1, wait);
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // Exponential backoff (2, 4, 8, 16 seconds), then every 30 seconds: a larger retry count does not mean waits of
    // minutes between attempts.
    internal static TimeSpan RetryDelay(int retryAttempt) =>
        retryAttempt >= 5 ? MaxRetryDelay : TimeSpan.FromSeconds(Math.Pow(2, retryAttempt));

    internal static bool IsTransient(Exception ex) => ex switch
    {
        // Transient: a failed connection (socket, IO or timeout) and a cluster that is not active yet. Any other
        // answer of the server (e.g., an invalid cache configuration) would be the same on a retry.
        IgniteClientException { StatusCode: ClientStatusCode.InvalidNodeState, } => true,
        // The answer of an inactive cluster has the general status: only its text tells it from other failures
        // (docs/adrs/0020; recheck on an Ignite upgrade).
        IgniteClientException { StatusCode: ClientStatusCode.Fail, } when ex.Message.Contains(
            "cluster is inactive",
            StringComparison.Ordinal
        ) => true,
        IgniteClientException { InnerException: { } inner, } => IsTransient(inner),
        IgniteClientException => false,
        AggregateException aex => aex.InnerExceptions.Count > 0 && aex.InnerExceptions.All(IsTransient),
        SocketException or IOException or TimeoutException => true,
        _ => false,
    };
}
