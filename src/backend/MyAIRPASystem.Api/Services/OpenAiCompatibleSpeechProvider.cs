using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace MyAIRPASystem.Api.Services;

public sealed class OpenAiCompatibleSpeechProvider : ISpeechToTextProvider, ITextToSpeechProvider
{
    private const int MaxAudioBytes = 20 * 1024 * 1024;
    private readonly HttpClient _httpClient;
    private readonly ILogger<OpenAiCompatibleSpeechProvider> _logger;
    private readonly Uri? _endpoint;
    private readonly string? _apiKey;
    private readonly string _sttModel;
    private readonly string _ttsModel;
    private readonly string _defaultVoice;

    public OpenAiCompatibleSpeechProvider(HttpClient httpClient, IConfiguration configuration, ILogger<OpenAiCompatibleSpeechProvider> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
        _apiKey = configuration["Speech:ApiKey"];
        _sttModel = configuration["Speech:SttModel"] ?? "whisper-1";
        _ttsModel = configuration["Speech:TtsModel"] ?? "tts-1";
        _defaultVoice = configuration["Speech:Voice"] ?? "alloy";
        var baseUrl = configuration["Speech:BaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return;
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
            !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
            throw new InvalidOperationException("Speech:BaseUrl 必须使用 HTTPS；仅允许通过 HTTP 访问本机回环地址。");
        _endpoint = new Uri(uri.AbsoluteUri.TrimEnd('/') + "/", UriKind.Absolute);
        var timeout = configuration.GetValue<int?>("Speech:TimeoutSeconds") ?? 90;
        _httpClient.Timeout = TimeSpan.FromSeconds(Math.Clamp(timeout, 5, 180));
    }

    public string Key => "openai-compatible-speech";
    public bool IsConfigured => _endpoint is not null;

    public async IAsyncEnumerable<SpeechRecognitionResult> TranscribeAsync(
        IAsyncEnumerable<ReadOnlyMemory<byte>> audioFrames,
        string? language,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (_endpoint is null) throw new InvalidOperationException("尚未配置 Speech:BaseUrl。");
        await using var buffer = new MemoryStream();
        await foreach (var frame in audioFrames.WithCancellation(cancellationToken))
        {
            if (buffer.Length + frame.Length > MaxAudioBytes) throw new InvalidDataException("音频大小超过 20 MB 限制。");
            await buffer.WriteAsync(frame, cancellationToken);
        }
        if (buffer.Length == 0) yield break;

        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(buffer.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/webm");
        form.Add(file, "file", "recording.webm");
        form.Add(new StringContent(_sttModel), "model");
        form.Add(new StringContent("json"), "response_format");
        if (!string.IsNullOrWhiteSpace(language)) form.Add(new StringContent(language), "language");
        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(_endpoint, "audio/transcriptions")) { Content = form };
        AddAuthorization(message);
        using var response = await _httpClient.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Speech-to-text provider returned HTTP {StatusCode}", (int)response.StatusCode);
            throw new HttpRequestException($"语音识别服务请求失败（HTTP {(int)response.StatusCode}）。");
        }
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var text = document.RootElement.TryGetProperty("text", out var textElement) ? textElement.GetString() : null;
        if (!string.IsNullOrWhiteSpace(text))
            yield return new SpeechRecognitionResult(text, language ?? "auto", true);
    }

    public async Task<Stream> SynthesizeAsync(string text, string? voice, CancellationToken cancellationToken)
    {
        if (_endpoint is null) throw new InvalidOperationException("尚未配置 Speech:BaseUrl。");
        if (string.IsNullOrWhiteSpace(text) || text.Length > 4000) throw new ArgumentException("TTS 文本必填且不能超过 4000 字。", nameof(text));
        var payload = JsonSerializer.Serialize(new
        {
            model = _ttsModel,
            input = text,
            voice = string.IsNullOrWhiteSpace(voice) ? _defaultVoice : voice,
            response_format = "mp3"
        });
        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(_endpoint, "audio/speech"))
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        AddAuthorization(message);
        using var response = await _httpClient.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Text-to-speech provider returned HTTP {StatusCode}", (int)response.StatusCode);
            throw new HttpRequestException($"语音合成服务请求失败（HTTP {(int)response.StatusCode}）。");
        }
        var audio = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        if (audio.Length == 0 || audio.Length > MaxAudioBytes) throw new InvalidDataException("语音合成返回的音频为空或超过大小限制。");
        return new MemoryStream(audio, writable: false);
    }

    private void AddAuthorization(HttpRequestMessage message)
    {
        if (!string.IsNullOrWhiteSpace(_apiKey))
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
    }
}
