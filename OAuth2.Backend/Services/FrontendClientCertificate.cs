using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using OAuth2.Security;

namespace OAuth2.Services;

internal sealed class FrontendClientCertificate(BackendTlsCertificates certificates, string dnsName)
{
    private const string ClientAuthentication = "1.3.6.1.5.5.7.3.2";

    public bool IsAllowed(X509Certificate2 certificate)
    {
        if (!certificate.MatchesHostname(dnsName, allowWildcards: false, allowCommonName: false)
            || certificate.Extensions.OfType<X509BasicConstraintsExtension>().Any(static extension => extension.CertificateAuthority)
            || !certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>()
                .Any(static extension => extension.EnhancedKeyUsages.Cast<Oid>().Any(static usage => usage.Value == ClientAuthentication)))
        {
            return false;
        }

        using var chain = new X509Chain();
        chain.ChainPolicy = certificates.CreateChainPolicy();
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(ClientAuthentication));
        return chain.Build(certificate);
    }
}
