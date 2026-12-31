using System.Globalization;
using System.Text;
using MarketPos.LocalAgent.Hub;

namespace MarketPos.LocalAgent.Printing;

/// <summary>
/// Lays out receipts for thermal printers and encodes them in the printer's code page.
/// ESC/POS mode adds init, code table, bold/centre, QR and cut; text mode sends plain lines.
/// </summary>
internal sealed class ReceiptFormatter
{
    private const byte Esc = 0x1B;
    private const byte Gs = 0x1D;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // Kazakh letters missing from CP866 → closest Russian letter, so names stay readable; plus typography.
    private static readonly Dictionary<char, char> Substitutes = new()
    {
        ['Ә'] = 'А', ['ә'] = 'а', ['Ғ'] = 'Г', ['ғ'] = 'г', ['Қ'] = 'К', ['қ'] = 'к',
        ['Ң'] = 'Н', ['ң'] = 'н', ['Ө'] = 'О', ['ө'] = 'о', ['Ұ'] = 'У', ['ұ'] = 'у',
        ['Ү'] = 'У', ['ү'] = 'у', ['Һ'] = 'Х', ['һ'] = 'х', ['І'] = 'И', ['і'] = 'и',
        // Typography that CP866 lacks.
        ['«'] = '"', ['»'] = '"', ['„'] = '"', ['“'] = '"', ['”'] = '"', ['‘'] = '\'', ['’'] = '\'',
        ['—'] = '-', ['–'] = '-', ['\u00A0'] = ' ', ['…'] = '.'
    };

    private readonly PrintingOptions _opts;
    private readonly Encoding _encoding;

