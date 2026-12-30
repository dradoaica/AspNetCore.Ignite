using Apache.Ignite.Core;
using Apache.Ignite.Core.Cache;
using Apache.Ignite.Core.Cache.Configuration;
using Apache.Ignite.Core.Client;
using Apache.Ignite.Core.Client.Cache;
using Apache.Ignite.Core.Log;
using AspNetCore.Ignite.Options;
using AspNetCore.Ignite.Utils;
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AspNetCore.Ignite;

/// <summary>
///     Creates caches (partitioned, with the defaults of this library) through thin clients, thick clients and server
///     nodes. Its client configuration and connection methods moved to <see cref="IgniteClientFactory" />: the ones here
///     are obsolete and forward to it.
/// </summary>
public static class CacheFactory
{
    /// <summary>The endpoint used when none is configured.</summary>
    [Obsolete("Use IgniteClientFactory.DefaultEndpoint.")]
    public const string DefaultEndpoint = IgniteClientFactory.DefaultEndpoint;

    /// <summary>
    ///     A persistent group is the directory <c>cacheGroup-NAME</c>, <c>_tmp_snp_restore_cacheGroup-NAME</c> while a
    ///     snapshot is restored. Such a name has at most 255 bytes: Ignite halts the node when it cannot create it.
    /// </summary>
    private const int MaxGroupNameBytes = 227;

    /// <summary>A thin client configuration for one endpoint.</summary>
    /// <param name="endpoint">The endpoint (host or host:port); the default endpoint when empty.</param>
    /// <param name="userName">The user name (authentication).</param>
    /// <param name="password">The password (authentication).</param>
    /// <param name="useSsl">Connects with SSL.</param>
    /// <param name="certificatePath">The client certificate (PKCS12), when the server requires one.</param>
    /// <param name="certificatePassword">The password of the client certificate.</param>
    /// <param name="skipServerCertificateValidation">Skips the server certificate validation: insecure, for testing only.</param>
    /// <param name="checkCertificateRevocation">Checks the revocation of the server certificate.</param>
    /// <param name="logger">The Ignite logger of the client (none when null).</param>
    [Obsolete("Use IgniteClientFactory.GetIgniteClientConfiguration.")]
    public static IgniteClientConfiguration GetIgniteClientConfiguration(
        string? endpoint = IgniteClientFactory.DefaultEndpoint,
        string? userName = null,
        string? password = null,
        bool useSsl = false,
        string? certificatePath = null,
        string? certificatePassword = null,
        bool skipServerCertificateValidation = false,
        bool checkCertificateRevocation = true,
        ILogger? logger = null
    ) => IgniteClientFactory.GetIgniteClientConfiguration(
        endpoint,
        userName,
        password,
        useSsl,
        certificatePath,
        certificatePassword,
        skipServerCertificateValidation,
        checkCertificateRevocation,
        logger
    );

    /// <summary>A thin client configuration from <paramref name="options" />.</summary>
    /// <param name="options">The options.</param>
    /// <param name="logger">The Ignite logger of the client (none when null).</param>
    [Obsolete("Use IgniteClientFactory.GetIgniteClientConfiguration.")]
    public static IgniteClientConfiguration GetIgniteClientConfiguration(
        IgniteClientOptions options,
        ILogger? logger = null
    ) => IgniteClientFactory.GetIgniteClientConfiguration(options, logger);

    /// <summary>Starts a thick client node (in this process) with <paramref name="igniteConfiguration" />.</summary>
    /// <param name="igniteConfiguration">The node configuration; its <c>ClientMode</c> is set to true.</param>
    [Obsolete("Use IgniteClientFactory.ConnectAsClient.")]
    public static IIgnite ConnectAsClient(IgniteConfiguration igniteConfiguration) =>
        IgniteClientFactory.ConnectAsClient(igniteConfiguration);

    /// <summary>Connects a thin client.</summary>
    /// <param name="igniteClientConfiguration">The thin client configuration.</param>
    [Obsolete("Use IgniteClientFactory.ConnectAsClient.")]
    public static IIgniteClient ConnectAsClient(IgniteClientConfiguration igniteClientConfiguration) =>
        IgniteClientFactory.ConnectAsClient(igniteClientConfiguration);

    /// <summary>Gets or creates a partitioned cache through a thick client or server node.</summary>
    /// <param name="ignite">The node.</param>
    /// <param name="cacheName">The cache name.</param>
    /// <param name="extendConfigurationAction">Adjusts the configuration of a cache that is created.</param>
    /// <param name="cacheOptions">The cache defaults (<see cref="IgniteCacheOptions" /> when null).</param>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TData">The value type.</typeparam>
    /// <exception cref="ArgumentException">The name of the cache, or of its group, does not work.</exception>
    public static ICache<TKey, TData> GetOrCreateCache<TKey, TData>(
        IIgnite ignite,
        string cacheName,
        Action<CacheConfiguration>? extendConfigurationAction = null,
        IgniteCacheOptions? cacheOptions = null
    )
    {
        cacheOptions ??= new IgniteCacheOptions();
        CacheConfiguration cacheCfg = new()
        {
            Name = cacheName,
            CacheMode = CacheMode.Partitioned,
            GroupName = GetGroupName<TData>(cacheOptions),
            QueryEntities =
            [
                new QueryEntity
                {
                    KeyType = typeof(TKey),
                    ValueType = typeof(TData),
                },
            ],
            Backups = cacheOptions.Backups,
            // a write returns before the backups have it (PrimarySync): reads there could miss it
            ReadFromBackup = false,
            PlatformCacheConfiguration = GetPlatformCacheConfiguration<TKey, TData>(cacheOptions),
        };
        extendConfigurationAction?.Invoke(cacheCfg);
        RefuseUnusableNames(cacheCfg.Name, cacheCfg.GroupName);

        return ignite.GetOrCreateCache<TKey, TData>(cacheCfg);
    }

