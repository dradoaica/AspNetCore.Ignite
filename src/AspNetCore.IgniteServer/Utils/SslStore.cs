using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace AspNetCore.IgniteServer.Utils;

internal static class SslStore
{
    private const uint JksMagic = 0xFEEDFEED;

    /// <summary>
    ///     Whether the key or trust store (JKS or PKCS12, whatever its configured type, as Java reads them) is complete
    ///     and opens with <paramref name="password" />. Its certificates are not checked.
    /// </summary>
    internal static bool Opens(string path, string? password)
    {
        try
        {
            var store = File.ReadAllBytes(path);
            if (store.Length > SHA1.HashSizeInBytes && BinaryPrimitives.ReadUInt32BigEndian(store) == JksMagic)
            {
                return HasJksDigest(store, password ?? string.Empty);
            }

            // Without .NET's limits (e.g., 200 certificates), which Java does not have: the store is the operator's own.
            foreach (var certificate in X509CertificateLoader.LoadPkcs12Collection(
                         store,
                         password,
                         loaderLimits: Pkcs12LoaderLimits.DangerousNoLimits
                     ))
            {
                certificate.Dispose();
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return false;
        }
    }

    // A JKS store ends with the SHA-1 hash of the password, this constant and everything before the hash (the format is
    // Java's own: sun.security.provider.JavaKeyStore).
    private static bool HasJksDigest(ReadOnlySpan<byte> store, string password)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.BigEndianUnicode.GetBytes(password));
        hash.AppendData("Mighty Aphrodite"u8);
        hash.AppendData(store[..^SHA1.HashSizeInBytes]);
        return hash.GetHashAndReset().AsSpan().SequenceEqual(store[^SHA1.HashSizeInBytes..]);
    }
}
