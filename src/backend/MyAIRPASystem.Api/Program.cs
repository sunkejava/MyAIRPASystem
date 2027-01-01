using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using MyAIRPASystem.Api;
using MyAIRPASystem.Api.Data;
using MyAIRPASystem.Api.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? "Data Source=myairpa.db"));
builder.Services.AddScoped<ITaskDispatcher, TaskDispatcher>();
builder.Services.AddSingleton<IAutomationAdapterRegistry, AutomationAdapterRegistry>();
if (builder.Configuration.GetValue<bool>("Automation:EnableDryRun"))
    builder.Services.AddSingleton<IAutomationSystemAdapter, DryRunAutomationAdapter>();
if (builder.Configuration.GetValue<bool>("Browser:EnablePlaywright") &&
    (builder.Configuration.GetSection("Browser:AllowedHosts").Get<string[]>()?.Length ?? 0) > 0)
{
    builder.Services.AddSingleton<PlaywrightBrowserSessionExecutor>();
    builder.Services.AddSingleton<IBrowserSessionExecutor>(sp => sp.GetRequiredService<PlaywrightBrowserSessionExecutor>());
    builder.Services.AddSingleton<IAutomationSystemAdapter, PlaywrightAutomationAdapter>();
}
builder.Services.AddHostedService<AutomationWorker>();
builder.Services.AddHostedService<ArtifactRetentionWorker>();
builder.Services.AddScoped<IPasswordService, PasswordService>();
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IRefreshTokenService, RefreshTokenService>();
builder.Services.AddScoped<IRevokedAccessTokenService, RevokedAccessTokenService>();
builder.Services.AddSingleton<ISecretVaultProvider, EnvironmentSecretVaultProvider>();
builder.Services.AddSingleton<ISecretVaultProvider, MountedFileSecretVaultProvider>();
builder.Services.AddHttpClient("hashicorp-vault", client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddSingleton<ISecretVaultProvider, HashicorpVaultSecretProvider>();
builder.Services.AddSingleton<ISecretVaultProviderRegistry, SecretVaultProviderRegistry>();
builder.Services.AddScoped<ICredentialResolver, CredentialResolver>();
builder.Services.AddHttpClient("agent-primary");
builder.Services.AddHttpClient("agent-fallback");
builder.Services.AddSingleton<IAgentModelProvider>(sp =>
{
    var factory = sp.GetRequiredService<IHttpClientFactory>();
    return new OpenAiCompatibleAgentProvider(factory.CreateClient("agent-primary"),
        sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<ILogger<OpenAiCompatibleAgentProvider>>(), "Agent");
});
builder.Services.AddSingleton<IAgentModelProvider>(sp =>
{
    var factory = sp.GetRequiredService<IHttpClientFactory>();
    return new OpenAiCompatibleAgentProvider(factory.CreateClient("agent-fallback"),
        sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<ILogger<OpenAiCompatibleAgentProvider>>(), "Agent:Fallback");
});
builder.Services.AddSingleton<IAgentModelRouter, AgentModelRouter>();
builder.Services.AddHttpClient<ISpeechToTextProvider, OpenAiCompatibleSpeechProvider>();
builder.Services.AddHttpClient<ITextToSpeechProvider, OpenAiCompatibleSpeechProvider>();
if (OperatingSystem.IsWindows())
    builder.Services.AddSingleton<ISmartCardCertificateProvider, WindowsSmartCardCertificateProvider>();
else
    builder.Services.AddSingleton<ISmartCardCertificateProvider, UnsupportedSmartCardCertificateProvider>();
builder.Services.AddSingleton<IWindowsDesktopExecutor, UnsupportedWindowsDesktopExecutor>();
#if WINDOWS
if (builder.Configuration.GetValue<bool>("Desktop:EnableUIA") &&
    (builder.Configuration.GetSection("Desktop:AllowedProcessNames").Get<string[]>()?.Length ?? 0) > 0 &&
    (builder.Configuration.GetSection("Desktop:AllowedProcessPaths").Get<string[]>()?.Length ?? 0) > 0)
{
    builder.Services.AddSingleton<FlaUiWindowsDesktopExecutor>();
    builder.Services.AddSingleton<IWindowsDesktopExecutor>(sp => sp.GetRequiredService<FlaUiWindowsDesktopExecutor>());
    builder.Services.AddSingleton<IAutomationSystemAdapter, WindowsDesktopAutomationAdapter>();
}
#endif
var signingKeyRing = new JwtSigningKeyRing(builder.Configuration);
builder.Services.AddSingleton<IJwtSigningKeyRing>(signingKeyRing);
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "MyAIRPASystem",
        ValidateAudience = true, ValidAudience = builder.Configuration["Jwt:Audience"] ?? "MyAIRPASystem.Client",
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = signingKeyRing.ActiveKey,
        IssuerSigningKeyResolver = (_, _, keyId, _) => signingKeyRing.ValidationKeys
            .Where(key => string.IsNullOrEmpty(keyId) || string.Equals(key.KeyId, keyId, StringComparison.Ordinal))
            .ToArray(),
        ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = ClaimTypes.NameIdentifier, RoleClaimType = ClaimTypes.Role
    };
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            var accessToken = context.Request.Query["access_token"];
            if (!string.IsNullOrEmpty(accessToken) && context.HttpContext.Request.Path.StartsWithSegments("/hubs/tasks"))
                context.Token = accessToken;
            return Task.CompletedTask;
        },
        OnTokenValidated = async context =>
        {
            var tokenId = context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Jti);
            if (string.IsNullOrWhiteSpace(tokenId))
            {
                context.Fail("Access token is missing its token identifier.");
                return;
            }
            var cancellationToken = context.HttpContext.RequestAborted;
            var revocations = context.HttpContext.RequestServices.GetRequiredService<IRevokedAccessTokenService>();
            if (await revocations.IsRevokedAsync(tokenId, cancellationToken))
            {
                context.Fail("Access token has been revoked.");
                return;
            }

            var principal = context.Principal!;
            if (!Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
                !Guid.TryParse(principal.FindFirstValue("tenant_id"), out var tenantId))
            {
                context.Fail("Access token is missing its user or tenant identity.");
                return;
            }
            var tokenRole = principal.FindFirstValue(ClaimTypes.Role);
            var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            var currentUser = await db.Users.AsNoTracking()
                .Where(x => x.Id == userId && x.TenantId == tenantId)
                .Select(x => new { x.Enabled, x.Role })
                .SingleOrDefaultAsync(cancellationToken);
            if (currentUser is null || !currentUser.Enabled ||
                !string.Equals(currentUser.Role, tokenRole, StringComparison.Ordinal))
            {
                context.Fail("User account is disabled or its access role has changed.");
                return;
            }

            var sessionId = principal.FindFirstValue("sid");
            if (!string.IsNullOrWhiteSpace(sessionId))
            {
                if (!Guid.TryParse(sessionId, out var familyId))
                {
                    context.Fail("Access token contains an invalid session identifier.");
                    return;
                }
                var sessions = context.HttpContext.RequestServices.GetRequiredService<IRefreshTokenService>();
                if (await sessions.IsFamilyRevokedAsync(userId, familyId, cancellationToken))
                    context.Fail("Access token session has been revoked.");
            }
        }
    };
});
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "__Host-myairpa_antiforgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.Path = "/";
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.Path = "/";
});
builder.Services.AddSignalR();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth-login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("auth-register", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 3, Window = TimeSpan.FromHours(1), QueueLimit = 0 }));
});
var corsOrigins = CorsOriginPolicy.Validate(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:5173"], builder.Environment.IsDevelopment());
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
    await SqliteSchemaUpgrade.ApplyAsync(db, CancellationToken.None);
    // Idempotent SQLite upgrade for databases created by the original MVP (EnsureCreated does not evolve schemas).
    await db.Database.ExecuteSqlRawAsync("""
        CREATE TABLE IF NOT EXISTS "Users" (
          "Id" TEXT NOT NULL CONSTRAINT "PK_Users" PRIMARY KEY,
          "TenantId" TEXT NOT NULL,
          "Email" TEXT NOT NULL,
          "NormalizedEmail" TEXT NOT NULL,
          "DisplayName" TEXT NOT NULL,
          "PasswordHash" TEXT NOT NULL,
          "Role" TEXT NOT NULL,
          "Enabled" INTEGER NOT NULL,
          "CreatedAt" TEXT NOT NULL,
          "LastLoginAt" TEXT NULL,
          CONSTRAINT "FK_Users_Tenants_TenantId" FOREIGN KEY ("TenantId") REFERENCES "Tenants" ("Id") ON DELETE CASCADE
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_Users_NormalizedEmail" ON "Users" ("NormalizedEmail");
        CREATE TABLE IF NOT EXISTS "AuditEvents" (
          "Id" TEXT NOT NULL CONSTRAINT "PK_AuditEvents" PRIMARY KEY,
          "TenantId" TEXT NOT NULL,
          "ActorUserId" TEXT NULL,
          "Action" TEXT NOT NULL,
          "ResourceType" TEXT NOT NULL,
          "ResourceId" TEXT NOT NULL,
          "IpAddress" TEXT NULL,
          "CreatedAt" TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_AuditEvents_TenantId_CreatedAt" ON "AuditEvents" ("TenantId", "CreatedAt");
        CREATE TRIGGER IF NOT EXISTS "TR_AuditEvents_NoUpdate" BEFORE UPDATE ON "AuditEvents" BEGIN SELECT RAISE(ABORT, 'AuditEvents is append-only'); END;
        CREATE TRIGGER IF NOT EXISTS "TR_AuditEvents_NoDelete" BEFORE DELETE ON "AuditEvents" BEGIN SELECT RAISE(ABORT, 'AuditEvents is append-only'); END;

        CREATE TABLE IF NOT EXISTS "AuthChallenges" (
          "Id" TEXT NOT NULL CONSTRAINT "PK_AuthChallenges" PRIMARY KEY,
          "TenantId" TEXT NOT NULL, "CompanyId" TEXT NOT NULL, "SystemId" TEXT NOT NULL, "TaskId" TEXT NULL,
          "Type" TEXT NOT NULL, "Status" TEXT NOT NULL, "DisplayMessage" TEXT NOT NULL, "ProviderKey" TEXT NOT NULL,
          "ProviderChallengeId" TEXT NULL, "ExpiresAt" TEXT NOT NULL, "CreatedAt" TEXT NOT NULL,
          "ResolvedAt" TEXT NULL, "ResolvedByUserId" TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_AuthChallenges_TenantId_Status_ExpiresAt" ON "AuthChallenges" ("TenantId", "Status", "ExpiresAt");
        CREATE TABLE IF NOT EXISTS "TaskApprovals" (
          "Id" TEXT NOT NULL CONSTRAINT "PK_TaskApprovals" PRIMARY KEY,
          "TenantId" TEXT NOT NULL, "TaskId" TEXT NOT NULL, "RequestedByUserId" TEXT NOT NULL,
          "DecidedByUserId" TEXT NULL, "Status" TEXT NOT NULL, "Reason" TEXT NOT NULL, "DecisionNote" TEXT NULL,
          "CreatedAt" TEXT NOT NULL, "DecidedAt" TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_TaskApprovals_TenantId_TaskId_Status" ON "TaskApprovals" ("TenantId", "TaskId", "Status");
        CREATE TABLE IF NOT EXISTS "CredentialReferences" (
          "Id" TEXT NOT NULL CONSTRAINT "PK_CredentialReferences" PRIMARY KEY,
          "TenantId" TEXT NOT NULL, "CompanyId" TEXT NOT NULL, "SystemId" TEXT NULL,
          "Name" TEXT NOT NULL, "CredentialType" TEXT NOT NULL, "VaultProvider" TEXT NOT NULL,
          "SecretReference" TEXT NOT NULL, "Enabled" INTEGER NOT NULL, "CreatedAt" TEXT NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_CredentialReferences_TenantId_CompanyId_Name" ON "CredentialReferences" ("TenantId", "CompanyId", "Name");
        """, cancellationToken: CancellationToken.None);
}
app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "MyAIRPASystem.Api" }));