    static ReceiptFormatter()
    {
        // CP866 / CP1251 are not built into .NET Core; the provider ships with the runtime.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public ReceiptFormatter(PrintingOptions opts)
    {
        _opts = opts;
        _encoding = Encoding.GetEncoding(
            opts.CodePage <= 0 ? 866 : opts.CodePage,
            new EncoderReplacementFallback("?"),
            DecoderFallback.ReplacementFallback);
    }

    private int Width => _opts.Width is >= 24 and <= 64 ? _opts.Width : 32;
    private bool EscPos => !string.Equals(_opts.Mode, "text", StringComparison.OrdinalIgnoreCase);

    public byte[] FormatText(string text)
    {
        Builder b = new(this);
        b.Init();
        foreach (string line in (text ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
        {
            b.Line(line);
        }

        b.Finish();
        return b.ToArray();
    }

    public byte[] FormatReceipt(ReceiptDocument r)
    {
        Builder b = new(this);
        b.Init();

        b.Align(1);
        b.Bold(true);
        foreach (string l in Wrap(r.Title))
        {
            b.Line(l);
        }

        b.Bold(false);
        if (!string.IsNullOrWhiteSpace(r.Subtitle))
        {
            foreach (string l in Wrap(r.Subtitle))
            {
                b.Line(l);
            }
        }

        b.Line();
        b.Bold(true);
        b.Line(r.IsReturn ? "ВОЗВРАТ ПРОДАЖИ" : "ПРОДАЖА");
        if (r.IsCopy)
        {
            b.Line("*** КОПИЯ ***");
        }

        b.Bold(false);
        b.Align(0);

        b.Line(Pair("Чек №", r.DocumentNumber));
        if (r.IsReturn && !string.IsNullOrWhiteSpace(r.ParentDocumentNumber))
        {
            b.Line(Pair("К чеку", r.ParentDocumentNumber));
        }

        b.Line(Pair("Дата", r.Date.ToString("dd.MM.yyyy HH:mm", Inv)));
        if (!string.IsNullOrWhiteSpace(r.Cashier))
        {
            b.Line(Pair("Кассир", r.Cashier));
        }

        b.Line(new string('-', Width));

        int n = 1;
        foreach (ReceiptLine line in r.Lines)
        {
            foreach (string l in Wrap($"{n++}. {line.Name}"))
            {
                b.Line(l);
            }

            string unit = string.IsNullOrWhiteSpace(line.Unit) ? string.Empty : " " + line.Unit;
            b.Line(Pair($"  {Qty(line.Quantity)}{unit} x {Money(line.Price)}", Money(line.Total + line.Discount)));
            if (line.Discount > 0)
            {
                b.Line(Pair("  Скидка", "-" + Money(line.Discount)));
            }
        }

        b.Line(new string('=', Width));
        decimal discount = r.Lines.Sum(l => l.Discount);
        if (discount > 0)
        {
            b.Line(Pair("Сумма без скидки", Money(r.Total + discount)));
            b.Line(Pair("Скидка", "-" + Money(discount)));
        }

        b.Bold(true);
        b.Line(Pair("ИТОГО", Money(r.Total)));
        b.Bold(false);
        decimal due = r.Total - (r.CardAmount ?? 0m);
        if (r.CardAmount is decimal byCard)
        {
            b.Line(Pair(r.IsReturn ? "Возврат на карту" : "Карта", Money(byCard)));
        }

        b.Line(Pair(r.PaymentLabel, Money(r.Received ?? due)));
        if (r.Received > due)
        {
            b.Line(Pair("Сдача", Money(r.Received.Value - due)));
        }

        if (!string.IsNullOrWhiteSpace(r.Rrn))
        {
            b.Line(Pair("RRN", r.Rrn));
        }

        b.Line(new string('-', Width));
        if (!string.IsNullOrWhiteSpace(r.FiscalNumber))
        {
            b.Line(Pair("ФП/№ ОФД", r.FiscalNumber));
        }

        if (!string.IsNullOrWhiteSpace(r.FiscalNote))
        {
            foreach (string l in Wrap(r.FiscalNote))
            {
                b.Line(l);
            }
        }

        if (!string.IsNullOrWhiteSpace(r.FiscalQrUrl) && _opts.PrintQr)
        {
            b.Line();
            b.Align(1);
            b.Qr(r.FiscalQrUrl);
            b.Align(0);
        }

        b.Line();
        b.Align(1);
        b.Line("Спасибо за покупку!");
        b.Align(0);
        b.Finish();
        return b.ToArray();
    }

    public byte[] FormatReport(ReportDocument r)
    {
        Builder b = new(this);
        b.Init();

        b.Align(1);
        b.Bold(true);
        foreach (string l in Wrap(r.Title))
        {
            b.Line(l);
        }

        b.Bold(false);
        if (!string.IsNullOrWhiteSpace(r.Subtitle))
        {
            foreach (string l in Wrap(r.Subtitle))
            {
                b.Line(l);
            }
        }

        b.Line();
        b.Bold(true);
        foreach (string l in Wrap(r.Heading))
        {
            b.Line(l);
        }

        b.Bold(false);
        b.Align(0);

        foreach (ReportRow row in r.Rows ?? new List<ReportRow>())
        {
            if (row.Bold)
            {
                b.Bold(true);
            }

            switch (row.Kind)
            {
                case "line":
                    b.Line(new string('-', Width));
                    break;
                case "dline":
                    b.Line(new string('=', Width));
                    break;
                case "blank":
                    b.Line();
                    break;
                case "text":
                    foreach (string l in Wrap(row.Label ?? string.Empty))
                    {
                        b.Line(l);
                    }

                    break;
                default:
                    b.Line(Pair(row.Label ?? string.Empty, row.Value ?? string.Empty));
                    break;
            }

            if (row.Bold)
            {
                b.Bold(false);
            }
        }

        if (!string.IsNullOrWhiteSpace(r.Footer))
        {
            b.Line();
            b.Align(1);
            foreach (string l in Wrap(r.Footer))
            {
                b.Line(l);
            }

            b.Align(0);
        }

        b.Finish();
        return b.ToArray();
    }

    private string Pair(string left, string right)
    {
        int space = Width - left.Length - right.Length;
        if (space >= 1)
        {
            return left + new string(' ', space) + right;
        }

        // Too long for one line: keep the value whole and cut the label.
        int keep = Math.Max(0, Width - right.Length - 1);
        return (left.Length > keep ? left[..keep] : left) + " " + right;
    }

    private IEnumerable<string> Wrap(string text)
    {
        string rest = (text ?? string.Empty).Trim();
        while (rest.Length > Width)
        {
            int cut = rest.LastIndexOf(' ', Width);
            if (cut <= Width / 3)
            {
                cut = Width;
            }

            yield return rest[..cut].TrimEnd();
            rest = rest[cut..].TrimStart();
        }

        yield return rest;
    }

    private static string Money(decimal v) => v.ToString("#,0.00", Inv).Replace(',', ' ');

    private static string Qty(decimal v) => v.ToString("0.###", Inv);

    private byte[] Encode(string s)
    {
        StringBuilder sb = new(s.Length);
        foreach (char c in s)
        {
            sb.Append(Substitutes.TryGetValue(c, out char repl) ? repl : c);
        }

        return _encoding.GetBytes(sb.ToString());
    }

    private sealed class Builder
    {
        private readonly ReceiptFormatter _f;
        private readonly List<byte> _bytes = new();

        public Builder(ReceiptFormatter f) => _f = f;

        public void Init()
        {
            if (!_f.EscPos)
            {
                return;
            }

            Raw(Esc, (byte)'@');
            // ESC t n — select character code table (CP866 is 17 on Epson; Xprinter/most clones also 17).
            Raw(Esc, (byte)'t', (byte)Math.Clamp(_f._opts.EscPosCodeTable, 0, 255));
        }

        public void Line(string text = "")
        {
            _bytes.AddRange(_f.Encode(text));
            _bytes.Add((byte)'\n');
        }

        public void Align(int mode)
        {
            if (_f.EscPos)
            {
                Raw(Esc, (byte)'a', (byte)mode);
            }
        }

        public void Bold(bool on)
        {
            if (_f.EscPos)
            {
                Raw(Esc, (byte)'E', (byte)(on ? 1 : 0));
            }
        }

        public void Qr(string data)
        {
            if (!_f.EscPos)
            {
                Line(data);
                return;
            }

            byte[] payload = Encoding.ASCII.GetBytes(data);
            if (payload.Length > 700)
            {
                Line(data);
                return;
            }

            Raw(Gs, (byte)'(', (byte)'k', 4, 0, 49, 65, 50, 0);     // model 2
            Raw(Gs, (byte)'(', (byte)'k', 3, 0, 49, 67, 5);         // module size
            Raw(Gs, (byte)'(', (byte)'k', 3, 0, 49, 69, 48);        // error correction L
            int len = payload.Length + 3;
            Raw(Gs, (byte)'(', (byte)'k', (byte)(len % 256), (byte)(len / 256), 49, 80, 48);
            _bytes.AddRange(payload);
            Raw(Gs, (byte)'(', (byte)'k', 3, 0, 49, 81, 48);        // print
            _bytes.Add((byte)'\n');
        }

        public void Finish()
        {
            for (int i = 0; i < Math.Clamp(_f._opts.FeedLines, 0, 10); i++)
            {
                _bytes.Add((byte)'\n');
            }

            if (_f.EscPos && _f._opts.Cut)
            {
                Raw(Gs, (byte)'V', 66, 0);                          // feed + partial cut
            }
        }

        public byte[] ToArray() => _bytes.ToArray();

        private void Raw(params byte[] b) => _bytes.AddRange(b);
    }
}

internal sealed class PrintingOptions
{
    /// <summary>"escpos" (thermal receipt printers) or "text" (plain lines, no control codes).</summary>
    public string Mode { get; set; } = "escpos";

    /// <summary>Windows code page used to encode text. 866 = DOS Cyrillic, the usual for ESC/POS.</summary>
    public int CodePage { get; set; } = 866;

    /// <summary>ESC t n value that selects the same code page in the printer (17 = PC866 on Epson).</summary>
    public int EscPosCodeTable { get; set; } = 17;

    /// <summary>Characters per line: 32 for 58 mm paper, 48 for 80 mm.</summary>
    public int Width { get; set; } = 32;

    public bool Cut { get; set; } = true;
    public bool PrintQr { get; set; } = true;
    public int FeedLines { get; set; } = 4;
}
