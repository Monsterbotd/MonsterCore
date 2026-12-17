using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MonsterCore.Tests")]

namespace MonsterCore.Shared;

public sealed record CertificateChoice(string Label, string Fingerprint, string Name)
{
    public override string ToString() => Label;
}

public static partial class PersonalCertificate
{
    private const string ServerAuth = "1.3.6.1.5.5.7.3.1";
    private const string ClientAuth = "1.3.6.1.5.5.7.3.2";

    private static bool Suitable(X509Certificate2 cert, bool server)
    {
        var usages = cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().FirstOrDefault();
        return cert.HasPrivateKey && cert.NotBefore <= DateTime.Now && DateTime.Now < cert.NotAfter &&
            (usages == null || usages.EnhancedKeyUsages.Cast<Oid>().Any(o => o.Value == (server ? ServerAuth : ClientAuth)));
    }

    public static CertificateChoice[] List(bool server)
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);
        var certificates = store.Certificates;
        try
        {
            return certificates.Where(c => Suitable(c, server)).OrderByDescending(c => c.NotAfter)
                .Select(c =>
                {
                    var hash = c.GetCertHashString(HashAlgorithmName.SHA256);
                    var name = c.GetNameInfo(X509NameType.SimpleName, false);
                    return new CertificateChoice($"{name}  |  expires {c.NotAfter:d}  |  {hash[..12]}", hash, name);
                }).ToArray();
        }
        finally { foreach (var cert in certificates) cert.Dispose(); }
    }

    public static X509ChainPolicy LocalTrust(IEnumerable<string> pins, bool server) =>
        LocalTrust(pins, server, Open);

    internal static X509ChainPolicy LocalTrust(IEnumerable<string> pins, bool server, Func<string, X509Certificate2> load)
    {
        var trust = new X509ChainPolicy
        {
            TrustMode = X509ChainTrustMode.CustomRootTrust,
            RevocationMode = X509RevocationMode.NoCheck,
            DisableCertificateDownloads = true
        };
        trust.ApplicationPolicy.Add(new Oid(server ? ServerAuth : ClientAuth));
        foreach (var pin in pins)
        {
            using var cert = load(pin);
            if (!Suitable(cert, server) || !cert.SubjectName.RawData.SequenceEqual(cert.IssuerName.RawData)
                || cert.Extensions.OfType<X509BasicConstraintsExtension>().Any(e => e.CertificateAuthority))
                throw new InvalidDataException("Select a self-signed local test certificate for the correct role.");
            trust.CustomTrustStore.Add(X509CertificateLoader.LoadCertificate(cert.RawData));
        }
        return trust;
    }

    public static X509Certificate2 GenerateLocal(bool server, string pair)
    {
        using var key = RSA.Create(2048);
        var role = server ? "server" : "client";
        var request = new CertificateRequest($"CN=MonsterCore local {role} {pair}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid(server ? ServerAuth : ClientAuth) }, false));
        if (server)
        {
            var names = new SubjectAlternativeNameBuilder();
            names.AddDnsName("localhost");
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());
        }
        var now = DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(now.AddMinutes(-5), now.AddDays(30));
    }

    // The UI calls this only after explicit confirmation. Never modify system trust.
    public static (string Server, string Client) InstallLocalPair()
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        var pair = Guid.NewGuid().ToString("N")[..8];
        using var server = GenerateLocal(true, pair);
        using var client = GenerateLocal(false, pair);
        using var savedServer = Persist(server);
        using var savedClient = Persist(client);
        store.AddRange(new X509Certificate2Collection { savedServer, savedClient });
        return (server.GetCertHashString(HashAlgorithmName.SHA256), client.GetCertHashString(HashAlgorithmName.SHA256));
    }

    private static X509Certificate2 Persist(X509Certificate2 cert)
    {
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var bytes = cert.Export(X509ContentType.Pfx, password);
        try { return X509CertificateLoader.LoadPkcs12(bytes, password, X509KeyStorageFlags.PersistKeySet); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}