var browserAuth = app.MapGroup("/api/v1/browser-auth");
const string browserRefreshCookieName = "__Host-myairpa_refresh";
var browserAuthOrigins = builder.Configuration.GetSection("BrowserAuth:Origins").Get<string[]>() ?? [];

bool IsAllowedBrowserAuthRequest(HttpContext context, bool requireOrigin = true)
{
    if (!context.Request.IsHttps) return false;
    var configuredOrigin = $"https://{context.Request.Host.Value}";
    if (!browserAuthOrigins.Contains(configuredOrigin, StringComparer.OrdinalIgnoreCase)) return false;
    var origin = context.Request.Headers["Origin"].ToString();
    if (string.IsNullOrWhiteSpace(origin)) return !requireOrigin;
    return browserAuthOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase) &&
        string.Equals(origin, configuredOrigin, StringComparison.OrdinalIgnoreCase);
}

DateTimeOffset BrowserRefreshCookieExpiry() =>
    DateTimeOffset.UtcNow.AddDays(Math.Clamp(
        int.TryParse(builder.Configuration["RefreshToken:ExpiresDays"], out var days) ? days : 30, 1, 90));

CookieOptions BrowserRefreshCookieOptions(DateTimeOffset? expires = null) => new()
{
    HttpOnly = true,
    Secure = true,
    SameSite = SameSiteMode.Strict,
    Path = "/",
    Expires = expires,
    IsEssential = true
};

