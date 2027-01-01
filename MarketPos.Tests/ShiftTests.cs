namespace MarketPos.Tests;

public sealed class ShiftTests : PosTest
{
    private int Status(Guid period)
    {
        using UnitOfWork u = Db();
        return (int)u.GetObjectByKey<WebPosWorkSessionPeriod>(period)!.SessionStatus;
    }

    private Guid DayOf(Guid till)
    {
        using UnitOfWork u = Db();
        return ShiftLedger.FindOpen(u, till)!.Parent!.Oid;
    }

    /// <summary>A cash sale returned in three parts, a card sale whose return was annulled.</summary>
    private (SaleResult Cash, SaleResult Card) Trade()
    {
        SaleResult cash = Complete(Quote("MONEY", Line("A", 3), Line("B", 3)));
        Check(Complete(QuoteReturn(cash, "A", 1)).Ok && Complete(QuoteReturn(cash, "B", 1)).Ok
            && Complete(QuoteReturn(cash, "r", (Article("A"), 2), (Article("B"), 2))).Ok, "cash sale returned");
        SaleResult card = Sell("CARD", "TEST-RRN-1");
        ReturnResult annulled = Complete(QuoteReturn(card, "A", 1));
        Check(annulled.Ok && Returns.AnnulReturn(annulled.ReturnOid!.Value, "Возврат на карту не прошёл"), "card return annulled");
        return (cash, card);
    }

    [Fact]
    public void Tills_and_opening()
    {
        Check(Shifts.EnsureDeviceTill(Device, "Касса 1").Oid == Till, "device till reused");
        Check(BrowserTill != Till, "browser till separate");
        SaleResult early = Complete(Quote("MONEY", Line("A", 1)));
        Check(!early.Ok && early.Message.Contains("Смена закрыта") && Stock("A") == 10, "sale without shift rejected: " + early.Message);

        Guid period = OpenShift(5000m);
        Check(!Shifts.OpenShift(Till, 1m, null, Senior).Ok, "second open rejected");
        Check(Cash == 5000m, "expected cash = opening 5000");
        using UnitOfWork u = Db();
        WebPosWorkSessionPeriod p = u.GetObjectByKey<WebPosWorkSessionPeriod>(period)!;
        Check(p.PeriodType == 1 && p.Parent?.PeriodType == 0 && p.Parent.SessionStatus == 0, "terminal period under open day period");
    }

    [Fact]
    public void X_report()
    {
        OpenShift(5000m);
        Trade();
        Check(Cash == 5000m, $"expected cash 5000 after cash sale+full return, card ops ({Cash})");
        ShiftReport x = Report;
        Check(x.SalesCount == 2 && x.SalesTotal == 3099.99m + 700m, $"X: sales 2 / {x.SalesTotal}");
        Check(x.ReturnsCount == 3 && x.ReturnsTotal == 3099.99m, $"X: returns 3 / {x.ReturnsTotal} (annulled card return excluded)");
        ShiftPaymentTotal? cash = x.ByPayment.FirstOrDefault(p => p.Token == "MONEY"), card = x.ByPayment.FirstOrDefault(p => p.Token == "CARD");
        Check(cash?.Net == 0m && card?.Net == 700m, $"X: by payment cash {cash?.Net} card {card?.Net}");
        Check(!x.Closed && x.CountedCash == null, "X report is not closed");
    }

    [Fact]
    public void Cash_in_and_out()
    {
        OpenShift(5000m);
        Check(Shifts.CashMovement(Till, 1000m, true, "размен", Senior).Ok, "deposit 1000");
        ShiftOpResult tooMuch = Shifts.CashMovement(Till, 7000m, false, null, Senior);
        Check(!tooMuch.Ok, "withdrawal above drawer rejected: " + tooMuch.Message);
        Check(Shifts.CashMovement(Till, 500m, false, "инкассация", Senior).Ok, "withdrawal 500");
        Check(!Shifts.CashMovement(Till, 0m, true, null, Senior).Ok, "zero amount rejected");
        Check(Cash == 5500m, $"expected 5500 ({Cash})");
    }

