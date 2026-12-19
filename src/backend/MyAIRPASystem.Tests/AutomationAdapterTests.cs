using System.Text.Json;
using MyAIRPASystem.Api.Services;
using Xunit;

namespace MyAIRPASystem.Tests;

public sealed class AutomationAdapterTests
{
    [Fact]
    public void Registry_ResolvesAdapterKeysCaseInsensitively()
    {
        IAutomationSystemAdapter adapter = new DryRunAutomationAdapter();
        var registry = new AutomationAdapterRegistry([adapter]);

        Assert.True(registry.TryGet("DRY-RUN", out var resolved));
        Assert.Same(adapter, resolved);
    }

    [Fact]
    public async Task DryRunAdapter_ReturnsExplicitSimulationWithoutExternalSideEffects()
    {
        var adapter = new DryRunAutomationAdapter();
        var context = new AutomationExecutionContext(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "test-trace", "查询本月记录");

        var result = await adapter.ExecuteAsync(context, CancellationToken.None);

        Assert.Equal("Succeeded", result.Status);
        using var document = JsonDocument.Parse(result.ResultJson!);
        Assert.Equal("dry-run", document.RootElement.GetProperty("mode").GetString());
        Assert.True(document.RootElement.GetProperty("simulated").GetBoolean());
        Assert.Equal("test-trace", document.RootElement.GetProperty("TraceId").GetString());
    }

    [Fact]
    public void Registry_RejectsDuplicateAdapterKeys()
    {
        var adapters = new IAutomationSystemAdapter[]
        {
            new DryRunAutomationAdapter(),
            new DryRunAutomationAdapter()
        };

        Assert.Throws<ArgumentException>(() => new AutomationAdapterRegistry(adapters));
    }
}
