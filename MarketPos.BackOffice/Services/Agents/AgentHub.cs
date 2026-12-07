using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace MarketPos.BackOffice.Services.Agents;

/// <summary>
/// LocalAgent connects here outbound from the till (no inbound ports on the shop PC).
/// The server calls the agent with client results (InvokeAsync&lt;T&gt;), see <see cref="LocalAgentClient"/>.
/// </summary>
[Authorize(AuthenticationSchemes = AgentTokenService.Scheme)]
public sealed class AgentHub : Hub
{
    public const string Path = "/office/hubs/agent";

    private readonly AgentRegistry _registry;
    private readonly ILogger<AgentHub> _logger;

    public AgentHub(AgentRegistry registry, ILogger<AgentHub> logger)
    {
        _registry = registry;
        _logger = logger;
    }

    public override Task OnConnectedAsync()
    {
        if (!Guid.TryParse(Context.User?.FindFirst(AgentTokenService.LicenseClaim)?.Value, out Guid licenseId) ||
            !Guid.TryParse(Context.User?.FindFirst(AgentTokenService.DeviceClaim)?.Value, out Guid deviceId))
        {
            Context.Abort();
            return Task.CompletedTask;
        }

        string name = Context.User?.FindFirst(AgentTokenService.DeviceNameClaim)?.Value ?? "till";
        _registry.Add(new AgentConnectionInfo(Context.ConnectionId, licenseId, deviceId, name, DateTime.UtcNow, null));
        _logger.LogInformation("Agent {Device} ({DeviceId}) connected for license {License}", name, deviceId, licenseId);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _registry.Remove(Context.ConnectionId);
        _logger.LogInformation("Agent connection {ConnectionId} closed: {Reason}", Context.ConnectionId, exception?.Message ?? "normal");
        return base.OnDisconnectedAsync(exception);
    }

    /// <summary>Agent → server: machine info right after connect.</summary>
    public void Hello(AgentHello hello) => _registry.SetHello(Context.ConnectionId, hello);
}
