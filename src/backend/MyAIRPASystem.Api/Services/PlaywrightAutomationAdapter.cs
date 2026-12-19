using System.Text.Json;
using MyAIRPASystem.Api.Services;

namespace MyAIRPASystem.Api.Services;

public sealed class PlaywrightAutomationAdapter(
    IBrowserSessionExecutor browser,
    ILogger<PlaywrightAutomationAdapter> logger) : IAutomationSystemAdapter
{
    public string Key => "playwright";
    public IReadOnlyCollection<AdapterCapability> Capabilities =>
    [
        new("navigate", "Navigate to an allowlisted enterprise portal"),
        new("observe", "Read page state and capture evidence"),
        new("fill", "Fill non-sensitive form fields"),
        new("click", "Click non-submit controls"),
        new("submit", "Submit a form only after task approval", RequiresHumanApproval: true),
        new("verify", "Verify the expected page outcome")
    ];

    public async Task<AutomationExecutionResult> ExecuteAsync(AutomationExecutionContext context, CancellationToken cancellationToken)
    {
        JsonDocument? document = null;
        JsonDocument? configuration = null;
        try
        {
            try { document = JsonDocument.Parse(context.Instruction); }
            catch (JsonException) { return new AutomationExecutionResult("Failed", Error: "Playwright 适配器要求 Instruction 为 JSON 执行计划。"); }

            try { configuration = JsonDocument.Parse(context.ConfigurationJson); }
            catch (JsonException) { return new AutomationExecutionResult("Failed", Error: "企业系统配置不是有效 JSON。"); }
            var baseUrl = configuration.RootElement.TryGetProperty("baseUrl", out var baseUrlElement) ? baseUrlElement.GetString() : null;

            if (!document.RootElement.TryGetProperty("actions", out var actionsElement) ||
                actionsElement.ValueKind != JsonValueKind.Array || actionsElement.GetArrayLength() is 0 or > 30)
                return new AutomationExecutionResult("Failed", Error: "执行计划必须包含 1 到 30 个 actions。");

            var actions = actionsElement.EnumerateArray().Select(item => new
            {
                Action = item.TryGetProperty("action", out var action) ? action.GetString() ?? "" : "",
                Target = item.TryGetProperty("target", out var target) ? target.GetString() ?? "" : "",
                Value = item.TryGetProperty("value", out var value) ? value.GetString() : null,
                Risk = item.TryGetProperty("risk", out var risk) ? risk.GetString() ?? "low" : "low"
            }).ToArray();

            var planPayload = document.RootElement.GetRawText();
            await RecordCheckpointAsync(context, "BrowserPlanValidated", "Started", planPayload, cancellationToken);
            if (!context.Approved && actions.Any(x =>
                x.Action.Equals("submit", StringComparison.OrdinalIgnoreCase) ||
                x.Risk.Equals("high", StringComparison.OrdinalIgnoreCase)))
            {
                await RecordCheckpointAsync(context, "BrowserPlanAwaitingApproval", "AwaitingApproval", planPayload, cancellationToken);
                return new AutomationExecutionResult("AwaitingApproval", Error: "执行计划包含提交或高风险步骤，已暂停并创建审批请求。");
            }

            var evidence = new List<string>();
            foreach (var action in actions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var target = action.Target;
                var isHttpAbsolute = Uri.TryCreate(target, UriKind.Absolute, out var targetUri) &&
                    (targetUri.Scheme == Uri.UriSchemeHttp || targetUri.Scheme == Uri.UriSchemeHttps);
                if (action.Action.Equals("navigate", StringComparison.OrdinalIgnoreCase) &&
                    !isHttpAbsolute &&
                    Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri) &&
                    (baseUri.Scheme == Uri.UriSchemeHttp || baseUri.Scheme == Uri.UriSchemeHttps))
                    target = new Uri(baseUri, target).ToString();
                var actionPayload = JsonSerializer.Serialize(new { action.Action, action.Target, action.Value });
                await RecordCheckpointAsync(context, "BrowserActionStarted", "Started", actionPayload, cancellationToken);
                var result = await browser.ActAsync(context.TenantId, context.TaskId,
                    new BrowserAction(action.Action, target, action.Value, context.Approved), cancellationToken);
                if (!result.Succeeded)
                {
                    if (result.ErrorCode == "ApprovalRequired")
                    {
                        await RecordCheckpointAsync(context, "BrowserActionAwaitingApproval", "AwaitingApproval", actionPayload, cancellationToken);
                        return new AutomationExecutionResult("AwaitingApproval", Error: "目标控件是提交按钮，需要人工审批后才能继续。");
                    }
                    await RecordCheckpointAsync(context, "BrowserActionFailed", "Failed", result.ErrorCode, cancellationToken);
                    logger.LogWarning("Playwright action failed. TaskId={TaskId}, ErrorCode={ErrorCode}", context.TaskId, result.ErrorCode);
                    return new AutomationExecutionResult("Failed",
                        System.Text.Json.JsonSerializer.Serialize(new { context.TraceId, evidence }),
                        $"浏览器动作失败：{result.ErrorCode}");
                }
                if (!string.IsNullOrWhiteSpace(result.EvidenceReference)) evidence.Add(result.EvidenceReference);
                await RecordCheckpointAsync(context, "BrowserActionCompleted", "Succeeded", actionPayload, cancellationToken);
            }

            var expected = document.RootElement.TryGetProperty("expectedOutcome", out var expectedElement)
                ? expectedElement.GetString()
                : null;
            var observation = await browser.ObserveAsync(context.TenantId, context.TaskId, cancellationToken);
            await RecordCheckpointAsync(context, "BrowserObserved", "Succeeded", JsonSerializer.Serialize(observation), cancellationToken);
            var verified = string.IsNullOrWhiteSpace(expected) ||
                           await browser.VerifyAsync(context.TenantId, context.TaskId, expected, cancellationToken);
            await RecordCheckpointAsync(context, "BrowserVerification", verified ? "Succeeded" : "Failed",
                JsonSerializer.Serialize(new { expectedOutcome = expected, verified }), cancellationToken);
            var resultJson = JsonSerializer.Serialize(new { context.TraceId, observation, evidence, verified });
            return new AutomationExecutionResult(verified ? "Succeeded" : "Failed", resultJson,
                verified ? null : "执行后未能验证预期结果。");
        }
        finally
        {
            document?.Dispose();
            configuration?.Dispose();
            await browser.CloseAsync(context.TenantId, context.TaskId, CancellationToken.None);
        }
    }

    private static Task RecordCheckpointAsync(
        AutomationExecutionContext context,
        string stage,
        string status,
        string? payload,
        CancellationToken cancellationToken) =>
        context.CheckpointSink?.AppendAsync(context.TenantId, context.TaskId, stage, status, payload, cancellationToken)
        ?? Task.CompletedTask;
}