    [Fact]
    public void Z_report_with_a_shortage()
    {
        OpenShift(5000m);
        (SaleResult cashSale, SaleResult cardSale) = Trade();
        Shifts.CashMovement(Till, 1000m, true, null, Senior);
        Shifts.CashMovement(Till, 500m, false, null, Senior);

        ShiftOpResult closed = Shifts.CloseShift(Till, 5400m, "конец дня", Senior);
        Check(closed.Ok && closed.Report is { Closed: true }, "shift closed with Z report");
        ShiftReport z = closed.Report!;
        Check(z.ExpectedCash == 5500m && z.CountedCash == 5400m && z.Difference == -100m, $"Z: expected {z.ExpectedCash} counted {z.CountedCash} diff {z.Difference}");
        Check(z.Deposits == 1000m && z.Withdrawals == 500m, $"Z: deposits {z.Deposits} withdrawals {z.Withdrawals} (adjustment not counted)");
        Check(!Shifts.GetState(Till).IsOpen, "state closed");
        Check(!Shifts.CloseShift(Till, 0m, null, Senior).Ok, "second close rejected");
        Check(!Complete(Quote("MONEY", Line("A", 1))).Ok, "sale after close rejected");

        Guid period = closed.PeriodOid!.Value;
        using (UnitOfWork u = Db())
        {
            WebPosWorkSessionPeriod p = u.GetObjectByKey<WebPosWorkSessionPeriod>(period)!;
            Check(p.SessionStatus == 1 && p.DateEnd != null, "period closed in DB");
            Check(p.Parent!.SessionStatus == 1, "web-opened day closed with the last shift");
            List<WebPosWorkSessionPeriodTotal> totals = u.Query<WebPosWorkSessionPeriodTotal>().Where(t => t.Period!.Oid == period).ToList();
            Check(totals.Count == 2 && totals.Sum(t => t.Total) == 700m, $"period totals per payment ({totals.Count} rows, sum {totals.Sum(t => t.Total)})");

            List<WebPosWorkSessionMovement> moves = u.Query<WebPosWorkSessionMovement>().Where(m => m.WorkSessionPeriod!.Oid == period).ToList();
            Check(moves.Count(m => m.WorkSessionMovementType!.Token == "CASHDRAWER_CLOSE" && m.MovementAmount == 5400m) == 1, "CASHDRAWER_CLOSE with counted cash");
            Check(moves.Any(m => m.WorkSessionMovementType!.Token == "CASHDRAWER_OUT" && m.MovementAmount == -100m && m.Description!.StartsWith(ShiftLedger.AdjustmentPrefix)), "shortage booked as cash out");
            List<WebPosWorkSessionMovement> ofCash = moves.Where(m => m.DocumentFinanceMaster?.Oid == cashSale.DocumentOid).ToList();
            Check(ofCash.Count == 2 && ofCash.All(m => m.PaymentMethod?.Token == "MONEY" && m.MovementAmount == 3099.99m), "cash sale → FINANCE_DOCUMENT + CASHDRAWER_IN");
            List<WebPosWorkSessionMovement> ofCard = moves.Where(m => m.DocumentFinanceMaster?.Oid == cardSale.DocumentOid).ToList();
            Check(ofCard.Count == 1 && ofCard[0].WorkSessionMovementType!.Token == "FINANCE_DOCUMENT", "card sale → FINANCE_DOCUMENT only");
        }

        ShiftReport again = Shifts.BuildReport(period)!;
        Check(again.Difference == -100m && again.Number == 1, "Z report rebuilt from DB identical (shift #1)");
    }

    [Fact]
    public void Shift_longer_than_24_hours()
    {
        Guid period = OpenShift(2900m);
        using (UnitOfWork u = Db())
        {
            u.GetObjectByKey<WebPosWorkSessionPeriod>(period)!.DateStart = Clock.Now.AddHours(-25);
            u.CommitChanges();
        }

        Check(Shifts.GetState(Till).Expired, "state expired after 25 h");
        SaleResult late = Complete(Quote("MONEY", Line("A", 1)));
        Check(!late.Ok && late.Message.Contains("24"), "sale in expired shift rejected: " + late.Message);
        Check(Shifts.CloseShift(Till, 2900m, null, Senior).Ok, "expired shift can be closed");
    }

    [Fact]
    public void Two_tills_share_a_day()
    {
        OpenShift();
        OpenShift(till: BrowserTill);
        Guid day = DayOf(Till);
        Check(day == DayOf(BrowserTill), "both shifts in the same day");
        Shifts.CloseShift(Till, 0m, null, Senior);
        Check(Status(day) == 0, "day stays open while other till works");
        Shifts.CloseShift(BrowserTill, 0m, null, Senior);
        Check(Status(day) == 1, "day closed with last till");
    }

    [Fact]
    public void Day_opened_by_the_desktop_is_left_open()
    {
        Guid day = Guid.NewGuid();
        using (UnitOfWork u = Db())
        {
            WebPosTerminal desktop = new(u) { Oid = Guid.NewGuid(), Code = 1, Ord = 1, Designation = "Desktop", HardwareId = "ABC-123" };
            _ = new WebPosWorkSessionPeriod(u) { Oid = day, PeriodType = 0, SessionStatus = 0, Designation = "Day - desktop", DateStart = Clock.Now, Terminal = desktop };
            u.CommitChanges();
        }

        OpenShift();
        Check(DayOf(Till) == day, "web shift joins the desktop day");
        Shifts.CloseShift(Till, 0m, null, Senior);
        Check(Status(day) == 0, "desktop day left open");
    }
}
