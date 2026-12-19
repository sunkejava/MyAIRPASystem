using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;

namespace MyAIRPASystem.Api.Services;

public static class SqliteSchemaUpgrade
{
    public static async Task ApplyAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // EnsureCreated does not add tables to a non-empty legacy database. Create missing tables first,
        // then apply additive, idempotent column migrations.
        await CreateMissingTablesAsync(db, cancellationToken);

        var columns = new (string Table, string Column, string Definition)[]
        {
            ("Tenants", "Code", "TEXT NOT NULL DEFAULT ''"),
            ("Users", "NormalizedEmail", "TEXT NOT NULL DEFAULT ''"),
            ("Users", "DisplayName", "TEXT NOT NULL DEFAULT ''"),
            ("Users", "PasswordHash", "TEXT NOT NULL DEFAULT ''"),
            ("Users", "Role", "TEXT NOT NULL DEFAULT 'Viewer'"),
            ("Users", "Enabled", "INTEGER NOT NULL DEFAULT 1"),
            ("Users", "CreatedAt", "TEXT NOT NULL DEFAULT '1970-01-01T00:00:00.0000000Z'"),
            ("Users", "LastLoginAt", "TEXT NULL"),
            ("Companies", "Code", "TEXT NOT NULL DEFAULT ''"),
            ("Systems", "Code", "TEXT NOT NULL DEFAULT ''"),
            ("Systems", "Enabled", "INTEGER NOT NULL DEFAULT 1"),
            ("Systems", "ConfigurationJson", "TEXT NOT NULL DEFAULT '{}'"),
            ("AuditEvents", "IpAddress", "TEXT NULL"),
            ("AutomationTasks", "TraceId", "TEXT NOT NULL DEFAULT ''"),
            ("AutomationTasks", "StartedAt", "TEXT NULL"),
            ("AutomationTasks", "CompletedAt", "TEXT NULL"),
            ("AutomationTasks", "AttemptCount", "INTEGER NOT NULL DEFAULT 0"),
            ("AutomationTasks", "LastError", "TEXT NULL"),
            ("AutomationTasks", "MaxAttempts", "INTEGER NOT NULL DEFAULT 3"),
            ("AutomationTasks", "NextAttemptAt", "TEXT NULL"),
            ("AutomationTasks", "LeaseExpiresAt", "TEXT NULL"),
            ("AutomationTasks", "LeaseId", "TEXT NULL"),
            ("AutomationTasks", "AgentPlanId", "TEXT NULL"),
            ("AutomationTasks", "CancelRequestedAt", "TEXT NULL"),
            ("RefreshTokens", "FamilyId", "TEXT NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000'"),
            ("AutomationTasks", "CreatedByUserId", "TEXT NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000'"),
            ("AutomationTasks", "RequiresApproval", "INTEGER NOT NULL DEFAULT 0")
        };

        foreach (var column in columns)
            await AddColumnIfMissingAsync(db, column.Table, column.Column, column.Definition, cancellationToken);

        await db.Database.ExecuteSqlRawAsync("UPDATE Tenants SET Code = 'legacy-' || Id WHERE Code IS NULL OR Code = ''", cancellationToken);
        await db.Database.ExecuteSqlRawAsync("UPDATE Companies SET Code = 'legacy-' || Id WHERE Code IS NULL OR Code = ''", cancellationToken);
        await db.Database.ExecuteSqlRawAsync("UPDATE Systems SET Code = 'legacy-' || Id WHERE Code IS NULL OR Code = ''", cancellationToken);
        await db.Database.ExecuteSqlRawAsync("UPDATE Users SET NormalizedEmail = UPPER(Email) WHERE NormalizedEmail IS NULL OR NormalizedEmail = ''", cancellationToken);
        await db.Database.ExecuteSqlRawAsync("UPDATE Users SET CreatedAt = CURRENT_TIMESTAMP WHERE CreatedAt = '1970-01-01T00:00:00.0000000Z'", cancellationToken);
        await db.Database.ExecuteSqlRawAsync("UPDATE AutomationTasks SET TraceId = lower(hex(randomblob(16))) WHERE TraceId IS NULL OR TraceId = ''", cancellationToken);

