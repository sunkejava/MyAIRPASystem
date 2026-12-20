using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;

namespace MyAIRPASystem.Api.Services;

/// <summary>
/// Catalogs only files emitted under the current tenant/task artifact directory.
/// Metadata is tenant-scoped; raw files stay outside the database.
/// </summary>
public static class ArtifactCatalog
{
    private const long MaxArtifactBytes = 25 * 1024 * 1024;
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".pdf", ".csv", ".xlsx", ".xls", ".zip", ".json", ".txt"
    };

    public static async Task RegisterFromResultAsync(
        AppDbContext db,
        AutomationTask task,
        string? resultJson,
        string artifactRoot,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(resultJson)) return;
        JsonDocument document;
        try { document = JsonDocument.Parse(resultJson, new JsonDocumentOptions { MaxDepth = 32 }); }
        catch (JsonException) { return; }

        using (document)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var reference in EnumerateStrings(document.RootElement))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var key = reference.Replace('\\', '/').Trim();
                if (!seen.Add(key) || !TryBuildPath(artifactRoot, task.TenantId, task.Id, key, out var path))
                    continue;
                var info = new FileInfo(path);
                if (!info.Exists || info.Length <= 0 || info.Length > MaxArtifactBytes) continue;
                if (await db.AutomationArtifacts.AnyAsync(x => x.TaskId == task.Id && x.StorageKey == key, cancellationToken))
                    continue;

                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
                db.AutomationArtifacts.Add(new AutomationArtifact
                {
                    TenantId = task.TenantId,
                    TaskId = task.Id,
                    FileName = Path.GetFileName(path),
                    ContentType = GetContentType(Path.GetExtension(path)),
                    StorageKey = key,
                    SizeBytes = info.Length,
                    Sha256 = hash,
                    CreatedAt = DateTime.UtcNow
                });
            }
        }
    }

    public static async Task<int> DeleteExpiredAsync(
        AppDbContext db,
        string artifactRoot,
        DateTime olderThanUtc,
        CancellationToken cancellationToken)
    {
        var expired = await db.AutomationArtifacts
            .Where(x => x.CreatedAt < olderThanUtc)
            .OrderBy(x => x.CreatedAt)
            .Take(200)
            .ToListAsync(cancellationToken);
        foreach (var artifact in expired)
        {
            if (TryResolvePath(artifactRoot, artifact, out var path))
            {
                try { File.Delete(path); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
            }
            db.AutomationArtifacts.Remove(artifact);
        }
        await db.SaveChangesAsync(cancellationToken);
        return expired.Count(x => db.Entry(x).State == EntityState.Detached);
    }

    public static async Task<FileStream?> OpenVerifiedReadAsync(
        AutomationArtifact artifact,
        string path,
        CancellationToken cancellationToken)
    {
        FileStream? stream = null;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (stream.Length <= 0 || stream.Length > MaxArtifactBytes || stream.Length != artifact.SizeBytes ||
                artifact.Sha256.Length != 64)
                return await DisposeAndReturnNullAsync(stream);
            byte[] expected;
            try { expected = Convert.FromHexString(artifact.Sha256); }
            catch (FormatException) { return await DisposeAndReturnNullAsync(stream); }
            var actual = await SHA256.HashDataAsync(stream, cancellationToken);
            if (!CryptographicOperations.FixedTimeEquals(expected, actual))
                return await DisposeAndReturnNullAsync(stream);
            stream.Position = 0;
            return stream;
        }
        catch (OperationCanceledException)
        {
            if (stream is not null) await stream.DisposeAsync();
            throw;
        }
        catch (FileNotFoundException) { if (stream is not null) await stream.DisposeAsync(); return null; }
        catch (DirectoryNotFoundException) { if (stream is not null) await stream.DisposeAsync(); return null; }
        catch (IOException) { if (stream is not null) await stream.DisposeAsync(); return null; }
        catch (UnauthorizedAccessException) { if (stream is not null) await stream.DisposeAsync(); return null; }
    }

    private static async Task<FileStream?> DisposeAndReturnNullAsync(FileStream stream)
    {
        await stream.DisposeAsync();
        return null;
    }

    public static bool TryResolvePath(string artifactRoot, AutomationArtifact artifact, out string path) =>
        TryBuildPath(artifactRoot, artifact.TenantId, artifact.TaskId, artifact.StorageKey, out path);

    private static bool TryBuildPath(string artifactRoot, Guid tenantId, Guid taskId, string key, out string path)
    {
        path = "";
        if (string.IsNullOrWhiteSpace(key) || Path.IsPathRooted(key) ||
            key.Contains(':') ||
            key.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(x => x is "." or ".."))
            return false;

        var requiredPrefix = $"{tenantId:N}/{taskId:N}/";
        if (!key.StartsWith(requiredPrefix, StringComparison.OrdinalIgnoreCase)) return false;
        var extension = Path.GetExtension(key);
        if (!AllowedExtensions.Contains(extension)) return false;

        var root = Path.GetFullPath(artifactRoot);
        var rootPrefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(rootPrefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return false;
        if (!File.Exists(candidate)) return false;

        var fileInfo = new FileInfo(candidate);
        var resolved = fileInfo.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? candidate;
        if (!resolved.StartsWith(rootPrefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return false;
        path = resolved;
        return true;
    }

    private static IEnumerable<string> EnumerateStrings(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            var value = element.GetString();
            if (!string.IsNullOrWhiteSpace(value)) yield return value;
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
                foreach (var nested in EnumerateStrings(property.Value))
                    yield return nested;
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                foreach (var nested in EnumerateStrings(item))
                    yield return nested;
        }
    }

    private static string GetContentType(string extension) => extension.ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".pdf" => "application/pdf",
        ".csv" => "text/csv",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".xls" => "application/vnd.ms-excel",
        ".zip" => "application/zip",
        ".json" => "application/json",
        ".txt" => "text/plain",
        _ => "application/octet-stream"
    };
}
