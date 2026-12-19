using MyAIRPASystem.Api.Services;

namespace MyAIRPASystem.Api.Services;

public sealed class UnsupportedSmartCardCertificateProvider : ISmartCardCertificateProvider
{
    public string Key => "unsupported";
    public bool IsSupported => false;
    public Task<IReadOnlyList<SmartCardCertificateSummary>> ListCertificatesAsync(CancellationToken cancellationToken) =>
        throw new PlatformNotSupportedException("Smart-card certificate access requires a Windows interactive worker.");
    public Task<byte[]> SignChallengeAsync(string thumbprint, ReadOnlyMemory<byte> challenge, CancellationToken cancellationToken) =>
        throw new PlatformNotSupportedException("Smart-card signing requires a Windows interactive worker.");
}
