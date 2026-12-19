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
    public DbSet<AuthChallenge> AuthChallenges => Set<AuthChallenge>();
    public DbSet<TaskApproval> TaskApprovals => Set<TaskApproval>();
    public DbSet<CredentialReference> CredentialReferences => Set<CredentialReference>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<RevokedAccessToken> RevokedAccessTokens => Set<RevokedAccessToken>();
    public DbSet<AutomationTaskCheckpoint> TaskCheckpoints => Set<AutomationTaskCheckpoint>();
    public DbSet<AutomationArtifact> AutomationArtifacts => Set<AutomationArtifact>();
    public DbSet<AgentPlan> AgentPlans => Set<AgentPlan>();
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
        b.Entity<AuthChallenge>().HasIndex(x => new { x.TenantId, x.Status, x.ExpiresAt });
        b.Entity<TaskApproval>().HasIndex(x => new { x.TenantId, x.TaskId, x.Status });
        b.Entity<CredentialReference>().HasIndex(x => new { x.TenantId, x.CompanyId, x.Name }).IsUnique();
        b.Entity<RefreshToken>().HasIndex(x => x.TokenHash).IsUnique();
        b.Entity<RefreshToken>().HasIndex(x => new { x.FamilyId, x.RevokedAt });
        b.Entity<RefreshToken>().HasIndex(x => new { x.UserId, x.ExpiresAt });
        b.Entity<RefreshToken>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<RevokedAccessToken>().HasKey(x => x.TokenId);
        b.Entity<RevokedAccessToken>().HasIndex(x => x.ExpiresAt);
        b.Entity<RevokedAccessToken>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AutomationTaskCheckpoint>().ToTable("AutomationTaskCheckpoints");
        b.Entity<AutomationTaskCheckpoint>().HasOne<AutomationTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AutomationTaskCheckpoint>().HasIndex(x => new { x.TaskId, x.Sequence }).IsUnique();
        b.Entity<AutomationTaskCheckpoint>().HasIndex(x => new { x.TenantId, x.TaskId, x.CreatedAt });
        b.Entity<AutomationArtifact>().HasIndex(x => new { x.TaskId, x.StorageKey }).IsUnique();
        b.Entity<AutomationArtifact>().HasIndex(x => new { x.TenantId, x.TaskId, x.CreatedAt });
        b.Entity<AutomationArtifact>().HasOne<AutomationTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AgentPlan>().HasIndex(x => new { x.TenantId, x.CompanyId, x.CreatedAt });
        b.Entity<AgentPlan>().HasIndex(x => x.TenantId).HasDatabaseName("IX_AgentPlans_TenantId");
    }
}
