using System.Text.Json;
using MyAIRPASystem.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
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
    [Fact]
    public void AgentProviderRejectsNonLoopbackPlainHttpEndpoints()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Agent:BaseUrl"] = "http://model.example.com/v1"
            }).Build();

        Assert.Throws<InvalidOperationException>(() =>
            new OpenAiCompatibleAgentProvider(new HttpClient(), configuration, NullLogger<OpenAiCompatibleAgentProvider>.Instance));
    }

    [Fact]
    public void AgentProviderAcceptsLoopbackHttpForLocalModels()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Agent:BaseUrl"] = "http://127.0.0.1:8888/v1",
                ["Agent:Model"] = "local-test-model"
            }).Build();

        var provider = new OpenAiCompatibleAgentProvider(new HttpClient(), configuration, NullLogger<OpenAiCompatibleAgentProvider>.Instance);

        Assert.True(provider.IsConfigured);
        Assert.Equal("openai-compatible-primary", provider.Key);
    }

    [Fact]
    public void SpeechProviderRejectsNonLoopbackPlainHttpEndpoints()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Speech:BaseUrl"] = "http://speech.example.com/v1"
            }).Build();

        Assert.Throws<InvalidOperationException>(() =>
            new OpenAiCompatibleSpeechProvider(new HttpClient(), configuration, NullLogger<OpenAiCompatibleSpeechProvider>.Instance));
    }

    [Fact]
    public void SpeechProviderAcceptsLoopbackHttpForLocalSpeechServices()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Speech:BaseUrl"] = "http://127.0.0.1:8889/v1"
            }).Build();

        var provider = new OpenAiCompatibleSpeechProvider(new HttpClient(), configuration, NullLogger<OpenAiCompatibleSpeechProvider>.Instance);

        Assert.True(provider.IsConfigured);
        Assert.Equal("openai-compatible-speech", provider.Key);
    }

    [Fact]
    public async Task UnsupportedSmartCardProviderDoesNotPretendToSign()
    {
        var provider = new UnsupportedSmartCardCertificateProvider();

        Assert.False(provider.IsSupported);
        await Assert.ThrowsAsync<PlatformNotSupportedException>(() =>
            provider.ListCertificatesAsync(CancellationToken.None));
        await Assert.ThrowsAsync<PlatformNotSupportedException>(() =>
            provider.SignChallengeAsync("thumbprint", new byte[] { 1, 2, 3 }, CancellationToken.None));
    }

    [Fact]
    public void AdapterConfigurationValidatorRejectsSecretFieldsAndExtractsCredentialReferences()
    {
        Assert.False(AdapterConfigurationValidator.TryNormalize(
            """{"api_key":"do-not-store"}""", out _, out _, out _));

        var credentialId = Guid.NewGuid();
        var configurationJson = System.Text.Json.JsonSerializer.Serialize(new
        {
            baseUrl = "https://portal.example.test",
            credentialReferenceId = credentialId
        });
        Assert.True(AdapterConfigurationValidator.TryNormalize(
            configurationJson, out var normalized, out var references, out var error));
        Assert.Null(error);
        Assert.Contains(credentialId, references);
        Assert.Contains("baseUrl", normalized);
    }

}
