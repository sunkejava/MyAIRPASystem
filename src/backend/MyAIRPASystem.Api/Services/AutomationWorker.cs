using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api;
using MyAIRPASystem.Api.Data;

namespace MyAIRPASystem.Api.Services;

public sealed class AutomationWorker(
    IServiceScopeFactory scopeFactory,
    IAutomationAdapterRegistry adapters,
    IHubContext<TaskHub> hubContext,
    ILogger<AutomationWorker> logger,
    IConfiguration configuration) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await ProcessBatchAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Automation worker loop failed"); }
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }

    private async Task ProcessBatchAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await RecoverExpiredLeasesAsync(db, ct);
        var now = DateTime.UtcNow;
        var ids = await db.AutomationTasks.AsNoTracking()
            .Where(x => x.Status == "Queued" && (x.NextAttemptAt == null || x.NextAttemptAt <= now))
            .OrderBy(x => x.CreatedAt).Select(x => x.Id).Take(10).ToListAsync(ct);

        foreach (var id in ids)
        {
            now = DateTime.UtcNow;
            var leaseId = Guid.NewGuid();
            var claimed = await db.AutomationTasks.Where(x => x.Id == id && x.Status == "Queued" &&
                    (x.NextAttemptAt == null || x.NextAttemptAt <= now))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Status, "Running")
                    .SetProperty(x => x.StartedAt, now)
                    .SetProperty(x => x.LeaseExpiresAt, now.AddMinutes(5))
                    .SetProperty(x => x.LeaseId, (Guid?)leaseId)
                    .SetProperty(x => x.AttemptCount, x => x.AttemptCount + 1)
                    .SetProperty(x => x.NextAttemptAt, (DateTime?)null)
                    .SetProperty(x => x.LastError, (string?)null), ct);
            if (claimed == 0) continue;

            var task = await db.AutomationTasks.SingleAsync(x => x.Id == id, ct);
            if (task.LeaseId != leaseId || task.Status != "Running") continue;
            await TaskCheckpointWriter.AppendAsync(db, task, "ExecutionStarted", "Running", null, ct);
            await db.SaveChangesAsync(ct);
            await PublishTaskUpdateAsync(task, ct);
            if (!task.SystemId.HasValue)
            {
                task.Status = "WaitingForConfiguration";
                task.LastError = "尚未选择企业自动化系统，请配置系统后重新入队。";
                task.StartedAt = null;
                task.LeaseExpiresAt = null;
                task.LeaseId = null;
                await TaskCheckpointWriter.AppendAsync(db, task, "WaitingForConfiguration", task.Status, null, ct);
                await db.SaveChangesAsync(ct);
                await PublishTaskUpdateAsync(task, ct);
                continue;
            }

            var system = await db.Systems.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == task.SystemId.Value && x.CompanyId == task.CompanyId && x.Enabled, ct);
            if (system is null || !adapters.TryGet(system.AdapterKey, out var adapter))
            {
                task.Status = "Failed";
                task.LastError = system is null ? "自动化系统不存在或已停用。" : $"未注册适配器：{system.AdapterKey}";
                task.CompletedAt = DateTime.UtcNow;
                task.LeaseExpiresAt = null;
                task.LeaseId = null;
                await TaskCheckpointWriter.AppendAsync(db, task, "AdapterUnavailable", task.Status, null, ct);
                await db.SaveChangesAsync(ct);
                await PublishTaskUpdateAsync(task, ct);
                continue;
            }

            try
            {
                AutomationExecutionResult result;
                using var executionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                using var monitorCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var cancellationMonitor = MonitorCancellationAsync(task.Id, task.TenantId, leaseId, executionCts, monitorCts.Token);
                try
                {
                    var credentialResolver = scope.ServiceProvider.GetRequiredService<ICredentialResolver>();
                    result = await adapter.ExecuteAsync(
                        new AutomationExecutionContext(task.TenantId, task.CompanyId, system.Id, task.Id, task.TraceId, task.Instruction,
                            await db.TaskApprovals.AnyAsync(x => x.TaskId == task.Id && x.TenantId == task.TenantId && x.Status == "Approved", ct),
                            system.ConfigurationJson, credentialResolver, new DatabaseExecutionCheckpointSink(db)), executionCts.Token);
                    executionCts.Token.ThrowIfCancellationRequested();
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested && executionCts.IsCancellationRequested)
                {
                    await db.Entry(task).ReloadAsync(ct);
                    if (task.LeaseId != leaseId) continue;
                    task.Status = "Cancelled";
                    task.CompletedAt = DateTime.UtcNow;
                    task.LeaseExpiresAt = null;
                    task.LeaseId = null;
                    task.LastError = "任务已按用户请求取消。";
                    await TaskCheckpointWriter.AppendAsync(db, task, "ExecutionCancelled", task.Status, null, ct);
                    await db.SaveChangesAsync(ct);
                    await PublishTaskUpdateAsync(task, ct);
                    continue;
                }
                finally
                {
                    monitorCts.Cancel();
                    try { await cancellationMonitor; }
                    catch (OperationCanceledException) when (monitorCts.IsCancellationRequested) { }
                }
                await db.Entry(task).ReloadAsync(ct);
                if (task.LeaseId != leaseId) continue;
                if (task.CancelRequestedAt is not null)
                {
                    task.Status = "Cancelled";
                    task.CompletedAt = DateTime.UtcNow;
                    task.LeaseExpiresAt = null;
                    task.LeaseId = null;
                    task.LastError = "任务已按用户请求取消。";
                    await TaskCheckpointWriter.AppendAsync(db, task, "ExecutionCancelled", task.Status, null, ct);
                    await db.SaveChangesAsync(ct);
                    await PublishTaskUpdateAsync(task, ct);
                    continue;
                }
                task.Status = result.Status is "Succeeded" or "WaitingForHuman" or "AwaitingApproval" or "Failed" ? result.Status : "Failed";
                task.ResultJson = result.ResultJson;
                await ArtifactCatalog.RegisterFromResultAsync(db, task, result.ResultJson, configuration["Browser:ArtifactsPath"] ?? "artifacts/browser", ct);
                task.LastError = result.Error;
                task.LeaseExpiresAt = null;
                task.LeaseId = null;
                if (task.Status == "Succeeded" || task.Status == "Failed") task.CompletedAt = DateTime.UtcNow;
                if (task.Status is "WaitingForHuman" or "AwaitingApproval") { task.StartedAt = null; task.AttemptCount = Math.Max(0, task.AttemptCount - 1); }
                if (task.Status == "AwaitingApproval" && !await db.TaskApprovals.AnyAsync(x => x.TaskId == task.Id && x.TenantId == task.TenantId && x.Status == "Pending", ct))
                {
                    db.TaskApprovals.Add(new TaskApproval
                    {
                        TenantId = task.TenantId,
                        TaskId = task.Id,
                        RequestedByUserId = task.CreatedByUserId,
                        Reason = result.Error ?? "执行计划包含需要人工审批的高风险操作。"
                    });
                    db.AuditEvents.Add(new AuditEvent { TenantId = task.TenantId, Action = "task_approval.automatically_requested", ResourceType = "AutomationTask", ResourceId = task.Id.ToString() });
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Task {TaskId} failed. TraceId={TraceId}", task.Id, task.TraceId);
                await db.Entry(task).ReloadAsync(ct);
                if (task.LeaseId != leaseId) continue;
                task.LeaseExpiresAt = null;
                task.LeaseId = null;
                if (task.AttemptCount < task.MaxAttempts)
                {
                    task.Status = "Queued";
                    task.StartedAt = null;
                    task.NextAttemptAt = DateTime.UtcNow.AddSeconds(Math.Min(60, Math.Pow(2, task.AttemptCount)));
                    task.LastError = "执行器暂时不可用，任务已安排自动重试。";
                }
                else
                {
                    task.Status = "Failed";
                    task.LastError = "执行器多次失败，请通过 TraceId 查看受控日志。";
                    task.CompletedAt = DateTime.UtcNow;
                }
            }
            var checkpointStage = task.Status == "Queued" ? "ExecutionRetryScheduled" : task.Status == "Failed" ? "ExecutionFailed" : "AdapterResult";
            await TaskCheckpointWriter.AppendAsync(db, task, checkpointStage, task.Status, task.ResultJson, ct);
            await db.SaveChangesAsync(ct);
            await PublishTaskUpdateAsync(task, ct);
        }
    }

    private async Task MonitorCancellationAsync(Guid taskId, Guid tenantId, Guid leaseId, CancellationTokenSource executionCts, CancellationToken monitorToken)
    {
        var lastHeartbeat = DateTime.UtcNow;
        while (!monitorToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var current = await db.AutomationTasks.AsNoTracking()
                    .Where(x => x.Id == taskId && x.TenantId == tenantId)
                    .Select(x => new { x.Status, x.LeaseId, x.CancelRequestedAt })
                    .SingleOrDefaultAsync(monitorToken);
                if (current is null || current.Status != "Running" || current.LeaseId != leaseId)
                {
                    executionCts.Cancel();
                    return;
                }
                if (current.CancelRequestedAt is not null)
                {
                    executionCts.Cancel();
                    return;
                }

                if (DateTime.UtcNow - lastHeartbeat >= TimeSpan.FromSeconds(30))
                {
                    var now = DateTime.UtcNow;
                    var renewed = await db.AutomationTasks
                        .Where(x => x.Id == taskId && x.TenantId == tenantId && x.Status == "Running" && x.LeaseId == leaseId)
                        .ExecuteUpdateAsync(update => update.SetProperty(x => x.LeaseExpiresAt, now.AddMinutes(5)), monitorToken);
                    if (renewed == 0)
                    {
                        executionCts.Cancel();
                        return;
                    }
                    lastHeartbeat = now;
                }
            }
            catch (OperationCanceledException) when (monitorToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not poll cancellation state or renew lease for task {TaskId}", taskId);
            }
            await Task.Delay(TimeSpan.FromSeconds(1), monitorToken);
        }
    }

    private Task PublishTaskUpdateAsync(AutomationTask task, CancellationToken ct) =>
        hubContext.Clients.Group(TaskHub.GroupName(task.TenantId)).SendAsync("taskUpdated", new
        {
            taskId = task.Id,
            task.Status,
            task.TraceId,
            updatedAt = DateTime.UtcNow
        }, ct);

    private static async Task RecoverExpiredLeasesAsync(AppDbContext db, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        await db.AutomationTasks.Where(x => x.Status == "Running" && x.LeaseExpiresAt != null && x.LeaseExpiresAt <= now && x.AttemptCount < x.MaxAttempts)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, "Queued")
                .SetProperty(x => x.StartedAt, (DateTime?)null)
                 .SetProperty(x => x.LeaseExpiresAt, (DateTime?)null)
                .SetProperty(x => x.LeaseId, (Guid?)null)
                .SetProperty(x => x.NextAttemptAt, now.AddSeconds(5))
                .SetProperty(x => x.LastError, "Worker 租约超时，任务已恢复到队列。"), ct);
        await db.AutomationTasks.Where(x => x.Status == "Running" && x.LeaseExpiresAt != null && x.LeaseExpiresAt <= now && x.AttemptCount >= x.MaxAttempts)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, "Failed")
                .SetProperty(x => x.CompletedAt, now)
                 .SetProperty(x => x.LeaseExpiresAt, (DateTime?)null)
                .SetProperty(x => x.LeaseId, (Guid?)null)
                .SetProperty(x => x.LastError, "Worker 租约多次超时，任务已终止。"), ct);
    }
}
