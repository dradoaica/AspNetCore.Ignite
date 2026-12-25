using AspNetCore.IgniteServer.Utils;
using Xunit;

namespace AspNetCore.Ignite.UnitTests;

/// <summary><see cref="SslStore" /> on the sample stores: two JKS stores and a PKCS12 one.</summary>
public sealed class SslStoreTests
{
    private const string Password = "123456";

    public static TheoryData<string> Stores => ["server.jks", "trust.jks", "thin-client-cert.pfx",];

    [Theory]
    [MemberData(nameof(Stores))]
    public void AStore_OpensWithItsPasswordOnly(string store)
    {
        Assert.True(SslStore.Opens(PathOf(store), Password));
        Assert.False(SslStore.Opens(PathOf(store), "654321"));
        Assert.False(SslStore.Opens(PathOf(store), null));
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public void AStoreThatIsNotWrittenCompletely_DoesNotOpen(string store)
    {
        var bytes = File.ReadAllBytes(PathOf(store));
        var partial = Path.GetTempFileName();
        try
        {
            foreach (var length in new[] { 0, 3, 10, bytes.Length / 2, bytes.Length - 1, })
            {
                File.WriteAllBytes(partial, bytes[..length]);
                Assert.False(SslStore.Opens(partial, Password), $"{length} bytes");
            }
        }
        finally
        {
            File.Delete(partial);
        }
    }

    [Fact]
    public void AMissingStore_DoesNotOpen() => Assert.False(SslStore.Opens(PathOf("missing.jks"), Password));

    private static string PathOf(string store) => Path.Combine(AppContext.BaseDirectory, "config", store);
}
