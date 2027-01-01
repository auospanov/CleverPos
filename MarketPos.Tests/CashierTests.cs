namespace MarketPos.Tests;

/// <summary>PIN login and rights. Failed PINs are counted per process, so only one test locks a user.</summary>
public sealed class CashierTests : PosTest
{
    [Fact]
    public void Pin_hash_is_compatible_with_the_desktop()
    {
        // Public LogicPOS seed data, PIN 0000.
        const string owner = "yJdqGtmx*Fzx5k5ALs8TzHgzegGxGbFYsdWrsAIH2vWcw8TM6FEGLHOeF0xn1gR7BSOf6PWl7X00GLsMfuvtxRBw/Y1yUCg==";
        const string manager = "HkF8cGI+*HFF4d9m8JWafP0yl7U6/e0Z4Bv/FBKbNM2mFto4UcV4UvglUAtYO2rRkKtd8B5ccRMniNothfh1cRLKAzWDKGw==";
        Check(PinHasher.Verify(owner, "0000") && PinHasher.Verify(manager, "0000"), "desktop seed hashes verify with PIN 0000");
        Check(!PinHasher.Verify(owner, "0001"), "wrong PIN rejected against desktop hash");
        Check(PinHasher.Verify(PinHasher.Hash("4321"), "4321") && !PinHasher.Verify(PinHasher.Hash("4321"), "1234"), "own hash round-trip");
        Check(PinHasher.Verify("9999", "9999") && !PinHasher.Verify("", "") && !PinHasher.Verify(null, "1"), "plain-text PIN ok, empty never matches");
    }

    [Fact]
    public void Lists()
    {
        IReadOnlyList<CashierListItem> cashiers = Auth.ListCashiers();
        Check(cashiers.Count == 3 && cashiers.All(c => c.Name != "Уволен" && c.Name != "Без PIN"), $"cashier list: active with PIN ({string.Join(", ", cashiers.Select(c => c.Name))})");
        IReadOnlyList<CashierListItem> approvers = Auth.ListApprovers(PosPermissions.Return);
        Check(approvers.Count == 1 && approvers[0].Oid == SeniorOid, "approvers for return: only senior (Granted=false ignored)");
    }

    [Fact]
    public void Login_and_pin_change()
    {
        PinResult senior = Auth.Login(SeniorOid, "2468");
        Check(senior.Ok && !senior.MustChangePin && senior.Operator!.Can(PosPermissions.Shift) && senior.Operator.Name == "Айгерім", "senior logs in with rights");
        PinResult junior = Auth.Login(JuniorOid, "1357");
        Check(junior.Ok && junior.MustChangePin && junior.Operator!.Permissions.Count == 0, "junior must change PIN, has no rights");
        Check(!Auth.ChangePin(JuniorOid, "1357", "1111").Ok, "weak new PIN rejected");
        Check(!Auth.ChangePin(JuniorOid, "1357", "1357").Ok, "same PIN rejected");
        Check(!Auth.ChangePin(JuniorOid, "0000", "8642").Ok, "change with wrong current PIN rejected");
        Check(Auth.ChangePin(JuniorOid, "1357", "8642").Ok && Auth.Login(JuniorOid, "8642") is { Ok: true, MustChangePin: false }
            && !Auth.Login(JuniorOid, "1357").Ok, "PIN changed, reset flag cleared");
        Check(!Auth.Login(DismissedOid, "1111").Ok, "disabled user cannot log in");
    }

    [Fact]
    public void Five_wrong_pins_lock_the_cashier()
    {
        for (int i = 0; i < 4; i++)
        {
            Auth.Login(LockableOid, "0000");
        }

        PinResult fifth = Auth.Login(LockableOid, "0000");
        Check(!fifth.Ok && fifth.Message.Contains("заблокирован"), "5th wrong PIN locks: " + fifth.Message);
        PinResult locked = Auth.Login(LockableOid, "9999");
        Check(!locked.Ok && locked.Message.Contains("Попробуйте"), "correct PIN refused while locked");
    }

