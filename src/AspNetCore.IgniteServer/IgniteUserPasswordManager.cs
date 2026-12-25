using Apache.Ignite.Core;
using Apache.Ignite.Core.Cache.Query;
using Apache.Ignite.Core.Client;
using Apache.Ignite.Core.Client.Cache;
using Apache.Ignite.Core.Common;
using AspNetCore.Ignite;
using AspNetCore.Ignite.Options;
using Serilog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;

namespace AspNetCore.IgniteServer;

/// <summary>Makes the configured password the password of the default <c>ignite</c> user of a node.</summary>
internal sealed class IgniteUserPasswordManager(IgniteServerSettings settings, ILogger logger)
{
    internal const string DefaultUserName = "ignite";
    internal const string DefaultPassword = "ignite";
    private const int DefaultThinClientPort = 10800;

    // The node attribute with the port the thin client connector bound (Ignite's ClientListenerProcessor).
    private const string ClientListenerPortAttribute = "clientListenerPort";
    private const string DdlCacheName = "alterUserSqlDdlCommand";

    // Ignite keeps each user in its metastorage under this prefix, followed by the user name.
    private const string UserKeyPrefix = "user.";

    internal const string ListUsersSql = "SELECT NAME FROM SYS.METASTORAGE WHERE NAME LIKE 'user.%'";

    // The cache is temporary: it needs no backups and must not join the cache group of the user's string caches.
    private static readonly IgniteCacheOptions DdlCacheOptions = new()
    {
        Backups = 0,
        GroupByValueType = false,
    };

    private readonly ILogger logger = logger.ForContext<IgniteUserPasswordManager>();

    /// <summary>
    ///     Nothing to do when <paramref name="password" /> is already accepted; otherwise it replaces the previous
    ///     password (rotation) or the default one (first start). Nodes that start together apply it at the same time: a
    ///     password another node applied first counts as applied.
    /// </summary>
    /// <exception cref="InvalidOperationException">None of these passwords is accepted.</exception>
    public void Apply(IIgnite node, string password, bool newCluster = false)
    {
        var endpoint = GetThinClientEndpoint(node);
        // The node logs every failed login as an error, so the most likely password is tried first: the default one
        // on a new cluster, the configured one otherwise.
        if (!newCluster && CanAuthenticate(endpoint, password))
        {
            return;
        }

        var ddlCacheName = GetDdlCacheName(node.GetCluster().GetLocalNode().ConsistentId);
        foreach (var currentPassword in GetCurrentPasswordCandidates(password, newCluster))
        {
            if (!CanAuthenticate(endpoint, currentPassword))
            {
                continue;
            }

            // False: another node changed the password after this one was accepted.
            if (!TryChangePassword(endpoint, currentPassword, password, ddlCacheName))
            {
                break;
            }

            logger.Information(
                "The password of the '{UserName:l}' user was changed (from the {PasswordKind:l} password).",
                DefaultUserName,
                currentPassword == DefaultPassword ? "default" : "previous"
            );
            return;
        }

        // Another node may have applied the password in the meantime.
        if (CanAuthenticate(endpoint, password))
        {
            return;
        }

        throw new InvalidOperationException(
            "IGNITE_USER_PASSWORD was not applied: neither it, IGNITE_USER_PREVIOUS_PASSWORD nor the default " +
            $"password is accepted for the '{DefaultUserName}' user."
        );
    }

    /// <summary>The passwords that may be the current one, most likely first.</summary>
    internal IEnumerable<string> GetCurrentPasswordCandidates(string password, bool newCluster)
    {
        string?[] candidates = newCluster ? [DefaultPassword, settings.IgniteUserPreviousPassword,]
            : [settings.IgniteUserPreviousPassword, DefaultPassword,];
        return candidates.Where(candidate => !string.IsNullOrWhiteSpace(candidate) && candidate != password)
            .Select(candidate => candidate!)
            .Distinct();
    }

