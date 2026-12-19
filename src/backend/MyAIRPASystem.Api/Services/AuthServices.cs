using System.Security.Cryptography;
using System.Text;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using MyAIRPASystem.Api.Data;
namespace MyAIRPASystem.Api.Services;
public interface IPasswordService { string Hash(string password); bool Verify(string password, string encodedHash); }
public sealed class PasswordService : IPasswordService
{
    private const int Iterations = 310_000;
    public string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return "pbkdf2-sha256$" + Iterations + "$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(hash);
    }
    public bool Verify(string password, string encodedHash)
    {
        try {
            var parts = encodedHash.Split('$');
            if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" || !int.TryParse(parts[1], out var iterations) || iterations < 100_000) return false;
            var salt = Convert.FromBase64String(parts[2]); var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        } catch (FormatException) { return false; }
    }
}
public interface ITokenService { TokenResponse Create(AppUser user, string? refreshToken = null, Guid? sessionFamilyId = null); }
public sealed class TokenService(IConfiguration configuration, IJwtSigningKeyRing keyRing) : ITokenService
{
    public TokenResponse Create(AppUser user, string? refreshToken = null, Guid? sessionFamilyId = null)
    {
        var issuer = configuration["Jwt:Issuer"] ?? "MyAIRPASystem"; var audience = configuration["Jwt:Audience"] ?? "MyAIRPASystem.Client";
        var expires = DateTime.UtcNow.AddMinutes(int.TryParse(configuration["Jwt:ExpiresMinutes"], out var minutes) ? Math.Clamp(minutes, 5, 1440) : 60);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email),
            new("tenant_id", user.TenantId.ToString()),
            new(ClaimTypes.Role, user.Role),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };
        if (sessionFamilyId.HasValue) claims.Add(new Claim("sid", sessionFamilyId.Value.ToString("D")));
        var credentials = new SigningCredentials(keyRing.ActiveKey, SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(issuer, audience, claims, expires: expires, signingCredentials: credentials);
        jwt.Header["kid"] = keyRing.ActiveKeyId;
        return new TokenResponse(new JwtSecurityTokenHandler().WriteToken(jwt), expires, user.Id, user.TenantId, user.Email, user.DisplayName, user.Role, refreshToken);
    }
}
public sealed record TokenResponse(string AccessToken, DateTime ExpiresAtUtc, Guid UserId, Guid TenantId, string Email, string DisplayName, string Role, string? RefreshToken = null);
