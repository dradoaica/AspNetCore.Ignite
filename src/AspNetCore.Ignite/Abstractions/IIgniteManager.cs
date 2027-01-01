using Apache.Ignite.Core.Client;
using Apache.Ignite.Core.Client.Cache;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace AspNetCore.Ignite.Abstractions;

/// <summary>The thin client connection to an Ignite cluster, and its caches (registered by <c>AddIgnite</c>).</summary>
public interface IIgniteManager
{
    /// <summary>
    ///     The thin client, for SQL, compute, transactions, cluster state, etc., connecting if needed; all callers share
    ///     one connection attempt, so waiting for it (e.g., with a timeout) does not tie up a thread per caller. All
    ///     callers and caches also share the client, which this manager owns: do not dispose it.
    /// </summary>
    Task<IIgniteClient> GetClientAsync(CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets the cache, creating it (partitioned, with the defaults of <c>IgniteClientOptions.Cache</c>) when it does
    ///     not exist; transient failures are retried. Blocks the calling thread while it connects or waits between
    ///     retries: use <see cref="GetOrCreateCacheClientAsync{TKey,TData}" /> instead.
    /// </summary>
    /// <param name="cacheName">The cache name.</param>
    /// <param name="extendConfigurationAction">Adjusts the configuration of a cache that is created.</param>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TData">The value type.</typeparam>
    [Obsolete(IgniteManager.BlockingGetOrCreateCacheClientObsolete)]
    ICacheClient<TKey, TData> GetOrCreateCacheClient<TKey, TData>(
        string cacheName,
        Action<CacheClientConfiguration>? extendConfigurationAction = null
    );

    /// <summary>
    ///     Gets the cache, creating it (partitioned, with the defaults of <c>IgniteClientOptions.Cache</c>) when it does
    ///     not exist; transient failures are retried. Blocks no thread while it connects or waits between retries.
    /// </summary>
    /// <param name="cacheName">The cache name.</param>
    /// <param name="extendConfigurationAction">Adjusts the configuration of a cache that is created.</param>
    /// <param name="cancellationToken">Stops waiting (the shared connection attempt goes on).</param>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TData">The value type.</typeparam>
    Task<ICacheClient<TKey, TData>> GetOrCreateCacheClientAsync<TKey, TData>(
        string cacheName,
        Action<CacheClientConfiguration>? extendConfigurationAction = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    ///     Destroys the cache; nothing happens when it does not exist, and transient failures are retried. Blocks the
    ///     calling thread while it connects or waits between retries: use <see cref="DestroyCacheAsync" /> instead.
    /// </summary>
    /// <param name="cacheName">The cache name.</param>
    [Obsolete(IgniteManager.BlockingDestroyCacheObsolete)]
    void DestroyCache(string cacheName);

    /// <summary>
    ///     Destroys the cache; nothing happens when it does not exist, and transient failures are retried. Blocks no
    ///     thread while it connects or waits between retries.
    /// </summary>
    /// <param name="cacheName">The cache name.</param>
    /// <param name="cancellationToken">Stops waiting (the shared connection attempt goes on).</param>
    Task DestroyCacheAsync(string cacheName, CancellationToken cancellationToken = default);
}
