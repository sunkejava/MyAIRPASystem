using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;

namespace MyAIRPASystem.Api.Services;

public sealed record IssuedRefreshToken(string Token, Guid FamilyId);
public sealed record RefreshTokenRotation(AppUser User, string RefreshToken, Guid FamilyId);

public interface IRefreshTokenService
{
    Task<IssuedRefreshToken> IssueAsync(AppUser user, string? ipAddress, CancellationToken cancellationToken);
    Task<RefreshTokenRotation?> RotateAsync(string presentedToken, string? ipAddress, CancellationToken cancellationToken);
    Task RevokeAsync(string presentedToken, string? ipAddress, CancellationToken cancellationToken);
    Task<bool> IsFamilyRevokedAsync(Guid userId, Guid familyId, CancellationToken cancellationToken);
}

/// <summary>
/// Opaque, single-use refresh tokens. Only SHA-256 hashes are persisted.
/// Reuse of a revoked token revokes all still-active refresh tokens in that session family.
/// </summary>
public sealed class RefreshTokenService(AppDbContext db, IConfiguration configuration) : IRefreshTokenService
{
    public async Task<IssuedRefreshToken> IssueAsync(AppUser user, string? ipAddress, CancellationToken cancellationToken)
    {
        var token = CreateOpaqueToken();
        var familyId = Guid.NewGuid();
        db.RefreshTokens.Add(CreateRecord(user.Id, familyId, token, ipAddress));
        db.AuditEvents.Add(new AuditEvent { TenantId = user.TenantId, ActorUserId = user.Id, Action = "auth.refresh_token_issued", ResourceType = "RefreshTokenFamily", ResourceId = familyId.ToString(), IpAddress = ipAddress });
        await db.SaveChangesAsync(cancellationToken);
        return new IssuedRefreshToken(token, familyId);
    }

    public async Task<RefreshTokenRotation?> RotateAsync(string presentedToken, string? ipAddress, CancellationToken cancellationToken)
    {
        if (presentedToken.Length > 512) return null;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var hash = Hash(presentedToken);
        var stored = await db.RefreshTokens.SingleOrDefaultAsync(x => x.TokenHash == hash, cancellationToken);
        if (stored is null) return null;

        var now = DateTime.UtcNow;
        if (stored.RevokedAt is not null)
        {
            await RevokeAllActiveAsync(stored.FamilyId, ipAddress, now, cancellationToken);
            var owner = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == stored.UserId, cancellationToken);
            if (owner is not null)
                db.AuditEvents.Add(new AuditEvent { TenantId = owner.TenantId, ActorUserId = owner.Id, Action = "auth.refresh_replay_detected", ResourceType = "RefreshTokenFamily", ResourceId = stored.FamilyId.ToString(), IpAddress = ipAddress });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }
        if (stored.ExpiresAt <= now)
        {
            stored.RevokedAt = now;
            stored.RevokedByIp = ipAddress;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == stored.UserId && x.Enabled, cancellationToken);
        if (user is null)
        {
            stored.RevokedAt = now;
            stored.RevokedByIp = ipAddress;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        var replacement = CreateOpaqueToken();
        var replacementHash = Hash(replacement);
        stored.RevokedAt = now;
        stored.RevokedByIp = ipAddress;
        stored.ReplacedByTokenHash = replacementHash;
        db.RefreshTokens.Add(CreateRecord(user.Id, stored.FamilyId, replacement, ipAddress));
        db.AuditEvents.Add(new AuditEvent { TenantId = user.TenantId, ActorUserId = user.Id, Action = "auth.refresh_token_rotated", ResourceType = "RefreshTokenFamily", ResourceId = stored.FamilyId.ToString(), IpAddress = ipAddress });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new RefreshTokenRotation(user, replacement, stored.FamilyId);
    }

    public async Task RevokeAsync(string presentedToken, string? ipAddress, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(presentedToken) || presentedToken.Length > 512) return;
        var hash = Hash(presentedToken);
        var stored = await db.RefreshTokens.SingleOrDefaultAsync(
            x => x.TokenHash == hash && x.RevokedAt == null, cancellationToken);
        if (stored is null) return;
        stored.RevokedAt = DateTime.UtcNow;
        stored.RevokedByIp = ipAddress;
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == stored.UserId, cancellationToken);
        if (user is not null)
            db.AuditEvents.Add(new AuditEvent { TenantId = user.TenantId, ActorUserId = user.Id, Action = "auth.refresh_token_revoked", ResourceType = "RefreshTokenFamily", ResourceId = stored.FamilyId.ToString(), IpAddress = ipAddress });
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<bool> IsFamilyRevokedAsync(Guid userId, Guid familyId, CancellationToken cancellationToken) =>
        db.RefreshTokens.AsNoTracking().AnyAsync(
            x => x.UserId == userId && x.FamilyId == familyId && x.RevokedAt == null,
            cancellationToken).ContinueWith(task => !task.Result, cancellationToken,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    private async Task RevokeAllActiveAsync(Guid familyId, string? ipAddress, DateTime now, CancellationToken cancellationToken)
    {
        await db.RefreshTokens.Where(x => x.FamilyId == familyId && x.RevokedAt == null)
            .ExecuteUpdateAsync(update => update
                .SetProperty(x => x.RevokedAt, now)
                .SetProperty(x => x.RevokedByIp, ipAddress), cancellationToken);
    }

    private RefreshToken CreateRecord(Guid userId, Guid familyId, string token, string? ipAddress)
    {
        var days = int.TryParse(configuration["RefreshToken:ExpiresDays"], out var configuredDays)
            ? Math.Clamp(configuredDays, 1, 90) : 30;
        return new RefreshToken
        {
            UserId = userId,
            FamilyId = familyId,
            TokenHash = Hash(token),
            CreatedByIp = ipAddress,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(days)
        };
    }

    private static string CreateOpaqueToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(64))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
}
