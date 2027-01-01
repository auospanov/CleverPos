namespace MarketPos.Tests;

/// <summary>Discount arithmetic, without a database.</summary>
public sealed class DiscountMathTests
{
    private static PricedReceipt Price(SaleDiscount? receipt, params PriceLine[] lines) => PosDiscounts.Price(lines, receipt);

    [Fact]
    public void Line_and_receipt_discounts()
    {
        PricedReceipt p = Price(null, new PriceLine("a", 700, 2, Percent(10)), new PriceLine("b", 333.33m, 1, Tenge(33.33m)));
        Check(p.Problem == null && p.Lines[0].Total == 1260m && p.Lines[1].Total == 300m && p.Gross == 1733.33m && p.Discount == 173.33m, "line discounts, percent and sum");
        p = Price(Tenge(100), new PriceLine("a", 1, 1), new PriceLine("b", 100, 1), new PriceLine("c", 100, 1), new PriceLine("d", 100, 1));
        Check(p.Problem == null && p.Discount == 100m && p.Total == 201m && p.Lines.All(l => l.Total > 0), "receipt discount spread to the tiyn");
        p = Price(Percent(10), new PriceLine("a", 1000, 1, Percent(10)));
        Check(p.Total == 810m && p.Lines[0].OwnPercent == 10 && p.ReceiptPercent == 10 && PosDiscounts.Exceeds(1000, 190, 10), "receipt discount after the line's; together above 10 %");
    }

    [Fact]
    public void Impossible_discounts_are_refused()
    {
        PriceLine plain = new("a", 100, 1);
        PricedReceipt[] refused =
        {
            Price(null, plain with { Discount = Tenge(100) }), Price(null, plain with { Discount = Percent(100) }), Price(null, plain with { Discount = Tenge(-5) }),
            Price(Tenge(100), plain), Price(Percent(-1), plain), Price(Percent(5), new PriceLine("a", 0, 1)), Price(null, new PriceLine("a", 0, 1, Percent(5))),
            Price(Percent(99.9m), new PriceLine("a", 0.01m, 1), new PriceLine("b", 1000, 1))
        };
        Check(refused.All(r => r.Problem != null), "free, negative and too large discounts refused");
        PricedReceipt tooBig = Price(Tenge(500), plain);
        Check(tooBig.Total == 100m && tooBig.Discount == 0, "a refused discount changes no sum");
    }

    [Fact]
    public void Random_receipts_add_up()
    {
        Random random = new(7);
        for (int i = 0; i < 20000; i++)
        {
            PriceLine[] lines = Enumerable.Range(0, random.Next(1, 9)).Select(_ => new PriceLine("x", random.Next(100, 900000) / 100m,
                random.Next(1, 5000) / 1000m + 0.1m, random.Next(3) == 0 ? Percent(random.Next(1, 1000) / 100m) : null)).ToArray();
            SaleDiscount discount = Percent(random.Next(1, 1000) / 100m);
            PricedReceipt priced = Price(discount, lines);
            decimal net = Price(null, lines).Total;
            bool ok = priced.Problem == null && net - priced.Total == discount.AmountOf(net) && priced.Lines.All(l => l.Total > 0 && l.Discount >= 0);
            if (lines.All(l => l.Discount == null))
            {
                ok &= !priced.Lines.Any(l => PosDiscounts.Exceeds(l.Gross, l.Discount, discount.Value));
            }

            Check(ok, $"random receipt {i}: shares add up, a discount at the limit needs no approval");
        }
    }

    [Fact]
    public void Zero_limit() =>
        Check(PosDiscounts.Exceeds(100, 0.01m, 0) && !PosDiscounts.Exceeds(100, 0, 0), "limit 0: any discount needs approval");

    [Fact]
    public void Single_returns_do_not_drift()
    {
        ReturnableLine sold = new(Guid.Empty, "", "", 1000, 1125m, 1.13m, 0, 0), line = sold;
        decimal returned = 0;
        for (int i = 0; i < 1000; i++)
        {
            returned += line.TotalFor(1);
            line = line with { ReturnedQuantity = i + 1, ReturnedTotal = returned };
        }

        Check(returned == 1125m && sold.TotalFor(999) == 1123.88m, "1000 single returns do not drift");
    }
}

/// <summary>Discounted sales: rights, document, OFD and returns.</summary>
public sealed class DiscountSaleTests : PosTest
{
    public DiscountSaleTests() => OpenShift(1000m);

    private SaleQuote Discounted(SaleDiscount? line, SaleDiscount? receipt) =>
        Quote("MONEY", receipt, Line("A", 3, line), Line("B", 3));

