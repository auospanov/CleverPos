namespace MarketPos.Tests;

/// <summary>Splitting a sum between card and cash, without a database.</summary>
public sealed class MixedPaymentMathTests
{
    [Fact]
    public void Split()
    {
        Check(MixedPayment.Resolve(1000m, 600m, null) is { Problem: null, Card: 600m, Cash: 400m, Received: null, Change: 0m }, "card typed, cash is the rest");
        Check(MixedPayment.Resolve(1000m, null, 250m) is { Problem: null, Card: 750m, Cash: 250m, Received: null }, "cash typed, card is the rest");
        Check(MixedPayment.Resolve(1000m, 600m, 500m) is { Problem: null, Card: 600m, Cash: 400m, Received: 500m, Change: 100m }, "both typed: change from the cash only");
    }

    [Fact]
    public void Impossible_splits_are_refused()
    {
        (decimal Total, decimal? Card, decimal? Received)[] splits =
        {
            (1000m, null, null), (1000m, 1000m, null), (1000m, 1200m, null), (1000m, 0m, null), (1000m, null, 1000m), (1000m, null, 0m),
            (1000m, 600m, 399.99m), (1000m, 600m, 500000m), (0.01m, 0.01m, null), (10m, 1.001m, null)
        };
        Check(splits.All(s => MixedPayment.Resolve(s.Total, s.Card, s.Received).Problem != null), "impossible splits refused");
    }

    [Fact]
    public void Random_splits_add_up()
    {
        Random random = new(7);
        for (int i = 0; i < 20000; i++)
        {
            decimal total = random.Next(2, 5_000_000) / 100m, part = random.Next(1, (int)(total * 100)) / 100m;
            MixedPayment card = MixedPayment.Resolve(total, part, null), cash = MixedPayment.Resolve(total, null, part), both = MixedPayment.Resolve(total, part, total - part + 5);
            Check(card.Problem == null && card.Card + card.Cash == total && cash.Problem == null && cash.Card == total - part && cash.Change == 0 && both.Change == 5m, $"split {total} / {part}");
        }
    }
}

public sealed class MixedPaymentSaleTests : PosTest
{
    public MixedPaymentSaleTests()
    {
        OpenShift(1000m);
        Agent.Set(Device);
    }

    private SaleQuote Mixed(int quantity) => Quote(PaymentTokens.Mixed, Line("A", quantity));

    /// <summary>2100 = 1200 by card + 900 in cash, 1000 received, change 100.</summary>
    private SaleResult SellMixed()
    {
        SaleResult sale = Complete(Mixed(3).WithCardPart(1200m).WithReceived(1000m), "MIX-1");
        Check(sale.Ok, "mixed sale saved: " + sale.Message);
        return sale;
    }

    private decimal Net(string token) => Report.ByPayment.FirstOrDefault(p => p.Token == token)?.Net ?? 0m;

    [Fact]
    public void Wrong_sums_are_refused()
    {
        Check(!Complete(Mixed(1)).Ok, "mixed without the card sum refused");
        Check(!Mixed(1).WithCardPart(700m).Ok && !Mixed(1).WithCardPart(-1m).Ok && !Complete(Mixed(1) with { CardPart = 700m }, "r").Ok, "card sum outside the receipt refused");
        Check(!Quote("MONEY", Line("A", 1)).WithCardPart(100m).Ok, "card sum on a cash sale refused");
        Check(!Complete(Mixed(1).WithCardPart(500m) with { Received = 199m }, "r").Ok, "too little cash refused");
        Check(Mixed(1).WithCardPart(699.99m).WithReceived(null).CashDue == 0.01m, "one tiyn in cash is allowed");
    }

