using AspNetCore.IgniteServer.Utils;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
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

    /// <summary>.NET refuses more than 200 certificates by default, Java does not (e.g., a trust store of public CAs).</summary>
    [Fact]
    public void ATrustStoreWithManyCertificates_Opens()
    {
        using var key = RSA.Create(2048);
        CertificateRequest request = new("CN=ca", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1));
        X509Certificate2Collection certificates = [.. Enumerable.Repeat(certificate, 201),];
        var store = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(store, certificates.Export(X509ContentType.Pkcs12, Password)!);

            Assert.True(SslStore.Opens(store, Password));
            Assert.False(SslStore.Opens(store, "654321"));
        }
        finally
        {
            File.Delete(store);
        }
    }

    [Fact]
    public void AMissingStore_DoesNotOpen() => Assert.False(SslStore.Opens(PathOf("missing.jks"), Password));

    private static string PathOf(string store) => Path.Combine(AppContext.BaseDirectory, "stores", store);
}