        await CreateIndexesAsync(db, cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TABLE IF NOT EXISTS \"SchemaMigrations\" (\"Version\" INTEGER NOT NULL CONSTRAINT \"PK_SchemaMigrations\" PRIMARY KEY, \"AppliedAt\" TEXT NOT NULL)", cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT OR IGNORE INTO \"SchemaMigrations\" (\"Version\", \"AppliedAt\") VALUES (1, CURRENT_TIMESTAMP)", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task CreateMissingTablesAsync(AppDbContext db, CancellationToken ct)
    {
        string[] statements =
        [
            """CREATE TABLE IF NOT EXISTS "Tenants" ("Id" TEXT NOT NULL CONSTRAINT "PK_Tenants" PRIMARY KEY, "Name" TEXT NOT NULL, "Code" TEXT NOT NULL DEFAULT '', "CreatedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP)""",
            """CREATE TABLE IF NOT EXISTS "Users" ("Id" TEXT NOT NULL CONSTRAINT "PK_Users" PRIMARY KEY, "TenantId" TEXT NOT NULL, "Email" TEXT NOT NULL, "NormalizedEmail" TEXT NOT NULL, "DisplayName" TEXT NOT NULL, "PasswordHash" TEXT NOT NULL, "Role" TEXT NOT NULL, "Enabled" INTEGER NOT NULL DEFAULT 1, "CreatedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP, "LastLoginAt" TEXT NULL, CONSTRAINT "FK_Users_Tenants_TenantId" FOREIGN KEY ("TenantId") REFERENCES "Tenants" ("Id") ON DELETE CASCADE)""",
            """CREATE TABLE IF NOT EXISTS "Companies" ("Id" TEXT NOT NULL CONSTRAINT "PK_Companies" PRIMARY KEY, "TenantId" TEXT NOT NULL, "Name" TEXT NOT NULL, "Code" TEXT NOT NULL DEFAULT '', "CreatedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP, CONSTRAINT "FK_Companies_Tenants_TenantId" FOREIGN KEY ("TenantId") REFERENCES "Tenants" ("Id") ON DELETE RESTRICT)""",
            """CREATE TABLE IF NOT EXISTS "Systems" ("Id" TEXT NOT NULL CONSTRAINT "PK_Systems" PRIMARY KEY, "CompanyId" TEXT NOT NULL, "Name" TEXT NOT NULL, "Code" TEXT NOT NULL DEFAULT '', "AdapterKey" TEXT NOT NULL, "Enabled" INTEGER NOT NULL DEFAULT 1, "ConfigurationJson" TEXT NOT NULL DEFAULT '{{}}', CONSTRAINT "FK_Systems_Companies_CompanyId" FOREIGN KEY ("CompanyId") REFERENCES "Companies" ("Id") ON DELETE CASCADE)""",
            """CREATE TABLE IF NOT EXISTS "AgentPlans" ("Id" TEXT NOT NULL CONSTRAINT "PK_AgentPlans" PRIMARY KEY, "TenantId" TEXT NOT NULL, "CompanyId" TEXT NOT NULL, "SystemId" TEXT NULL, "CreatedByUserId" TEXT NOT NULL, "Provider" TEXT NOT NULL, "Model" TEXT NOT NULL, "InstructionSha256" TEXT NOT NULL, "PlanJson" TEXT NOT NULL, "Status" TEXT NOT NULL DEFAULT 'Draft', "CreatedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP, "ExpiresAt" TEXT NOT NULL, "UsedAt" TEXT NULL)""",
            """CREATE TABLE IF NOT EXISTS "AutomationTasks" ("Id" TEXT NOT NULL CONSTRAINT "PK_AutomationTasks" PRIMARY KEY, "TenantId" TEXT NOT NULL, "CreatedByUserId" TEXT NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000', "RequiresApproval" INTEGER NOT NULL DEFAULT 0, "AgentPlanId" TEXT NULL, "CompanyId" TEXT NOT NULL, "SystemId" TEXT NULL, "Instruction" TEXT NOT NULL, "InputMode" TEXT NOT NULL, "Status" TEXT NOT NULL, "TraceId" TEXT NOT NULL, "ResultJson" TEXT NULL, "LastError" TEXT NULL, "StartedAt" TEXT NULL, "CompletedAt" TEXT NULL, "AttemptCount" INTEGER NOT NULL DEFAULT 0, "MaxAttempts" INTEGER NOT NULL DEFAULT 3, "NextAttemptAt" TEXT NULL, "LeaseExpiresAt" TEXT NULL, "LeaseId" TEXT NULL, "CreatedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP)""",
            """CREATE TABLE IF NOT EXISTS "AuditEvents" ("Id" TEXT NOT NULL CONSTRAINT "PK_AuditEvents" PRIMARY KEY, "TenantId" TEXT NOT NULL, "ActorUserId" TEXT NULL, "Action" TEXT NOT NULL, "ResourceType" TEXT NOT NULL, "ResourceId" TEXT NOT NULL, "IpAddress" TEXT NULL, "CreatedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP)""",
            """CREATE TABLE IF NOT EXISTS "AuthChallenges" ("Id" TEXT NOT NULL CONSTRAINT "PK_AuthChallenges" PRIMARY KEY, "TenantId" TEXT NOT NULL, "CompanyId" TEXT NOT NULL, "SystemId" TEXT NOT NULL, "TaskId" TEXT NULL, "Type" TEXT NOT NULL, "Status" TEXT NOT NULL, "DisplayMessage" TEXT NOT NULL, "ProviderKey" TEXT NOT NULL, "ProviderChallengeId" TEXT NULL, "ExpiresAt" TEXT NOT NULL, "CreatedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP, "ResolvedAt" TEXT NULL, "ResolvedByUserId" TEXT NULL)""",
            """CREATE TABLE IF NOT EXISTS "TaskApprovals" ("Id" TEXT NOT NULL CONSTRAINT "PK_TaskApprovals" PRIMARY KEY, "TenantId" TEXT NOT NULL, "TaskId" TEXT NOT NULL, "RequestedByUserId" TEXT NOT NULL, "DecidedByUserId" TEXT NULL, "Status" TEXT NOT NULL, "Reason" TEXT NOT NULL, "DecisionNote" TEXT NULL, "CreatedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP, "DecidedAt" TEXT NULL)""",
            """CREATE TABLE IF NOT EXISTS "CredentialReferences" ("Id" TEXT NOT NULL CONSTRAINT "PK_CredentialReferences" PRIMARY KEY, "TenantId" TEXT NOT NULL, "CompanyId" TEXT NOT NULL, "SystemId" TEXT NULL, "Name" TEXT NOT NULL, "CredentialType" TEXT NOT NULL, "VaultProvider" TEXT NOT NULL, "SecretReference" TEXT NOT NULL, "Enabled" INTEGER NOT NULL DEFAULT 1, "CreatedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP)""",
            """CREATE TABLE IF NOT EXISTS "RefreshTokens" ("Id" TEXT NOT NULL CONSTRAINT "PK_RefreshTokens" PRIMARY KEY, "UserId" TEXT NOT NULL, "FamilyId" TEXT NOT NULL, "TokenHash" TEXT NOT NULL, "ReplacedByTokenHash" TEXT NULL, "CreatedByIp" TEXT NULL, "RevokedByIp" TEXT NULL, "CreatedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP, "ExpiresAt" TEXT NOT NULL, "RevokedAt" TEXT NULL, CONSTRAINT "FK_RefreshTokens_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE)""",
            """CREATE TABLE IF NOT EXISTS "RevokedAccessTokens" ("TokenId" TEXT NOT NULL CONSTRAINT "PK_RevokedAccessTokens" PRIMARY KEY, "UserId" TEXT NOT NULL, "TenantId" TEXT NOT NULL, "ExpiresAt" TEXT NOT NULL, "RevokedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP, "RevokedByIp" TEXT NULL, CONSTRAINT "FK_RevokedAccessTokens_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE)""",
            """CREATE TABLE IF NOT EXISTS "AutomationTaskCheckpoints" ("Id" TEXT NOT NULL CONSTRAINT "PK_AutomationTaskCheckpoints" PRIMARY KEY, "TenantId" TEXT NOT NULL, "TaskId" TEXT NOT NULL, "Sequence" INTEGER NOT NULL, "Stage" TEXT NOT NULL, "Status" TEXT NOT NULL, "PayloadSha256" TEXT NULL, "CreatedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP, CONSTRAINT "FK_AutomationTaskCheckpoints_AutomationTasks_TaskId" FOREIGN KEY ("TaskId") REFERENCES "AutomationTasks" ("Id") ON DELETE CASCADE)""",
            """CREATE TABLE IF NOT EXISTS "AutomationArtifacts" ("Id" TEXT NOT NULL CONSTRAINT "PK_AutomationArtifacts" PRIMARY KEY, "TenantId" TEXT NOT NULL, "TaskId" TEXT NOT NULL, "FileName" TEXT NOT NULL, "ContentType" TEXT NOT NULL, "StorageKey" TEXT NOT NULL, "SizeBytes" INTEGER NOT NULL, "Sha256" TEXT NOT NULL, "CreatedAt" TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP, CONSTRAINT "FK_AutomationArtifacts_AutomationTasks_TaskId" FOREIGN KEY ("TaskId") REFERENCES "AutomationTasks" ("Id") ON DELETE CASCADE)""",
        ];

        foreach (var statement in statements)
            await db.Database.ExecuteSqlRawAsync(statement, ct);
    }

    private static async Task AddColumnIfMissingAsync(AppDbContext db, string table, string column, string definition, CancellationToken ct)
    {
        var count = await db.Database.SqlQuery<int>(
            $"SELECT COUNT(*) AS Value FROM pragma_table_info({table}) WHERE name = {column}").SingleAsync(ct);
        if (count != 0) return;

        var statement = (table, column) switch
        {
            ("Tenants", "Code") => "ALTER TABLE \"Tenants\" ADD COLUMN \"Code\" TEXT NOT NULL DEFAULT ''",
            ("Users", "NormalizedEmail") => "ALTER TABLE \"Users\" ADD COLUMN \"NormalizedEmail\" TEXT NOT NULL DEFAULT ''",
            ("Users", "DisplayName") => "ALTER TABLE \"Users\" ADD COLUMN \"DisplayName\" TEXT NOT NULL DEFAULT ''",
            ("Users", "PasswordHash") => "ALTER TABLE \"Users\" ADD COLUMN \"PasswordHash\" TEXT NOT NULL DEFAULT ''",
            ("Users", "Role") => "ALTER TABLE \"Users\" ADD COLUMN \"Role\" TEXT NOT NULL DEFAULT 'Viewer'",
            ("Users", "Enabled") => "ALTER TABLE \"Users\" ADD COLUMN \"Enabled\" INTEGER NOT NULL DEFAULT 1",
            ("Users", "CreatedAt") => "ALTER TABLE \"Users\" ADD COLUMN \"CreatedAt\" TEXT NOT NULL DEFAULT '1970-01-01T00:00:00.0000000Z'",
            ("Users", "LastLoginAt") => "ALTER TABLE \"Users\" ADD COLUMN \"LastLoginAt\" TEXT NULL",
            ("Companies", "Code") => "ALTER TABLE \"Companies\" ADD COLUMN \"Code\" TEXT NOT NULL DEFAULT ''",
            ("Systems", "Code") => "ALTER TABLE \"Systems\" ADD COLUMN \"Code\" TEXT NOT NULL DEFAULT ''",
            ("Systems", "Enabled") => "ALTER TABLE \"Systems\" ADD COLUMN \"Enabled\" INTEGER NOT NULL DEFAULT 1",
            ("Systems", "ConfigurationJson") => """ALTER TABLE "Systems" ADD COLUMN "ConfigurationJson" TEXT NOT NULL DEFAULT '{{}}'""",
            ("AuditEvents", "IpAddress") => "ALTER TABLE \"AuditEvents\" ADD COLUMN \"IpAddress\" TEXT NULL",
            ("AutomationTasks", "TraceId") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"TraceId\" TEXT NOT NULL DEFAULT ''",
            ("AutomationTasks", "StartedAt") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"StartedAt\" TEXT NULL",
            ("AutomationTasks", "CompletedAt") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"CompletedAt\" TEXT NULL",
            ("AutomationTasks", "AttemptCount") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"AttemptCount\" INTEGER NOT NULL DEFAULT 0",
            ("AutomationTasks", "LastError") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"LastError\" TEXT NULL",
            ("AutomationTasks", "MaxAttempts") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"MaxAttempts\" INTEGER NOT NULL DEFAULT 3",
            ("AutomationTasks", "NextAttemptAt") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"NextAttemptAt\" TEXT NULL",
            ("AutomationTasks", "LeaseExpiresAt") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"LeaseExpiresAt\" TEXT NULL",
            ("AutomationTasks", "LeaseId") => """ALTER TABLE "AutomationTasks" ADD COLUMN "LeaseId" TEXT NULL""",
            ("AutomationTasks", "AgentPlanId") => """ALTER TABLE "AutomationTasks" ADD COLUMN "AgentPlanId" TEXT NULL""",
            ("AutomationTasks", "CancelRequestedAt") => """ALTER TABLE "AutomationTasks" ADD COLUMN "CancelRequestedAt" TEXT NULL""",
            ("RefreshTokens", "FamilyId") => """ALTER TABLE "RefreshTokens" ADD COLUMN "FamilyId" TEXT NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000'""",
            ("AutomationTasks", "CreatedByUserId") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"CreatedByUserId\" TEXT NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000'",
            ("AutomationTasks", "RequiresApproval") => "ALTER TABLE \"AutomationTasks\" ADD COLUMN \"RequiresApproval\" INTEGER NOT NULL DEFAULT 0",
            _ => throw new InvalidOperationException($"Unsupported SQLite schema upgrade column: {table}.{column} ({definition})")
        };
        await db.Database.ExecuteSqlRawAsync(statement, ct);
    }

    private static async Task CreateIndexesAsync(AppDbContext db, CancellationToken ct)
    {
        string[] statements =
        [
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_Tenants_Code" ON "Tenants" ("Code")""",
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_Users_NormalizedEmail" ON "Users" ("NormalizedEmail")""",
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_Companies_TenantId_Code" ON "Companies" ("TenantId", "Code")""",
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_Systems_CompanyId_Code" ON "Systems" ("CompanyId", "Code")""",
            """CREATE INDEX IF NOT EXISTS "IX_AutomationTasks_TenantId_CreatedAt" ON "AutomationTasks" ("TenantId", "CreatedAt")""",
            """CREATE INDEX IF NOT EXISTS "IX_AuditEvents_TenantId_CreatedAt" ON "AuditEvents" ("TenantId", "CreatedAt")""",
            """CREATE INDEX IF NOT EXISTS "IX_AuthChallenges_TenantId_Status_ExpiresAt" ON "AuthChallenges" ("TenantId", "Status", "ExpiresAt")""",
            """CREATE INDEX IF NOT EXISTS "IX_TaskApprovals_TenantId_TaskId_Status" ON "TaskApprovals" ("TenantId", "TaskId", "Status")""",
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_CredentialReferences_TenantId_CompanyId_Name" ON "CredentialReferences" ("TenantId", "CompanyId", "Name")""",
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_RefreshTokens_TokenHash" ON "RefreshTokens" ("TokenHash")""",
            """CREATE INDEX IF NOT EXISTS "IX_RefreshTokens_UserId_ExpiresAt" ON "RefreshTokens" ("UserId", "ExpiresAt")""",
            """CREATE INDEX IF NOT EXISTS "IX_RefreshTokens_FamilyId_RevokedAt" ON "RefreshTokens" ("FamilyId", "RevokedAt")""",
            """CREATE INDEX IF NOT EXISTS "IX_RevokedAccessTokens_ExpiresAt" ON "RevokedAccessTokens" ("ExpiresAt")""",
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_AutomationTaskCheckpoints_TaskId_Sequence" ON "AutomationTaskCheckpoints" ("TaskId", "Sequence")""",
            """CREATE INDEX IF NOT EXISTS "IX_AutomationTaskCheckpoints_TenantId_TaskId_CreatedAt" ON "AutomationTaskCheckpoints" ("TenantId", "TaskId", "CreatedAt")""",
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_AutomationArtifacts_TaskId_StorageKey" ON "AutomationArtifacts" ("TaskId", "StorageKey")""",
            """CREATE INDEX IF NOT EXISTS "IX_AutomationArtifacts_TenantId_TaskId_CreatedAt" ON "AutomationArtifacts" ("TenantId", "TaskId", "CreatedAt")""",
            """CREATE INDEX IF NOT EXISTS "IX_AgentPlans_TenantId_CompanyId_CreatedAt" ON "AgentPlans" ("TenantId", "CompanyId", "CreatedAt")"""
        ];

        foreach (var statement in statements)
            await db.Database.ExecuteSqlRawAsync(statement, ct);
    }
}
