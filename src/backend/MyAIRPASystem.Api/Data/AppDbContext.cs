using Microsoft.EntityFrameworkCore;
namespace MyAIRPASystem.Api.Data;
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<AutomationSystem> Systems => Set<AutomationSystem>();
    public DbSet<AutomationTask> AutomationTasks => Set<AutomationTask>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Tenant>().HasIndex(x => x.Code).IsUnique();
        b.Entity<AppUser>().HasIndex(x => x.NormalizedEmail).IsUnique();
        b.Entity<AppUser>().HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Company>().HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        b.Entity<Company>().HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AutomationSystem>().HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
        b.Entity<AutomationSystem>().HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AutomationTask>().HasIndex(x => new { x.TenantId, x.CreatedAt });
        b.Entity<AuditEvent>().HasIndex(x => new { x.TenantId, x.CreatedAt });
    }
}