    /// <summary>Gets or creates a partitioned cache through a thin client.</summary>
    /// <param name="ignite">The thin client.</param>
    /// <param name="cacheName">The cache name.</param>
    /// <param name="extendConfigurationAction">Adjusts the configuration of a cache that is created.</param>
    /// <param name="cacheOptions">The cache defaults (<see cref="IgniteCacheOptions" /> when null).</param>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TData">The value type.</typeparam>
    /// <exception cref="NotSupportedException">
    ///     <see cref="IgniteCacheOptions.EnablePlatformCache" /> is set: a thin client
    ///     cannot configure a platform cache.
    /// </exception>
    /// <exception cref="ArgumentException">The name of the cache, or of its group, does not work.</exception>
    public static ICacheClient<TKey, TData> GetOrCreateCacheClient<TKey, TData>(
        IIgniteClient ignite,
        string cacheName,
        Action<CacheClientConfiguration>? extendConfigurationAction = null,
        IgniteCacheOptions? cacheOptions = null
    )
    {
        cacheOptions ??= new IgniteCacheOptions();
        if (cacheOptions.EnablePlatformCache)
        {
            // The thin client protocol has no platform cache configuration, so it would be dropped silently.
            throw new NotSupportedException(
                "EnablePlatformCache applies only to caches created through a thick client or a server node " +
                "(CacheFactory.GetOrCreateCache); a thin client cannot configure a platform cache."
            );
        }

        CacheClientConfiguration cacheCfg = new()
        {
            Name = cacheName,
            CacheMode = CacheMode.Partitioned,
            GroupName = GetGroupName<TData>(cacheOptions),
            QueryEntities =
            [
                new QueryEntity
                {
                    KeyType = typeof(TKey),
                    ValueType = typeof(TData),
                },
            ],
            Backups = cacheOptions.Backups,
            // a write returns before the backups have it (PrimarySync): reads there could miss it
            ReadFromBackup = false,
        };
        extendConfigurationAction?.Invoke(cacheCfg);
        RefuseUnusableNames(cacheCfg.Name, cacheCfg.GroupName);

        return ignite.GetOrCreateCache<TKey, TData>(cacheCfg);
    }

    /// <summary>
    ///     Refuses names that do not work. Ignite keeps a persistent cache in the directory <c>cacheGroup-GROUP</c> or,
    ///     without a group, <c>cache-NAME</c>, and every server halts when it cannot make it: a file name has at most
    ///     255 bytes. Ignite.NET adds NUL characters to a text with a surrogate pair (e.g., an emoji): servers halt on
    ///     them in the name of a directory too, and thin clients do not find a cache with such a name.
    /// </summary>
    private static void RefuseUnusableNames(string cacheName, string? groupName)
    {
        var directory = groupName is null ? $"cache-{cacheName}" : $"cacheGroup-{groupName}";
        if (Encoding.UTF8.GetByteCount(directory) > 255 || $"{cacheName}{groupName}".Any(char.IsSurrogate))
        {
            throw new ArgumentException(
                $"The cache '{cacheName}' is not created. Persistent servers would halt on a directory name over 255 " +
                $"bytes ('{directory}'), and neither the cache nor its group can have an emoji in its name."
            );
        }
    }

    internal static string? GetGroupName<TData>(IgniteCacheOptions cacheOptions) =>
        cacheOptions.GroupByValueType ? GetGroupName(typeof(TData)) : null;

    /// <summary>
    ///     The name of <paramref name="valueType" />, or its short name and a hash of the full one when that is longer
    ///     than <see cref="MaxGroupNameBytes" />, as the names of nested generic types soon are.
    /// </summary>
    internal static string GetGroupName(Type valueType)
    {
        var name = valueType.FullNameWithoutAssemblyInfo();
        var bytes = Encoding.UTF8.GetBytes(name);
        if (bytes.Length <= MaxGroupNameBytes)
        {
            return name;
        }

        var shortName = valueType.Name;
        return $"{shortName[..Math.Min(shortName.Length, 50)]}-{Convert.ToHexStringLower(SHA256.HashData(bytes))}";
    }

    internal static PlatformCacheConfiguration? GetPlatformCacheConfiguration<TKey, TData>(
        IgniteCacheOptions cacheOptions
    ) => cacheOptions.EnablePlatformCache ? new PlatformCacheConfiguration
    {
        KeyTypeName = typeof(TKey).FullNameWithoutAssemblyInfo(),
        ValueTypeName = typeof(TData).FullNameWithoutAssemblyInfo(),
    } : null;
}
