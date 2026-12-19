using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace MyAIRPASystem.Api.Services;

public sealed class OpenAiCompatibleAgentProvider : IAgentModelProvider
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<OpenAiCompatibleAgentProvider> _logger;
    private readonly Uri? _endpoint;
    private readonly string _model;
    private readonly string _key;
    private readonly string? _apiKey;

    public OpenAiCompatibleAgentProvider(HttpClient httpClient, IConfiguration configuration, ILogger<OpenAiCompatibleAgentProvider> logger, string sectionName = "Agent")
    {
        _httpClient = httpClient;
        _logger = logger;
        _key = configuration[$"{sectionName}:Key"] ??
            (sectionName == "Agent" ? "openai-compatible-primary" : sectionName.Replace(':', '-').ToLowerInvariant());
        var configuredModel = configuration[$"{sectionName}:Model"];
        _model = !string.IsNullOrWhiteSpace(configuredModel) ? configuredModel : configuration["Agent:Model"] ?? "qwen3.8-27b";
        _apiKey = configuration[$"{sectionName}:ApiKey"];
        var baseUrl = configuration[$"{sectionName}:BaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return;
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
            !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
            throw new InvalidOperationException("Agent:BaseUrl 必须使用 HTTPS；仅允许通过 HTTP 访问本机回环地址。");
        _endpoint = new Uri(uri.AbsoluteUri.TrimEnd('/') + "/", UriKind.Absolute);
        var timeout = configuration.GetValue<int?>($"{sectionName}:TimeoutSeconds") ??
            configuration.GetValue<int?>("Agent:TimeoutSeconds") ?? 60;
        _httpClient.Timeout = TimeSpan.FromSeconds(Math.Clamp(timeout, 5, 180));
    }

    public string Key => _key;
    public bool IsConfigured => _endpoint is not null;

    public async Task<AgentResponse> CompleteAsync(AgentRequest request, CancellationToken cancellationToken)
    {
        if (_endpoint is null) throw new InvalidOperationException("尚未配置 Agent:BaseUrl。");
        var payload = JsonSerializer.Serialize(new
        {
            model = string.IsNullOrWhiteSpace(request.Model) ? _model : request.Model,
            messages = request.Messages.Select(x => new { role = x.Role, content = x.Content }),
            temperature = request.Temperature,
            max_tokens = request.MaxOutputTokens
        });
        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(_endpoint, "chat/completions"))
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(_apiKey))
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

        using var response = await _httpClient.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Agent provider {Provider} returned HTTP {StatusCode}", Key, (int)response.StatusCode);
            throw new HttpRequestException($"模型服务请求失败（HTTP {(int)response.StatusCode}）。");
        }
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var content = document.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        if (string.IsNullOrWhiteSpace(content)) throw new InvalidDataException("模型服务没有返回文本内容。");
        return new AgentResponse(Key, string.IsNullOrWhiteSpace(request.Model) ? _model : request.Model, content);
    }
}
