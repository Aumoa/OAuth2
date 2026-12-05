using System.Security.Cryptography.X509Certificates;

namespace OAuth2.Security;

public sealed class BackendTlsCertificates : IDisposable
{
    private readonly X509Certificate2Collection m_TrustedRoots;

    private BackendTlsCertificates(X509Certificate2 certificate, X509Certificate2Collection trustedRoots)
    {
        Certificate = certificate;
        m_TrustedRoots = trustedRoots;
    }

    public X509Certificate2 Certificate { get; }

    public static BackendTlsCertificates Load(string? certificatePath, string? privateKeyPath, string? caCertificatePath)
    {
        if (string.IsNullOrWhiteSpace(certificatePath) || string.IsNullOrWhiteSpace(privateKeyPath)
            || string.IsNullOrWhiteSpace(caCertificatePath))
        {
            throw new InvalidOperationException(
                "BackendTls requires CertificatePath, PrivateKeyPath, and CaCertificatePath.");
        }

        var trustedRoots = new X509Certificate2Collection();
        try
        {
            trustedRoots.ImportFromPemFile(caCertificatePath);
            if (trustedRoots.Count == 0 || trustedRoots.Cast<X509Certificate2>().Any(static certificate =>
                !certificate.Extensions.OfType<X509BasicConstraintsExtension>().Any(static extension => extension.CertificateAuthority)))
            {
                throw new InvalidOperationException("BackendTls:CaCertificatePath must contain trusted CA certificates.");
            }

            return new BackendTlsCertificates(
                X509Certificate2.CreateFromPemFile(certificatePath, privateKeyPath), trustedRoots);
        }
        catch
        {
            foreach (var root in trustedRoots)
            {
                root.Dispose();
            }

            throw;
        }
    }

    public X509ChainPolicy CreateChainPolicy()
    {
        var policy = new X509ChainPolicy
        {
            TrustMode = X509ChainTrustMode.CustomRootTrust,
            RevocationMode = X509RevocationMode.NoCheck,
            DisableCertificateDownloads = true
        };
        policy.CustomTrustStore.AddRange(m_TrustedRoots);
        return policy;
    }

    public void Dispose()
    {
        Certificate.Dispose();
        foreach (var root in m_TrustedRoots)
        {
            root.Dispose();
        }
    }
}
