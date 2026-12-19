using System.Text.Json;

namespace MyAIRPASystem.Api.Services;

public sealed class WindowsDesktopAutomationAdapter(
    IWindowsDesktopExecutor desktop,
    ILogger<WindowsDesktopAutomationAdapter> logger) : IAutomationSystemAdapter
{
    public string Key => "windows-uia";
    public IReadOnlyCollection<AdapterCapability> Capabilities =>
    [
        new("observe", "Inspect an allowlisted Windows application window"),
        new("fill", "Fill non-sensitive desktop controls"),
        new("click", "Invoke desktop controls"),
        new("submit", "Submit desktop forms only after task approval", RequiresHumanApproval: true),
        new("verify", "Verify expected desktop UI state")
    ];

    public async Task<AutomationExecutionResult> ExecuteAsync(AutomationExecutionContext context, CancellationToken cancellationToken)
    {
        JsonDocument? document = null;
        JsonDocument? configuration = null;
        try
        {
            try { document = JsonDocument.Parse(context.Instruction); }
            catch (JsonException) { return new AutomationExecutionResult("Failed", Error: "Windows UIA 适配器要求 Instruction 为 JSON 执行计划。"); }
            var root = document.RootElement;
            try { configuration = JsonDocument.Parse(context.ConfigurationJson); }
            catch (JsonException) { return new AutomationExecutionResult("Failed", Error: "企业系统配置不是有效 JSON。"); }
            var processName = root.TryGetProperty("processName", out var processElement) ? processElement.GetString() : null;
            if (string.IsNullOrWhiteSpace(processName) && configuration.RootElement.TryGetProperty("processName", out var configuredProcess))
                processName = configuredProcess.GetString();
            if (string.IsNullOrWhiteSpace(processName)) return new AutomationExecutionResult("Failed", Error: "执行计划必须指定 processName。");
            if (!root.TryGetProperty("actions", out var actionsElement) || actionsElement.ValueKind != JsonValueKind.Array || actionsElement.GetArrayLength() is 0 or > 30)
                return new AutomationExecutionResult("Failed", Error: "执行计划必须包含 1 到 30 个 actions。");

            var actions = actionsElement.EnumerateArray().Select(item => new
            {
                Action = item.TryGetProperty("action", out var action) ? action.GetString() ?? "" : "",
                Target = item.TryGetProperty("target", out var target) ? target.GetString() ?? "" : "",
                Value = item.TryGetProperty("value", out var value) ? value.GetString() : null,
                Risk = item.TryGetProperty("risk", out var risk) ? risk.GetString() ?? "low" : "low"
            }).ToArray();

            if (!context.Approved && actions.Any(x =>
                x.Action.Equals("submit", StringComparison.OrdinalIgnoreCase) ||
                x.Risk.Equals("high", StringComparison.OrdinalIgnoreCase)))
                return new AutomationExecutionResult("AwaitingApproval", Error: "Windows UIA 执行计划包含提交或高风险步骤，已暂停并创建审批请求。");

            var completed = new List<string>();
            foreach (var action in actions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await desktop.ActAsync(context.TenantId, context.TaskId,
                    new DesktopAction(action.Action, processName, action.Target, action.Value, context.Approved), cancellationToken);
                if (!result.Succeeded)
                {
                    if (result.ErrorCode == "ApprovalRequired")
                        return new AutomationExecutionResult("AwaitingApproval", Error: "目标桌面控件需要审批后才能操作。");
                    logger.LogWarning("Windows UIA action failed. TaskId={TaskId}, ErrorCode={ErrorCode}", context.TaskId, result.ErrorCode);
                    return new AutomationExecutionResult("Failed", System.Text.Json.JsonSerializer.Serialize(new { context.TraceId, completed }), $"桌面动作失败：{result.ErrorCode}");
                }
                completed.Add(action.Action + ":" + action.Target);
            }

            var expected = root.TryGetProperty("expectedOutcome", out var expectedElement) ? expectedElement.GetString() : null;
            var observation = await desktop.ObserveAsync(context.TenantId, context.TaskId, processName, cancellationToken);
            var verified = string.IsNullOrWhiteSpace(expected) || await desktop.VerifyAsync(context.TenantId, context.TaskId, processName, expected, cancellationToken);
            return new AutomationExecutionResult(verified ? "Succeeded" : "Failed",
                JsonSerializer.Serialize(new { context.TraceId, observation, completed, verified }),
                verified ? null : "桌面执行后未能验证预期结果。");
        }
        finally
        {
            document?.Dispose();
            configuration?.Dispose();
            await desktop.CloseAsync(context.TenantId, context.TaskId, CancellationToken.None);
        }
    }
}
