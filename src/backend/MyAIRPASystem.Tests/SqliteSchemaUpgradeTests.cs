using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;
using MyAIRPASystem.Api.Services;
using Xunit;

namespace MyAIRPASystem.Tests;

public sealed class SqliteSchemaUpgradeTests
{
    [Fact]
    public async Task UpgradeAddsMissingTablesAndColumnsToLegacyDatabaseIdempotently()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE "Tenants" ("Id" TEXT NOT NULL PRIMARY KEY, "Name" TEXT NOT NULL, "CreatedAt" TEXT NOT NULL);
            CREATE TABLE "Companies" ("Id" TEXT NOT NULL PRIMARY KEY, "TenantId" TEXT NOT NULL, "Name" TEXT NOT NULL, "CreatedAt" TEXT NOT NULL);
            CREATE TABLE "Systems" ("Id" TEXT NOT NULL PRIMARY KEY, "CompanyId" TEXT NOT NULL, "Name" TEXT NOT NULL, "AdapterKey" TEXT NOT NULL);
            CREATE TABLE "AutomationTasks" ("Id" TEXT NOT NULL PRIMARY KEY, "TenantId" TEXT NOT NULL, "CompanyId" TEXT NOT NULL, "SystemId" TEXT NULL, "Instruction" TEXT NOT NULL, "InputMode" TEXT NOT NULL, "Status" TEXT NOT NULL, "ResultJson" TEXT NULL, "CreatedAt" TEXT NOT NULL);
            INSERT INTO "Tenants" ("Id", "Name", "CreatedAt") VALUES ('tenant-legacy', 'Legacy tenant', CURRENT_TIMESTAMP);
            INSERT INTO "Companies" ("Id", "TenantId", "Name", "CreatedAt") VALUES ('company-legacy', 'tenant-legacy', 'Legacy company', CURRENT_TIMESTAMP);
            INSERT INTO "Systems" ("Id", "CompanyId", "Name", "AdapterKey") VALUES ('system-legacy', 'company-legacy', 'Legacy system', 'playwright');
            INSERT INTO "AutomationTasks" ("Id", "TenantId", "CompanyId", "Instruction", "InputMode", "Status", "CreatedAt")
            VALUES ('task-legacy', 'tenant-legacy', 'company-legacy', 'legacy task', 'Text', 'Queued', CURRENT_TIMESTAMP);
            """);

        // EnsureCreated intentionally does nothing for a non-empty legacy schema.
        await db.Database.EnsureCreatedAsync();
        await SqliteSchemaUpgrade.ApplyAsync(db, CancellationToken.None);
        await SqliteSchemaUpgrade.ApplyAsync(db, CancellationToken.None);

        Assert.Equal("legacy-tenant-legacy", await ScalarAsync(connection, "SELECT \"Code\" FROM \"Tenants\" WHERE \"Id\"='tenant-legacy'"));
        Assert.Equal("legacy-company-legacy", await ScalarAsync(connection, "SELECT \"Code\" FROM \"Companies\" WHERE \"Id\"='company-legacy'"));
        Assert.Equal("legacy-system-legacy", await ScalarAsync(connection, "SELECT \"Code\" FROM \"Systems\" WHERE \"Id\"='system-legacy'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM pragma_table_info('AutomationTasks') WHERE name='RequiresApproval'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM pragma_table_info('Systems') WHERE name='ConfigurationJson'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM pragma_table_info('AutomationTasks') WHERE name='CreatedByUserId'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM pragma_table_info('AutomationTasks') WHERE name='LeaseId'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM pragma_table_info('AutomationTasks') WHERE name='AgentPlanId'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='AgentPlans'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM pragma_table_info('AutomationTasks') WHERE name='CancelRequestedAt'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM pragma_table_info('AutomationTasks') WHERE name='LeaseId'"));
        Assert.Equal("{}", await ScalarAsync(connection, "SELECT \"ConfigurationJson\" FROM \"Systems\" WHERE \"Id\"='system-legacy'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='RefreshTokens'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='RevokedAccessTokens'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='AutomationTaskCheckpoints'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='AutomationArtifacts'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='TaskApprovals'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='AuthChallenges'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='CredentialReferences'"));
        Assert.Equal("1", await ScalarAsync(connection, "SELECT COUNT(*) FROM \"SchemaMigrations\" WHERE \"Version\"=1"));
    }

    [Fact]
    public async Task DatabaseExecutionCheckpointSinkStoresOnlyPayloadHashAndEnforcesTenantScope()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        await SqliteSchemaUpgrade.ApplyAsync(db, CancellationToken.None);

        var tenant = new Tenant { Name = "Checkpoint tenant", Code = "checkpoint-tenant" };
        var company = new Company { TenantId = tenant.Id, Name = "Checkpoint company", Code = "checkpoint-company" };
        var user = new AppUser
        {
            TenantId = tenant.Id, Email = "checkpoint@example.test", NormalizedEmail = "CHECKPOINT@EXAMPLE.TEST",
            DisplayName = "Checkpoint owner", PasswordHash = "test-hash", Role = "Owner"
        };
        var system = new AutomationSystem
        {
            CompanyId = company.Id, Name = "Checkpoint system", Code = "checkpoint-system", AdapterKey = "playwright"
        };
        var task = new AutomationTask
        {
            TenantId = tenant.Id, CompanyId = company.Id, SystemId = system.Id, CreatedByUserId = user.Id,
            Instruction = "{}", InputMode = "Text", Status = "Running"
        };
        db.AddRange(tenant, company, user, system, task);
        await db.SaveChangesAsync();

        const string sensitivePayload = "employee-id=123456789;amount=9876.54";
        var sink = new DatabaseExecutionCheckpointSink(db);
        await sink.AppendAsync(tenant.Id, task.Id, "BrowserActionCompleted", "Succeeded", sensitivePayload, CancellationToken.None);

        var checkpoint = await db.AutomationTaskCheckpoints.SingleAsync();
        var expectedHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(sensitivePayload)));
        Assert.Equal(expectedHash, checkpoint.PayloadSha256);
        Assert.NotEqual(sensitivePayload, checkpoint.PayloadSha256);

        await sink.AppendAsync(Guid.NewGuid(), task.Id, "CrossTenantAttempt", "Succeeded", sensitivePayload, CancellationToken.None);
        Assert.Single(await db.AutomationTaskCheckpoints.ToListAsync());
    }

    private static async Task<string> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync()) ?? "";
    }
}
