using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;

namespace MyAIRPASystem.Api.Services;

/// <summary>
/// Appends a metadata-only execution checkpoint. Payloads are represented by a SHA-256 digest;
/// raw instructions, credentials, provider responses and artifacts are never copied here.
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
        var lastSequence = await db.TaskCheckpoints
            .Where(x => x.TaskId == task.Id && x.TenantId == task.TenantId)
            .Select(x => (int?)x.Sequence)
            .MaxAsync(cancellationToken) ?? 0;

        var payloadHash = string.IsNullOrEmpty(payload)
            ? null
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));

        db.TaskCheckpoints.Add(new AutomationTaskCheckpoint
        {
            TenantId = task.TenantId,
            TaskId = task.Id,
            Sequence = lastSequence + 1,
            Stage = stage,
            Status = status,
            PayloadSha256 = payloadHash,
            CreatedAt = DateTime.UtcNow
        });
    }
}
