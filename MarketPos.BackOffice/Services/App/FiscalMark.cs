using System.Globalization;
using System.Text.RegularExpressions;

namespace MarketPos.BackOffice.Services.App;

public enum FiscalState
{
    /// <summary>No mark: a desktop document, or a web sale made before the queue existed. Never sent automatically.</summary>
    Unknown,

    /// <summary>Must be registered with the OFD; resent until it is.</summary>
    Pending,

    /// <summary>Card return whose refund on the terminal is not confirmed yet; only sent on request.</summary>
    Held,

    Done,

    /// <summary>The OFD is turned off on the agent.</summary>
    Skipped
}

/// <summary>
/// OFD status of a document, kept as the last "ОФД …" segment of <c>Notes</c>. The web never alters the LogicPOS
/// schema, and a segment of the document itself is saved in the same transaction as the sale.
/// </summary>
public sealed partial record FiscalMark(FiscalState State)
{
    /// <summary>Text all marks to be sent contain, for database queries.</summary>
    public const string PendingText = "ОФД ожидает";
    public const string HeldText = "ОФД удержан";
    private const string SkippedText = "ОФД отключён";
    private const string Separator = " · ";
    private const string DateFormat = "yyyy-MM-ddTHH:mm:ss";

    public static readonly FiscalMark Pending = new(FiscalState.Pending);
    public static readonly FiscalMark Held = new(FiscalState.Held);

    public string? Number { get; init; }
    public string? RegistrationNumber { get; init; }
    public DateTime? CheckDate { get; init; }
    public bool Offline { get; init; }
    public string? QrUrl { get; init; }

    /// <summary>Agent the receipt was sent through. Resends stay on it: another till is another cash register.</summary>
    public Guid? DeviceId { get; init; }
    public int Attempts { get; init; }
    public DateTime? LastAttempt { get; init; }
    public string? Error { get; init; }

    public bool NeedsSending => State is FiscalState.Pending or FiscalState.Held;

    public static FiscalMark Parse(string? notes)
    {
        Match m = MarkRegex().Match(notes ?? string.Empty);
        if (!m.Success)
        {
            return new FiscalMark(FiscalState.Unknown);
        }

        Dictionary<string, string> v = m.Groups["data"].Value
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .GroupBy(p => p[0].Trim())
            .ToDictionary(g => g.Key, g => g.First()[1]);
        string word = m.Groups["word"].Value;
        FiscalState state = word switch
        {
            "ожидает" => FiscalState.Pending,
            "удержан" => FiscalState.Held,
            "отключён" => FiscalState.Skipped,
            _ => FiscalState.Done
        };
        return new FiscalMark(state)
        {
            Number = state == FiscalState.Done ? word : null,
            RegistrationNumber = v.GetValueOrDefault("рнм"),
            CheckDate = Date(v.GetValueOrDefault("время")),
            Offline = v.GetValueOrDefault("автономно") == "1",
            QrUrl = v.GetValueOrDefault("url")?.Replace("%3B", ";"),
            DeviceId = Guid.TryParse(v.GetValueOrDefault("касса"), out Guid d) ? d : null,
            Attempts = int.TryParse(v.GetValueOrDefault("попыток"), out int n) ? n : 0,
            LastAttempt = Date(v.GetValueOrDefault("последняя")),
            Error = v.GetValueOrDefault("ошибка")
        };
    }

    /// <summary>Replaces the mark in the notes, or appends it.</summary>
    public string WriteTo(string? notes)
    {
        string rest = notes ?? string.Empty;
        Match m = MarkRegex().Match(rest);
        if (m.Success)
        {
            rest = rest.Remove(m.Index, m.Length);
        }

        return rest.Length == 0 ? ToString() : rest + Separator + ToString();
    }

    public override string ToString()
    {
        List<string> data = new();
        void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                data.Add($"{key}={value}");
            }
        }

        Add("рнм", Clean(RegistrationNumber, 40));
        Add("время", CheckDate?.ToString(DateFormat, CultureInfo.InvariantCulture));
        Add("автономно", Offline ? "1" : null);
        Add("касса", DeviceId?.ToString("N"));
        if (State != FiscalState.Done)
        {
            Add("попыток", Attempts > 0 ? Attempts.ToString(CultureInfo.InvariantCulture) : null);
            Add("последняя", LastAttempt?.ToString(DateFormat, CultureInfo.InvariantCulture));
            Add("ошибка", Clean(Error, 200));
        }

        Add("url", QrUrl?.Replace(";", "%3B").Replace("{", "%7B").Replace("}", "%7D"));
        string head = State switch
        {
            FiscalState.Pending => PendingText,
            FiscalState.Held => HeldText,
            FiscalState.Skipped => SkippedText,
            FiscalState.Done => "ОФД " + Number,
            _ => string.Empty
        };
        return data.Count == 0 ? head : $"{head} {{{string.Join(";", data)}}}";
    }

    private static DateTime? Date(string? s) =>
        DateTime.TryParseExact(s, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d) ? d : null;

    /// <summary>Keeps free text (OFD errors) from breaking the segment.</summary>
    private static string? Clean(string? s, int max)
    {
        if (s == null)
        {
            return null;
        }

        string c = UnsafeRegex().Replace(s, " ").Trim();
        return c.Length > max ? c[..max] : c;
    }

    // Right to left: the last mark wins, so a return reason typed by a cashier cannot pose as one.
    [GeneratedRegex(@"(?:^| · )ОФД (?<word>[^\s{}]+)(?: \{(?<data>[^{}]*)\})?(?= · |$)", RegexOptions.RightToLeft)]
    private static partial Regex MarkRegex();

    [GeneratedRegex(@"[\s;{}·]+")]
    private static partial Regex UnsafeRegex();
}
