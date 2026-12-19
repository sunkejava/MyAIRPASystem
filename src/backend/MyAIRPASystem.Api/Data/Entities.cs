namespace MyAIRPASystem.Api.Data;
public sealed class Tenant { public Guid Id { get; set; } = Guid.NewGuid(); public string Name { get; set; } = ""; public string Code { get; set; } = ""; public DateTime CreatedAt { get; set; } = DateTime.UtcNow; }
public sealed class AppUser { public Guid Id { get; set; } = Guid.NewGuid(); public Guid TenantId { get; set; } public string Email { get; set; } = ""; public string NormalizedEmail { get; set; } = ""; public string DisplayName { get; set; } = ""; public string PasswordHash { get; set; } = ""; public string Role { get; set; } = "Viewer"; public bool Enabled { get; set; } = true; public DateTime CreatedAt { get; set; } = DateTime.UtcNow; public DateTime? LastLoginAt { get; set; } }
public sealed class Company { public Guid Id { get; set; } = Guid.NewGuid(); public Guid TenantId { get; set; } public Tenant? Tenant { get; set; } public string Name { get; set; } = ""; public string Code { get; set; } = ""; public DateTime CreatedAt { get; set; } = DateTime.UtcNow; }
public sealed class AutomationSystem { public Guid Id { get; set; } = Guid.NewGuid(); public Guid CompanyId { get; set; } public Company? Company { get; set; } public string Name { get; set; } = ""; public string Code { get; set; } = ""; public string AdapterKey { get; set; } = ""; public string ConfigurationJson { get; set; } = "{}"; public bool Enabled { get; set; } = true; }
public sealed class AutomationTask { public Guid Id { get; set; } = Guid.NewGuid(); public Guid TenantId { get; set; } public Guid CreatedByUserId { get; set; } public bool RequiresApproval { get; set; } public Guid? AgentPlanId { get; set; } public Guid CompanyId { get; set; } public Guid? SystemId { get; set; } public string Instruction { get; set; } = ""; public string InputMode { get; set; } = "Text"; public string Status { get; set; } = "Queued"; public string TraceId { get; set; } = Guid.NewGuid().ToString("N"); public string? ResultJson { get; set; } public string? LastError { get; set; } public DateTime? StartedAt { get; set; } public DateTime? CompletedAt { get; set; } public int AttemptCount { get; set; } public int MaxAttempts { get; set; } = 3; public DateTime? NextAttemptAt { get; set; } public DateTime? LeaseExpiresAt { get; set; } public Guid? LeaseId { get; set; } public DateTime? CancelRequestedAt { get; set; } public DateTime CreatedAt { get; set; } = DateTime.UtcNow; }
public sealed class AuditEvent { public Guid Id { get; set; } = Guid.NewGuid(); public Guid TenantId { get; set; } public Guid? ActorUserId { get; set; } public string Action { get; set; } = ""; public string ResourceType { get; set; } = ""; public string ResourceId { get; set; } = ""; public string? IpAddress { get; set; } public DateTime CreatedAt { get; set; } = DateTime.UtcNow; }

public sealed class AuthChallenge
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid SystemId { get; set; }
    public Guid? TaskId { get; set; }
    public string Type { get; set; } = "ManualHandoff";
    public string Status { get; set; } = "WaitingForUser";
    public string DisplayMessage { get; set; } = "";
    public string ProviderKey { get; set; } = "manual";
    public string? ProviderChallengeId { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }
    public Guid? ResolvedByUserId { get; set; }
}
public sealed class TaskApproval
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid TaskId { get; set; }
    public Guid RequestedByUserId { get; set; }
    public Guid? DecidedByUserId { get; set; }
    public string Status { get; set; } = "Pending";
    public string Reason { get; set; } = "";
    public string? DecisionNote { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DecidedAt { get; set; }
}
public sealed class CredentialReference
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? SystemId { get; set; }
    public string Name { get; set; } = "";
    public string CredentialType { get; set; } = "";
    public string VaultProvider { get; set; } = "";
    public string SecretReference { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid FamilyId { get; set; } = Guid.NewGuid();
    public string TokenHash { get; set; } = "";
    public string? ReplacedByTokenHash { get; set; }
    public string? CreatedByIp { get; set; }
    public string? RevokedByIp { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

public sealed class RevokedAccessToken
{
    public string TokenId { get; set; } = "";
    public Guid UserId { get; set; }
    public Guid TenantId { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime RevokedAt { get; set; } = DateTime.UtcNow;
    public string? RevokedByIp { get; set; }
}

public sealed class AutomationTaskCheckpoint
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid TaskId { get; set; }
    public int Sequence { get; set; }
    public string Stage { get; set; } = "";
    public string Status { get; set; } = "";
    public string? PayloadSha256 { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class AutomationArtifact
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid TaskId { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "application/octet-stream";
    public string StorageKey { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class AgentPlan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? SystemId { get; set; }
    public Guid CreatedByUserId { get; set; }
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public string InstructionSha256 { get; set; } = "";
    public string PlanJson { get; set; } = "{}";
    public string Status { get; set; } = "Draft";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddHours(24);
    public DateTime? UsedAt { get; set; }
}
