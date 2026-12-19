namespace MyAIRPASystem.Api.Services;

// Provider contracts intentionally carry references and structured text only.
// Passwords, OTPs, PINs, certificates and private-key bytes must never enter an LLM prompt or application logs.
public sealed record AgentMessage(string Role, string Content);
public sealed record AgentRequest(string Model, IReadOnlyList<AgentMessage> Messages, double Temperature = 0.2, int MaxOutputTokens = 2048);
public sealed record AgentResponse(string Provider, string Model, string Content, string? ProviderRequestId = null);
public interface IAgentModelProvider
{
    string Key { get; }
    bool IsConfigured { get; }
    Task<AgentResponse> CompleteAsync(AgentRequest request, CancellationToken cancellationToken);
}

public sealed record SpeechRecognitionResult(string Text, string Language, bool IsFinal, double? Confidence = null);
public interface ISpeechToTextProvider
{
    string Key { get; }
    bool IsConfigured { get; }
    IAsyncEnumerable<SpeechRecognitionResult> TranscribeAsync(IAsyncEnumerable<ReadOnlyMemory<byte>> audioFrames, string? language, CancellationToken cancellationToken);
}
public interface ITextToSpeechProvider
{
    string Key { get; }
    bool IsConfigured { get; }
    Task<Stream> SynthesizeAsync(string text, string? voice, CancellationToken cancellationToken);
}

public sealed record AuthenticationChallengeContext(Guid TenantId, Guid CompanyId, Guid SystemId, Guid? TaskId, string ChallengeType, string? ProviderChallengeId);
public sealed record AuthenticationChallengeResult(string Status, string DisplayMessage, DateTime ExpiresAt, string? ProviderChallengeId = null);
public interface IAuthenticationChallengeProvider
{
    string Key { get; }
    IReadOnlyCollection<string> SupportedChallengeTypes { get; }
    Task<AuthenticationChallengeResult> BeginAsync(AuthenticationChallengeContext context, CancellationToken cancellationToken);
    Task<AuthenticationChallengeResult> PollAsync(AuthenticationChallengeContext context, CancellationToken cancellationToken);
}



public sealed record DesktopObservation(string ProcessName, string WindowTitle, string TextSummary);
public sealed record DesktopAction(string Action, string ProcessName, string Target, string? Value = null, bool Approved = false);
public sealed record DesktopActionResult(bool Succeeded, string? ErrorCode = null);
public interface IWindowsDesktopExecutor
{
    Task<DesktopObservation> ObserveAsync(Guid tenantId, Guid taskId, string processName, CancellationToken cancellationToken);
    Task<DesktopActionResult> ActAsync(Guid tenantId, Guid taskId, DesktopAction action, CancellationToken cancellationToken);
    Task<bool> VerifyAsync(Guid tenantId, Guid taskId, string processName, string expectedOutcome, CancellationToken cancellationToken);
    Task CloseAsync(Guid tenantId, Guid taskId, CancellationToken cancellationToken);
}

public sealed record SmartCardCertificateSummary(string Thumbprint, string Subject, DateTime NotBeforeUtc, DateTime NotAfterUtc);
public interface ISmartCardCertificateProvider
{
    string Key { get; }
    bool IsSupported { get; }
    Task<IReadOnlyList<SmartCardCertificateSummary>> ListCertificatesAsync(CancellationToken cancellationToken);
    Task<byte[]> SignChallengeAsync(string thumbprint, ReadOnlyMemory<byte> challenge, CancellationToken cancellationToken);
}

public sealed record BrowserObservation(string Url, string Title, string TextSummary, string? ScreenshotReference);
public sealed record BrowserAction(string Action, string Target, string? Value = null, bool Approved = false);
public sealed record BrowserActionResult(bool Succeeded, string? EvidenceReference, string? ErrorCode = null);
public interface IBrowserSessionExecutor
{
    Task<BrowserObservation> ObserveAsync(Guid tenantId, Guid taskId, CancellationToken cancellationToken);
    Task<BrowserActionResult> ActAsync(Guid tenantId, Guid taskId, BrowserAction action, CancellationToken cancellationToken);
    Task<bool> VerifyAsync(Guid tenantId, Guid taskId, string expectedOutcome, CancellationToken cancellationToken);
    Task CloseAsync(Guid tenantId, Guid taskId, CancellationToken cancellationToken);
}