    [Fact]
    public void Cashier_limit()
    {
        SaleResult big = Complete(Discounted(Percent(50), null), actor: Junior);
        Check(!big.Ok && big.Message.Contains("скидка"), "50 % without approval refused by the server: " + big.Message);
        Check(!Complete(Discounted(Percent(8), Percent(8)), actor: Junior).Ok, "8 % + 8 % is above the limit too");
        Check(!Complete(Discounted(Percent(50), null), actor: new PosActor(JuniorOid, JuniorOid)).Ok
            && !Complete(Discounted(Percent(50), null), actor: new PosActor(JuniorOid, DismissedOid)).Ok, "approver without the right or disabled refused");
        SaleResult small = Complete(Discounted(Percent(5), null), actor: Junior);
        Check(small.Ok && small.TotalFinal == 2100m - 105m + 999.99m, "cashier gives 5 % alone: " + small.Message);
    }

    [Fact]
    public async Task Approved_discount_from_sale_to_full_return()
    {
        Agent.Set(Device);
        SaleQuote quote = Discounted(Percent(50), Tenge(49.99m)).WithReceived(3000m);
        Check(quote.Ok && quote.Total == 2000m && quote.Discount == 1099.99m, "50 % on A, 49.99 off the receipt: " + quote.Total);
        SaleResult sale = Complete(quote, actor: JuniorApproved);
        Check(sale.Ok && Cash == 1000m + 2000m, "approved; drawer gets the discounted sum: " + sale.Message);
        ShiftReport report = Report;
        Check(report.Discounts == 1099.99m && PosShiftReports.ForShift("X", report, Clock.Now).Rows.Any(r => r.Label == "Дано скидок"), "shift report counts discounts: " + report.Discounts);

        using (UnitOfWork u = Db())
        {
            WebFinDocumentFinanceMaster m = u.GetObjectByKey<WebFinDocumentFinanceMaster>(sale.DocumentOid!.Value)!;
            List<WebFinDocumentFinanceDetail> lines = u.Query<WebFinDocumentFinanceDetail>().Where(d => d.DocumentMaster!.Oid == m.Oid).OrderBy(d => d.Ord).ToList();
            Check(m.TotalGross == 3099.99m && m.TotalDiscount == 1099.99m && m.TotalFinal == 2000m && m.TotalNet == 2000m && m.Discount > 0, "document totals like on the desktop");
            Check(lines[0].Price == 700m && lines[0].Discount == 50m && lines[0].TotalGross == 2100m && lines.Sum(d => d.TotalDiscount) == 1099.99m
                && lines.Sum(d => d.TotalFinal) == 2000m && lines.All(d => d.TotalGross - d.TotalDiscount == d.TotalFinal), "lines add up");
            Check(m.Notes!.Contains("скидку подтвердил #10") && FiscalMark.Parse(m.Notes).State == FiscalState.Pending && m.CreatedBy!.Oid == JuniorOid, "approver noted, cashier is the author: " + m.Notes);
        }

        await Fiscal.SendAsync(sale.DocumentOid!.Value, default);
        FiscalRequest sent = Agent.LastRequest;
        Check(sent.Total == 2000m && sent.Received == 3000m && sent.Lines.Sum(l => l.Total) == 2000m && sent.Lines[0].Price == 700m, "OFD request: list price and paid sum");
        ReceiptDocument receipt = Fiscal.BuildReceipt(sale.DocumentOid.Value, "X", false)!;
        Check(receipt.Lines.Sum(l => l.Discount) == 1099.99m && receipt.Lines.Sum(l => l.Total) == 2000m, "receipt lines carry the discount");

        decimal back = 0;
        for (int i = 0; i < 3; i++)
        {
            ReturnQuote part = QuoteReturn(sale, "r", (Article("A"), 1), (Article("B"), 1));
            if (i == 0)
            {
                Check(part.Total < 700m, "return gives back what was paid, not the list price: " + part.Total);
            }

            ReturnResult returned = Complete(part);
            back += returned.Ok ? returned.Total : 0;
        }

        Check(back == 2000m && Returns.GetSale(sale.DocumentOid.Value)!.RemainingTotal == 0 && Cash == 1000m, "three partial returns give back exactly 2000: " + back);
    }

    [Fact]
    public void Same_article_twice_with_a_discount() =>
        Check(!Quote("MONEY", Line("A", 1, Percent(5)), Line("A", 1)).Ok, "same article twice with a discount refused");
}
