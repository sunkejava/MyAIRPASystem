using System.Text.Json;

namespace MyAIRPASystem.Api.Services;

/// <summary>
/// Validates tenant-owned adapter settings. Secret material must be stored in a Vault;
/// adapter configuration may contain only non-secret settings and credential-reference IDs.
/// </summary>
public static class AdapterConfigurationValidator
{
    private const int MaxLength = 16 * 1024;
    private static readonly string[] ForbiddenKeyFragments =
    [
        "password", "passwd", "secret", "token", "apikey", "authorization",
        "cookie", "session", "privatekey", "pin", "otp", "captcha", "certificate"
    ];

    public static bool TryNormalize(string? json, out string normalized,
        out IReadOnlyCollection<Guid> credentialReferenceIds, out string? error)
    {
        normalized = "{}";
        credentialReferenceIds = Array.Empty<Guid>();
        error = null;
        if (string.IsNullOrWhiteSpace(json)) return true;
        if (json.Length > MaxLength) { error = $"系统配置不能超过 {MaxLength} 个字符。"; return false; }
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            { error = "系统配置必须是 JSON 对象。"; return false; }
            var references = new List<Guid>();
            if (!Visit(document.RootElement, references, out error)) return false;
            normalized = JsonSerializer.Serialize(document.RootElement);
            credentialReferenceIds = references;
            return true;
        }
        catch (JsonException) { error = "系统配置不是有效的 JSON。"; return false; }
    }

    private static bool Visit(JsonElement element, List<Guid> references, out string? error)
    {
        error = null;
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var key = property.Name.Replace("_", "", StringComparison.Ordinal)
                    .Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
                if (key is "credentialreferenceid" or "credentialreferenceids")
                {
                    if (property.Value.ValueKind == JsonValueKind.String)
                    {
                        if (!Guid.TryParse(property.Value.GetString(), out var id))
                        { error = "credentialReferenceId 必须是有效 GUID。"; return false; }
                        references.Add(id);
                    }
                    else if (property.Value.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in property.Value.EnumerateArray())
                        {
                            if (item.ValueKind != JsonValueKind.String || !Guid.TryParse(item.GetString(), out var id))
                            { error = "credentialReferenceIds 必须是 GUID 字符串数组。"; return false; }
                            references.Add(id);
                        }
                    }
                    else { error = "凭据引用必须是 GUID 字符串或 GUID 字符串数组。"; return false; }
                }
                else if (ForbiddenKeyFragments.Any(fragment => key.Contains(fragment, StringComparison.Ordinal)))
                { error = $"配置字段“{property.Name}”疑似包含秘密材料；请改用 Vault 凭据引用。"; return false; }

                if ((property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array) &&
                    !Visit(property.Value, references, out error)) return false;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                if (!Visit(item, references, out error)) return false;
        }
        return true;
    }
}