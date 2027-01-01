namespace MarketPos.Tests;

/// <summary>Sales, payment methods, weighed goods and change.</summary>
public sealed class SaleTests : PosTest
{
    [Fact]
    public void Cash_sale_takes_goods_from_stock()
    {
        OpenShift();
        SaleResult sale = Complete(Quote("MONEY", Line("A", 3), Line("B", 3)));
        Check(sale.Ok && Stock("A") == 7 && Stock("B") == 2, $"cash sale saved, stock A=7 B=2 (got {Stock("A")}/{Stock("B")})");
        Check(Returns.FindSales(sale.DocumentNumber).Count == 1, "sale found by number");
    }

    [Fact]
    public void Card_sale_uses_the_desktop_card_method()
    {
        using (UnitOfWork u = Db())
        {
            u.Query<WebFinConfigurationPaymentMethod>().Single(p => p.Token == "CARD").Token = "CREDIT_CARD";
            u.CommitChanges();
        }

        OpenShift();
        SaleResult sale = Sell("CARD", "RRN-LP");
        Check(Returns.GetSale(sale.DocumentOid!.Value)!.CardLeft > 0m && Cash == 0m, "card sale maps to CREDIT_CARD, not cash");

        using (UnitOfWork u = Db())
        {
            u.Query<WebFinConfigurationPaymentMethod>().Single(p => p.Token == "CREDIT_CARD").Disabled = true;
            u.CommitChanges();
        }

        SaleQuote quote = Quote("CARD", Line("A", 1));
        Check(!quote.Ok, "no card method → rejected before charging: " + quote.Message);
    }

    [Fact]
    public void Units_and_weighed_goods()
    {
        (Guid cheese, Guid broken) = AddWeighedGoods();
        Dictionary<string, PosArticleItem> items = Sales.GetArticles(new[] { cheese, broken, Article("A"), Guid.NewGuid() }).ToDictionary(x => x.Code);
        Check(items.Count == 3 && items["CH"] is { Unit: "кг", Measured: true } && items["SW"].Measured && items["A"] is { Unit: "шт", Measured: false }, "units; unknown article left out");
        Check(Sales.SearchArticles("Сыр").All(x => x.Measured) && Sales.SearchArticles(null).Any(x => x.Code == "A"), "search keeps articles without a unit");
        Check(!Quote("MONEY", Line(cheese, 0.0005m)).Ok && !Quote("MONEY", Line(cheese, 200_000m)).Ok && !Quote("MONEY", Line(broken, 0.00001m)).Ok, "bad quantities refused by the server");
        SaleQuote quote = Quote("MONEY", Line(cheese, 0.345m));
        Check(quote.Ok && quote.Total == 1449.00m, "0.345 kg x 4199.99 = 1449.00: " + quote.Total);
    }

    [Fact]
    public async Task Change_from_cash_and_return_by_weight()
    {
        (Guid cheese, _) = AddWeighedGoods();
        OpenShift(1000m);
        Agent.Set(Device);
        SaleQuote quote = Quote("MONEY", Line(cheese, 0.345m));
        Check(!quote.WithReceived(1000m).Ok && !quote.WithReceived(4600001001m).Ok && quote.WithReceived(null).Change == 0, "too little, or a barcode as money, refused");

        SaleResult sale = Complete(quote.WithReceived(2000m));
        Check(sale.Ok && Cash == 1000m + 1449m, "drawer grows by the total, not by the note");
        using (UnitOfWork u = Db())
        {
            WebFinDocumentFinanceMaster m = u.GetObjectByKey<WebFinDocumentFinanceMaster>(sale.DocumentOid!.Value)!;
            Check(m.TotalDelivery == 2000m && m.TotalChange == 551m && m.TotalFinal == 1449m, "received and change saved like on the desktop");
        }

        await Fiscal.SendAsync(sale.DocumentOid!.Value, default);
        FiscalRequest sent = Agent.LastRequest;
        Check(sent.Received == 2000m && sent.Total == 1449m && sent.Lines.Single().UnitCode == 166 && sent.Lines.Single().Quantity == 0.345m, "OFD request: received sum and kilograms");
        ReceiptDocument receipt = Fiscal.BuildReceipt(sale.DocumentOid.Value, "ТОО", true)!;
        Check(receipt.Received == 2000m && receipt.Lines.Single().Unit == "кг", "receipt copy shows received sum and unit");

        ReturnQuote part = QuoteReturn(sale, "брак", (cheese, 0.145m));
        ReturnResult returned = Complete(part);
        decimal left = Returns.GetSale(sale.DocumentOid.Value)!.Lines.Single().RemainingQuantity;
        Check(returned.Ok && left == 0.2m, "part of the weight returned: " + left);
        await Fiscal.SendAsync(returned.ReturnOid!.Value, default);
        Check(Agent.LastRequest is { Received: null } r && r.Lines.Single().UnitCode == 166, "return in kilograms, without change");
        ReturnQuote rest = QuoteReturn(sale, "брак", (cheese, 0.2m));
        Check(rest.Ok && part.Total + rest.Total == 1449m, "both returns add up to the sale");
    }

    [Fact]
    public void Exact_payment_and_wrong_received_sums()
    {
        OpenShift();
        SaleResult exact = Complete(Quote("MONEY", Line("A", 1)).WithReceived(700m));
        ReceiptDocument receipt = Fiscal.BuildReceipt(exact.DocumentOid!.Value, "ТОО", false)!;
        Check(receipt.Received == null && receipt.Lines.Single().Unit == null, "exact payment: no change, no unit for pieces");
        Check(!Complete(Quote("CARD", Line("A", 1)) with { Received = 1000m }, "R").Ok
            && !Complete(Quote("MONEY", Line("A", 1)) with { Received = 1m }).Ok, "no change from a card, no underpaid sale");
    }
}
