using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;

namespace AspNetCore.Ignite.Options;

/// <summary>Options of the thin client connection made by <see cref="IgniteManager" />.</summary>
public sealed class IgniteClientOptions
{
    /// <summary>Thin client endpoints (host or host:port); <see cref="IgniteClientFactory.DefaultEndpoint" /> when empty.</summary>
    public List<string> Endpoints { get; set; } = [];

    /// <summary>The user name (authentication).</summary>
    public string? UserName { get; set; }

    /// <summary>The password (authentication).</summary>
    public string? Password { get; set; }

    /// <summary>Connects with SSL (the OS chooses the protocol, TLS 1.3 included).</summary>
    public bool UseSsl { get; set; }

    /// <summary>The client certificate (PKCS12), when the server requires one.</summary>
    public string? SslCertificatePath { get; set; }

    /// <summary>The password of the client certificate.</summary>
    public string? SslCertificatePassword { get; set; }

    /// <summary>Skips the server certificate validation: insecure, for testing only.</summary>
    public bool SslSkipServerCertificateValidation { get; set; }

    /// <summary>Checks the revocation of the server certificate.</summary>
    public bool SslCheckCertificateRevocation { get; set; } = true;

    /// <summary>
    ///     Discovers the other server nodes of the cluster and connects to them too (partition awareness); turn it off
    ///     when their addresses are not reachable from the client (e.g., through a load balancer or port forwarding).
    /// </summary>
    public bool EnableClusterDiscovery { get; set; } = true;

    /// <summary>Retries of failed read operations by the thin client itself; none with 0.</summary>
    public int RetryLimit { get; set; } = 5;

    /// <summary>The socket timeout of the thin client.</summary>
    public TimeSpan SocketTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     Connection retries when the first operation connects, after waits of 2, 4, 8 and 16 seconds, then of 30
    ///     seconds each (with the default 6, about 90 seconds in all).
    /// </summary>
    public int ConnectRetryCount { get; set; } = 6;

    /// <summary>
    ///     Retries (exponential backoff) of transient failures of <see cref="IgniteManager" /> operations once connected;
    ///     a connection that failed after <see cref="ConnectRetryCount" /> attempts is not retried by them.
    /// </summary>
    public int OperationRetryCount { get; set; } = 3;

    /// <summary>Defaults of the caches created by <see cref="IgniteManager.GetOrCreateCacheClientAsync{TKey,TData}" />.</summary>
    public IgniteCacheOptions Cache { get; set; } = new();

    /// <summary>
    ///     Applies the flat <c>ASPNETCORE_IGNITE_*</c> keys (environment variables); <c>ASPNETCORE_IGNITE_ENDPOINT</c>
    ///     may list several comma-separated endpoints.
    /// </summary>
    public void ApplyConfigurationKeys(IConfiguration configuration)
    {
        if (configuration["ASPNETCORE_IGNITE_ENDPOINT"] is { } endpoints && !string.IsNullOrWhiteSpace(endpoints))
        {
            Endpoints = SplitEndpoints(endpoints);
        }

        UserName = configuration["ASPNETCORE_IGNITE_USER_NAME"] ?? UserName;
        Password = configuration["ASPNETCORE_IGNITE_PASSWORD"] ?? Password;
        UseSsl = GetBool(configuration, "ASPNETCORE_IGNITE_USE_SSL") ?? UseSsl;
        SslCertificatePath = configuration["ASPNETCORE_IGNITE_SSL_CERTIFICATE_PATH"] ?? SslCertificatePath;
        SslCertificatePassword = configuration["ASPNETCORE_IGNITE_SSL_CERTIFICATE_PASSWORD"] ?? SslCertificatePassword;
        SslSkipServerCertificateValidation =
            GetBool(configuration, "ASPNETCORE_IGNITE_SSL_SKIP_SERVER_CERTIFICATE_VALIDATION") ??
            SslSkipServerCertificateValidation;
        SslCheckCertificateRevocation = GetBool(configuration, "ASPNETCORE_IGNITE_SSL_CHECK_CERTIFICATE_REVOCATION") ??
                                        SslCheckCertificateRevocation;
        EnableClusterDiscovery = GetBool(configuration, "ASPNETCORE_IGNITE_ENABLE_CLUSTER_DISCOVERY") ??
                                 EnableClusterDiscovery;
    }

    internal static List<string> SplitEndpoints(string endpoints) =>
        [.. endpoints.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),];

    // Unset or empty keeps the current value. Anything but true or false fails, as on the server: a value that is
    // ignored (e.g., USE_SSL=1) would leave the setting off without a word.
    private static bool? GetBool(IConfiguration configuration, string key) => configuration[key] switch
    {
        null or "" => null,
        var value when bool.TryParse(value, out var parsed) => parsed,
        var value => throw new InvalidOperationException($"{key} must be true or false, not '{value}'."),
    };
}
