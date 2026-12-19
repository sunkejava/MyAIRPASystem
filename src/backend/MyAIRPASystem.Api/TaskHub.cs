using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace MyAIRPASystem.Api;

[Authorize]
public sealed class TaskHub : Hub
{
    public static string GroupName(Guid tenantId) => $"tenant:{tenantId:N}";

    public override async Task OnConnectedAsync()
    {
        var tenantValue = Context.User?.FindFirst("tenant_id")?.Value;
        if (!Guid.TryParse(tenantValue, out var tenantId))
        {
            Context.Abort();
            return;
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(tenantId));
        await base.OnConnectedAsync();
    }
}
