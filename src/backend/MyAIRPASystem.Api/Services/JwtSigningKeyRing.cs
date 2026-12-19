using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace MyAIRPASystem.Api.Services;

public interface IJwtSigningKeyRing
{
    string ActiveKeyId { get; }
    SymmetricSecurityKey ActiveKey { get; }
    IReadOnlyCollection<SecurityKey> ValidationKeys { get; }
}

/// <summary>
/// Supports overlapping HMAC signing keys for zero-downtime rotation. Secrets can be supplied
/// by a platform secret provider through configuration or mounted secret files.
/// </summary>
public sealed class JwtSigningKeyRing : IJwtSigningKeyRing
{
    private readonly IReadOnlyDictionary<string, SymmetricSecurityKey> _keys;

    public JwtSigningKeyRing(IConfiguration configuration)
    {
        var keys = new Dictionary<string, SymmetricSecurityKey>(StringComparer.Ordinal);
        foreach (var section in configuration.GetSection("Jwt:SigningKeys").GetChildren())
        {
            var value = section.Value ?? configuration[$"Jwt:SigningKeys:{section.Key}:Value"];
            var file = configuration[$"Jwt:SigningKeys:{section.Key}:File"];
            if (string.IsNullOrWhiteSpace(value) && !string.IsNullOrWhiteSpace(file))
                value = ReadSecretFile(file);
            AddKey(keys, section.Key, value);
        }

        if (keys.Count == 0)
        {
            var value = configuration["Jwt:SigningKey"];
            var file = configuration["Jwt:SigningKeyFile"] ?? Environment.GetEnvironmentVariable("MYAIRPA_JWT_SIGNING_KEY_FILE");
            if (string.IsNullOrWhiteSpace(value) && !string.IsNullOrWhiteSpace(file))
                value = ReadSecretFile(file);
            AddKey(keys, configuration["Jwt:ActiveKeyId"] ?? "primary", value);
        }

        if (keys.Count == 0)
            throw new InvalidOperationException("Configure Jwt:SigningKey, Jwt:SigningKeyFile or Jwt:SigningKeys.");
        ActiveKeyId = configuration["Jwt:ActiveKeyId"] ?? keys.Keys.First();
        if (!keys.TryGetValue(ActiveKeyId, out var active))
            throw new InvalidOperationException($"Jwt:ActiveKeyId '{ActiveKeyId}' does not exist in Jwt:SigningKeys.");
        ActiveKey = active;
        _keys = keys;
    }

    public string ActiveKeyId { get; }
    public SymmetricSecurityKey ActiveKey { get; }
    public IReadOnlyCollection<SecurityKey> ValidationKeys => _keys.Values.Cast<SecurityKey>().ToArray();

    private static void AddKey(IDictionary<string, SymmetricSecurityKey> keys, string id, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var material = Encoding.UTF8.GetBytes(value.Trim());
        if (material.Length < 32)
            throw new InvalidOperationException($"JWT signing key '{id}' must contain at least 32 UTF-8 bytes.");
        if (!keys.TryAdd(id, new SymmetricSecurityKey(material) { KeyId = id }))
            throw new InvalidOperationException($"Duplicate JWT signing key id '{id}'.");
    }

    private static string ReadSecretFile(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
            throw new InvalidOperationException($"Configured JWT signing key file does not exist: {fullPath}");
        var value = File.ReadAllText(fullPath).Trim();
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException("JWT signing key file is empty.");
        return value;
    }
}
