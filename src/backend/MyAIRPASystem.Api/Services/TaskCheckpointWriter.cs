using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;

namespace MyAIRPASystem.Api.Services;

/// <summary>
/// Appends a metadata-only execution checkpoint using one atomic INSERT..SELECT statement.
/// Payloads are represented by a SHA-256 digest; raw instructions, credentials, provider
/// responses and artifacts are never copied into the checkpoint table.
/// </summary>
public static class TaskCheckpointWriter
{
    public static async Task AppendAsync(
        AppDbContext db,
        AutomationTask task,
        string stage,
        string status,
        string? payload,
        CancellationToken cancellationToken)
    {
        var payloadHash = string.IsNullOrEmpty(payload)
            ? null
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
        var id = Guid.NewGuid();
        var createdAt = DateTime.UtcNow;

        // Save task/audit changes and append the checkpoint in one transaction. The INSERT..SELECT
        // serializes sequence allocation across API/Worker writers under SQLite's write lock.
        var ownsTransaction = db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        await db.SaveChangesAsync(cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AutomationTaskCheckpoints"
                ("Id", "TenantId", "TaskId", "Sequence", "Stage", "Status", "PayloadSha256", "CreatedAt")
            SELECT {id}, {task.TenantId}, {task.Id}, COALESCE(MAX("Sequence"), 0) + 1,
                   {stage}, {status}, {payloadHash}, {createdAt}
            FROM "AutomationTaskCheckpoints"
            WHERE "TaskId" = {task.Id} AND "TenantId" = {task.TenantId}
            """, cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
    }
}


/// <summary>
/// Worker-scoped checkpoint sink. It resolves the task within the supplied tenant and delegates
/// to the atomic metadata-only writer; raw payloads are hashed and never stored.
/// </summary>
public sealed class DatabaseExecutionCheckpointSink(AppDbContext db) : IExecutionCheckpointSink
{
    public async Task AppendAsync(
        Guid tenantId,
        Guid taskId,
        string stage,
        string status,
        string? payload,
        CancellationToken cancellationToken)
    {
        var task = await db.AutomationTasks.SingleOrDefaultAsync(
            x => x.Id == taskId && x.TenantId == tenantId, cancellationToken);
        if (task is null) return;
        await TaskCheckpointWriter.AppendAsync(db, task, stage, status, payload, cancellationToken);
    }
}
