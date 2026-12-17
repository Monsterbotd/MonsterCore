using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MonsterCore.Networking.Tcp;

public sealed record MutualTls(string ServerSha256, string ClientSha256, int FailureLimit = 5, bool LocalTest = false)
{
    public string[] Clients() => (ClientSha256 ?? "").Split([',', ';', ' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries);

    public void Validate()
    {
        var clients = Clients();
        if (FailureLimit is < 1 or > 100) throw new InvalidDataException("Choose 1 to 100 TLS failures per minute.");
        if (clients.Length is < 1 or > 64 || ClientSha256.Length > 5000)
            throw new InvalidDataException("Enter 1 to 64 allowed client fingerprints.");
        if (clients.Distinct(StringComparer.OrdinalIgnoreCase).Count() != clients.Length)
            throw new InvalidDataException("Remove duplicate client fingerprints.");
        foreach (var value in clients.Append(ServerSha256))
            if (value is not { Length: 64 } || !value.All(char.IsAsciiHexDigit))
                throw new InvalidDataException("Enter valid SHA-256 certificate fingerprints (64 hex digits each).");
        if (clients.Contains(ServerSha256, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("Use separate server and client certificates.");
    }

    internal X509Certificate2 OpenServerCertificate()
    {
        Validate();
        return Shared.PersonalCertificate.Open(ServerSha256);
    }

    internal SslServerAuthenticationOptions CreateOptions(X509Certificate2 server, ListenerSecurity? access = null)
    {
        Validate();
        var pins = Clients().ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Allowed(System.Security.Cryptography.X509Certificates.X509Certificate certificate)
        {
            var pin = certificate.GetCertHashString(HashAlgorithmName.SHA256);
            return pins.Contains(pin) && access?.Revoked(pin) != true;
        }
        return new()
        {
            CertificateChainPolicy = LocalTest ? Shared.PersonalCertificate.LocalTrust(pins, false) : null,
            ServerCertificateContext = SslStreamCertificateContext.Create(server, null),
            ClientCertificateRequired = true,
            AllowTlsResume = false,
            AllowRenegotiation = false,
            CertificateRevocationCheckMode = X509RevocationMode.Online,
            RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
                errors == SslPolicyErrors.None && certificate != null &&
                Allowed(certificate)
        };
    }
}
