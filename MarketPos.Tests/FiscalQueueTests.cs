namespace MarketPos.Tests;

/// <summary>Sending receipts to the OFD through the till's agent.</summary>
public sealed class FiscalQueueTests : PosTest
{
    private readonly Guid _otherDevice = Guid.NewGuid();

    public FiscalQueueTests()
    {
        OpenShift(100000m);
        OpenShift(1000m, BrowserTill);
        Agent.Set(Device);
    }

    private Task<FiscalResult> Send(Guid? document) => Fiscal.SendAsync(document!.Value, default);

    private void SetMark(SaleResult sale, FiscalMark mark)
    {
        using UnitOfWork u = Db();
        u.GetObjectByKey<WebFinDocumentFinanceMaster>(sale.DocumentOid!.Value)!.Notes = mark.WriteTo("x");
        u.CommitChanges();
    }

    [Fact]
    public async Task Waits_for_its_own_till()
    {
        Check(Fiscal.CountPending() == 0, "queue empty");
        Agent.Set();
        SaleResult sale = Sell(code: "B", quantity: 3);
        Check(Mark(sale.DocumentOid).State == FiscalState.Pending && Fiscal.CountPending(Till) == 1 && Fiscal.CountPending(BrowserTill) == 0, "sale saved as waiting, counted per till");
        var offline = await Send(sale.DocumentOid);
        Check(!offline.Ok && Mark(sale.DocumentOid).Attempts == 0, "offline: no attempt recorded: " + offline.Message);
        Agent.Set(_otherDevice);
        var foreign = await Send(sale.DocumentOid);
        Check(!foreign.Ok && Agent.Calls.Count == 0, "another till's agent is not used: " + foreign.Message);
    }

    [Fact]
    public async Task Lost_answer_does_not_make_a_second_receipt()
    {
        int events = 0;
        Monitor.Changed += license => { if (license == Tenant.LicenseId) events++; };
        SaleResult sale = Sell(code: "B", quantity: 3);
        Agent.Set(_otherDevice, Device);
        Agent.LoseAnswer = true;
        var lost = await Send(sale.DocumentOid);
        FiscalMark waiting = Mark(sale.DocumentOid);
        Check(!lost.Ok && waiting.State == FiscalState.Pending && waiting.Attempts == 1 && waiting.DeviceId == Device && waiting.Error != null, "lost answer keeps it waiting, pinned to the till");

        Agent.LoseAnswer = false;
        var batch = await Fiscal.SendPendingAsync(null, force: false, default);
        Check(batch.Sent + batch.Failed == 0, "worker waits for the retry time");
        batch = await Fiscal.SendPendingAsync(null, force: true, default);
        FiscalMark done = Mark(sale.DocumentOid);
        Check(batch.Sent == 1 && done.State == FiscalState.Done && done.Number == Agent.Registered[sale.DocumentNumber!].FiscalNumber && Agent.Registered.Count == 1, "resend: one receipt in the OFD, its number saved");
        Check(done.RegistrationNumber == "852873427095" && done.QrUrl!.Contains("t=1") && done.CheckDate != null, "registration number, QR and time saved");

        int calls = Agent.Calls.Count;
        Check((await Send(sale.DocumentOid)).FiscalNumber == done.Number && Agent.Calls.Count == calls, "done receipt is not sent again");
        FiscalRequest sent = Agent.LastRequest;
        Check(sent.PaymentType == "cash" && sent.Total == 999.99m && sent.Lines.Single().Quantity == 3 && sent.Lines.Single().Price == 333.33m && sent.Basis == null, "request rebuilt from the document");
        Check(events > 0, "POS screens notified");
    }

    [Fact]
    public async Task Return_goes_after_its_sale()
    {
        SaleResult sale = Sell();
        ReturnResult returned = Complete(QuoteReturn(sale, "A", 1));
        var early = await Send(returned.ReturnOid);
        Check(!early.Ok && early.Message!.Contains(sale.DocumentNumber!), "return refused before its sale: " + early.Message);
        var batch = await Fiscal.SendPendingAsync(Till, force: true, default);
        var last = Agent.Calls[^1];
        Check(batch.Sent == 2 && last.IsReturn && last.Request.Basis is { Total: 700m, RegistrationNumber: "852873427095" } basis && basis.CheckNumber == Mark(sale.DocumentOid).Number, "sale then return, with basis");
    }