    /// <summary>The temporary cache of this node (other nodes may change the password at the same time).</summary>
    internal static string GetDdlCacheName(object consistentId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(consistentId.ToString() ?? string.Empty));
        return $"{DdlCacheName}-{Convert.ToHexStringLower(hash.AsSpan(0, 8))}";
    }

    internal static string BuildAlterUserPasswordSql(string userName, string password)
    {
        var quotedName = userName.Replace("\"", "\"\"", StringComparison.Ordinal);
        var quotedPassword = password.Replace("'", "''", StringComparison.Ordinal);
        return $"ALTER USER \"{quotedName}\" WITH PASSWORD '{quotedPassword}';";
    }

    /// <summary>
    ///     The endpoint of this node's own thin client connector: the address it listens on, and the port it bound (the
    ///     first free one of its port range, which the node publishes for thin clients as an attribute).
    /// </summary>
    private static string GetThinClientEndpoint(IIgnite node)
    {
        var configuration = node.GetConfiguration();
        var connector = configuration.ClientConnectorConfiguration;
        var port = node.GetCluster().GetLocalNode().TryGetAttribute<int>(ClientListenerPortAttribute, out var bound)
            ? bound : connector?.Port ?? DefaultThinClientPort;
        return GetThinClientEndpoint(
            connector?.Host,
            configuration.Localhost,
            port,
            Dns.GetHostAddresses,
            IsAddressOfThisMachine
        );
    }

    /// <summary>
    ///     As Ignite binds the connector: to its host, else (when that is null) to the node's Localhost, as a -ConfigFile may
    ///     set them. Without either, or with a wildcard address, it listens on all interfaces, loopback included.
    ///     <para>
    ///         A host name is resolved here, once, and only an address of this machine is used: the client skips the
    ///         certificate validation, so a name that DNS resolved elsewhere would hand the password to another host. The
    ///         endpoint is that address, so the client does not resolve the name again.
    ///     </para>
    /// </summary>
    /// <exception cref="InvalidOperationException">The host name resolves to no address of this machine.</exception>
    internal static string GetThinClientEndpoint(
        string? connectorHost,
        string? localhost,
        int port,
        Func<string, IPAddress[]> resolve,
        Func<IPAddress, bool> isAddressOfThisMachine
    )
    {
        var host = (connectorHost ?? localhost)?.Trim();
        IPAddress address;
        if (string.IsNullOrEmpty(host))
        {
            address = IPAddress.Loopback;
        }
        else if (IPAddress.TryParse(host, out var parsed))
        {
            // Ignite binds only to an address of this machine, so a literal one needs no check.
            address = parsed.Equals(IPAddress.Any) || parsed.Equals(IPAddress.IPv6Any) ? IPAddress.Loopback : parsed;
        }
        else
        {
            address = resolve(host).FirstOrDefault(isAddressOfThisMachine) ??
                      throw new InvalidOperationException(
                          $"The thin client connector's host '{host}' resolves to no address of this machine, so the " +
                          "password is not sent to it."
                      );
        }

        // Ignite.NET splits an endpoint at its last colon, so an IPv6 address needs no brackets.
        return $"{address}:{port}";
    }

    private static bool IsAddressOfThisMachine(IPAddress address) =>
        IPAddress.IsLoopback(address) ||
        NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(networkInterface => networkInterface.GetIPProperties().UnicastAddresses)
            .Any(unicast => unicast.Address.Equals(address));

    private bool CanAuthenticate(string endpoint, string password)
    {
        try
        {
            using var igniteClient = Connect(endpoint, password);
            return true;
        }
        catch (IgniteClientException icex) when (icex.StatusCode == ClientStatusCode.AuthenticationFailed)
        {
            return false;
        }
    }

    /// <summary>
    ///     The users other than <c>ignite</c>, from the metastorage keys of the users (<c>user.&lt;name&gt;</c>), in
    ///     ordinal order.
    /// </summary>
    internal static List<string> GetOtherUsers(IEnumerable<string> userKeys) =>
    [
        .. userKeys.Where(key => key.StartsWith(UserKeyPrefix, StringComparison.Ordinal))
            .Select(key => key[UserKeyPrefix.Length..])
            .Where(name => name != DefaultUserName)
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>False when <paramref name="currentPassword" /> is no longer accepted (another node changed it).</summary>
    private bool TryChangePassword(string endpoint, string currentPassword, string password, string ddlCacheName)
    {
        IIgniteClient igniteClient;
        try
        {
            igniteClient = Connect(endpoint, currentPassword);
        }
        catch (IgniteClientException icex) when (icex.StatusCode == ClientStatusCode.AuthenticationFailed)
        {
            return false;
        }

        // Once connected, the session stays authenticated even if another node changes the password.
        using (igniteClient)
        {
            var ddlCache = CacheFactory.GetOrCreateCacheClient<string, string>(
                igniteClient,
                ddlCacheName,
                null,
                DdlCacheOptions
            );
            try
            {
                ddlCache.Query(new SqlFieldsQuery(BuildAlterUserPasswordSql(DefaultUserName, password))).GetAll();
                if (currentPassword == DefaultPassword)
                {
                    ReportUsersCreatedWithTheDefaultPassword(ddlCache);
                }
            }
            finally
            {
                DestroyDdlCache(igniteClient, ddlCacheName);
            }
        }

        return true;
    }

    /// <summary>
    ///     Until now, the well-known default password was accepted, also by anyone who reached the thin client port (on
    ///     a new cluster, between its activation and this change): a user other than <c>ignite</c> may have been
    ///     created then, and the password change does not remove it (docs/adrs/0010). Logged, not fatal: the server
    ///     cannot tell an operator's user from an intruder's, and the user would stay across restarts.
    /// </summary>
    private void ReportUsersCreatedWithTheDefaultPassword(ICacheClient<string, string> ddlCache)
    {
        try
        {
            var userKeys = ddlCache.Query(new SqlFieldsQuery(ListUsersSql))
                .GetAll()
                .Select(row => row[0] as string ?? string.Empty);
            var users = GetOtherUsers(userKeys);
            if (users.Count > 0)
            {
                logger.Error(
                    "The cluster has users other than '{UserName:l}' ({Users:l}), created while it accepted the " +
                    "default password: drop those you did not create (DROP USER).",
                    DefaultUserName,
                    string.Join(", ", users)
                );
            }
        }
        catch (IgniteClientException ex)
        {
            logger.Warning(ex, "The users of the cluster were not listed after its default password was changed.");
        }
    }

    /// <summary>Not fatal: the next password change of this node reuses a cache left behind, then destroys it.</summary>
    private void DestroyDdlCache(IIgniteClient igniteClient, string ddlCacheName)
    {
        try
        {
            igniteClient.DestroyCache(ddlCacheName);
        }
        catch (Exception ex) when (ex is IgniteClientException or IgniteException)
        {
            logger.Warning(ex, "The temporary cache {CacheName} was not destroyed.", ddlCacheName);
        }
    }

    private IIgniteClient Connect(string endpoint, string password) =>
        IgniteClientFactory.ConnectAsClient(GetClientConfiguration(endpoint, password));

    /// <summary>
    ///     A connection to this very node only: without cluster discovery, the client would also connect (and send the
    ///     password) to every other server node, whose certificates it does not validate either.
    /// </summary>
    internal IgniteClientConfiguration GetClientConfiguration(string endpoint, string password) =>
        IgniteClientFactory.GetIgniteClientConfiguration(
            new IgniteClientOptions
            {
                Endpoints = [endpoint,],
                UserName = DefaultUserName,
                Password = password,
                UseSsl = settings.UseClientSsl,
                SslCertificatePath = settings.SslClientCertificatePath,
                SslCertificatePassword = settings.SslClientCertificatePassword,
                // The connection goes to this node's own connector (usually over loopback), for whose address its
                // certificate is not issued.
                SslSkipServerCertificateValidation = true,
                EnableClusterDiscovery = false,
            }
        );
}
