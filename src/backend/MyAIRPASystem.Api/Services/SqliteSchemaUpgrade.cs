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
        await AddColumnIfMissing(db, "CreatedByUserId", "TEXT NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000'", cancellationToken);
        await AddColumnIfMissing(db, "RequiresApproval", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
    }

    private static async Task AddColumnIfMissing(AppDbContext db, string column, string definition, CancellationToken ct)
    {
        var count = await db.Database.SqlQuery<int>(
            $"SELECT COUNT(*) AS Value FROM pragma_table_info('AutomationTasks') WHERE name = {column}")
            .SingleAsync(ct);
        if (count != 0) return;

        var statement = (column, definition) switch
        {
            ("StartedAt", "TEXT NULL") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"StartedAt\" TEXT NULL",
            ("CompletedAt", "TEXT NULL") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"CompletedAt\" TEXT NULL",
            ("AttemptCount", "INTEGER NOT NULL DEFAULT 0") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"AttemptCount\" INTEGER NOT NULL DEFAULT 0",
            ("LastError", "TEXT NULL") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"LastError\" TEXT NULL",
            ("MaxAttempts", "INTEGER NOT NULL DEFAULT 3") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"MaxAttempts\" INTEGER NOT NULL DEFAULT 3",
            ("NextAttemptAt", "TEXT NULL") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"NextAttemptAt\" TEXT NULL",
            ("LeaseExpiresAt", "TEXT NULL") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"LeaseExpiresAt\" TEXT NULL",
            ("CreatedByUserId", "TEXT NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000'") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"CreatedByUserId\" TEXT NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000'",
            ("RequiresApproval", "INTEGER NOT NULL DEFAULT 0") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"RequiresApproval\" INTEGER NOT NULL DEFAULT 0",
            _ => throw new InvalidOperationException($"Unsupported SQLite schema upgrade column: {column}")
        };
        await db.Database.ExecuteSqlRawAsync(statement, ct);
    }
}
