using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;
using MyAIRPASystem.Api.Services;

namespace MyAIRPASystem.Api;

public static class WorkflowEndpoints
{
    private static readonly HashSet<string> ChallengeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "SmsOtp", "EmailOtp", "ImageCaptcha", "SliderChallenge", "QrCode", "Totp",
        "ClientCertificate", "UsbKey", "SmartCard", "UKey", "CA", "ManualHandoff"
    };

    public static IEndpointRouteBuilder MapWorkflowEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api/v1").RequireAuthorization();

        api.MapGet("/auth-challenges", async (ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
        {
            var tenantId = principal.GetTenantId();
            var now = DateTime.UtcNow;
            var expired = await db.AuthChallenges.Where(x => x.TenantId == tenantId && x.Status == "WaitingForUser" && x.ExpiresAt <= now)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Expired"), ct);
            return Results.Ok(await db.AuthChallenges.AsNoTracking().Where(x => x.TenantId == tenantId)
                .OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(ct));
        });

        api.MapPost("/auth-challenges", async (CreateAuthChallengeRequest request, ClaimsPrincipal principal, AppDbContext db, HttpContext http, CancellationToken ct) =>
        {
            var tenantId = principal.GetTenantId();
            var userId = principal.GetUserId();
            if (!ChallengeTypes.Contains(request.Type) || string.IsNullOrWhiteSpace(request.DisplayMessage) ||
                request.DisplayMessage.Length > 500 || request.ExpiresInMinutes is < 1 or > 30)
                return Results.BadRequest(new { message = "认证类型、提示内容或有效期无效" });
            var system = await db.Systems.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == request.SystemId && x.CompanyId == request.CompanyId && x.Enabled && x.Company!.TenantId == tenantId, ct);
            if (system is null) return Results.NotFound(new { message = "企业或自动化系统不存在" });
            AutomationTask? task = null;
            if (request.TaskId.HasValue)
            {
                task = await db.AutomationTasks.SingleOrDefaultAsync(x => x.Id == request.TaskId && x.TenantId == tenantId && x.CompanyId == request.CompanyId, ct);
                if (task is null) return Results.NotFound(new { message = "关联任务不存在" });
                if (task.Status is "Succeeded" or "Failed" or "Cancelled" or "AwaitingApproval") return Results.Conflict(new { message = "当前任务状态不能创建认证挑战" });
                if (await db.TaskApprovals.AnyAsync(x => x.TaskId == task.Id && x.TenantId == tenantId && x.Status == "Pending", ct))
                    return Results.Conflict(new { message = "任务存在待处理审批，不能同时进入认证接管" });
                task.Status = "WaitingForHuman";
            }
            var challenge = new AuthChallenge
            {
                TenantId = tenantId, CompanyId = request.CompanyId, SystemId = request.SystemId, TaskId = request.TaskId,
                Type = request.Type, DisplayMessage = request.DisplayMessage.Trim(), ProviderKey = string.IsNullOrWhiteSpace(request.ProviderKey) ? "manual" : request.ProviderKey.Trim(),
                ProviderChallengeId = null,
                ExpiresAt = DateTime.UtcNow.AddMinutes(request.ExpiresInMinutes)
            };
            db.AuthChallenges.Add(challenge);
            db.AuditEvents.Add(new AuditEvent { TenantId = tenantId, ActorUserId = userId, Action = "auth_challenge.created", ResourceType = "AuthChallenge", ResourceId = challenge.Id.ToString(), IpAddress = http.Connection.RemoteIpAddress?.ToString() });
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/auth-challenges/{challenge.Id}", challenge);
        }).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin", "Operator"));

        api.MapPost("/auth-challenges/{challengeId:guid}/resolve", async (Guid challengeId, ResolveAuthChallengeRequest request, ClaimsPrincipal principal, AppDbContext db, HttpContext http, CancellationToken ct) =>
        {
            var tenantId = principal.GetTenantId();
            var challenge = await db.AuthChallenges.SingleOrDefaultAsync(x => x.Id == challengeId && x.TenantId == tenantId, ct);
            if (challenge is null) return Results.NotFound();
            if (!request.UserConfirmed) return Results.BadRequest(new { message = "必须明确确认已完成外部认证" });
            if (challenge.Status != "WaitingForUser") return Results.Conflict(new { message = "认证挑战已处理或已过期" });
            if (challenge.ExpiresAt <= DateTime.UtcNow) { challenge.Status = "Expired"; await db.SaveChangesAsync(ct); return Results.Conflict(new { message = "认证挑战已过期" }); }
            // This endpoint records a human-confirmed external login. It deliberately accepts no OTP, PIN, password or private-key material.
            challenge.Status = "Resolved";
            challenge.ResolvedAt = DateTime.UtcNow;
            challenge.ResolvedByUserId = principal.GetUserId();
            if (challenge.TaskId.HasValue)
            {
                var task = await db.AutomationTasks.SingleOrDefaultAsync(x => x.Id == challenge.TaskId && x.TenantId == tenantId, ct);
                if (task is not null && task.Status == "WaitingForHuman")
                {
                    var hasPendingApproval = await db.TaskApprovals.AnyAsync(x => x.TaskId == task.Id && x.TenantId == tenantId && x.Status == "Pending", ct);
                    task.Status = hasPendingApproval ? "AwaitingApproval" : "Queued";
                    task.LastError = null;
                }
            }
            db.AuditEvents.Add(new AuditEvent { TenantId = tenantId, ActorUserId = principal.GetUserId(), Action = "auth_challenge.resolved", ResourceType = "AuthChallenge", ResourceId = challenge.Id.ToString(), IpAddress = http.Connection.RemoteIpAddress?.ToString() });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { challenge.Id, challenge.Status, challenge.ResolvedAt, message = "已记录人工确认；外部系统会话是否有效仍需执行器验证。" });
        }).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin", "Operator"));

        api.MapPost("/auth-challenges/{challengeId:guid}/cancel", async (Guid challengeId, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
        {
            var tenantId = principal.GetTenantId();
            var challenge = await db.AuthChallenges.SingleOrDefaultAsync(x => x.Id == challengeId && x.TenantId == tenantId, ct);
            if (challenge is null) return Results.NotFound();
            if (challenge.Status != "WaitingForUser") return Results.Conflict(new { message = "只有等待中的认证挑战可以取消" });
            challenge.Status = "Cancelled";
            if (challenge.TaskId.HasValue)
            {
                var task = await db.AutomationTasks.SingleOrDefaultAsync(x => x.Id == challenge.TaskId && x.TenantId == tenantId, ct);
                if (task is not null && task.Status == "WaitingForHuman") { task.Status = "Failed"; task.LastError = "人工认证挑战已取消"; task.CompletedAt = DateTime.UtcNow; }
            }
            db.AuditEvents.Add(new AuditEvent { TenantId = tenantId, ActorUserId = principal.GetUserId(), Action = "auth_challenge.cancelled", ResourceType = "AuthChallenge", ResourceId = challenge.Id.ToString() });
            await db.SaveChangesAsync(ct);
            return Results.Ok(challenge);
        }).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin", "Operator"));

        api.MapPost("/tasks/{taskId:guid}/approvals", async (Guid taskId, RequestTaskApprovalRequest request, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
        {
            var tenantId = principal.GetTenantId();
            var task = await db.AutomationTasks.SingleOrDefaultAsync(x => x.Id == taskId && x.TenantId == tenantId, ct);
            if (task is null) return Results.NotFound();
            if (task.Status is "Running" or "Succeeded" or "Failed" or "Cancelled" or "WaitingForHuman") return Results.Conflict(new { message = "当前任务状态不允许发起审批" });
            if (await db.AuthChallenges.AnyAsync(x => x.TaskId == taskId && x.TenantId == tenantId && x.Status == "WaitingForUser" && x.ExpiresAt > DateTime.UtcNow, ct))
                return Results.Conflict(new { message = "任务存在待处理认证挑战，不能同时发起审批" });
            if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 1000) return Results.BadRequest(new { message = "审批原因必填且不能超过 1000 字" });
            if (await db.TaskApprovals.AnyAsync(x => x.TaskId == taskId && x.TenantId == tenantId && x.Status == "Pending", ct))
                return Results.Conflict(new { message = "该任务已有待处理审批" });
            var approval = new TaskApproval { TenantId = tenantId, TaskId = taskId, RequestedByUserId = principal.GetUserId(), Reason = request.Reason.Trim() };
            task.Status = "AwaitingApproval";
            db.TaskApprovals.Add(approval);
            db.AuditEvents.Add(new AuditEvent { TenantId = tenantId, ActorUserId = principal.GetUserId(), Action = "task_approval.requested", ResourceType = "TaskApproval", ResourceId = approval.Id.ToString() });
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/approvals/{approval.Id}", approval);
        }).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin", "Operator"));

        api.MapPost("/tasks/{taskId:guid}/cancel", async (Guid taskId, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var tenantId = principal.GetTenantId();
            var task = await db.AutomationTasks.SingleOrDefaultAsync(x => x.Id == taskId && x.TenantId == tenantId, ct);
            if (task is null) return Results.NotFound();
            if (task.Status is "Succeeded" or "Failed" or "Cancelled")
                return Results.Conflict(new { message = "任务已经结束，不能取消。" });

            var running = task.Status == "Running";
            task.CancelRequestedAt ??= DateTime.UtcNow;
            if (running)
            {
                task.LastError = "已请求取消，正在等待执行器安全停止。";
            }
            else
            {
                task.Status = "Cancelled";
                task.CompletedAt = DateTime.UtcNow;
                task.LeaseExpiresAt = null;
                task.LeaseId = null;
            }

            await db.AuthChallenges.Where(x => x.TaskId == taskId && x.TenantId == tenantId && x.Status == "WaitingForUser")
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Cancelled"), ct);
            var pendingApprovals = await db.TaskApprovals.Where(x => x.TaskId == taskId && x.TenantId == tenantId && x.Status == "Pending")
                .ToListAsync(ct);
            foreach (var approval in pendingApprovals)
            {
                approval.Status = "Cancelled";
                approval.DecidedAt = DateTime.UtcNow;
                approval.DecidedByUserId = principal.GetUserId();
            }

            db.AuditEvents.Add(new AuditEvent { TenantId = tenantId, ActorUserId = principal.GetUserId(), Action = "task.cancel_requested", ResourceType = "AutomationTask", ResourceId = task.Id.ToString() });
            await TaskCheckpointWriter.AppendAsync(db, task, running ? "CancellationRequested" : "CancelledBeforeExecution", task.Status, null, ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return running ? Results.Accepted($"/api/v1/tasks/{task.Id}", task) : Results.Ok(task);
        }).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin", "Operator"));

        api.MapPost("/tasks/{taskId:guid}/retry", async (Guid taskId, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
        {
            var tenantId = principal.GetTenantId();
            var task = await db.AutomationTasks.SingleOrDefaultAsync(x => x.Id == taskId && x.TenantId == tenantId, ct);
            if (task is null) return Results.NotFound();
            if (task.Status != "Failed") return Results.Conflict(new { message = "只有失败任务可以手动重试" });
            var priorApprovals = await db.TaskApprovals.Where(x => x.TaskId == taskId && x.TenantId == tenantId).ToListAsync(ct);
            var needsApproval = task.RequiresApproval || priorApprovals.Any(x => x.Status is "Pending" or "Approved");
            foreach (var prior in priorApprovals)
                if (prior.Status is "Pending" or "Approved") { prior.Status = "Superseded"; prior.DecidedAt = DateTime.UtcNow; }
            task.Status = needsApproval ? "AwaitingApproval" : task.SystemId.HasValue ? "Queued" : "WaitingForConfiguration";
            if (needsApproval)
                db.TaskApprovals.Add(new TaskApproval { TenantId = tenantId, TaskId = taskId, RequestedByUserId = principal.GetUserId(), Reason = "失败任务重新执行需要再次审批。" });
            task.AttemptCount = 0;
            task.NextAttemptAt = null;
            task.LeaseExpiresAt = null;
            task.StartedAt = null;
            task.CompletedAt = null;
            task.LastError = null;
            db.AuditEvents.Add(new AuditEvent { TenantId = tenantId, ActorUserId = principal.GetUserId(), Action = "task.retried", ResourceType = "AutomationTask", ResourceId = task.Id.ToString() });
            await db.SaveChangesAsync(ct);
            return Results.Accepted($"/api/v1/tasks/{task.Id}", task);
        }).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin", "Operator"));

        api.MapGet("/approvals", async (ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.TaskApprovals.AsNoTracking().Where(x => x.TenantId == principal.GetTenantId())
                .OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(ct)));

        api.MapPost("/approvals/{approvalId:guid}/decision", async (Guid approvalId, DecideTaskApprovalRequest request, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
        {
            if (request.Decision is not ("Approved" or "Rejected")) return Results.BadRequest(new { message = "Decision 仅允许 Approved 或 Rejected" });
            var tenantId = principal.GetTenantId();
            var approval = await db.TaskApprovals.SingleOrDefaultAsync(x => x.Id == approvalId && x.TenantId == tenantId, ct);
            if (approval is null) return Results.NotFound();
            if (approval.Status != "Pending") return Results.Conflict(new { message = "审批已处理" });
            if (approval.RequestedByUserId == principal.GetUserId()) return Results.Conflict(new { message = "申请人不能审批自己的申请" });
            var task = await db.AutomationTasks.SingleOrDefaultAsync(x => x.Id == approval.TaskId && x.TenantId == tenantId, ct);
            if (task is null) return Results.Conflict(new { message = "关联任务不存在" });
            if (request.Decision == "Approved" && task.AgentPlanId.HasValue)
            {
                var planIsValid = await db.AgentPlans.AnyAsync(x =>
                    x.Id == task.AgentPlanId && x.TenantId == tenantId &&
                    x.Status == "TaskCreated" && x.ExpiresAt > DateTime.UtcNow, ct);
                if (!planIsValid)
                    return Results.Conflict(new { message = "Agent plan has expired or is no longer valid; generate a new plan before approval." });
            }
            approval.Status = request.Decision;
            approval.DecidedByUserId = principal.GetUserId();
            approval.DecidedAt = DateTime.UtcNow;
            approval.DecisionNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim()[..Math.Min(request.Note.Trim().Length, 1000)];
            if (request.Decision == "Approved") { task.Status = "Queued"; task.LastError = null; task.CompletedAt = null; }
            else { task.Status = "Failed"; task.LastError = "审批未通过"; task.CompletedAt = DateTime.UtcNow; }
            db.AuditEvents.Add(new AuditEvent { TenantId = tenantId, ActorUserId = principal.GetUserId(), Action = $"task_approval.{request.Decision.ToLowerInvariant()}", ResourceType = "TaskApproval", ResourceId = approval.Id.ToString() });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { approval.Id, approval.Status, approval.DecidedAt, TaskStatus = task.Status });
        }).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin"));

        api.MapGet("/credential-references", async (ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.CredentialReferences.AsNoTracking().Where(x => x.TenantId == principal.GetTenantId())
                .Select(x => new CredentialReferenceSummary(x.Id, x.CompanyId, x.SystemId, x.Name, x.CredentialType, x.VaultProvider, x.Enabled, x.CreatedAt))
                .OrderBy(x => x.Name).ToListAsync(ct)));

        api.MapPost("/credential-references", async (CreateCredentialReferenceRequest request, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
        {
            var tenantId = principal.GetTenantId();
            if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.CredentialType) ||
                string.IsNullOrWhiteSpace(request.VaultProvider) || string.IsNullOrWhiteSpace(request.SecretReference))
                return Results.BadRequest(new { message = "凭据名称、类型、Vault 提供方和引用必填" });
            if (!Uri.TryCreate(request.SecretReference, UriKind.Absolute, out var secretUri) ||
                !new[] { "vault", "azure-keyvault", "aws-secretsmanager", "op", "1password", "gcp-secretmanager", "env", "file" }.Contains(secretUri.Scheme, StringComparer.OrdinalIgnoreCase) ||
                !string.IsNullOrEmpty(secretUri.UserInfo) || !string.IsNullOrEmpty(secretUri.Query) ||
                !string.IsNullOrEmpty(secretUri.Fragment) || request.SecretReference.Length > 500)
                return Results.BadRequest(new { message = "SecretReference 必须是受支持的 Vault URI，不能包含 userinfo、query 或 fragment；禁止提交明文密码、PIN、验证码或密钥" });
            if ((request.VaultProvider.Equals("environment", StringComparison.OrdinalIgnoreCase) && !secretUri.Scheme.Equals("env", StringComparison.OrdinalIgnoreCase)) ||
                (request.VaultProvider.Equals("mounted-file", StringComparison.OrdinalIgnoreCase) && !secretUri.Scheme.Equals("file", StringComparison.OrdinalIgnoreCase)) ||
                (request.VaultProvider.Equals("hashicorp-vault", StringComparison.OrdinalIgnoreCase) && !secretUri.Scheme.Equals("vault", StringComparison.OrdinalIgnoreCase)))
                return Results.BadRequest(new { message = "environment 提供方必须使用 env://，mounted-file 提供方必须使用 file:///。" });
            if (!await db.Companies.AnyAsync(x => x.Id == request.CompanyId && x.TenantId == tenantId, ct)) return Results.NotFound(new { message = "企业不存在" });
            if (request.SystemId.HasValue && !await db.Systems.AnyAsync(x => x.Id == request.SystemId && x.CompanyId == request.CompanyId, ct))
                return Results.BadRequest(new { message = "系统不属于指定企业" });
            var item = new CredentialReference { TenantId = tenantId, CompanyId = request.CompanyId, SystemId = request.SystemId,
                Name = request.Name.Trim(), CredentialType = request.CredentialType.Trim(), VaultProvider = request.VaultProvider.Trim(), SecretReference = request.SecretReference.Trim() };
            db.CredentialReferences.Add(item);
            db.AuditEvents.Add(new AuditEvent { TenantId = tenantId, ActorUserId = principal.GetUserId(), Action = "credential_reference.created", ResourceType = "CredentialReference", ResourceId = item.Id.ToString() });
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/credential-references/{item.Id}",
                new CredentialReferenceSummary(item.Id, item.CompanyId, item.SystemId, item.Name, item.CredentialType, item.VaultProvider, item.Enabled, item.CreatedAt));
        }).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin"));

        return endpoints;
    }
}

internal static class WorkflowPrincipalExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : throw new UnauthorizedAccessException("Token 缺少用户声明");
}

public sealed record CreateAuthChallengeRequest(Guid CompanyId, Guid SystemId, Guid? TaskId, string Type, string DisplayMessage, string? ProviderKey, int ExpiresInMinutes = 10);
public sealed record ResolveAuthChallengeRequest(bool UserConfirmed);
public sealed record RequestTaskApprovalRequest(string Reason);
public sealed record DecideTaskApprovalRequest(string Decision, string? Note);
public sealed record CreateCredentialReferenceRequest(Guid CompanyId, Guid? SystemId, string Name, string CredentialType, string VaultProvider, string SecretReference);
public sealed record CredentialReferenceSummary(Guid Id, Guid CompanyId, Guid? SystemId, string Name, string CredentialType, string VaultProvider, bool Enabled, DateTime CreatedAt);
