using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;

namespace MyAIRPASystem.Api.Services;

public sealed class AutomationWorker(
    IServiceScopeFactory scopeFactory,
    IAutomationAdapterRegistry adapters,
    ILogger<AutomationWorker> logger) : BackgroundService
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
        var ids = await db.AutomationTasks.AsNoTracking()
            .Where(x => x.Status == "Queued")
            .OrderBy(x => x.CreatedAt).Select(x => x.Id).Take(10).ToListAsync(ct);

        foreach (var id in ids)
        {
            var now = DateTime.UtcNow;
            var claimed = await db.AutomationTasks.Where(x => x.Id == id && x.Status == "Queued")
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Status, "Running")
                    .SetProperty(x => x.StartedAt, now)
                    .SetProperty(x => x.AttemptCount, x => x.AttemptCount + 1)
                    .SetProperty(x => x.LastError, (string?)null), ct);
            if (claimed == 0) continue;

            var task = await db.AutomationTasks.SingleAsync(x => x.Id == id, ct);
            if (!task.SystemId.HasValue)
            {
                task.Status = "WaitingForConfiguration";
                task.LastError = "尚未选择企业自动化系统，请配置系统后重新入队。";
                task.StartedAt = null;
                await db.SaveChangesAsync(ct);
                continue;
            }

            var system = await db.Systems.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == task.SystemId.Value && x.CompanyId == task.CompanyId && x.Enabled, ct);
            if (system is null || !adapters.TryGet(system.AdapterKey, out var adapter))
            {
                task.Status = "Failed";
                task.LastError = system is null ? "自动化系统不存在或已停用。" : $"未注册适配器：{system.AdapterKey}";
                task.CompletedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                continue;
            }

            try
            {
                var result = await adapter.ExecuteAsync(
                    new AutomationExecutionContext(task.TenantId, task.CompanyId, system.Id, task.Id, task.TraceId, task.Instruction), ct);
                task.Status = result.Status is "Succeeded" or "WaitingForHuman" or "Failed" ? result.Status : "Failed";
                task.ResultJson = result.ResultJson;
                task.LastError = result.Error;
                if (task.Status is "Succeeded" or "Failed") task.CompletedAt = DateTime.UtcNow;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Task {TaskId} failed. TraceId={TraceId}", task.Id, task.TraceId);
                task.Status = "Failed";
                task.LastError = "执行器发生异常，请通过 TraceId 查看受控日志。";
                task.CompletedAt = DateTime.UtcNow;
            }
            await db.SaveChangesAsync(ct);
        }
    }
}
