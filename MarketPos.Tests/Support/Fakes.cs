using Microsoft.JSInterop;

namespace MarketPos.Tests.Support;

/// <summary>Till agents with a Webkassa behind them: one receipt per document number, like the real one.</summary>
internal sealed class FakeAgent : IFiscalAgent
{
    private List<AgentConnectionInfo> _online = new();

    public List<(Guid Device, FiscalRequest Request, bool IsReturn)> Calls { get; } = new();

    public Dictionary<string, FiscalResult> Registered { get; } = new();

    /// <summary>The receipt is registered, but the answer never arrives.</summary>
    public bool LoseAnswer { get; set; }

    /// <summary>OFD is switched off on the till.</summary>
    public bool Skip { get; set; }

    public string? Fail { get; set; }

    public int Delay { get; set; }

    /// <summary>The till picked on the POS screen.</summary>
    public Guid? Selected { get; set; }

    /// <summary>As in background work: several tills online, none picked.</summary>
    public bool CurrentNull { get; set; }

    public IReadOnlyList<AgentConnectionInfo> OnlineAgents => _online;

    public AgentConnectionInfo? Current =>
        CurrentNull ? null : _online.FirstOrDefault(a => a.DeviceId == Selected) ?? _online.FirstOrDefault();

    public FiscalRequest LastRequest => Calls[^1].Request;

    public void Set(params Guid[] deviceIds) =>
        _online = deviceIds.Select(i => new AgentConnectionInfo(i.ToString(), Guid.Empty, i, "K", DateTime.UtcNow, null)).ToList();

    public async Task<FiscalResult?> SendFiscalAsync(Guid deviceId, FiscalRequest request, bool isReturn, CancellationToken ct)
    {
        Calls.Add((deviceId, request, isReturn));
        await Task.Delay(Delay, ct);
        if (Skip)
        {
            return new FiscalResult(true, true, "off", null, null);
        }

        if (Fail != null)
        {
            return new FiscalResult(false, false, Fail, null, null);
        }

        if (!Registered.TryGetValue(request.DocumentNumber, out FiscalResult? result))
        {
            result = new FiscalResult(true, false, "ok", (1000 + Registered.Count).ToString(),
                "https://ofd/c?i=1&t=1", "852873427095", new DateTime(2026, 12, 31, 10, 0, 0));
            Registered[request.DocumentNumber] = result;
        }

        return LoseAnswer ? null : result;
    }
}

/// <summary>Browser localStorage.</summary>
internal sealed class FakeStorage : IJSRuntime
{
    public Dictionary<string, string> Data { get; } = new();

    public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => InvokeAsync<T>(identifier, default, args);

    public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args)
    {
        string key = (string)args![0]!;
        if (identifier == "localStorage.setItem")
        {
            Data[key] = (string)args[1]!;
            return default;
        }

        return ValueTask.FromResult((T)(object?)Data.GetValueOrDefault(key)!);
    }
}
