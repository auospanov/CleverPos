namespace MarketPos.Tests;

/// <summary>OFD status kept as text in the document notes.</summary>
public sealed class FiscalMarkTests
{
    [Fact]
    public void Round_trip()
    {
        Guid device = Guid.NewGuid();
        FiscalMark mark = new(FiscalState.Done)
        {
            Number = "872504459323", RegistrationNumber = "852873427095", CheckDate = new DateTime(2026, 12, 9, 17, 10, 27),
            Offline = true, QrUrl = "https://x/c?i=1&f=2;z={1}", DeviceId = device
        };
        FiscalMark back = FiscalMark.Parse(mark.WriteTo("Web POS · CARD · RRN 555"));
        Check(back.Number == mark.Number && back.RegistrationNumber == mark.RegistrationNumber && back.CheckDate == mark.CheckDate
            && back.Offline && back.DeviceId == device && back.QrUrl!.StartsWith("https://x/c?i=1&f=2;z="), "done mark round-trip");
    }

    [Fact]
    public void Foreign_text_cannot_pose_as_a_mark()
    {
        FiscalMark failed = new(FiscalState.Pending) { Attempts = 3, Error = "плохо; {x} · ОФД 999 {a}", LastAttempt = new DateTime(2026, 1, 2, 3, 4, 5) };
        string notes = failed.WriteTo("a · ОФД ожидает · b");
        FiscalMark back = FiscalMark.Parse(notes);
        Check(back.State == FiscalState.Pending && back.Attempts == 3 && back.LastAttempt == failed.LastAttempt && notes.Split("ОФД ожидает").Length == 2, "error text cannot break the mark; mark replaced, not duplicated");
        Check(FiscalMark.Parse("x · ОФД 777 · возврат · ОФД ожидает").State == FiscalState.Pending, "typed reason cannot pose as a mark");
    }

    [Fact]
    public void Old_and_missing_marks()
    {
        Check(FiscalMark.Parse("Web POS · ОФД 12345") is { State: FiscalState.Done, Number: "12345" }, "old number-only mark is done");
        Check(FiscalMark.Parse("Web POS · MONEY").State == FiscalState.Unknown && FiscalMark.Parse(null).State == FiscalState.Unknown, "no mark = unknown");
    }
}