async Task<bool> ValidateBrowserMutationAsync(HttpContext context, IAntiforgery antiforgery)
{
    if (!IsAllowedBrowserAuthRequest(context)) return false;
    try
    {
        await antiforgery.ValidateRequestAsync(context);
        return true;
    }
    catch (AntiforgeryValidationException)
    {
        return false;
    }
}

browserAuth.MapGet("/antiforgery", (HttpContext http, IAntiforgery antiforgery) =>
{
    if (!IsAllowedBrowserAuthRequest(http, requireOrigin: false)) return Results.StatusCode(StatusCodes.Status403Forbidden);
    var tokens = antiforgery.GetAndStoreTokens(http);
    return Results.Ok(new { requestToken = tokens.RequestToken });
});

browserAuth.MapPost("/register", async (BrowserRegisterRequest request, AppDbContext db, IPasswordService passwords,
    ITokenService tokens, IRefreshTokenService refreshTokens, IAntiforgery antiforgery, HttpContext http, CancellationToken ct) =>
{
    if (!await ValidateBrowserMutationAsync(http, antiforgery)) return Results.StatusCode(StatusCodes.Status400BadRequest);
    if (string.IsNullOrWhiteSpace(request.TenantName) || string.IsNullOrWhiteSpace(request.Email) ||
        string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 12)
        return Results.BadRequest(new { message = "租户名称、邮箱必填，密码至少 12 位" });
    var email = request.Email.Trim().ToUpperInvariant();
    if (await db.Users.AnyAsync(x => x.NormalizedEmail == email, ct)) return Results.Conflict(new { message = "邮箱已注册" });
    var tenant = new Tenant { Name = request.TenantName.Trim(), Code = Guid.NewGuid().ToString("N")[..10] };
    var user = new AppUser { TenantId = tenant.Id, Email = request.Email.Trim(), NormalizedEmail = email,
        PasswordHash = passwords.Hash(request.Password),
        DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? request.Email.Trim() : request.DisplayName.Trim(),
        Role = "Owner" };
    db.Tenants.Add(tenant);
    db.Users.Add(user);
    db.AuditEvents.Add(new AuditEvent { TenantId = tenant.Id, ActorUserId = user.Id, Action = "auth.browser_register",
        ResourceType = "Tenant", ResourceId = tenant.Id.ToString(), IpAddress = http.Connection.RemoteIpAddress?.ToString() });
    await db.SaveChangesAsync(ct);
    var issued = await refreshTokens.IssueAsync(user, http.Connection.RemoteIpAddress?.ToString(), ct);
    var token = tokens.Create(user, null, issued.FamilyId);
    http.Response.Cookies.Append(browserRefreshCookieName, issued.Token,
        BrowserRefreshCookieOptions(BrowserRefreshCookieExpiry()));
    return Results.Ok(BrowserTokenResponse.From(token));
}).RequireRateLimiting("auth-register");

