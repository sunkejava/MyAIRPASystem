using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MyAIRPASystem.Api.Services;
using Xunit;

namespace MyAIRPASystem.Tests;

public sealed class AgentModelRouterTests
{
    [Fact]
    public async Task FailsOverToNextProviderAndPlacesFailedProviderInCooldown()
    {
        var primary = new StubProvider("primary", true, (_, _) => throw new HttpRequestException("unavailable"));
        var fallback = new StubProvider("fallback", true, (_, _) => Task.FromResult(new AgentResponse("fallback", "local-model", "{}")));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Agent:ProviderOrder:0"] = "primary",
                ["Agent:ProviderOrder:1"] = "fallback"
            }).Build();
        var router = new AgentModelRouter([fallback, primary], configuration, NullLogger<AgentModelRouter>.Instance);

        var response = await router.CompleteAsync(new AgentRequest("", []), CancellationToken.None);

        Assert.Equal("fallback", response.Provider);
        var health = router.GetHealth();
        Assert.Contains(health, x => x.Provider == "primary" && x.InCooldown);
        Assert.Contains(health, x => x.Provider == "fallback" && x.Configured && !x.InCooldown);
    }

    [Fact]
    public async Task SkipsUnconfiguredProviders()
    {
        var unconfigured = new StubProvider("offline", false, (_, _) => throw new InvalidOperationException());
        var fallback = new StubProvider("local", true, (_, _) => Task.FromResult(new AgentResponse("local", "qwen", "{}")));
        var configuration = new ConfigurationBuilder().Build();
        var router = new AgentModelRouter([unconfigured, fallback], configuration, NullLogger<AgentModelRouter>.Instance);

        var response = await router.CompleteAsync(new AgentRequest("", []), CancellationToken.None);

        Assert.Equal("local", response.Provider);
    }

    private sealed class StubProvider(
        string key,
        bool configured,
        Func<AgentRequest, CancellationToken, Task<AgentResponse>> complete) : IAgentModelProvider
    {
        public string Key => key;
        public bool IsConfigured => configured;
        public Task<AgentResponse> CompleteAsync(AgentRequest request, CancellationToken cancellationToken) =>
            complete(request, cancellationToken);
    }
}
