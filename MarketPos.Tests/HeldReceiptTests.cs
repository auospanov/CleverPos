using System.Text.Json;

namespace MarketPos.Tests;

/// <summary>Held receipts in the browser storage.</summary>
public sealed class HeldReceiptTests
{
    private static readonly Guid Cheese = Guid.NewGuid(), Coffee = Guid.NewGuid();

    private readonly FakeStorage _storage = new();
    private readonly HeldReceiptStore _held;
    private readonly CompanyTenantContext _tenant = Company("Test");

    public HeldReceiptTests() => _held = new HeldReceiptStore(_storage, _tenant);

    private static CompanyTenantContext Company(string name)
    {
        CompanyTenantContext tenant = new();
        tenant.Select(Guid.NewGuid(), name, "XpoProvider=SQLite;Data Source=unused.db", "MySql");
        return tenant;
    }

    private static HeldReceipt Receipt(string cashier = "Айгерім") =>
        new(Guid.NewGuid(), new DateTime(2026, 12, 31, 12, 0, 0), cashier, "Сыр \"Гауда\"", 1449m, new() { new(Cheese, 0.345m), new(Coffee, 2) });

    [Fact]
    public async Task Hold_reload_and_take()
    {
        HeldReceipt first = Receipt(), second = Receipt("Болат");
        Check((await _held.ListAsync()).Count == 0 && await _held.AddAsync(first) == null && await _held.AddAsync(second) == null, "two receipts held");
        var again = await new HeldReceiptStore(_storage, _tenant).ListAsync();
        Check(again.Count == 2 && again[0].Lines[0] == new HeldLine(Cheese, 0.345m) && again[0].Title == first.Title && again[1].Cashier == "Болат", "survive a page reload");
        Check((await new HeldReceiptStore(_storage, Company("Other")).ListAsync()).Count == 0, "another company does not see them");
        Check((await _held.TakeAsync(first.Id))?.Id == first.Id && await _held.TakeAsync(first.Id) == null && (await _held.ListAsync()).Single().Id == second.Id, "taken only once");
    }

    [Fact]
    public async Task Limit_and_damaged_storage()
    {
        for (int i = 0; i < 30; i++)
        {
            Check(await _held.AddAsync(Receipt()) == null, "held below the limit");
        }

        Check(await _held.AddAsync(Receipt()) != null && (await _held.ListAsync()).Count == 30, "limit of 30");
        _storage.Data[_storage.Data.Keys.First()] = "{broken";
        Check((await _held.ListAsync()).Count == 0 && await _held.AddAsync(Receipt()) == null, "damaged storage does not block the POS");
    }

    [Fact]
    public async Task Discounts_are_kept()
    {
        HeldReceipt receipt = new(Guid.NewGuid(), new DateTime(2026, 12, 31), "x", "y", 1m, new() { new(Cheese, 1m, Percent(5)) }, Tenge(10));
        await _held.AddAsync(receipt);
        HeldReceipt back = (await _held.ListAsync()).Single();
        Check(back.D == Tenge(10) && back.Lines[0].D == Percent(5), "held receipt keeps discounts");

        _storage.Data[_storage.Data.Keys.First()] = JsonSerializer.Serialize(new[]
        {
            new { receipt.Id, receipt.At, Cashier = "x", Title = "y", Total = 1m, Lines = new[] { new { A = Cheese, Q = 1m } } }
        });
        back = (await _held.ListAsync()).Single();
        Check(back.D == null && back.Lines[0].D == null, "receipts held before the update still open");
    }
}
