using MyAIRPASystem.Api.Data;
namespace MyAIRPASystem.Api.Services;

public interface ITaskDispatcher { Task<AutomationTask> DispatchAsync(CreateTaskRequest request, CancellationToken ct); }
public sealed class TaskDispatcher(AppDbContext db) : ITaskDispatcher
{
    public async Task<AutomationTask> DispatchAsync(CreateTaskRequest request, CancellationToken ct)
    {
        var task = new AutomationTask
        {
            TenantId = request.TenantId,
            CreatedByUserId = request.CreatedByUserId,
            RequiresApproval = request.RequiresApproval,
            CompanyId = request.CompanyId,
            SystemId = request.SystemId,
            Instruction = request.Instruction.Trim(),
            InputMode = request.InputMode ?? "Text",
            Status = request.RequiresApproval ? "AwaitingApproval" : "Queued"
        };
        db.AutomationTasks.Add(task);
        await db.SaveChangesAsync(ct);
        return task;
    }
}
