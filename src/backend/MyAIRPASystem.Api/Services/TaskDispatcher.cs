using MyAIRPASystem.Api.Data;
namespace MyAIRPASystem.Api.Services;

public interface ITaskDispatcher { Task<AutomationTask> DispatchAsync(CreateTaskRequest request, CancellationToken ct); }
public sealed class TaskDispatcher(AppDbContext db) : ITaskDispatcher
{
    public async Task<AutomationTask> DispatchAsync(CreateTaskRequest request, CancellationToken ct)
    {
        var task = new AutomationTask { TenantId = request.TenantId, CompanyId = request.CompanyId, SystemId = request.SystemId, Instruction = request.Instruction.Trim(), InputMode = request.InputMode ?? "Text" };
        db.AutomationTasks.Add(task);
        await db.SaveChangesAsync(ct);
        // MVP: persist the request. A durable worker/agent planner will claim and execute queued tasks in the next milestone.
        return task;
    }
}
