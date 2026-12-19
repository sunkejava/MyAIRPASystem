using Microsoft.Extensions.Logging.Abstractions;
using MyAIRPASystem.Api.Services;
using Xunit;

namespace MyAIRPASystem.Tests;

public sealed class WindowsDesktopAutomationAdapterTests
{
    [Fact]
    public async Task HighRiskDesktopPlanWaitsForApproval()
    {
        var desktop = new FakeDesktop();
        var adapter = new WindowsDesktopAutomationAdapter(desktop, NullLogger<WindowsDesktopAutomationAdapter>.Instance);
        const string plan = """
            {
              "processName": "notepad",
              "actions": [
                { "action": "fill", "target": "TextBox", "value": "draft", "risk": "low" },
                { "action": "submit", "target": "Save", "risk": "high" }
              ],
              "expectedOutcome": "saved"
            }
            """;

        var result = await adapter.ExecuteAsync(CreateContext(plan, false), CancellationToken.None);

        Assert.Equal("AwaitingApproval", result.Status);
        Assert.Empty(desktop.Actions);
        Assert.Equal(1, desktop.CloseCount);
    }

    [Fact]
    public async Task ApprovedDesktopPlanExecutesAndVerifies()
    {
        var desktop = new FakeDesktop();
        var adapter = new WindowsDesktopAutomationAdapter(desktop, NullLogger<WindowsDesktopAutomationAdapter>.Instance);
        const string plan = """
            {
              "processName": "notepad",
              "actions": [
                { "action": "fill", "target": "TextBox", "value": "draft", "risk": "low" },
                { "action": "submit", "target": "Save", "risk": "high" }
              ],
              "expectedOutcome": "saved"
            }
            """;

        var result = await adapter.ExecuteAsync(CreateContext(plan, true), CancellationToken.None);

        Assert.Equal("Succeeded", result.Status);
        Assert.Equal(2, desktop.Actions.Count);
        Assert.All(desktop.Actions, action => Assert.True(action.Approved));
        Assert.Equal(1, desktop.CloseCount);
    }

    private static AutomationExecutionContext CreateContext(string plan, bool approved) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "desktop-trace", plan, approved);

    private sealed class FakeDesktop : IWindowsDesktopExecutor
    {
        public List<DesktopAction> Actions { get; } = [];
        public int CloseCount { get; private set; }

        public Task<DesktopObservation> ObserveAsync(Guid tenantId, Guid taskId, string processName, CancellationToken cancellationToken) =>
            Task.FromResult(new DesktopObservation(processName, "Notepad", "saved"));

        public Task<DesktopActionResult> ActAsync(Guid tenantId, Guid taskId, DesktopAction action, CancellationToken cancellationToken)
        {
            Actions.Add(action);
            return Task.FromResult(new DesktopActionResult(true));
        }

        public Task<bool> VerifyAsync(Guid tenantId, Guid taskId, string processName, string expectedOutcome, CancellationToken cancellationToken) =>
            Task.FromResult(expectedOutcome == "saved");

        public Task CloseAsync(Guid tenantId, Guid taskId, CancellationToken cancellationToken)
        {
            CloseCount++;
            return Task.CompletedTask;
        }
    }
}
