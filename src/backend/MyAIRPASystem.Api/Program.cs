using Microsoft.EntityFrameworkCore;
using MyAIRPASystem.Api.Data;
using MyAIRPASystem.Api.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? "Data Source=myairpa.db"));
builder.Services.AddScoped<ITaskDispatcher, TaskDispatcher>();
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:5173"])
     .AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors();
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
}
app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "MyAIRPASystem.Api" }));

app.MapGet("/api/v1/tenants", async (AppDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Tenants.AsNoTracking().OrderBy(x => x.Name).ToListAsync(ct)));
app.MapPost("/api/v1/tenants", async (CreateTenantRequest request, AppDbContext db, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Name)) return Results.BadRequest(new { message = "租户名称不能为空" });
    var entity = new Tenant { Name = request.Name.Trim(), Code = string.IsNullOrWhiteSpace(request.Code) ? Guid.NewGuid().ToString("N")[..8] : request.Code.Trim() };
    db.Tenants.Add(entity); await db.SaveChangesAsync(ct);
    return Results.Created($"/api/v1/tenants/{entity.Id}", entity);
});
app.MapGet("/api/v1/companies", async (Guid tenantId, AppDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Companies.AsNoTracking().Where(x => x.TenantId == tenantId).ToListAsync(ct)));
app.MapPost("/api/v1/companies", async (CreateCompanyRequest request, AppDbContext db, CancellationToken ct) =>
{
    if (request.TenantId == Guid.Empty || string.IsNullOrWhiteSpace(request.Name)) return Results.BadRequest();
    if (!await db.Tenants.AnyAsync(x => x.Id == request.TenantId, ct)) return Results.NotFound(new { message = "租户不存在" });
    var entity = new Company { TenantId = request.TenantId, Name = request.Name.Trim(), Code = string.IsNullOrWhiteSpace(request.Code) ? Guid.NewGuid().ToString("N")[..8] : request.Code.Trim() };
    db.Companies.Add(entity); await db.SaveChangesAsync(ct);
    return Results.Created($"/api/v1/companies/{entity.Id}", entity);
});
app.MapGet("/api/v1/systems", async (Guid companyId, AppDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Systems.AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync(ct)));
app.MapPost("/api/v1/systems", async (CreateSystemRequest request, AppDbContext db, CancellationToken ct) =>
{
    if (request.CompanyId == Guid.Empty || string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.AdapterKey)) return Results.BadRequest();
    if (!await db.Companies.AnyAsync(x => x.Id == request.CompanyId, ct)) return Results.NotFound(new { message = "企业不存在" });
    var entity = new AutomationSystem { CompanyId = request.CompanyId, Name = request.Name.Trim(), Code = string.IsNullOrWhiteSpace(request.Code) ? Guid.NewGuid().ToString("N")[..8] : request.Code.Trim(), AdapterKey = request.AdapterKey.Trim() };
    db.Systems.Add(entity); await db.SaveChangesAsync(ct);
    return Results.Created($"/api/v1/systems/{entity.Id}", entity);
});
app.MapGet("/api/v1/tasks", async (AppDbContext db, Guid? tenantId, CancellationToken ct) =>
{
    var query = db.AutomationTasks.AsNoTracking();
    if (tenantId.HasValue) query = query.Where(x => x.TenantId == tenantId.Value);
    return Results.Ok(await query.OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(ct));
});
app.MapPost("/api/v1/tasks", async (CreateTaskRequest request, AppDbContext db, ITaskDispatcher dispatcher, CancellationToken ct) =>
{
    if (request.TenantId == Guid.Empty || request.CompanyId == Guid.Empty || string.IsNullOrWhiteSpace(request.Instruction))
        return Results.BadRequest(new { message = "TenantId、CompanyId 和 Instruction 为必填项" });
    if (!await db.Companies.AnyAsync(x => x.Id == request.CompanyId && x.TenantId == request.TenantId, ct))
        return Results.BadRequest(new { message = "企业不属于指定租户" });
    if (request.SystemId.HasValue && !await db.Systems.AnyAsync(x => x.Id == request.SystemId && x.CompanyId == request.CompanyId, ct))
        return Results.BadRequest(new { message = "自动化系统不属于指定企业" });
    var task = await dispatcher.DispatchAsync(request, ct);
    return Results.Accepted($"/api/v1/tasks/{task.Id}", task);
});
app.Run();

public sealed record CreateTenantRequest(string Name, string? Code);
public sealed record CreateCompanyRequest(Guid TenantId, string Name, string? Code);
public sealed record CreateSystemRequest(Guid CompanyId, string Name, string? Code, string AdapterKey);
public sealed record CreateTaskRequest(Guid TenantId, Guid CompanyId, Guid? SystemId, string Instruction, string? InputMode);
