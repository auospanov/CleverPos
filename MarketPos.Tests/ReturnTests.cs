namespace MarketPos.Tests;

public sealed class ReturnTests : PosTest
{
    public ReturnTests() => OpenShift(5000m);

    // 3 x 333.33 = 999.99: the parts must still add up to the paid sum.
    private SaleResult SellBoth() => Complete(Quote("MONEY", Line("A", 3), Line("B", 3)));

    [Fact]
    public void Partial_return_restores_stock_and_points_to_the_sale()
    {
        SaleResult sale = SellBoth();
        ReturnResult returned = Complete(QuoteReturn(sale, "A", 1));
        Check(returned.Ok && returned.Total == 700 && Stock("A") == 8, $"partial return 1 A, total 700, stock A=8 ({returned.Message})");

        ReturnableSale left = Returns.GetSale(sale.DocumentOid!.Value)!;
        ReturnableLine line = left.Lines.First(l => l.Code == "A");
        Check(line.ReturnedQuantity == 1 && line.RemainingQuantity == 2, "remaining A = 2 after return");
        Check(left.RemainingTotal == sale.TotalFinal - 700, $"remaining total {left.RemainingTotal}");

        using UnitOfWork u = Db();
        WebFinDocumentFinanceMaster note = u.GetObjectByKey<WebFinDocumentFinanceMaster>(returned.ReturnOid!.Value)!;
        Check(note.DocumentType?.Oid == ReturnAppService.CreditNoteTypeOid && note.DocumentType.Acronym == "NC", "credit note has standard NC type");
        Check(note.DocumentParent?.Oid == sale.DocumentOid, "DocumentParent = sale");
        List<WebFinDocumentFinanceDetailReference> refs = u.Query<WebFinDocumentFinanceDetailReference>().Where(x => x.DocumentDetail!.DocumentMaster!.Oid == note.Oid).ToList();
        Check(refs.Count == 1 && refs[0].DocumentMaster?.Oid == sale.DocumentOid && refs[0].Reference == sale.DocumentNumber && refs[0].Reason == "брак", "detail reference → sale");
        Check(Returns.FindSales("WEB-NC").Count == 0, "credit notes not listed as sales");
    }

    [Fact]
    public void Too_much_or_without_a_reason_is_refused()
    {
        SaleResult sale = SellBoth();
        Complete(QuoteReturn(sale, "A", 1));
        ReturnQuote tooMuch = QuoteReturn(sale, "A", 3);
        Check(!tooMuch.Ok, "over-return rejected: " + tooMuch.Message);
        Check(!QuoteReturn(sale, " ", (Article("A"), 1)).Ok, "empty reason rejected");
    }

    [Fact]
    public void Returns_in_parts_give_back_the_whole_sum()
    {
        SaleResult sale = SellBoth();
        ReturnResult first = Complete(QuoteReturn(sale, "A", 1));
        ReturnResult second = Complete(QuoteReturn(sale, "B", 1));
        ReturnResult rest = Complete(QuoteReturn(sale, "r", (Article("A"), 2), (Article("B"), 2)));
        ReturnableSale left = Returns.GetSale(sale.DocumentOid!.Value)!;
        Check(first.Ok && second.Ok && rest.Ok && left.RemainingTotal == 0 && left.Lines.All(l => l.RemainingQuantity == 0), $"full return, remaining total {left.RemainingTotal}");
        Check(Stock("A") == 10 && Stock("B") == 5, $"stock fully restored A={Stock("A")} B={Stock("B")}");
    }

    [Fact]
    public void Same_item_is_not_returned_twice_and_annulment_undoes_a_return()
    {
        SaleResult sale = Sell("CARD", "TEST-RRN-1");
        ReturnableSale found = Returns.GetSale(sale.DocumentOid!.Value)!;
        Check(found.CardLeft == 700m && found.CardPartOf(300m) == 300m && found.Rrn == "TEST-RRN-1", $"card sale detected, RRN parsed ({found.Rrn})");

        // Two tills prepare the same last item.
        ReturnQuote one = QuoteReturn(sale, "A", 1), two = QuoteReturn(sale, "A", 1);
        ReturnResult first = Complete(one), second = Complete(two);
        Check(first.Ok && !second.Ok, "double return of same item blocked: " + second.Message);

        decimal before = Stock("A");
        Check(Returns.AnnulReturn(first.ReturnOid!.Value, "Возврат на карту не прошёл"), "annul ok");
        Check(Stock("A") == before - 1, $"annul took stock back out ({Stock("A")})");
        Check(Returns.GetSale(sale.DocumentOid.Value)!.Lines[0].RemainingQuantity == 1, "annulled return no longer counts");

        Returns.AppendNote(sale.DocumentOid.Value, "ОФД 12345");
        using UnitOfWork u = Db();
        Check(u.GetObjectByKey<WebFinDocumentFinanceMaster>(sale.DocumentOid.Value)!.Notes!.EndsWith("ОФД 12345"), "note appended");
    }

    [Fact]
    public void Cash_return_needs_cash_in_the_drawer()
    {
        SaleResult sale = Sell();
        Check(Cash == 5700m, "cash sale 700 → 5700");
        Check(Shifts.CashMovement(Till, 5700m, false, "всё в сейф", Senior).Ok, "withdraw all");
        ReturnResult refused = Complete(QuoteReturn(sale, "A", 1));
        Check(!refused.Ok && refused.Message.Contains("не хватает"), "cash return without cash rejected: " + refused.Message);
        Shifts.CashMovement(Till, 700m, true, null, Senior);
        Check(Complete(QuoteReturn(sale, "A", 1)).Ok && Cash == 0m, "cash return after deposit, drawer 0");
    }
}
