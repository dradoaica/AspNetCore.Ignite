using Apache.Ignite.Core.Client;
using AspNetCore.IgniteServer;
using Serilog.Core;
using System.Net;
using Xunit;

namespace AspNetCore.Ignite.UnitTests;

public sealed class IgniteUserPasswordManagerTests
{
    [Fact]
    public void BuildAlterUserPasswordSql_EscapesQuotes() => Assert.Equal(
        "ALTER USER \"ig\"\"nite\" WITH PASSWORD 'it''s; DROP';",
        IgniteUserPasswordManager.BuildAlterUserPasswordSql("ig\"nite", "it's; DROP")
    );

    [Theory]
    [InlineData(true, "ignite", "old")]
    [InlineData(false, "old", "ignite")]
    public void PasswordCandidates_MostLikelyFirst(bool newCluster, string first, string second)
    {
        IgniteUserPasswordManager manager = new(
            new IgniteServerSettings
            {
                IgniteUserPreviousPassword = "old",
            },
            Logger.None
        );

        Assert.Equal([first, second,], manager.GetCurrentPasswordCandidates("new", newCluster));
    }

    [Fact]
    public void PasswordCandidates_NeverTheConfiguredPassword()
    {
        IgniteUserPasswordManager manager = new(new IgniteServerSettings(), Logger.None);

        Assert.Empty(manager.GetCurrentPasswordCandidates("ignite", true));
    }

    [Fact]
    public void PasswordClient_ConnectsToTheLocalNodeOnly()
    {
        IgniteUserPasswordManager manager = new(
            new IgniteServerSettings
            {
                UseClientSsl = true,
                SslKeyStorePassword = "key-password",
                SslClientCertificatePath = "client.pfx",
                SslClientCertificatePassword = "client-password",
            },
            Logger.None
        );

        var cfg = manager.GetClientConfiguration("127.0.0.1:10800", "secret");

        // the other nodes would get the password too, over connections whose certificates are not validated
        Assert.False(cfg.EnableClusterDiscovery);
        Assert.False(cfg.EnableHeartbeats);
        Assert.Equal(["127.0.0.1:10800",], cfg.Endpoints);
        Assert.Equal(IgniteUserPasswordManager.DefaultUserName, cfg.UserName);
        Assert.Equal("secret", cfg.Password);
        var ssl = Assert.IsType<SslStreamFactory>(cfg.SslStreamFactory);
        Assert.Equal(("client.pfx", "client-password"), (ssl.CertificatePath, ssl.CertificatePassword));
    }

    [Theory]
    // all interfaces (no host, or a wildcard address): over loopback
    [InlineData(null, null, "127.0.0.1:10800")]
    [InlineData("", "10.0.0.5", "127.0.0.1:10800")]
    [InlineData("0.0.0.0", null, "127.0.0.1:10800")]
    [InlineData("::", null, "127.0.0.1:10800")]
    // the connector's host, else the node's Localhost (Ignite falls back to it only when the host is null)
    [InlineData("10.0.0.7", "10.0.0.5", "10.0.0.7:10800")]
    [InlineData(null, " 10.0.0.5 ", "10.0.0.5:10800")]
    [InlineData("fd00::7", null, "fd00::7:10800")]
    // a host name: the address of this machine it resolves to, not the remote one DNS lists first
    [InlineData(null, "ignite-0.ignite", "10.0.0.5:10800")]
    public void ThinClientEndpoint_IsWhereTheConnectorListens(
        string? connectorHost,
        string? localhost,
        string expected
    ) =>
        Assert.Equal(expected, GetThinClientEndpoint(connectorHost, localhost));

    [Fact]
    public void ThinClientEndpoint_IsRefused_ForAHostNameOfAnotherMachine()
    {
        // the client does not validate the certificate: the password would go to whoever DNS points to
        var refused = Assert.Throws<InvalidOperationException>(() => GetThinClientEndpoint("elsewhere.example", null));

        Assert.Contains("elsewhere.example", refused.Message);
    }

    private static string GetThinClientEndpoint(string? connectorHost, string? localhost) =>
        IgniteUserPasswordManager.GetThinClientEndpoint(
            connectorHost,
            localhost,
            10800,
            name => name switch
            {
                "ignite-0.ignite" => [IPAddress.Parse("10.9.9.9"), IPAddress.Parse("10.0.0.5"),],
                "elsewhere.example" => [IPAddress.Parse("10.9.9.9"),],
                _ => throw new InvalidOperationException(name),
            },
            address => address.Equals(IPAddress.Parse("10.0.0.5"))
        );

    [Fact]
    public void OtherUsers_AreTheUsersButIgnite_FromTheirMetastorageKeys() => Assert.Equal(
        ["admin", "intruder",],
        IgniteUserPasswordManager.GetOtherUsers(["user.intruder", "user.ignite", "metastoreBltKey", "user.admin",])
    );

    [Fact]
    public void DdlCacheName_IsStablePerNode()
    {
        var name = IgniteUserPasswordManager.GetDdlCacheName("ignite-0");

        // nodes that apply the password at the same time do not share (and destroy) one cache
        Assert.Equal(name, IgniteUserPasswordManager.GetDdlCacheName("ignite-0"));
        Assert.NotEqual(name, IgniteUserPasswordManager.GetDdlCacheName("ignite-1"));
        Assert.Matches("^alterUserSqlDdlCommand-[0-9a-f]{16}$", name);
    }
}
