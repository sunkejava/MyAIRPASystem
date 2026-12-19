using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;

namespace MyAIRPASystem.Api.Services;

public interface IRevokedAccessTokenService
{
    Task<bool> IsRevokedAsync(string tokenId, CancellationToken cancellationToken);
    Task RevokeCurrentAsync(ClaimsPrincipal principal, string? ipAddress, CancellationToken cancellationToken);
}

/// <summary>
/// Immediate access-JWT revocation by jti. Only token identifiers and expiry metadata are persisted.
/// </summary>
public sealed class RevokedAccessTokenService(AppDbContext db) : IRevokedAccessTokenService
{
    public Task<bool> IsRevokedAsync(string tokenId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(tokenId)) return Task.FromResult(true);
        var now = DateTime.UtcNow;
        return db.RevokedAccessTokens.AsNoTracking()
            .AnyAsync(x => x.TokenId == tokenId && x.ExpiresAt > now, cancellationToken);
    }

    public async Task RevokeCurrentAsync(ClaimsPrincipal principal, string? ipAddress, CancellationToken cancellationToken)
    {
        var tokenId = principal.FindFirstValue(JwtRegisteredClaimNames.Jti) ?? principal.FindFirstValue(ClaimTypes.SerialNumber);
        var userIdText = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var tenantIdText = principal.FindFirstValue("tenant_id");
        var expiresText = principal.FindFirstValue(JwtRegisteredClaimNames.Exp);
        if (string.IsNullOrWhiteSpace(tokenId) ||
            !Guid.TryParse(userIdText, out var userId) ||
            !Guid.TryParse(tenantIdText, out var tenantId) ||
            !long.TryParse(expiresText, out var expiresUnix)) return;

        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(expiresUnix).UtcDateTime;
        if (expiresAt <= DateTime.UtcNow) return;
        if (await db.RevokedAccessTokens.AnyAsync(x => x.TokenId == tokenId, cancellationToken)) return;

        db.RevokedAccessTokens.Add(new RevokedAccessToken
        {
            TokenId = tokenId,
            UserId = userId,
            TenantId = tenantId,
            ExpiresAt = expiresAt,
            RevokedAt = DateTime.UtcNow,
            RevokedByIp = ipAddress
        });
        db.AuditEvents.Add(new AuditEvent
        {
            TenantId = tenantId,
            ActorUserId = userId,
            Action = "auth.access_token_revoked",
            ResourceType = "AccessToken",
            ResourceId = tokenId,
            IpAddress = ipAddress
        });
        await db.SaveChangesAsync(cancellationToken);
    }
}
