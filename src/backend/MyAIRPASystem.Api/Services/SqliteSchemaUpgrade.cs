using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;

namespace MyAIRPASystem.Api.Services;

public static class SqliteSchemaUpgrade
{
    public static async Task EnsureTaskLifecycleColumnsAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        await AddColumnIfMissing(db, "StartedAt", "TEXT NULL", cancellationToken);
        await AddColumnIfMissing(db, "CompletedAt", "TEXT NULL", cancellationToken);
        await AddColumnIfMissing(db, "AttemptCount", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
        await AddColumnIfMissing(db, "LastError", "TEXT NULL", cancellationToken);
        await AddColumnIfMissing(db, "MaxAttempts", "INTEGER NOT NULL DEFAULT 3", cancellationToken);
        await AddColumnIfMissing(db, "NextAttemptAt", "TEXT NULL", cancellationToken);
        await AddColumnIfMissing(db, "LeaseExpiresAt", "TEXT NULL", cancellationToken);
    }

    private static async Task AddColumnIfMissing(AppDbContext db, string column, string definition, CancellationToken ct)
    {
        var count = await db.Database.SqlQueryRaw<int>(
            $"SELECT COUNT(*) AS Value FROM pragma_table_info('AutomationTasks') WHERE name = '{column}'")
            .SingleAsync(ct);
        if (count == 0)
            await db.Database.ExecuteSqlRawAsync($"ALTER TABLE \"AutomationTasks\" ADD COLUMN \"{column}\" {definition}", ct);
    }
}
