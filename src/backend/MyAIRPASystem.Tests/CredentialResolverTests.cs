using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MyAIRPASystem.Api.Data;
using MyAIRPASystem.Api.Services;
using Xunit;

namespace MyAIRPASystem.Tests;

public sealed class CredentialResolverTests
{
    [Fact]
    public async Task EnvironmentSecretIsDisposableAndNeverStringifiesItsValue()
    {
        var name = "MYAIRPA_TEST_SECRET_" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        Environment.SetEnvironmentVariable(name, "sensitive-test-value");
        try
        {
            using var secret = await new EnvironmentSecretVaultProvider().ResolveAsync($"env://{name}", CancellationToken.None);
            Assert.Equal("sensitive-test-value", new string(secret.Value.Span));
            Assert.Equal("[REDACTED]", secret.ToString());
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Fact]
    public async Task MountedFileProviderRestrictsPathsToConfiguredSecretRoot()
    {
        using var temp = new TemporaryDirectory();
        var file = Path.Combine(temp.Path, "tenant", "portal-password");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "mounted-secret-value\n");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Secrets:MountedFilesRoot"] = temp.Path })
            .Build();
        var provider = new MountedFileSecretVaultProvider(configuration);

        using var secret = await provider.ResolveAsync("file:///tenant/portal-password", CancellationToken.None);
        Assert.Equal("mounted-secret-value", new string(secret.Value.Span));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.ResolveAsync("file:///../outside-secret", CancellationToken.None));
    }

    [Fact]
    public async Task HashicorpVaultProviderResolvesKvV2FieldWithoutLoggingToken()
    {
        var tokenName = "MYAIRPA_VAULT_TOKEN_" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        Environment.SetEnvironmentVariable(tokenName, "vault-token-never-log");
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"data":{"data":{"password":"vault-secret-value"}}}""")
        });
        var factory = new StubHttpClientFactory(handler);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Secrets:HashicorpVault:Address"] = "https://vault.example.test",
            ["Secrets:HashicorpVault:TokenEnvironmentVariable"] = tokenName,
            ["Secrets:HashicorpVault:Namespace"] = "tenant-a"
        }).Build();
        try
        {
            using var secret = await new HashicorpVaultSecretProvider(configuration, factory)
                .ResolveAsync("vault://secret/tenant-a/company-a/portal/password", CancellationToken.None);

            Assert.Equal("vault-secret-value", new string(secret.Value.Span));
            Assert.Equal("/v1/secret/data/tenant-a/company-a/portal", handler.LastUri!.AbsolutePath);
            Assert.Equal("vault-token-never-log", handler.LastVaultToken);
            Assert.Equal("tenant-a", handler.LastNamespace);
        }
        finally
        {
            Environment.SetEnvironmentVariable(tokenName, null);
        }
    }

    [Fact]
    public async Task CredentialResolverRejectsReferencesOutsideTenantAndCompany()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var tenantId = Guid.NewGuid();
        var companyId = Guid.NewGuid();
        var systemId = Guid.NewGuid();
        var name = "MYAIRPA_TEST_CREDENTIAL_" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        Environment.SetEnvironmentVariable(name, "credential-value");
        try
        {
            var reference = new CredentialReference
            {
                TenantId = tenantId,
                CompanyId = companyId,
                SystemId = systemId,
                Name = "Portal",
                CredentialType = "Password",
                VaultProvider = "environment",
                SecretReference = $"env://{name}"
            };
            db.CredentialReferences.Add(reference);
            await db.SaveChangesAsync();
            var registry = new SecretVaultProviderRegistry([new EnvironmentSecretVaultProvider()]);
            var resolver = new CredentialResolver(db, registry);

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                resolver.ResolveAsync(Guid.NewGuid(), companyId, systemId, reference.Id, CancellationToken.None));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                resolver.ResolveAsync(tenantId, Guid.NewGuid(), systemId, reference.Id, CancellationToken.None));

            using var secret = await resolver.ResolveAsync(tenantId, companyId, systemId, reference.Id, CancellationToken.None);
            Assert.Equal("credential-value", new string(secret.Value.Span));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public Uri? LastUri { get; private set; }
        public string? LastVaultToken { get; private set; }
        public string? LastNamespace { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            LastVaultToken = request.Headers.TryGetValues("X-Vault-Token", out var token) ? token.Single() : null;
            LastNamespace = request.Headers.TryGetValues("X-Vault-Namespace", out var ns) ? ns.Single() : null;
            return Task.FromResult(respond(request));
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() { try { Directory.Delete(Path, recursive: true); } catch (IOException) { } }
    }
}
