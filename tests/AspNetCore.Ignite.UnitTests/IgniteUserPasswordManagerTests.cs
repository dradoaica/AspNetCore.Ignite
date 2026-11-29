using Apache.Ignite.Core.Client;
using AspNetCore.IgniteServer;
using Serilog.Core;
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
                SslClientCertificatePath = "client.pfx",
            },
            Logger.None
        );

        var cfg = manager.GetClientConfiguration("127.0.0.1:10800", "secret");

        // the other nodes would get the password too, over connections whose certificates are not validated
        Assert.False(cfg.EnableClusterDiscovery);
        Assert.Equal(["127.0.0.1:10800",], cfg.Endpoints);
        Assert.Equal(IgniteUserPasswordManager.DefaultUserName, cfg.UserName);
        Assert.Equal("secret", cfg.Password);
        Assert.Equal("client.pfx", Assert.IsType<SslStreamFactory>(cfg.SslStreamFactory).CertificatePath);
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
    [InlineData(null, "ignite-0.ignite", "ignite-0.ignite:10800")]
    [InlineData("fd00::7", null, "fd00::7:10800")]
    public void ThinClientEndpoint_IsWhereTheConnectorListens(
        string? connectorHost,
        string? localhost,
        string expected
    ) =>
        Assert.Equal(expected, IgniteUserPasswordManager.GetThinClientEndpoint(connectorHost, localhost, 10800));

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
