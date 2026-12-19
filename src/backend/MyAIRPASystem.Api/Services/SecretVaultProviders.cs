using System.Security.Cryptography;
using System.Text;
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
