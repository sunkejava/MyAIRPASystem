namespace MyAIRPASystem.Api.Services;

public sealed class UnsupportedWindowsDesktopExecutor : IWindowsDesktopExecutor
{
    public Task<DesktopObservation> ObserveAsync(Guid tenantId, Guid taskId, string processName, CancellationToken cancellationToken) =>
        throw new PlatformNotSupportedException("Windows UI Automation is available only on an enabled interactive Windows worker.");
    public Task<DesktopActionResult> ActAsync(Guid tenantId, Guid taskId, DesktopAction action, CancellationToken cancellationToken) =>
        throw new PlatformNotSupportedException("Windows UI Automation is available only on an enabled interactive Windows worker.");
    public Task<bool> VerifyAsync(Guid tenantId, Guid taskId, string processName, string expectedOutcome, CancellationToken cancellationToken) =>
        throw new PlatformNotSupportedException("Windows UI Automation is available only on an enabled interactive Windows worker.");
    public Task CloseAsync(Guid tenantId, Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
}
