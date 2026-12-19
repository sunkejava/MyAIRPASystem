using System.Runtime.CompilerServices;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;
using MyAIRPASystem.Api.Services;

namespace MyAIRPASystem.Api;

public static class VoiceEndpoints
{
    private const long MaxAudioBytes = 20 * 1024 * 1024;

    public static IEndpointRouteBuilder MapVoiceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api/v1").RequireAuthorization();

        api.MapPost("/voice/transcriptions", async (HttpRequest request, ClaimsPrincipal principal,
            ISpeechToTextProvider provider, AppDbContext db, CancellationToken ct) =>
        {
            if (!provider.IsConfigured) return Results.Problem(title: "Speech provider is not configured", statusCode: StatusCodes.Status503ServiceUnavailable);
            if (request.ContentLength is > MaxAudioBytes) return Results.BadRequest(new { message = "音频不能超过 20 MB" });
            if (request.ContentType is null || !request.ContentType.StartsWith("audio/webm", StringComparison.OrdinalIgnoreCase))
                return Results.BadRequest(new { message = "仅支持 audio/webm 音频流" });
            var segments = new List<SpeechRecognitionResult>();
            try
            {
                await foreach (var segment in provider.TranscribeAsync(ReadFramesAsync(request.Body, ct), "zh", ct))
                    segments.Add(segment);
            }
            catch (InvalidDataException ex) { return Results.BadRequest(new { message = ex.Message }); }
            db.AuditEvents.Add(new AuditEvent { TenantId = principal.GetTenantId(), ActorUserId = principal.GetUserId(), Action = "voice.transcription", ResourceType = "VoiceRequest", ResourceId = Guid.NewGuid().ToString() });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { text = string.Join(" ", segments.Select(x => x.Text)), segments, isFinal = true });
        }).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin", "Operator"));

        api.MapPost("/voice/speech", async (SynthesizeSpeechRequest request, ClaimsPrincipal principal,
            ITextToSpeechProvider provider, AppDbContext db, CancellationToken ct) =>
        {
            if (!provider.IsConfigured) return Results.Problem(title: "Speech provider is not configured", statusCode: StatusCodes.Status503ServiceUnavailable);
            if (string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > 4000)
                return Results.BadRequest(new { message = "语音文本必填且不能超过 4000 字" });
            try
            {
                var audio = await provider.SynthesizeAsync(request.Text, request.Voice, ct);
                db.AuditEvents.Add(new AuditEvent { TenantId = principal.GetTenantId(), ActorUserId = principal.GetUserId(), Action = "voice.synthesis", ResourceType = "VoiceRequest", ResourceId = Guid.NewGuid().ToString() });
                await db.SaveChangesAsync(ct);
                return Results.File(audio, "audio/mpeg");
            }
            catch (HttpRequestException) { return Results.Problem(title: "Speech provider unavailable", statusCode: StatusCodes.Status502BadGateway); }
        }).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin", "Operator"));

        return endpoints;
    }

    private static async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadFramesAsync(
        Stream stream, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0) yield break;
            yield return buffer.AsMemory(0, read).ToArray();
        }
    }
}

public sealed record SynthesizeSpeechRequest(string Text, string? Voice);
