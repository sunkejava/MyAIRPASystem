using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;

namespace MyAIRPASystem.Api.Services;

/// <summary>
/// Secret material is held only in disposable memory and is never serialized or logged.
/// </summary>
public sealed class SecretValue : IDisposable
{
    private char[]? _characters;
    public SecretValue(char[] characters) => _characters = characters;
    public ReadOnlyMemory<char> Value => _characters is null ? ReadOnlyMemory<char>.Empty : new ReadOnlyMemory<char>(_characters);
    public override string ToString() => "[REDACTED]";
    public void Dispose()
    {
        if (_characters is null) return;
        Array.Clear(_characters);
        _characters = null;
    }
}

public interface ISecretVaultProvider
{
    string ProviderKey { get; }
    Task<SecretValue> ResolveAsync(string secretReference, CancellationToken cancellationToken);
}

public interface ISecretVaultProviderRegistry
{
    ISecretVaultProvider GetRequired(string providerKey);
}

public sealed class SecretVaultProviderRegistry(IEnumerable<ISecretVaultProvider> providers) : ISecretVaultProviderRegistry
{
    private readonly IReadOnlyDictionary<string, ISecretVaultProvider> _providers =
        providers.ToDictionary(x => x.ProviderKey, StringComparer.OrdinalIgnoreCase);

    public ISecretVaultProvider GetRequired(string providerKey) =>
        _providers.TryGetValue(providerKey, out var provider)
            ? provider
            : throw new InvalidOperationException($"Vault provider '{providerKey}' is not installed.");
}

public sealed class EnvironmentSecretVaultProvider : ISecretVaultProvider
{
    public string ProviderKey => "environment";

    public Task<SecretValue> ResolveAsync(string secretReference, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        const string prefix = "env://";
        if (!secretReference.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Environment secret reference must use env://VARIABLE_NAME.");
        var name = secretReference[prefix.Length..];
        if (name.Contains('/') || name.Contains('\\') || name.Contains('?') || name.Contains('#'))
            throw new InvalidOperationException("Environment secret reference contains an invalid variable name.");
        if (string.IsNullOrWhiteSpace(name) || !IsEnvironmentName(name))
            throw new InvalidOperationException("Environment secret reference contains an invalid variable name.");
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrEmpty(value))
            throw new InvalidOperationException($"Configured environment secret '{name}' is not available.");
        return Task.FromResult(new SecretValue(value.ToCharArray()));
    }

    private static bool IsEnvironmentName(string value) =>
        (char.IsLetter(value[0]) || value[0] == '_') &&
        value.All(c => char.IsLetterOrDigit(c) || c == '_');
}

public sealed class MountedFileSecretVaultProvider(IConfiguration configuration) : ISecretVaultProvider
{
    public string ProviderKey => "mounted-file";

    public async Task<SecretValue> ResolveAsync(string secretReference, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(secretReference, UriKind.Absolute, out var uri) ||
            !uri.Scheme.Equals("file", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(uri.Host))
            throw new InvalidOperationException("Mounted file secret reference must use file:///relative/path.");

        var relative = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) ||
            relative.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(x => x is "." or ".."))
            throw new InvalidOperationException("Mounted file secret reference contains an invalid relative path.");

        var root = Path.GetFullPath(configuration["Secrets:MountedFilesRoot"] ?? "/run/secrets");
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
            !File.Exists(path))
            throw new InvalidOperationException("Mounted secret file is not available under the configured secrets root.");

        var resolved = new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path;
        if (!resolved.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidOperationException("Mounted secret file resolves outside the configured secrets root.");

        var fileInfo = new FileInfo(resolved);
        if (fileInfo.Length <= 0 || fileInfo.Length > 1024 * 1024)
            throw new InvalidOperationException("Mounted secret file must contain between 1 byte and 1 MiB.");
        var bytes = await File.ReadAllBytesAsync(resolved, cancellationToken);
        try
        {
            var characters = Encoding.UTF8.GetChars(bytes);
            while (characters.Length > 0 && (characters[^1] == '\r' || characters[^1] == '\n'))
                Array.Resize(ref characters, characters.Length - 1);
            return new SecretValue(characters);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}

public interface ICredentialResolver
{
    Task<SecretValue> ResolveAsync(
        Guid tenantId,
        Guid companyId,
        Guid systemId,
        Guid credentialReferenceId,
        CancellationToken cancellationToken);
}

public sealed class CredentialResolver(AppDbContext db, ISecretVaultProviderRegistry providers) : ICredentialResolver
{
    public async Task<SecretValue> ResolveAsync(
        Guid tenantId,
        Guid companyId,
        Guid systemId,
        Guid credentialReferenceId,
        CancellationToken cancellationToken)
    {
        var reference = await db.CredentialReferences.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == credentialReferenceId &&
            x.TenantId == tenantId &&
            x.CompanyId == companyId &&
            (x.SystemId == null || x.SystemId == systemId) &&
            x.Enabled, cancellationToken);

        if (reference is null)
            throw new UnauthorizedAccessException("Credential reference is missing, disabled or outside the current tenant/company/system.");

        var provider = providers.GetRequired(reference.VaultProvider);
        return await provider.ResolveAsync(reference.SecretReference, cancellationToken);
    }
}

