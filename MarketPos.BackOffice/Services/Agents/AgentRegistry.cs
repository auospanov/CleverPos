using System.Collections.Concurrent;

namespace MarketPos.BackOffice.Services.Agents;

public sealed record AgentConnectionInfo(
    string ConnectionId,
    Guid LicenseId,
    Guid DeviceId,
    string DeviceName,
    DateTime ConnectedUtc,
    AgentHello? Hello);

/// <summary>
/// In-memory map of LocalAgents connected to this web instance.
/// Single instance only: with several web replicas add a SignalR backplane and a shared registry.
/// </summary>
public sealed class AgentRegistry
{
    private readonly ConcurrentDictionary<string, AgentConnectionInfo> _byConnection = new(StringComparer.Ordinal);

    /// <summary>Raised on connect / hello / disconnect with the affected license.</summary>
    public event Action<Guid>? Changed;

    public void Add(AgentConnectionInfo info)
    {
        _byConnection[info.ConnectionId] = info;
        Changed?.Invoke(info.LicenseId);
    }

    public void SetHello(string connectionId, AgentHello hello)
    {
        if (_byConnection.TryGetValue(connectionId, out AgentConnectionInfo? info))
        {
            _byConnection[connectionId] = info with { Hello = hello };
            Changed?.Invoke(info.LicenseId);
        }
    }

    public void Remove(string connectionId)
    {
        if (_byConnection.TryRemove(connectionId, out AgentConnectionInfo? info))
        {
            Changed?.Invoke(info.LicenseId);
        }
    }

    /// <summary>Online agents of a company; one entry per device (latest connection wins).</summary>
    public IReadOnlyList<AgentConnectionInfo> ForLicense(Guid licenseId) =>
        _byConnection.Values
            .Where(a => a.LicenseId == licenseId)
            .GroupBy(a => a.DeviceId)
            .Select(g => g.OrderByDescending(a => a.ConnectedUtc).First())
            .OrderBy(a => a.DeviceName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public AgentConnectionInfo? Find(Guid licenseId, Guid? deviceId)
    {
        IReadOnlyList<AgentConnectionInfo> agents = ForLicense(licenseId);
        return deviceId.HasValue
            ? agents.FirstOrDefault(a => a.DeviceId == deviceId.Value)
            : agents.FirstOrDefault();
    }
}
