using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MyAIRPASystem.Api.Services;

public static partial class AgentPlanValidator
{
    private const int MaxPlanLength = 64 * 1024;
    private static readonly HashSet<string> AllowedActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "observe", "navigate", "fill", "click", "submit", "screenshot", "human"
    };
    private static readonly string[] SecretKeyFragments =
    [
        "password", "passwd", "secret", "token", "authorization", "cookie",
        "session", "privatekey", "pin", "otp", "captcha", "certificate"
    ];

    public static bool TryNormalize(
        string? json,
        IReadOnlyCollection<string> allowedProcessNames,
        out string normalized,
        out bool requiresHumanApproval,
        out string? error)
    {
        normalized = "{}";
        requiresHumanApproval = true;
        error = null;
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxPlanLength)
        {
            error = $"Agent plan must be non-empty and no larger than {MaxPlanLength} characters.";
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "Agent plan must be a JSON object.";
                return false;
            }
            if (ContainsSecretKey(root))
            {
                error = "Agent plan contains a secret-bearing field; credentials must remain in the Vault.";
                return false;
            }
            if (SecretAssignmentRegex().IsMatch(json))
            {
                error = "Agent plan appears to contain a plaintext credential or token.";
                return false;
            }

            if (!TryString(root, "goal", 1000, out _) ||
                !TryString(root, "expectedOutcome", 2000, out _))
            {
                error = "Agent plan must include goal and expectedOutcome strings.";
                return false;
            }
            if (!root.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array || actions.GetArrayLength() is < 1 or > 50)
            {
                error = "Agent plan must contain between 1 and 50 actions.";
                return false;
            }

            if (!root.TryGetProperty("requiresHumanApproval", out var approval) ||
                approval.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                error = "Agent plan must explicitly declare requiresHumanApproval.";
                return false;
            }
            requiresHumanApproval = approval.GetBoolean();
            foreach (var action in actions.EnumerateArray())
            {
                if (action.ValueKind != JsonValueKind.Object ||
                    !TryString(action, "action", 32, out var actionName) ||
                    !AllowedActions.Contains(actionName) ||
                    !TryString(action, "target", 2048, out _))
                {
                    error = "Agent plan contains an invalid action or target.";
                    return false;
                }
                if (!action.TryGetProperty("risk", out var risk) || risk.ValueKind != JsonValueKind.String ||
                    !new[] { "low", "medium", "high" }.Contains(risk.GetString(), StringComparer.OrdinalIgnoreCase))
                {
                    error = "Agent plan action risk must be low, medium or high.";
                    return false;
                }
                if (risk.GetString()!.Equals("high", StringComparison.OrdinalIgnoreCase))
                    requiresHumanApproval = true;
                if (actionName.Equals("submit", StringComparison.OrdinalIgnoreCase))
                    requiresHumanApproval = true;
            }

            if (root.TryGetProperty("processName", out var processName) && processName.ValueKind == JsonValueKind.String)
            {
                var process = processName.GetString();
                if (!string.IsNullOrWhiteSpace(process) &&
                    !allowedProcessNames.Contains(process, StringComparer.OrdinalIgnoreCase))
                {
                    error = "Agent plan references a Windows process that is not in the configured allowlist.";
                    return false;
                }
            }

            var node = JsonNode.Parse(json)!.AsObject();
            node["requiresHumanApproval"] = requiresHumanApproval;
            normalized = node.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
            return true;
        }
        catch (JsonException)
        {
            error = "Agent plan is not valid JSON.";
            return false;
        }
    }

    private static bool TryString(JsonElement element, string name, int maxLength, out string value)
    {
        value = "";
        if (!element.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String)
            return false;
        value = property.GetString() ?? "";
        return !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength;
    }

    private static bool ContainsSecretKey(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var key = property.Name.Replace("_", "", StringComparison.Ordinal)
                    .Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
                if (SecretKeyFragments.Any(fragment => key.Contains(fragment, StringComparison.Ordinal)) ||
                    ContainsSecretKey(property.Value)) return true;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                if (ContainsSecretKey(item)) return true;
        }
        return false;
    }

    [GeneratedRegex(@"(?i)(?:password|passwd|secret|api[_-]?key|authorization|cookie|session|pin|otp|captcha|token)\s*[:=]\s*[^\s,;]+")]
    private static partial Regex SecretAssignmentRegex();
}