    [Fact]
    public void Shift_needs_the_right_or_an_approval()
    {
        ShiftOpResult alone = Shifts.OpenShift(Till, 0m, null, Junior);
        Check(!alone.Ok && alone.Message.Contains("Нет права"), "junior cannot open shift: " + alone.Message);
        Check(!Shifts.OpenShift(Till, 0m, null, new PosActor(JuniorOid, LockableOid)).Ok, "approver without the right does not help");
        Check(!Shifts.OpenShift(Till, 0m, null, new PosActor(JuniorOid, DismissedOid)).Ok, "disabled approver does not help");
        ShiftOpResult opened = Shifts.OpenShift(Till, 1000m, null, JuniorApproved);
        Check(opened.Ok, "junior opens shift with senior approval");
        using (UnitOfWork u = Db())
        {
            WebPosWorkSessionMovement move = u.Query<WebPosWorkSessionMovement>().First(m => m.WorkSessionPeriod!.Oid == opened.PeriodOid && m.WorkSessionMovementType!.Token == "CASHDRAWER_OPEN");
            Check(move.UserDetail?.Oid == JuniorOid, "movement records the cashier");
        }

        ShiftOpResult closed = Shifts.CloseShift(Till, 1000m, null, Senior);
        Check(closed.Ok && closed.Report!.OpenedBy == "Болат" && closed.Report.ClosedBy == "Айгерім", $"Z report: opened by {closed.Report?.OpenedBy}, closed by {closed.Report?.ClosedBy}");
        var slip = PosShiftReports.ForShift("Test", closed.Report!, Clock.Now);
        Check(slip.Rows.Any(r => r.Label == "Открыл" && r.Value == "Болат") && slip.Rows.Any(r => r.Label == "Закрыл"), "printed Z shows who opened and closed");
    }

    [Fact]
    public void Sale_and_return_by_a_junior()
    {
        OpenShift(1000m);
        SaleResult sale = Complete(Quote("MONEY", Line("A", 1)), actor: Junior);
        Check(sale.Ok, "junior can sell without special rights");
        using (UnitOfWork u = Db())
        {
            WebFinDocumentFinanceMaster d = u.GetObjectByKey<WebFinDocumentFinanceMaster>(sale.DocumentOid!.Value)!;
            Check(d.CreatedBy?.Oid == JuniorOid && d.DocumentCreatorUser == "junior-code" && d.DocumentStatusUser == "junior-code" && d.CreatedWhere?.Oid == Till, "sale: CreatedBy, DocumentCreatorUser, CreatedWhere");
            List<WebPosWorkSessionMovement> moves = u.Query<WebPosWorkSessionMovement>().Where(m => m.DocumentFinanceMaster!.Oid == sale.DocumentOid).ToList();
            Check(moves.Count == 2 && moves.All(m => m.UserDetail?.Oid == JuniorOid), "sale movements carry the cashier");
        }

        ReturnQuote quote = QuoteReturn(sale, "A", 1);
        ReturnResult alone = Complete(quote, Junior);
        Check(!alone.Ok && alone.Message.Contains("Нет права"), "junior return refused: " + alone.Message);
        ReturnResult approved = Complete(quote, JuniorApproved);
        Check(approved.Ok, "junior return with senior approval");
        using (UnitOfWork u = Db())
        {
            Check(u.GetObjectByKey<WebFinDocumentFinanceMaster>(approved.ReturnOid!.Value)!.CreatedBy?.Oid == JuniorOid, "credit note created by the cashier");
        }

        Check(Returns.AnnulReturn(approved.ReturnOid!.Value, "тест", SeniorOid), "annul with user");
        using (UnitOfWork u = Db())
        {
            Check(u.GetObjectByKey<WebFinDocumentFinanceMaster>(approved.ReturnOid!.Value)!.DocumentStatusUser == "senior-code", "annul records DocumentStatusUser");
        }

        SaleResult dismissed = Complete(Quote("MONEY", Line("A", 1)), actor: new PosActor(DismissedOid));
        Check(!dismissed.Ok && dismissed.Message.Contains("отключён"), "disabled cashier cannot sell: " + dismissed.Message);
    }

    [Fact]
    public void Demo_data_adds_no_cashier_to_a_working_shop()
    {
        var seed = new DemoSeedAppService(Xpo).EnsureDemoData();
        Check(seed.Ok && !seed.Message.Contains("PIN"), "demo seed ok, no demo cashier when cashiers exist: " + seed.Message);
    }
}

public sealed class DemoSeedTests : PosTest
{
    public DemoSeedTests() : base(emptyDatabase: true)
    {
    }

    [Fact]
    public void Demo_cashier_in_an_empty_database()
    {
        var seed = new DemoSeedAppService(Xpo).EnsureDemoData();
        IReadOnlyList<CashierListItem> cashiers = Auth.ListCashiers();
        PinResult login = cashiers.Count == 1 ? Auth.Login(cashiers[0].Oid, "1111") : PinResult.Fail("нет");
        Check(seed.Ok && seed.Message.Contains("PIN 1111") && login.Ok && login.Operator!.Can(PosPermissions.Shift) && login.Operator.Can(PosPermissions.Return)
            && login.Operator.Can(PosPermissions.RemoveFromCart), "demo cashier created with all POS rights: " + seed.Message);
        Check(new DemoSeedAppService(Xpo).EnsureDemoData().Ok && Auth.ListCashiers().Count == 1, "demo seed is idempotent");
    }
}