browserAuth.MapPost("/login", async (LoginRequest request, AppDbContext db, IPasswordService passwords,
    ITokenService tokens, IRefreshTokenService refreshTokens, IAntiforgery antiforgery, HttpContext http, CancellationToken ct) =>
{
    if (!await ValidateBrowserMutationAsync(http, antiforgery)) return Results.StatusCode(StatusCodes.Status400BadRequest);
    if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        return Results.BadRequest(new { message = "邮箱和密码不能为空" });
    var email = request.Email.Trim().ToUpperInvariant();
    var user = await db.Users.SingleOrDefaultAsync(x => x.NormalizedEmail == email && x.Enabled, ct);
    if (user is null || !passwords.Verify(request.Password, user.PasswordHash)) return Results.Unauthorized();
    user.LastLoginAt = DateTime.UtcNow;
    db.AuditEvents.Add(new AuditEvent { TenantId = user.TenantId, ActorUserId = user.Id, Action = "auth.browser_login",
        ResourceType = "User", ResourceId = user.Id.ToString(), IpAddress = http.Connection.RemoteIpAddress?.ToString() });
    await db.SaveChangesAsync(ct);
    var issued = await refreshTokens.IssueAsync(user, http.Connection.RemoteIpAddress?.ToString(), ct);
    var token = tokens.Create(user, null, issued.FamilyId);
    http.Response.Cookies.Append(browserRefreshCookieName, issued.Token,
        BrowserRefreshCookieOptions(BrowserRefreshCookieExpiry()));
    return Results.Ok(BrowserTokenResponse.From(token));
}).RequireRateLimiting("auth-login");

browserAuth.MapPost("/refresh", async (ITokenService tokens, IRefreshTokenService refreshTokens,
    IAntiforgery antiforgery, HttpContext http, CancellationToken ct) =>
{
    if (!await ValidateBrowserMutationAsync(http, antiforgery)) return Results.StatusCode(StatusCodes.Status400BadRequest);
    if (!http.Request.Cookies.TryGetValue(browserRefreshCookieName, out var presented) || string.IsNullOrWhiteSpace(presented))
        return Results.Unauthorized();
    var rotated = await refreshTokens.RotateAsync(presented, http.Connection.RemoteIpAddress?.ToString(), ct);
    if (rotated is null)
    {
        http.Response.Cookies.Delete(browserRefreshCookieName, BrowserRefreshCookieOptions());
        return Results.Unauthorized();
    }
    http.Response.Cookies.Append(browserRefreshCookieName, rotated.RefreshToken,
        BrowserRefreshCookieOptions(BrowserRefreshCookieExpiry()));
    return Results.Ok(BrowserTokenResponse.From(tokens.Create(rotated.User, null, rotated.FamilyId)));
}).RequireRateLimiting("auth-login");

browserAuth.MapPost("/logout", async (IRefreshTokenService refreshTokens, IRevokedAccessTokenService accessTokens,
    IAntiforgery antiforgery, HttpContext http, CancellationToken ct) =>
{
    if (!await ValidateBrowserMutationAsync(http, antiforgery)) return Results.StatusCode(StatusCodes.Status400BadRequest);
    if (http.Request.Cookies.TryGetValue(browserRefreshCookieName, out var presented) && !string.IsNullOrWhiteSpace(presented))
        await refreshTokens.RevokeAsync(presented, http.Connection.RemoteIpAddress?.ToString(), ct);
    if (http.User.Identity?.IsAuthenticated == true)
        await accessTokens.RevokeCurrentAsync(http.User, http.Connection.RemoteIpAddress?.ToString(), ct);
    http.Response.Cookies.Delete(browserRefreshCookieName, BrowserRefreshCookieOptions());
    return Results.NoContent();
}).RequireRateLimiting("auth-login");

var auth = app.MapGroup("/api/v1/auth");
auth.MapPost("/register", async (RegisterRequest request, AppDbContext db, IPasswordService passwords, ITokenService tokens, IRefreshTokenService refreshTokens, HttpContext http, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.TenantName) || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 12)
        return Results.BadRequest(new { message = "租户名称、邮箱必填，密码至少 12 位" });
    var email = request.Email.Trim().ToUpperInvariant();
    if (await db.Users.AnyAsync(x => x.NormalizedEmail == email, ct)) return Results.Conflict(new { message = "邮箱已注册" });
    var tenant = new Tenant { Name = request.TenantName.Trim(), Code = Guid.NewGuid().ToString("N")[..10] };
    var user = new AppUser { TenantId = tenant.Id, Email = request.Email.Trim(), NormalizedEmail = email,
        PasswordHash = passwords.Hash(request.Password), DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? request.Email.Trim() : request.DisplayName.Trim(), Role = "Owner" };
    db.Tenants.Add(tenant); db.Users.Add(user);
    db.AuditEvents.Add(new AuditEvent { TenantId = tenant.Id, ActorUserId = user.Id, Action = "auth.register", ResourceType = "Tenant", ResourceId = tenant.Id.ToString(), IpAddress = http.Connection.RemoteIpAddress?.ToString() });
    await db.SaveChangesAsync(ct);
    var refreshToken = await refreshTokens.IssueAsync(user, http.Connection.RemoteIpAddress?.ToString(), ct);
    return Results.Ok(tokens.Create(user, refreshToken.Token, refreshToken.FamilyId));
}).RequireRateLimiting("auth-register");
auth.MapPost("/login", async (LoginRequest request, AppDbContext db, IPasswordService passwords, ITokenService tokens, IRefreshTokenService refreshTokens, HttpContext http, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password)) return Results.BadRequest(new { message = "邮箱和密码不能为空" });
    var email = request.Email.Trim().ToUpperInvariant();
    var user = await db.Users.SingleOrDefaultAsync(x => x.NormalizedEmail == email && x.Enabled, ct);
    if (user is null || !passwords.Verify(request.Password, user.PasswordHash)) return Results.Unauthorized();
    user.LastLoginAt = DateTime.UtcNow;
    db.AuditEvents.Add(new AuditEvent { TenantId = user.TenantId, ActorUserId = user.Id, Action = "auth.login", ResourceType = "User", ResourceId = user.Id.ToString(), IpAddress = http.Connection.RemoteIpAddress?.ToString() });
    await db.SaveChangesAsync(ct);
    var refreshToken = await refreshTokens.IssueAsync(user, http.Connection.RemoteIpAddress?.ToString(), ct);
    return Results.Ok(tokens.Create(user, refreshToken.Token, refreshToken.FamilyId));
}).RequireRateLimiting("auth-login");
auth.MapPost("/logout", async (RefreshRequest request, IRefreshTokenService refreshTokens, IRevokedAccessTokenService accessTokens, HttpContext http, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.RefreshToken)) return Results.BadRequest(new { message = "RefreshToken 不能为空。" });
    await refreshTokens.RevokeAsync(request.RefreshToken, http.Connection.RemoteIpAddress?.ToString(), ct);
    if (http.User.Identity?.IsAuthenticated == true)
        await accessTokens.RevokeCurrentAsync(http.User, http.Connection.RemoteIpAddress?.ToString(), ct);
    return Results.NoContent();
}).RequireRateLimiting("auth-login");
auth.MapPost("/refresh", async (RefreshRequest request, ITokenService tokens, IRefreshTokenService refreshTokens, HttpContext http, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.RefreshToken)) return Results.BadRequest(new { message = "RefreshToken 不能为空。" });
    var rotated = await refreshTokens.RotateAsync(request.RefreshToken, http.Connection.RemoteIpAddress?.ToString(), ct);
    if (rotated is null) return Results.Unauthorized();
    return Results.Ok(tokens.Create(rotated.User, rotated.RefreshToken, rotated.FamilyId));
}).RequireRateLimiting("auth-login");

