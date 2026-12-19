using System.Collections.Concurrent;
using System.Text.Json;

namespace MyAIRPASystem.Api.Services;

public sealed record AgentProviderHealth(string Provider, bool Configured, bool InCooldown, DateTime? RetryAfterUtc);

public interface IAgentModelRouter
{
    bool IsConfigured { get; }
    IReadOnlyList<AgentProviderHealth> GetHealth();
    Task<AgentResponse> CompleteAsync(AgentRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Ordered provider router with a short per-provider cooldown. It fails over only on
/// transport/provider failures; invalid model output is rejected by the plan validator.
/// </summary>
public sealed class AgentModelRouter(
    IEnumerable<IAgentModelProvider> providers,
    IConfiguration configuration,
    ILogger<AgentModelRouter> logger) : IAgentModelRouter
{
    private static readonly TimeSpan FailureCooldown = TimeSpan.FromSeconds(30);
    private readonly ConcurrentDictionary<string, DateTime> _cooldowns = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyList<IAgentModelProvider> _orderedProviders = OrderProviders(providers, configuration);

    public bool IsConfigured => _orderedProviders.Any(x => x.IsConfigured);

    public IReadOnlyList<AgentProviderHealth> GetHealth()
    {
        var now = DateTime.UtcNow;
        return _orderedProviders.Select(provider =>
        {
            var cooling = _cooldowns.TryGetValue(provider.Key, out var retryAt) && retryAt > now;
            return new AgentProviderHealth(provider.Key, provider.IsConfigured, cooling, cooling ? retryAt : null);
        }).ToArray();
    }

    public async Task<AgentResponse> CompleteAsync(AgentRequest request, CancellationToken cancellationToken)
    {
        var attempted = new List<string>();
        foreach (var provider in _orderedProviders)
        {
            if (!provider.IsConfigured) continue;
            if (_cooldowns.TryGetValue(provider.Key, out var retryAt) && retryAt > DateTime.UtcNow)
                continue;

            attempted.Add(provider.Key);
            try
            {
                var response = await provider.CompleteAsync(request, cancellationToken);
                _cooldowns.TryRemove(provider.Key, out _);
                return response;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TimeoutException or TaskCanceledException or InvalidDataException or JsonException)
            {
                _cooldowns[provider.Key] = DateTime.UtcNow.Add(FailureCooldown);
                logger.LogWarning("Agent provider {Provider} failed with {FailureType}; trying the next configured provider",
                    provider.Key, ex.GetType().Name);
            }
        }

        var detail = attempted.Count == 0 ? "No configured provider is available." : $"Providers attempted: {string.Join(", ", attempted)}.";
        throw new HttpRequestException($"All configured Agent providers failed. {detail}");
    }

    private static IReadOnlyList<IAgentModelProvider> OrderProviders(
        IEnumerable<IAgentModelProvider> providers,
        IConfiguration configuration)
    {
        var all = providers.ToArray();
        var configuredOrder = configuration.GetSection("Agent:ProviderOrder").Get<string[]>() ?? [];
        if (configuredOrder.Length == 0) return all;
        var rank = configuredOrder.Select((key, index) => (key, index))
            .ToDictionary(x => x.key, x => x.index, StringComparer.OrdinalIgnoreCase);
        return all.OrderBy(x => rank.TryGetValue(x.Key, out var index) ? index : int.MaxValue).ToArray();
    }
}
