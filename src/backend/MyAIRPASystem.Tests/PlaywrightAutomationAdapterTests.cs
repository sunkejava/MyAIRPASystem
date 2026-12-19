using MyAIRPASystem.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MyAIRPASystem.Tests;

public sealed class PlaywrightAutomationAdapterTests
{
    [Fact]
    public async Task HighRiskPlanDoesNotExecuteBeforeApproval()
    {
        var browser = new FakeBrowser();
        var adapter = new PlaywrightAutomationAdapter(browser, NullLogger<PlaywrightAutomationAdapter>.Instance);
        var context = CreateContext(approved: false);
        const string plan = """
            {
              "actions": [
                { "action": "navigate", "target": "https://portal.example.test", "risk": "low" },
                { "action": "submit", "target": "button[type=submit]", "risk": "high" }
              ],
              "expectedOutcome": "提交成功"
            }
            """;

        var result = await adapter.ExecuteAsync(context with { Instruction = plan }, CancellationToken.None);

        Assert.Equal("AwaitingApproval", result.Status);
        Assert.Empty(browser.Actions);
        Assert.Equal(1, browser.CloseCount);
    }

    [Fact]
    public async Task RelativeNavigationUsesTenantSystemBaseUrl()
    {
        var browser = new FakeBrowser();
        var adapter = new PlaywrightAutomationAdapter(browser, NullLogger<PlaywrightAutomationAdapter>.Instance);
        const string plan = """
            {
              "actions": [
                { "action": "navigate", "target": "/login", "risk": "low" }
              ],
              "expectedOutcome": "提交成功"
            }
            """;
        var context = CreateContext(approved: false) with
        {
            Instruction = plan,
            ConfigurationJson = """{"baseUrl":"https://portal.example.test"}"""
        };

        var result = await adapter.ExecuteAsync(context, CancellationToken.None);

        Assert.Equal("Succeeded", result.Status);
        Assert.Equal("https://portal.example.test/login", browser.Actions.Single().Target);
    }

    [Fact]
    public async Task ApprovedPlanWritesDurableObserveActVerifyCheckpointStages()
    {
        var browser = new FakeBrowser();
        var checkpoints = new RecordingCheckpointSink();
        var adapter = new PlaywrightAutomationAdapter(browser, NullLogger<PlaywrightAutomationAdapter>.Instance);
        const string plan = """
            {
              "actions": [
                { "action": "navigate", "target": "https://portal.example.test", "risk": "low" },
                { "action": "click", "target": "button.refresh", "risk": "low" }
              ],
              "expectedOutcome": "提交成功"
            }
            """;

        var result = await adapter.ExecuteAsync(
            CreateContext(approved: true) with { Instruction = plan, CheckpointSink = checkpoints },
            CancellationToken.None);

        Assert.Equal("Succeeded", result.Status);
        Assert.Equal(
            new[] { "BrowserPlanValidated", "BrowserActionStarted", "BrowserActionCompleted", "BrowserActionStarted", "BrowserActionCompleted", "BrowserObserved", "BrowserVerification" },
            checkpoints.Records.Select(x => x.Stage));
        Assert.All(checkpoints.Records, record => Assert.False(string.IsNullOrWhiteSpace(record.Status)));
    }

    [Fact]
    public async Task ApprovedPlanExecutesAndVerifiesExpectedOutcome()
    {
        var browser = new FakeBrowser();
        var adapter = new PlaywrightAutomationAdapter(browser, NullLogger<PlaywrightAutomationAdapter>.Instance);
        var context = CreateContext(approved: true);
        const string plan = """
            {
              "actions": [
                { "action": "navigate", "target": "https://portal.example.test", "risk": "low" },
                { "action": "submit", "target": "button[type=submit]", "risk": "high" }
              ],
              "expectedOutcome": "提交成功"
            }
            """;

        var result = await adapter.ExecuteAsync(context with { Instruction = plan }, CancellationToken.None);

        Assert.Equal("Succeeded", result.Status);
        Assert.Equal(2, browser.Actions.Count);
        Assert.All(browser.Actions, action => Assert.True(action.Approved));
        Assert.Equal(1, browser.CloseCount);
    }

    private static AutomationExecutionContext CreateContext(bool approved) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "test-trace", "{}", approved);

    private sealed class RecordingCheckpointSink : IExecutionCheckpointSink
    {
        public List<(string Stage, string Status)> Records { get; } = [];

        public Task AppendAsync(Guid tenantId, Guid taskId, string stage, string status, string? payload, CancellationToken cancellationToken)
        {
            Records.Add((stage, status));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeBrowser : IBrowserSessionExecutor
    {
        public List<BrowserAction> Actions { get; } = [];
        public int CloseCount { get; private set; }

        public Task<BrowserObservation> ObserveAsync(Guid tenantId, Guid taskId, CancellationToken cancellationToken) =>
            Task.FromResult(new BrowserObservation("https://portal.example.test", "Portal", "提交成功", null));

        public Task<BrowserActionResult> ActAsync(Guid tenantId, Guid taskId, BrowserAction action, CancellationToken cancellationToken)
        {
            Actions.Add(action);
            return Task.FromResult(new BrowserActionResult(true, null));
        }

        public Task<bool> VerifyAsync(Guid tenantId, Guid taskId, string expectedOutcome, CancellationToken cancellationToken) =>
            Task.FromResult(expectedOutcome == "提交成功");

        public Task CloseAsync(Guid tenantId, Guid taskId, CancellationToken cancellationToken)
        {
            CloseCount++;
            return Task.CompletedTask;
        }
    }
}