auth.MapGet("/sessions", async (ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
{
    var userId = principal.GetUserId();
    var now = DateTime.UtcNow;
    // Select the newest 100 session families, not the newest 500 token rows.
    // A frequently rotated family must not hide another device from the inventory.
    var familyIds = await db.RefreshTokens.AsNoTracking()
        .Where(x => x.UserId == userId)
        .GroupBy(x => x.FamilyId)
        .Select(group => new { FamilyId = group.Key, LastRotatedAt = group.Max(x => x.CreatedAt) })
        .OrderByDescending(x => x.LastRotatedAt)
        .Take(100)
        .Select(x => x.FamilyId)
        .ToListAsync(ct);
    var records = await db.RefreshTokens.AsNoTracking()
        .Where(x => x.UserId == userId && familyIds.Contains(x.FamilyId))
        .Select(x => new { x.FamilyId, x.CreatedAt, x.ExpiresAt, x.RevokedAt, x.CreatedByIp, x.RevokedByIp })
        .ToListAsync(ct);
    var sessions = records.GroupBy(x => x.FamilyId)
        .Select(group =>
        {
            var ordered = group.OrderBy(x => x.CreatedAt).ToArray();
            var latest = ordered[^1];
            return new
            {
                familyId = group.Key,
                createdAt = ordered[0].CreatedAt,
                lastRotatedAt = latest.CreatedAt,
                expiresAt = latest.ExpiresAt,
                active = group.Any(x => x.RevokedAt is null && x.ExpiresAt > now),
                lastIpAddress = latest.CreatedByIp,
                revokedAt = ordered.Where(x => x.RevokedAt.HasValue).Select(x => x.RevokedAt).Max()
            };
        })
        .OrderByDescending(x => x.lastRotatedAt)
        .ToArray();
    return Results.Ok(sessions);
}).RequireAuthorization();

auth.MapPost("/sessions/{familyId:guid}/revoke", async (
    Guid familyId, ClaimsPrincipal principal, AppDbContext db, HttpContext http, CancellationToken ct) =>
{
    var userId = principal.GetUserId();
    await using var transaction = await db.Database.BeginTransactionAsync(ct);
    var familyExists = await db.RefreshTokens.AnyAsync(x => x.UserId == userId && x.FamilyId == familyId, ct);
    if (!familyExists) return Results.NotFound();

    var now = DateTime.UtcNow;
    var ipAddress = http.Connection.RemoteIpAddress?.ToString();
    var revokedCount = await db.RefreshTokens
        .Where(x => x.UserId == userId && x.FamilyId == familyId && x.RevokedAt == null)
        .ExecuteUpdateAsync(update => update
            .SetProperty(x => x.RevokedAt, now)
            .SetProperty(x => x.RevokedByIp, ipAddress), ct);
    if (revokedCount > 0)
    {
        var tenantId = principal.GetTenantId();
        db.AuditEvents.Add(new AuditEvent
        {
            TenantId = tenantId, ActorUserId = userId, Action = "auth.session_family_revoked",
            ResourceType = "RefreshTokenFamily", ResourceId = familyId.ToString(), IpAddress = ipAddress
        });
        await db.SaveChangesAsync(ct);
    }
    await transaction.CommitAsync(ct);
    return Results.NoContent();
}).RequireAuthorization();

var api = app.MapGroup("/api/v1").RequireAuthorization();
api.MapGet("/tasks/{taskId:guid}/checkpoints", async (Guid taskId, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
{
    var tenantId = principal.GetTenantId();
    if (!await db.AutomationTasks.AnyAsync(x => x.Id == taskId && x.TenantId == tenantId, ct))
        return Results.NotFound();
    var checkpoints = await db.TaskCheckpoints.AsNoTracking()
        .Where(x => x.TaskId == taskId && x.TenantId == tenantId)
        .OrderBy(x => x.Sequence)
        .Select(x => new { x.Sequence, x.Stage, x.Status, x.PayloadSha256, x.CreatedAt })
        .ToListAsync(ct);
    return Results.Ok(checkpoints);
});
api.MapGet("/tasks/{taskId:guid}/artifacts", async (Guid taskId, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
{
    var tenantId = principal.GetTenantId();
    if (!await db.AutomationTasks.AnyAsync(x => x.Id == taskId && x.TenantId == tenantId, ct))
        return Results.NotFound();
    var artifacts = await db.AutomationArtifacts.AsNoTracking()
        .Where(x => x.TaskId == taskId && x.TenantId == tenantId)
        .OrderBy(x => x.CreatedAt)
        .Select(x => new { x.Id, x.FileName, x.ContentType, x.SizeBytes, x.Sha256, x.CreatedAt })
        .ToListAsync(ct);
    return Results.Ok(artifacts);
});
api.MapGet("/tasks/{taskId:guid}/artifacts/{artifactId:guid}", async (Guid taskId, Guid artifactId, ClaimsPrincipal principal, AppDbContext db, IConfiguration configuration, CancellationToken ct) =>
{
    var tenantId = principal.GetTenantId();
    var artifact = await db.AutomationArtifacts.AsNoTracking()
        .SingleOrDefaultAsync(x => x.Id == artifactId && x.TaskId == taskId && x.TenantId == tenantId, ct);
    if (artifact is null || !ArtifactCatalog.TryResolvePath(configuration["Browser:ArtifactsPath"] ?? "artifacts/browser", artifact, out var path))
        return Results.NotFound();

    // Hash the same open file handle that is returned to the client, avoiding a
    // path re-open between verification and download.
    var stream = await ArtifactCatalog.OpenVerifiedReadAsync(artifact, path, ct);
    if (stream is null)
    {
        db.AuditEvents.Add(new AuditEvent
        {
            TenantId = tenantId, ActorUserId = principal.GetUserId(), Action = "artifact.integrity_check_failed",
            ResourceType = "AutomationArtifact", ResourceId = artifact.Id.ToString()
        });
        await db.SaveChangesAsync(ct);
        return Results.Conflict(new { message = "Artifact is unavailable or failed its integrity check." });
    }

    db.AuditEvents.Add(new AuditEvent { TenantId = tenantId, ActorUserId = principal.GetUserId(), Action = "artifact.downloaded", ResourceType = "AutomationArtifact", ResourceId = artifact.Id.ToString() });
    await db.SaveChangesAsync(ct);
    return Results.File(stream, artifact.ContentType, artifact.FileName, enableRangeProcessing: false);
}).RequireAuthorization();
api.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new { userId = user.FindFirstValue(ClaimTypes.NameIdentifier), tenantId = user.FindFirstValue("tenant_id"), email = user.FindFirstValue(ClaimTypes.Email), role = user.FindFirstValue(ClaimTypes.Role) }));
api.MapGet("/users", async (ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Users.AsNoTracking().Where(x => x.TenantId == principal.GetTenantId())
        .Select(x => new UserSummary(x.Id, x.Email, x.DisplayName, x.Role, x.Enabled, x.CreatedAt)).ToListAsync(ct)))
    .RequireAuthorization(policy => policy.RequireRole("Owner", "Admin"));
api.MapPost("/users", async (CreateUserRequest request, ClaimsPrincipal principal, AppDbContext db, IPasswordService passwords, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 12)
        return Results.BadRequest(new { message = "邮箱必填，密码至少 12 位" });
    var role = request.Role?.Trim();
    if (role is not ("Admin" or "Operator" or "Viewer")) return Results.BadRequest(new { message = "角色仅允许 Admin、Operator、Viewer" });
    var email = request.Email.Trim().ToUpperInvariant();
    if (await db.Users.AnyAsync(x => x.NormalizedEmail == email, ct)) return Results.Conflict(new { message = "邮箱已注册" });
    var user = new AppUser { TenantId = principal.GetTenantId(), Email = request.Email.Trim(), NormalizedEmail = email,
        DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? request.Email.Trim() : request.DisplayName.Trim(),
        PasswordHash = passwords.Hash(request.Password), Role = role };
    db.Users.Add(user);
    db.AuditEvents.Add(new AuditEvent { TenantId = user.TenantId, ActorUserId = Guid.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!), Action = "user.create", ResourceType = "User", ResourceId = user.Id.ToString() });
    await db.SaveChangesAsync(ct);
    return Results.Created($"/api/v1/users/{user.Id}", new UserSummary(user.Id, user.Email, user.DisplayName, user.Role, user.Enabled, user.CreatedAt));
}).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin"));
api.MapPut("/users/{userId:guid}/access", async (Guid userId, UpdateUserAccessRequest request, ClaimsPrincipal principal, AppDbContext db, HttpContext http, CancellationToken ct) =>
{
    var actorId = principal.GetUserId();
    if (userId == actorId) return Results.Conflict(new { message = "不能通过此接口修改自己的角色或启用状态。" });
    await using var transaction = await db.Database.BeginTransactionAsync(ct);
    var user = await db.Users.SingleOrDefaultAsync(x => x.Id == userId && x.TenantId == principal.GetTenantId(), ct);
    if (user is null) return Results.NotFound();
    if (user.Role == "Owner") return Results.Conflict(new { message = "租户 Owner 账号受保护，不能通过成员管理接口修改。" });
    var role = request.Role?.Trim();
    if (role is not ("Admin" or "Operator" or "Viewer"))
        return Results.BadRequest(new { message = "角色仅允许 Admin、Operator、Viewer。" });

    var accessChanged = !string.Equals(user.Role, role, StringComparison.Ordinal) || user.Enabled != request.Enabled;
    user.Role = role;
    user.Enabled = request.Enabled;
    var revokedSessions = 0;
    if (accessChanged)
    {
        var now = DateTime.UtcNow;
        revokedSessions = await db.RefreshTokens
            .Where(x => x.UserId == user.Id && x.RevokedAt == null)
            .ExecuteUpdateAsync(update => update
                .SetProperty(x => x.RevokedAt, now)
                .SetProperty(x => x.RevokedByIp, http.Connection.RemoteIpAddress?.ToString()), ct);
    }
    db.AuditEvents.Add(new AuditEvent
    {
        TenantId = user.TenantId, ActorUserId = actorId, Action = "user.access_updated",
        ResourceType = "User", ResourceId = user.Id.ToString()
    });
    if (revokedSessions > 0)
        db.AuditEvents.Add(new AuditEvent
        {
            TenantId = user.TenantId, ActorUserId = actorId, Action = "auth.sessions_revoked_by_user_access_change",
            ResourceType = "User", ResourceId = user.Id.ToString(), IpAddress = http.Connection.RemoteIpAddress?.ToString()
        });
    await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
    return Results.Ok(new UserSummary(user.Id, user.Email, user.DisplayName, user.Role, user.Enabled, user.CreatedAt));
}).RequireAuthorization(policy => policy.RequireRole("Owner"));
api.MapGet("/audit", async (
    ClaimsPrincipal principal,
    AppDbContext db,
    int? take,
    string? action,
    string? resourceType,
    DateTime? fromUtc,
    DateTime? toUtc,
    CancellationToken ct) =>
{
    if (fromUtc.HasValue && toUtc.HasValue && fromUtc.Value > toUtc.Value)
        return Results.BadRequest(new { message = "fromUtc 不能晚于 toUtc。" });

    var query = db.AuditEvents.AsNoTracking().Where(x => x.TenantId == principal.GetTenantId());
    if (!string.IsNullOrWhiteSpace(action))
        query = query.Where(x => x.Action == action.Trim());
    if (!string.IsNullOrWhiteSpace(resourceType))
        query = query.Where(x => x.ResourceType == resourceType.Trim());
    if (fromUtc.HasValue)
        query = query.Where(x => x.CreatedAt >= fromUtc.Value.ToUniversalTime());
    if (toUtc.HasValue)
        query = query.Where(x => x.CreatedAt <= toUtc.Value.ToUniversalTime());

    return Results.Ok(await query.OrderByDescending(x => x.CreatedAt)
        .Take(Math.Clamp(take ?? 50, 1, 200)).ToListAsync(ct));
}).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin"));
api.MapGet("/tenants/current", async (ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
{
    var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(x => x.Id == principal.GetTenantId(), ct);
    return tenant is null ? Results.NotFound() : Results.Ok(tenant);
});
api.MapGet("/companies", async (ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Companies.AsNoTracking().Where(x => x.TenantId == principal.GetTenantId()).OrderBy(x => x.Name).ToListAsync(ct)));
api.MapPost("/companies", async (CreateCompanyRequest request, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Name)) return Results.BadRequest(new { message = "企业名称不能为空" });
    var entity = new Company { TenantId = principal.GetTenantId(), Name = request.Name.Trim(), Code = string.IsNullOrWhiteSpace(request.Code) ? Guid.NewGuid().ToString("N")[..8] : request.Code.Trim() };
    db.Companies.Add(entity);
    db.AuditEvents.Add(new AuditEvent { TenantId = entity.TenantId, ActorUserId = principal.GetUserId(), Action = "company.created", ResourceType = "Company", ResourceId = entity.Id.ToString() });
    await db.SaveChangesAsync(ct);
    return Results.Created($"/api/v1/companies/{entity.Id}", entity);
}).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin"));
api.MapGet("/systems", async (Guid companyId, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Systems.AsNoTracking().Where(x => x.CompanyId == companyId && x.Company!.TenantId == principal.GetTenantId()).ToListAsync(ct)));
api.MapPost("/systems", async (CreateSystemRequest request, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.AdapterKey)) return Results.BadRequest();
    if (!await db.Companies.AnyAsync(x => x.Id == request.CompanyId && x.TenantId == principal.GetTenantId(), ct)) return Results.NotFound(new { message = "企业不存在" });
    var entity = new AutomationSystem { CompanyId = request.CompanyId, Name = request.Name.Trim(), Code = string.IsNullOrWhiteSpace(request.Code) ? Guid.NewGuid().ToString("N")[..8] : request.Code.Trim(), AdapterKey = request.AdapterKey.Trim() };
    db.Systems.Add(entity);
    db.AuditEvents.Add(new AuditEvent { TenantId = principal.GetTenantId(), ActorUserId = principal.GetUserId(), Action = "system.created", ResourceType = "AutomationSystem", ResourceId = entity.Id.ToString() });
    await db.SaveChangesAsync(ct);
    return Results.Created($"/api/v1/systems/{entity.Id}", entity);
}).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin"));
api.MapPut("/systems/{systemId:guid}/configuration", async (Guid systemId, UpdateSystemConfigurationRequest request, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
{
    var tenantId = principal.GetTenantId();
    var system = await db.Systems.Include(x => x.Company)
        .SingleOrDefaultAsync(x => x.Id == systemId && x.Company!.TenantId == tenantId, ct);
    if (system is null) return Results.NotFound();
    if (!AdapterConfigurationValidator.TryNormalize(request.ConfigurationJson, out var normalized, out var credentialIds, out var error))
        return Results.BadRequest(new { message = error });
    var distinctIds = credentialIds.Distinct().ToArray();
    if (distinctIds.Length > 0)
    {
        var validCount = await db.CredentialReferences.CountAsync(x =>
            distinctIds.Contains(x.Id) && x.TenantId == tenantId && x.CompanyId == system.CompanyId &&
            (x.SystemId == null || x.SystemId == system.Id) && x.Enabled, ct);
        if (validCount != distinctIds.Length)
            return Results.BadRequest(new { message = "配置引用了不存在、已停用或不属于当前租户/企业/系统的凭据引用" });
    }
    system.ConfigurationJson = normalized;
    db.AuditEvents.Add(new AuditEvent { TenantId = tenantId, ActorUserId = principal.GetUserId(), Action = "system.configuration_updated", ResourceType = "AutomationSystem", ResourceId = system.Id.ToString() });
    await db.SaveChangesAsync(ct);
    return Results.Ok(new { system.Id, system.AdapterKey, system.ConfigurationJson });
}).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin"));
api.MapGet("/adapters", (IAutomationAdapterRegistry registry) =>
    Results.Ok(registry.All.Select(x => new { x.Key, capabilities = x.Capabilities })));
api.MapPost("/tasks/{taskId:guid}/configure", async (Guid taskId, ConfigureTaskRequest request, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
{
    var tenantId = principal.GetTenantId();
    var task = await db.AutomationTasks.SingleOrDefaultAsync(x => x.Id == taskId && x.TenantId == tenantId, ct);
    if (task is null) return Results.NotFound();
    var system = await db.Systems.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.SystemId && x.CompanyId == task.CompanyId && x.Enabled && x.Company!.TenantId == tenantId, ct);
    if (system is null) return Results.BadRequest(new { message = "自动化系统不存在、已停用或不属于当前企业" });
    task.SystemId = system.Id;
    if (task.Status == "WaitingForConfiguration") task.Status = "Queued";
    task.LastError = null;
    task.CompletedAt = null;
    db.AuditEvents.Add(new AuditEvent { TenantId = tenantId, ActorUserId = principal.GetUserId(), Action = "task.configured", ResourceType = "AutomationTask", ResourceId = task.Id.ToString() });
    await db.SaveChangesAsync(ct);
    return Results.Ok(task);
}).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin", "Operator"));
api.MapGet("/tasks", async (ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
    Results.Ok(await db.AutomationTasks.AsNoTracking().Where(x => x.TenantId == principal.GetTenantId()).OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(ct)));
api.MapPost("/tasks", async (CreateTaskApiRequest request, ClaimsPrincipal principal, AppDbContext db, ITaskDispatcher dispatcher, CancellationToken ct) =>
{
    var tenantId = principal.GetTenantId();
    if (request.CompanyId == Guid.Empty || string.IsNullOrWhiteSpace(request.Instruction)) return Results.BadRequest(new { message = "CompanyId 和 Instruction 为必填项" });
    if (!await db.Companies.AnyAsync(x => x.Id == request.CompanyId && x.TenantId == tenantId, ct)) return Results.NotFound(new { message = "企业不存在" });
    if (request.SystemId.HasValue && !await db.Systems.AnyAsync(x => x.Id == request.SystemId && x.CompanyId == request.CompanyId, ct)) return Results.BadRequest(new { message = "自动化系统不属于指定企业" });
    var userId = principal.GetUserId();
    var task = await dispatcher.DispatchAsync(new CreateTaskRequest(tenantId, userId, request.CompanyId, request.SystemId, request.Instruction, request.InputMode, request.RequiresApproval), ct);
    if (request.RequiresApproval)
        db.TaskApprovals.Add(new TaskApproval { TenantId = tenantId, TaskId = task.Id, RequestedByUserId = userId, Reason = "任务创建时标记为高风险，执行前需要审批。" });
    db.AuditEvents.Add(new AuditEvent { TenantId = tenantId, ActorUserId = userId, Action = "task.created", ResourceType = "AutomationTask", ResourceId = task.Id.ToString() });
    await db.SaveChangesAsync(ct);
    return Results.Accepted($"/api/v1/tasks/{task.Id}", task);
}).RequireAuthorization(policy => policy.RequireRole("Owner", "Admin", "Operator"));
app.MapGet("/health/live", () => Results.Ok(new { status = "live" })).AllowAnonymous();
app.MapGet("/health/ready", async (AppDbContext db, CancellationToken ct) =>
{
    try { return await db.Database.CanConnectAsync(ct) ? Results.Ok(new { status = "ready" }) : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable); }
    catch { return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable); }
}).AllowAnonymous();
app.MapWorkflowEndpoints();
app.MapAgentEndpoints();
app.MapVoiceEndpoints();
app.MapSmartCardEndpoints();
app.MapHub<TaskHub>("/hubs/tasks").RequireAuthorization();
app.Run();

