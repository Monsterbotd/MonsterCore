using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MonsterCore.Shared;

public static partial class PersonalCertificate
{
    public static X509Certificate2 Open(string sha256)
    {
        if (sha256.Length != 64 || !sha256.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Enter a SHA-256 certificate fingerprint (64 hex digits).");
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var certificates = store.Certificates;
        try
        {
            var match = certificates.FirstOrDefault(c =>
                sha256.Equals(c.GetCertHashString(HashAlgorithmName.SHA256), StringComparison.OrdinalIgnoreCase)
                && c.HasPrivateKey && c.NotBefore <= DateTime.Now && DateTime.Now < c.NotAfter);
            return match == null
                ? throw new InvalidOperationException("A current certificate with a private key is required in Current User / Personal. Check the SHA-256 fingerprint.")
                : new X509Certificate2(match);
        }
        finally { foreach (var cert in certificates) cert.Dispose(); }
    }
}
