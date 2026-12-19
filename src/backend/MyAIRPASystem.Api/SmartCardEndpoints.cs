using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;
using MyAIRPASystem.Api.Services;

namespace MyAIRPASystem.Api;

public static class SmartCardEndpoints
{
    public static IEndpointRouteBuilder MapSmartCardEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api/v1").RequireAuthorization();

        api.MapGet("/smartcards/certificates", async (ISmartCardCertificateProvider provider, CancellationToken ct) =>
        {
            if (!provider.IsSupported) return Results.Problem(title: "Smart-card provider unavailable", statusCode: StatusCodes.Status503ServiceUnavailable);
            try { return Results.Ok(await provider.ListCertificatesAsync(ct)); }
            catch (CryptographicException) { return Results.Problem(title: "Certificate store unavailable", statusCode: StatusCodes.Status503ServiceUnavailable); }
        }).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin", "Operator"));

        api.MapPost("/smartcards/sign", async (SmartCardSignRequest request, ClaimsPrincipal principal,
            ISmartCardCertificateProvider provider, AppDbContext db, CancellationToken ct) =>
        {
            if (!provider.IsSupported) return Results.Problem(title: "Smart-card provider unavailable", statusCode: StatusCodes.Status503ServiceUnavailable);
            if (request.TaskId == Guid.Empty || string.IsNullOrWhiteSpace(request.Thumbprint) || request.Thumbprint.Length > 128 || string.IsNullOrWhiteSpace(request.ChallengeBase64) || request.ChallengeBase64.Length > 5500)
                return Results.BadRequest(new { message = "TaskId 和证书 Thumbprint 必填" });
            byte[] challenge;
            try { challenge = Convert.FromBase64String(request.ChallengeBase64); }
            catch (FormatException) { return Results.BadRequest(new { message = "ChallengeBase64 格式错误" }); }
            if (challenge.Length is 0 or > 4096) return Results.BadRequest(new { message = "签名挑战长度必须在 1 到 4096 字节之间" });

            var tenantId = principal.GetTenantId();
            var task = await db.AutomationTasks.SingleOrDefaultAsync(x => x.Id == request.TaskId && x.TenantId == tenantId, ct);
            if (task is null) return Results.NotFound(new { message = "任务不存在" });
            var hasApprovedTask = await db.TaskApprovals.AnyAsync(x => x.TaskId == task.Id && x.TenantId == tenantId && x.Status == "Approved", ct);
            if (!hasApprovedTask) return Results.Conflict(new { message = "UKey/CA 签名必须关联已审批任务" });
            if (task.Status != "WaitingForHuman") return Results.Conflict(new { message = "任务当前不处于人工认证接管状态" });
            var activeChallenge = await db.AuthChallenges.AnyAsync(x =>
                x.TaskId == task.Id && x.TenantId == tenantId && x.Status == "WaitingForUser" && x.ExpiresAt > DateTime.UtcNow &&
                (x.Type == "UKey" || x.Type == "CA"), ct);
            if (!activeChallenge) return Results.Conflict(new { message = "任务没有待处理的 UKey/CA 认证挑战" });

            try
            {
                var signature = await provider.SignChallengeAsync(request.Thumbprint, challenge, ct);
                db.AuditEvents.Add(new AuditEvent
                {
                    TenantId = tenantId,
                    ActorUserId = principal.GetUserId(),
                    Action = "smartcard.challenge.signed",
                    ResourceType = "AutomationTask",
                    ResourceId = task.Id.ToString()
                });
                await db.SaveChangesAsync(ct);
                return Results.Ok(new { signatureBase64 = Convert.ToBase64String(signature), request.Thumbprint });
            }
            catch (CryptographicException) { return Results.Problem(title: "Smart-card signing failed", statusCode: StatusCodes.Status400BadRequest); }
            catch (InvalidOperationException ex) { return Results.Problem(title: "Smart-card signing unavailable", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest); }
        }).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin", "Operator"));

        return endpoints;
    }
}

public sealed record SmartCardSignRequest(Guid TaskId, string Thumbprint, string ChallengeBase64);
