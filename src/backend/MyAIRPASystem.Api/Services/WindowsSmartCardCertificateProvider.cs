using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.Versioning;

namespace MyAIRPASystem.Api.Services;

[SupportedOSPlatform("windows")]
public sealed class WindowsSmartCardCertificateProvider : ISmartCardCertificateProvider
{
    public string Key => "windows-certificate-store";
    public bool IsSupported => OperatingSystem.IsWindows();

    public Task<IReadOnlyList<SmartCardCertificateSummary>> ListCertificatesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows certificate store is available only on Windows.");
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var certificates = store.Certificates
            .Cast<X509Certificate2>()
            .Where(certificate => certificate.HasPrivateKey && certificate.NotAfter.ToUniversalTime() > DateTime.UtcNow)
            .Select(certificate => new SmartCardCertificateSummary(
                certificate.Thumbprint ?? "",
                certificate.Subject,
                certificate.NotBefore.ToUniversalTime(),
                certificate.NotAfter.ToUniversalTime()))
            .OrderBy(certificate => certificate.Subject)
            .ToArray();
        return Task.FromResult<IReadOnlyList<SmartCardCertificateSummary>>(certificates);
    }

    public Task<byte[]> SignChallengeAsync(string thumbprint, ReadOnlyMemory<byte> challenge, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows certificate store is available only on Windows.");
        if (challenge.IsEmpty || challenge.Length > 4096) throw new ArgumentOutOfRangeException(nameof(challenge));
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var normalizedThumbprint = thumbprint.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
        var certificate = store.Certificates
            .Find(X509FindType.FindByThumbprint, normalizedThumbprint, validOnly: true)
            .OfType<X509Certificate2>()
            .FirstOrDefault(item => item.HasPrivateKey);
        if (certificate is null) throw new InvalidOperationException("找不到可用的证书或证书没有私钥。");
        using (certificate)
        using (var rsa = certificate.GetRSAPrivateKey())
        {
            if (rsa is null) throw new InvalidOperationException("当前证书不是受支持的 RSA 私钥证书。");
            // Hardware-backed CSP/KSP may display the provider's native PIN prompt. The PIN never enters this process as application data.
            var signature = rsa.SignData(challenge.Span, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return Task.FromResult(signature);
        }
    }
}
