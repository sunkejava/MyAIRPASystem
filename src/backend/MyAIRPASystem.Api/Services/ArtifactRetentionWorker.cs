using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;

namespace MyAIRPASystem.Api.Services;

/// <summary>
/// Periodically removes expired artifact files and their catalog records.
/// The configured retention is bounded to avoid accidental unlimited deletion.
/// </summary>
public sealed class ArtifactRetentionWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<ArtifactRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retentionDays = int.TryParse(configuration["Automation:ArtifactRetentionDays"], out var configured)
            ? Math.Clamp(configured, 7, 3650) : 90;
        var artifactRoot = configuration["Browser:ArtifactsPath"] ?? "artifacts/browser";

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
                var totalDeleted = 0;
                while (!stoppingToken.IsCancellationRequested)
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    var deleted = await ArtifactCatalog.DeleteExpiredAsync(db, artifactRoot, cutoff, stoppingToken);
                    totalDeleted += deleted;
                    if (deleted < 200) break;
                }
                if (totalDeleted > 0)
                    logger.LogInformation("Artifact retention removed {Count} expired artifacts older than {RetentionDays} days", totalDeleted, retentionDays);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Artifact retention cleanup failed");
            }

            try { await Task.Delay(TimeSpan.FromHours(24), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
