using AspNetCore.IgniteServer.Utils;
using System.Net;
using Xunit;

namespace AspNetCore.Ignite.UnitTests;

public sealed class DnsUtilsTests
{
    [Fact]
    public void LocalIpAddress_IsTheSameWhateverTheResolverOrder()
    {
        IPAddress[] addresses =
        [
            IPAddress.Parse("172.17.0.2"), IPAddress.Parse("10.0.0.9"), IPAddress.Parse("10.0.0.10"),
        ];

        var first = DnsUtils.GetLocalIpAddress(addresses);
        var reversed = DnsUtils.GetLocalIpAddress(addresses.AsEnumerable().Reverse());

        Assert.Equal(first, reversed);
        // ordinal text order, not numeric order
        Assert.Equal("10.0.0.10", first);
    }

    [Fact]
    public void LocalIpAddress_IsAnIPv4Address() => Assert.Equal(
        "192.168.1.5",
        DnsUtils.GetLocalIpAddress(
            [IPAddress.Parse("::1"), IPAddress.Parse("fd00::5"), IPAddress.Parse("192.168.1.5"),]
        )
    );

    [Fact]
    public void WithoutAnIPv4Address_TheLookupFails() => Assert.Throws<InvalidOperationException>(() =>
        DnsUtils.GetLocalIpAddress([IPAddress.Parse("fd00::5"),])
    );
}
