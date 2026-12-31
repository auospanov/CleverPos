using System.Globalization;
using MarketPos.BackOffice.Services.Agents;

namespace MarketPos.BackOffice.Services.App;

/// <summary>Printable X / Z reports and cash in / out slips.</summary>
public static class PosShiftReports
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static ReportDocument ForShift(string company, ShiftReport r, DateTime now, string? ofdShiftNumber = null)
    {
        List<ReportRow> rows = new()
        {
            Pair("Касса", r.TerminalName),
            Pair("Смена №", r.Number.ToString(Inv)),
            Pair("Открыта", Date(r.OpenedAt))
        };
        if (r.ClosedAt is DateTime closed)
        {
            rows.Add(Pair("Закрыта", Date(closed)));
        }
        else
        {
            rows.Add(Pair("Сформирован", Date(now)));
        }

        if (!string.IsNullOrWhiteSpace(r.OpenedBy))
        {
            rows.Add(Pair("Открыл", r.OpenedBy));
        }

        if (!string.IsNullOrWhiteSpace(r.ClosedBy))
        {
            rows.Add(Pair("Закрыл", r.ClosedBy));
        }

        if (!string.IsNullOrWhiteSpace(ofdShiftNumber))
        {
            rows.Add(Pair("Смена ОФД", ofdShiftNumber));
        }

        rows.Add(Rule());
        rows.Add(Pair($"Продажи ({r.SalesCount})", Money(r.SalesTotal)));
        rows.Add(Pair($"Возвраты ({r.ReturnsCount})", Money(r.ReturnsTotal)));
        rows.Add(new ReportRow("pair", "Выручка", Money(r.Net), true));
        if (r.Discounts > 0)
        {
            rows.Add(Pair("Дано скидок", Money(r.Discounts)));
        }

        if (r.ByPayment.Count > 0)
        {
            rows.Add(Rule());
            rows.Add(Text("По способам оплаты:"));
            foreach (ShiftPaymentTotal p in r.ByPayment)
            {
                rows.Add(Pair(" " + p.Name, Money(p.Net)));
                if (p.Returns != 0)
                {
                    rows.Add(Pair("   продажи / возвраты", $"{Money(p.Sales)} / {Money(p.Returns)}"));
                }
            }
        }

        rows.Add(Rule());
        rows.Add(Text("Наличные в кассе:"));
        rows.Add(Pair(" На начало смены", Money(r.OpeningCash)));
        rows.Add(Pair(" Внесения", Money(r.Deposits)));
        rows.Add(Pair(" Изъятия", Money(r.Withdrawals)));
        rows.Add(new ReportRow("pair", " Ожидается", Money(r.ExpectedCash), true));
        if (r.CountedCash is decimal counted)
        {
            rows.Add(Pair(" Пересчитано", Money(counted)));
            if (r.Difference is decimal diff && diff != 0)
            {
                rows.Add(new ReportRow("pair", diff > 0 ? " Излишек" : " Недостача", Money(Math.Abs(diff)), true));
            }
        }

        rows.Add(new ReportRow("dline", null, null, false));

        return new ReportDocument(
            company,
            null,
            r.Closed ? "Z-ОТЧЁТ (закрытие смены)" : "X-ОТЧЁТ (без гашения)",
            rows,
            r.Closed ? "Смена закрыта" : null);
    }

    public static ReportDocument ForCash(string company, string till, decimal amount, bool deposit, decimal inDrawer, string? note, DateTime date, string? cashier = null)
    {
        List<ReportRow> rows = new()
        {
            Pair("Касса", till),
            Pair("Дата", Date(date)),
            Pair("Кассир", cashier ?? "-"),
            Rule(),
            new ReportRow("pair", deposit ? "Внесено" : "Изъято", Money(amount), true),
            Pair("В кассе", Money(inDrawer))
        };
        if (!string.IsNullOrWhiteSpace(note))
        {
            rows.Add(Text(note.Trim()));
        }

        rows.Add(Rule());
        rows.Add(Text("Подпись: ____________"));
        return new ReportDocument(company, null, deposit ? "ВНЕСЕНИЕ НАЛИЧНЫХ" : "ИЗЪЯТИЕ НАЛИЧНЫХ", rows, null);
    }

    private static ReportRow Pair(string label, string value) => new("pair", label, value, false);

    private static ReportRow Text(string text) => new("text", text, null, false);

    private static ReportRow Rule() => new("line", null, null, false);

    private static string Money(decimal v) => v.ToString("#,0.00", Inv).Replace(',', ' ');

    private static string Date(DateTime d) => d.ToString("dd.MM.yyyy HH:mm", Inv);
}
