using MyAIRPASystem.Api.Data;
namespace MyAIRPASystem.Api.Services;

public sealed record AdapterCapability(string Key, string Description, bool RequiresHumanApproval = false);
public interface IExecutionCheckpointSink
{
    /// <summary>Append a metadata-only checkpoint. Payload is hashed by the implementation and must never be persisted as plaintext.</summary>
    Task AppendAsync(Guid tenantId, Guid taskId, string stage, string status, string? payload, CancellationToken cancellationToken);
}

public sealed record AutomationExecutionContext(Guid TenantId, Guid CompanyId, Guid SystemId, Guid TaskId, string TraceId, string Instruction, bool Approved = false, string ConfigurationJson = "{}", ICredentialResolver? CredentialResolver = null, IExecutionCheckpointSink? CheckpointSink = null);
public sealed record AutomationExecutionResult(string Status, string? ResultJson = null, string? Error = null);

public interface IAutomationSystemAdapter
{
    string Key { get; }
    IReadOnlyCollection<AdapterCapability> Capabilities { get; }
    Task<AutomationExecutionResult> ExecuteAsync(AutomationExecutionContext context, CancellationToken cancellationToken);
}
public interface IAutomationAdapterRegistry
{
    IReadOnlyCollection<IAutomationSystemAdapter> All { get; }
    bool TryGet(string key, out IAutomationSystemAdapter adapter);
}
public sealed class AutomationAdapterRegistry(IEnumerable<IAutomationSystemAdapter> adapters) : IAutomationAdapterRegistry
{
    private readonly IReadOnlyDictionary<string, IAutomationSystemAdapter> _adapters =
        adapters.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
    public IReadOnlyCollection<IAutomationSystemAdapter> All => _adapters.Values.ToArray();
    public bool TryGet(string key, out IAutomationSystemAdapter adapter) => _adapters.TryGetValue(key, out adapter!);
}

// Explicitly opt-in development adapter. It never connects to an external system or submits real data.
public sealed class DryRunAutomationAdapter : IAutomationSystemAdapter
{
    public string Key => "dry-run";
    public IReadOnlyCollection<AdapterCapability> Capabilities =>
        [new("observe", "Generate a dry-run observation"), new("execute", "Simulate an action without external side effects"), new("verify", "Return a simulated verification result")];
    public Task<AutomationExecutionResult> ExecuteAsync(AutomationExecutionContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = System.Text.Json.JsonSerializer.Serialize(new
        {
            mode = "dry-run",
            simulated = true,
            context.TraceId,
            context.Instruction,
            message = "仅完成模拟执行；未登录、未访问或修改任何外部系统。"
        });
        return Task.FromResult(new AutomationExecutionResult("Succeeded", result));
    }
}