public sealed record ConfigureTaskRequest(Guid SystemId);
public sealed record UserSummary(Guid Id, string Email, string DisplayName, string Role, bool Enabled, DateTime CreatedAt);
public sealed record CreateUserRequest(string Email, string Password, string? DisplayName, string? Role);
public sealed record UpdateUserAccessRequest(string Role, bool Enabled);
public sealed record RegisterRequest(string TenantName, string Email, string Password, string? DisplayName);
public sealed record LoginRequest(string Email, string Password);
public sealed record RefreshRequest(string RefreshToken);
public sealed record BrowserRegisterRequest(string TenantName, string Email, string Password, string? DisplayName);
public sealed record BrowserTokenResponse(string AccessToken, DateTime ExpiresAtUtc, Guid UserId, Guid TenantId, string Email, string DisplayName, string Role)
{
    public static BrowserTokenResponse From(TokenResponse token) => new(token.AccessToken, token.ExpiresAtUtc, token.UserId, token.TenantId, token.Email, token.DisplayName, token.Role);
}
public sealed record CreateCompanyRequest(string Name, string? Code);
public sealed record CreateSystemRequest(Guid CompanyId, string Name, string? Code, string AdapterKey);
public sealed record UpdateSystemConfigurationRequest(string ConfigurationJson);
public sealed record CreateTaskApiRequest(Guid CompanyId, Guid? SystemId, string Instruction, string? InputMode, bool RequiresApproval = false);
public sealed record CreateTaskRequest(Guid TenantId, Guid CreatedByUserId, Guid CompanyId, Guid? SystemId, string Instruction, string? InputMode, bool RequiresApproval = false);
internal static class ClaimsPrincipalExtensions
{
    public static Guid GetTenantId(this ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue("tenant_id"), out var id) ? id : throw new UnauthorizedAccessException("Token 缺少租户声明");
}

public partial class Program { }
