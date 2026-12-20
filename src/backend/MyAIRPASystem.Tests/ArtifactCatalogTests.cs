using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;
using MyAIRPASystem.Api.Services;
using Xunit;

namespace MyAIRPASystem.Tests;

public sealed class ArtifactCatalogTests
{
    [Fact]
    public async Task RegistersOnlyAllowlistedFilesInsideTheOwningTenantTaskDirectory()
    {
        using var temp = new TemporaryDirectory();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var tenantId = Guid.NewGuid();
        var task = new AutomationTask { TenantId = tenantId, CompanyId = Guid.NewGuid(), Instruction = "test" };
        db.AutomationTasks.Add(task);
        await db.SaveChangesAsync();

        var taskDirectory = Path.Combine(temp.Path, tenantId.ToString("N"), task.Id.ToString("N"));
        Directory.CreateDirectory(taskDirectory);
        var imagePath = Path.Combine(taskDirectory, "evidence.png");
        await File.WriteAllBytesAsync(imagePath, [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3]);
        var key = $"{tenantId:N}/{task.Id:N}/evidence.png";
        var foreignKey = $"{Guid.NewGuid():N}/{task.Id:N}/foreign.png";
        var traversal = $"{tenantId:N}/{task.Id:N}/../../outside.png";
        var result = JsonSerializer.Serialize(new { evidence = new[] { key, foreignKey, traversal, "https://example.test/image.png" } });

        await ArtifactCatalog.RegisterFromResultAsync(db, task, result, temp.Path, CancellationToken.None);
        await db.SaveChangesAsync();

        var artifacts = await db.AutomationArtifacts.ToListAsync();
        var artifact = Assert.Single(artifacts);
        Assert.Equal(key, artifact.StorageKey);
        Assert.Equal("image/png", artifact.ContentType);
        Assert.Equal(new FileInfo(imagePath).Length, artifact.SizeBytes);
        Assert.False(string.IsNullOrWhiteSpace(artifact.Sha256));
        Assert.True(ArtifactCatalog.TryResolvePath(temp.Path, artifact, out var resolved));
        Assert.Equal(imagePath, resolved);
    }

    [Fact]
    public async Task IgnoresUnsupportedExtensionsAndOversizedFiles()
    {
        using var temp = new TemporaryDirectory();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var tenantId = Guid.NewGuid();
        var task = new AutomationTask { TenantId = tenantId, CompanyId = Guid.NewGuid(), Instruction = "test" };
        db.AutomationTasks.Add(task);
        await db.SaveChangesAsync();
        var directory = Path.Combine(temp.Path, tenantId.ToString("N"), task.Id.ToString("N"));
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "secret.exe"), "not allowed");
        await File.WriteAllBytesAsync(Path.Combine(directory, "large.pdf"), new byte[26 * 1024 * 1024]);
        var result = JsonSerializer.Serialize(new
        {
            evidence = new[] { $"{tenantId:N}/{task.Id:N}/secret.exe", $"{tenantId:N}/{task.Id:N}/large.pdf" }
        });

        await ArtifactCatalog.RegisterFromResultAsync(db, task, result, temp.Path, CancellationToken.None);

        Assert.Empty(await db.AutomationArtifacts.ToListAsync());
    }

    [Fact]
    public async Task DownloadVerificationReturnsOnlyTheExactRegisteredBytes()
    {
        using var temp = new TemporaryDirectory();
        var tenantId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var directory = Path.Combine(temp.Path, tenantId.ToString("N"), taskId.ToString("N"));
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "evidence.txt");
        var original = System.Text.Encoding.UTF8.GetBytes("verified evidence");
        await File.WriteAllBytesAsync(file, original);
        var artifact = new AutomationArtifact
        {
            TenantId = tenantId, TaskId = taskId, FileName = "evidence.txt",
            StorageKey = $"{tenantId:N}/{taskId:N}/evidence.txt", SizeBytes = original.Length,
            Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(original))
        };

        var verified = await ArtifactCatalog.OpenVerifiedReadAsync(artifact, file, CancellationToken.None);
        Assert.NotNull(verified);
        await using (verified)
        {
            using var output = new MemoryStream();
            await verified!.CopyToAsync(output);
            Assert.Equal(original, output.ToArray());
        }

        await File.WriteAllTextAsync(file, "tampered evidence");
        Assert.Null(await ArtifactCatalog.OpenVerifiedReadAsync(artifact, file, CancellationToken.None));
        await File.WriteAllBytesAsync(file, original);
        artifact.SizeBytes++;
        Assert.Null(await ArtifactCatalog.OpenVerifiedReadAsync(artifact, file, CancellationToken.None));
        artifact.SizeBytes = original.Length;
        artifact.Sha256 = "not-a-sha256";
        Assert.Null(await ArtifactCatalog.OpenVerifiedReadAsync(artifact, file, CancellationToken.None));
    }

    [Fact]
    public async Task RetentionDeletesExpiredFilesAndMetadata()
    {
        using var temp = new TemporaryDirectory();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var tenantId = Guid.NewGuid();
        var task = new AutomationTask { TenantId = tenantId, CompanyId = Guid.NewGuid(), Instruction = "retention" };
        db.AutomationTasks.Add(task);
        await db.SaveChangesAsync();
        var directory = Path.Combine(temp.Path, tenantId.ToString("N"), task.Id.ToString("N"));
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "expired.pdf");
        await File.WriteAllTextAsync(file, "expired");
        db.AutomationArtifacts.Add(new AutomationArtifact
        {
            TenantId = tenantId,
            TaskId = task.Id,
            FileName = "expired.pdf",
            ContentType = "application/pdf",
            StorageKey = $"{tenantId:N}/{task.Id:N}/expired.pdf",
            SizeBytes = new FileInfo(file).Length,
            Sha256 = "test",
            CreatedAt = DateTime.UtcNow.AddDays(-100)
        });
        await db.SaveChangesAsync();

        var deleted = await ArtifactCatalog.DeleteExpiredAsync(db, temp.Path, DateTime.UtcNow.AddDays(-90), CancellationToken.None);

        Assert.Equal(1, deleted);
        Assert.False(File.Exists(file));
        Assert.Empty(await db.AutomationArtifacts.ToListAsync());
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() { try { Directory.Delete(Path, recursive: true); } catch (IOException) { } }
    }
}
