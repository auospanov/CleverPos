using System.Text.Json;
using Microsoft.JSInterop;

namespace MarketPos.BackOffice.Services.App;

public sealed record HeldLine(Guid A, decimal Q, SaleDiscount? D = null);

/// <summary>A receipt put aside (<paramref name="Title"/> = its first article, to recognize it). Only articles, quantities and discounts: names and prices are read again when it is resumed, and a discount above the limit is approved again.</summary>
public sealed record HeldReceipt(Guid Id, DateTime At, string Cashier, string Title, decimal Total, List<HeldLine> Lines, SaleDiscount? D = null);

/// <summary>
/// Held receipts of this till, kept in its browser: they survive a page reload and a server restart, and nothing is
/// written to the LogicPOS database for goods that are not sold yet.
/// </summary>
public sealed class HeldReceiptStore
{
    public const int MaxReceipts = 30;
    private const int MaxJsonLength = 200_000; // below the SignalR message limit set in Program.cs

    private readonly IJSRuntime _js;
    private readonly ICompanyTenantContext _tenant;

    public HeldReceiptStore(IJSRuntime js, ICompanyTenantContext tenant)
    {
        _js = js;
        _tenant = tenant;
    }

    private string Key => $"marketpos.held.{_tenant.LicenseId:N}";

    public async Task<List<HeldReceipt>> ListAsync()
    {
        string? json = await _js.InvokeAsync<string?>("localStorage.getItem", Key);
        if (string.IsNullOrEmpty(json))
        {
            return new List<HeldReceipt>();
        }

        try
        {
            return (JsonSerializer.Deserialize<List<HeldReceipt>>(json) ?? new())
                .Where(r => r is { Lines.Count: > 0 })
                .ToList();
        }
        catch (JsonException)
        {
            return new List<HeldReceipt>();
        }
    }

    /// <summary>Returns the problem, or null when stored.</summary>
    public async Task<string?> AddAsync(HeldReceipt receipt)
    {
        List<HeldReceipt> all = await ListAsync();
        if (all.Count >= MaxReceipts)
        {
            return $"Отложено уже {MaxReceipts} чеков — завершите или удалите старые.";
        }

        all.Add(receipt);
        string json = JsonSerializer.Serialize(all);
        if (json.Length > MaxJsonLength)
        {
            return "Отложенные чеки занимают слишком много места — завершите или удалите старые.";
        }

        await _js.InvokeVoidAsync("localStorage.setItem", Key, json);
        return null;
    }

    /// <summary>Removes and returns the receipt; null when another tab has already taken it.</summary>
    public async Task<HeldReceipt?> TakeAsync(Guid id)
    {
        List<HeldReceipt> all = await ListAsync();
        HeldReceipt? found = all.FirstOrDefault(r => r.Id == id);
        if (found != null)
        {
            all.Remove(found);
            await _js.InvokeVoidAsync("localStorage.setItem", Key, JsonSerializer.Serialize(all));
        }

        return found;
    }
}