    [Fact]
    public async Task Sale()
    {
        SaleResult sale = SellMixed();
        Check(Cash == 1000m + 900m, "drawer grows by the cash part only");
        Check(Report is { SalesCount: 1, SalesTotal: 2100m } && Net("CARD") == 1200m && Net("MONEY") == 900m, "report: one sale, each part in its own total");
        using (UnitOfWork u = Db())
        {
            WebFinDocumentFinanceMaster m = u.GetObjectByKey<WebFinDocumentFinanceMaster>(sale.DocumentOid!.Value)!;
            Check(m.PaymentMethod!.Token == "MONEY" && m.TotalFinal == 2100m && m.TotalDelivery == 2200m && m.TotalChange == 100m && FiscalMark.Parse(m.Notes).State == FiscalState.Pending, "document totals; " + m.Notes);
            List<WebPosWorkSessionMovement> moves = u.Query<WebPosWorkSessionMovement>().Where(x => x.DocumentFinanceMaster!.Oid == m.Oid).ToList();
            Check(moves.Count == 3 && moves.Count(x => x.WorkSessionMovementType!.Token == "FINANCE_DOCUMENT") == 2
                && moves.Single(x => x.WorkSessionMovementType!.Token == "CASHDRAWER_IN").MovementAmount == 900m, "two document movements and one drawer movement");
        }

        await Fiscal.SendAsync(sale.DocumentOid!.Value, default);
        Check(Agent.LastRequest is { PaymentType: "mixed", CardAmount: 1200m, Received: 1000m, Total: 2100m }, "OFD request has both parts");
        Check(Fiscal.BuildReceipt(sale.DocumentOid.Value, "X", false) is { CardAmount: 1200m, Received: 1000m, PaymentLabel: "Наличные", Rrn: "MIX-1" }, "receipt has both parts");
        Check(Returns.FindSales(sale.DocumentNumber)[0].Payment == "Карта + Наличные" && Fiscal.ListRecent(sale.DocumentNumber, false)[0].Payment == "Карта + Наличные", "lists name both methods");
    }

    [Fact]
    public async Task Returns_go_to_the_card_first()
    {
        SaleResult sale = SellMixed();
        await Fiscal.SendAsync(sale.DocumentOid!.Value, default);

        ReturnQuote first = QuoteReturn(sale, "A", 1);
        Check(first.CardAmount == 700m && first.CashAmount == 0m, "first 700 back to the card");
        ReturnResult firstDone = Complete(first);
        Check(firstDone.Ok && Cash == 1900m, "card return leaves the drawer alone");
        using (UnitOfWork u = Db())
        {
            WebFinDocumentFinanceMaster m = u.GetObjectByKey<WebFinDocumentFinanceMaster>(firstDone.ReturnOid!.Value)!;
            Check(m.PaymentMethod!.Token == "CARD" && FiscalMark.Parse(m.Notes).State == FiscalState.Held, "credit note by card, held until the refund");
        }

        await Fiscal.SendAsync(firstDone.ReturnOid!.Value, default);
        Check(Agent.LastRequest is { PaymentType: "card", CardAmount: null }, "OFD return by card");

        ReturnQuote second = QuoteReturn(sale, "A", 1), stale = QuoteReturn(sale, "A", 1);
        Check(second.CardAmount == 500m && second.CashAmount == 200m, "second: 500 to the card and 200 in cash");
        ReturnResult secondDone = Complete(second);
        Check(secondDone.Ok && Cash == 1700m, "mixed return takes only its cash from the drawer");
        ReturnResult staleDone = Complete(stale);
        Check(!staleDone.Ok, "stale split refused: " + staleDone.Message);
        Check(Report.ReturnsCount == 2, "mixed return counted once");
        Check(Mark(secondDone.ReturnOid).State == FiscalState.Held, "mixed return held until the card refund");
        await Fiscal.SendAsync(secondDone.ReturnOid!.Value, default);
        Check(Agent.Calls[^1] is { IsReturn: true, Request: { PaymentType: "mixed", CardAmount: 500m, Total: 700m, Received: null } }, "OFD return with both parts");

        Check(Returns.AnnulReturn(secondDone.ReturnOid.Value, "refund failed") && Cash == 1900m && Returns.GetSale(sale.DocumentOid.Value)!.CardLeft == 500m, "annulled return gives both parts back");
        ReturnQuote rest = QuoteReturn(sale, "A", 2);
        Check(rest.CardAmount == 500m && rest.CashAmount == 900m && Complete(rest).Ok && Cash == 1000m
            && Returns.GetSale(sale.DocumentOid.Value) is { RemainingTotal: 0m, CardLeft: 0m }, "full return: 1200 card, 900 cash, nothing left");
        Check(Net("CARD") == 0m && Net("MONEY") == 0m, "report nets to zero per method");
    }

    [Fact]
    public void Cash_sale_is_still_returned_in_cash()
    {
        SaleResult sale = Sell();
        ReturnQuote quote = QuoteReturn(sale, "A", 1);
        Check(quote is { CardAmount: 0m, CashAmount: 700m } && Complete(quote).Ok, "cash sale still returned in cash");
    }
}