/// <summary>
/// HashiCorp Vault KV v2 provider. The Vault token is read from an environment variable
/// or a mounted token file and is never included in logs or error messages.
/// SecretReference format: vault://mount/path/to/secret/field
/// </summary>
public sealed class HashicorpVaultSecretProvider(
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory) : ISecretVaultProvider
{
    public string ProviderKey => "hashicorp-vault";

    public async Task<SecretValue> ResolveAsync(string secretReference, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(secretReference, UriKind.Absolute, out var reference) ||
            !reference.Scheme.Equals("vault", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(reference.Host) ||
            !string.IsNullOrEmpty(reference.Query) ||
            !string.IsNullOrEmpty(reference.Fragment) ||
            !string.IsNullOrEmpty(reference.UserInfo))
            throw new InvalidOperationException("HashiCorp Vault reference must use vault://mount/path/secret/field.");

        var segments = reference.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.UnescapeDataString).ToArray();
        if (segments.Length < 2 || segments.Any(x =>
            string.IsNullOrWhiteSpace(x) || x is "." or ".." ||
            x.Any(ch => !(char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.'))))
            throw new InvalidOperationException("HashiCorp Vault reference contains an invalid path or field.");

        var mount = reference.Host;
        if (mount.Any(ch => !(char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.')))
            throw new InvalidOperationException("HashiCorp Vault mount name is invalid.");
        var field = segments[^1];
        var secretPath = string.Join('/', segments[..^1].Select(Uri.EscapeDataString));
        var relativeUri = $"/v1/{Uri.EscapeDataString(mount)}/data/{secretPath}";

        var addressText = configuration["Secrets:HashicorpVault:Address"];
        if (!Uri.TryCreate(addressText, UriKind.Absolute, out var address) ||
            (address.Scheme != Uri.UriSchemeHttps && !(address.Scheme == Uri.UriSchemeHttp && address.IsLoopback)))
            throw new InvalidOperationException("HashiCorp Vault address must be HTTPS (HTTP is allowed only for loopback development).");

        var token = ReadVaultToken();
        using var client = httpClientFactory.CreateClient("hashicorp-vault");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(address, relativeUri));
        request.Headers.TryAddWithoutValidation("X-Vault-Token", token);
        var namespaceValue = configuration["Secrets:HashicorpVault:Namespace"];
        if (!string.IsNullOrWhiteSpace(namespaceValue))
            request.Headers.TryAddWithoutValidation("X-Vault-Namespace", namespaceValue);

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"HashiCorp Vault returned HTTP {(int)response.StatusCode}.");

        if (response.Content.Headers.ContentLength is > 1024 * 1024)
            throw new InvalidOperationException("HashiCorp Vault response exceeds the 1 MiB limit.");
        await using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await responseStream.ReadAsync(chunk, cancellationToken);
            if (read == 0) break;
            if (buffer.Length + read > 1024 * 1024)
                throw new InvalidOperationException("HashiCorp Vault response exceeds the 1 MiB limit.");
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }
        CryptographicOperations.ZeroMemory(chunk);

        var payload = buffer.ToArray();
        try
        {
            using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 12 });
            if (!document.RootElement.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("data", out var secretData) ||
                !secretData.TryGetProperty(field, out var secretElement) ||
                secretElement.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                throw new InvalidOperationException("HashiCorp Vault secret field was not found.");

            var secretText = secretElement.ValueKind == JsonValueKind.String
                ? secretElement.GetString()
                : secretElement.GetRawText();
            if (string.IsNullOrEmpty(secretText))
                throw new InvalidOperationException("HashiCorp Vault secret field is empty.");
            return new SecretValue(secretText.ToCharArray());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    private string ReadVaultToken()
    {
        var environmentName = configuration["Secrets:HashicorpVault:TokenEnvironmentVariable"] ?? "VAULT_TOKEN";
        var token = Environment.GetEnvironmentVariable(environmentName);
        var tokenFile = configuration["Secrets:HashicorpVault:TokenFile"];
        if (string.IsNullOrWhiteSpace(token) && !string.IsNullOrWhiteSpace(tokenFile))
        {
            var fullPath = Path.GetFullPath(tokenFile);
            if (!File.Exists(fullPath))
                throw new InvalidOperationException("Configured HashiCorp Vault token file is not available.");
            token = File.ReadAllText(fullPath).Trim();
        }
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("HashiCorp Vault token is not configured.");
        return token;
    }
}