    [Fact]
    public async Task Card_return_is_held_until_the_refund()
    {
        SaleResult sale = Sell("CARD", "RRN777");
        await Send(sale.DocumentOid);
        ReturnResult returned = Complete(QuoteReturn(sale, "A", 1));
        Check(returned.Ok && Mark(returned.ReturnOid).State == FiscalState.Held && Fiscal.CountPending() == 1, "card return held but visible");
        var batch = await Fiscal.SendPendingAsync(null, force: true, default);
        Check(batch.Sent + batch.Failed == 0, "held return is never sent by the queue");

        Returns.AppendNote(returned.ReturnOid!.Value, "RRN 888");
        Check((await Send(returned.ReturnOid)).Ok && Mark(returned.ReturnOid).State == FiscalState.Done, "sent after the refund");
        ReceiptDocument copy = Fiscal.BuildReceipt(returned.ReturnOid.Value, "ТОО", copy: true)!;
        Check(copy is { IsCopy: true, IsReturn: true, Rrn: "888", PaymentLabel: "Возврат на карту", Cashier: "Айгерім" } && copy.FiscalNumber == Mark(returned.ReturnOid).Number
            && copy.ParentDocumentNumber == sale.DocumentNumber && copy.Lines.Count == 1 && copy.FiscalNote == null, "copy of a return receipt");
        Check(Returns.GetSale(sale.DocumentOid!.Value)?.Rrn == "RRN777", "RRN still read next to the mark");
    }

    [Fact]
    public async Task Annulled_return_leaves_the_queue()
    {
        SaleResult sale = Sell("CARD", "R1");
        ReturnResult returned = Complete(QuoteReturn(sale, "A", 1));
        Returns.AnnulReturn(returned.ReturnOid!.Value, "Возврат на карту не прошёл");
        Check(!(await Send(returned.ReturnOid)).Ok && Fiscal.CountPending() == 1, "annulled return leaves the queue");
    }

    [Fact]
    public async Task Browser_till_uses_only_an_unambiguous_agent()
    {
        SaleResult sale = Sell(till: BrowserTill);
        Agent.Set(_otherDevice, Device);
        Agent.CurrentNull = true;
        Check(!(await Send(sale.DocumentOid)).Ok, "two tills online: background does not guess");
        Agent.CurrentNull = false;
        Agent.Selected = _otherDevice;
        Check((await Send(sale.DocumentOid)).Ok && Agent.Calls[^1].Device == _otherDevice, "goes through the till selected in the POS");
    }

    [Fact]
    public async Task Ofd_error_is_kept_and_listed()
    {
        SaleResult sale = Sell();
        Agent.Fail = "Продолжительность смены превышает 24 часа (код 11)";
        var batch = await Fiscal.SendPendingAsync(null, force: true, default);
        Check(batch.Failed == 1 && Mark(sale.DocumentOid).Error!.Contains("код 11") && Fiscal.ListRecent(null, true).Single().Fiscal.Error != null, "OFD error kept and listed");
    }

    [Fact]
    public async Task Retry_delay_grows()
    {
        SaleResult sale = Sell();
        Check((await Fiscal.SendPendingAsync(null, false, default)).Sent == 0, "fresh sale is left to its POS for a minute");
        FiscalMark mark = new(FiscalState.Pending) { Attempts = 3, DeviceId = Device };
        SetMark(sale, mark with { LastAttempt = Clock.Now.AddMinutes(-3) });
        Check((await Fiscal.SendPendingAsync(null, false, default)).Sent == 0, "3 attempts: not after 3 minutes");
        SetMark(sale, mark with { LastAttempt = Clock.Now.AddMinutes(-5) });
        Check((await Fiscal.SendPendingAsync(null, false, default)).Sent == 1, "but after 4");
    }

    [Fact]
    public async Task Same_receipt_sent_twice_at_once()
    {
        SaleResult sale = Sell();
        Agent.Delay = 150;
        var both = await Task.WhenAll(Send(sale.DocumentOid), Send(sale.DocumentOid));
        Check(both.Count(x => x.Ok) == 1 && Agent.Calls.Count == 1, "same receipt sent twice at once: one call");
    }

    [Fact]
    public async Task Ofd_switched_off_on_the_till()
    {
        Agent.Skip = true;
        SaleResult sale = Sell();
        var skipped = await Send(sale.DocumentOid);
        Check(skipped.Skipped && Mark(sale.DocumentOid).State == FiscalState.Skipped && Fiscal.CountPending() == 0, "OFD disabled on the agent: out of the queue");
        Agent.Skip = false;
        Check((await Send(sale.DocumentOid)).Ok, "and can be sent by hand later");
        Check(Fiscal.ListRecent(sale.DocumentNumber, false).Single() is { IsReturn: false, Total: 700m }, "search by number");
    }

    [Fact]
    public async Task Silent_till_costs_one_timeout_per_batch()
    {
        Agent.LoseAnswer = true;
        for (int i = 0; i < 3; i++)
        {
            Sell();
        }

        var batch = await Fiscal.SendPendingAsync(null, true, default);
        Check(batch.Failed == 3 && Agent.Calls.Count == 1 && batch.Error!.Contains("Нет ответа"), "silent till asked once per batch");
        Agent.LoseAnswer = false;
        batch = await Fiscal.SendPendingAsync(null, true, default);
        Check(batch.Sent == 3 && Fiscal.CountPending() == 0, "all sent when it answers again");
    }
}
