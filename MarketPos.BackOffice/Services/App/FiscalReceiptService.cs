using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;
using DevExpress.Xpo;
using DevExpress.Xpo.DB.Exceptions;
using MarketPos.BackOffice.Services.Agents;
using MarketPos.BackOffice.Xpo;

namespace MarketPos.BackOffice.Services.App;

/// <summary>The tills' agents as the OFD queue sees them.</summary>
public interface IFiscalAgent
{
    IReadOnlyList<AgentConnectionInfo> OnlineAgents { get; }

    /// <summary>Agent selected in this POS; null when none is online.</summary>
    AgentConnectionInfo? Current { get; }

    /// <summary>Null = no answer: the receipt may or may not have been registered.</summary>
    Task<FiscalResult?> SendFiscalAsync(Guid deviceId, FiscalRequest request, bool isReturn, CancellationToken ct);
}

/// <summary>
/// Registers web receipts with the OFD and keeps retrying until it succeeds. The document number is the OFD
/// idempotency key, so a resend after a lost answer returns the first receipt instead of making a second one.
/// </summary>
public interface IFiscalReceiptService
{
    /// <summary>Receipts not registered yet; all tills, or one.</summary>
    int CountPending(Guid? tillOid = null);

    IReadOnlyList<FiscalReceiptItem> ListRecent(string? query, bool onlyPending, int take = 50);

    /// <summary>Sends one receipt now (or returns the number it already has).</summary>
    Task<FiscalResult> SendAsync(Guid documentOid, CancellationToken ct);

    /// <summary>Sends waiting receipts, oldest first. Not <paramref name="force"/>: only those whose retry time has come.</summary>
    Task<FiscalBatchResult> SendPendingAsync(Guid? tillOid, bool force, CancellationToken ct);

    /// <summary>The receipt as saved, with its OFD number if any.</summary>
    ReceiptDocument? BuildReceipt(Guid documentOid, string company, bool copy);
}

public sealed record FiscalReceiptItem(
    Guid Oid,
    string DocumentNumber,
    DateTime Date,
    bool IsReturn,
    bool Annulled,
    decimal Total,
    string Payment,
    string? Till,
    FiscalMark Fiscal);

/// <param name="Error">First failure: the later ones are often its consequence (a return waiting for its sale).</param>
public sealed record FiscalBatchResult(int Sent, int Failed, string? Error);

public sealed partial class FiscalReceiptService : IFiscalReceiptService
{
    private const int MaxSaveAttempts = 5;
    private const string WebNumberPrefix = "WEB-";
    private const string NoAnswer = "Нет ответа от агента кассы.";

    /// <summary>A cashier may be waiting for the batch (closing the shift); the worker sends the rest.</summary>
    private static readonly TimeSpan MaxBatchTime = TimeSpan.FromMinutes(1);

    /// <summary>The POS that made the sale sends it itself first.</summary>
    private static readonly TimeSpan FirstAttemptGrace = TimeSpan.FromMinutes(1);

    // Same document from the POS and the background worker at once. Single web instance, like AgentRegistry.
    private static readonly ConcurrentDictionary<Guid, byte> InFlight = new();

    private readonly ScopedXpoSession _xpo;
    private readonly ICompanyTenantContext _tenant;
    private readonly IFiscalAgent _agent;
    private readonly FiscalQueueMonitor _monitor;
    private readonly BusinessClock _clock;
    private readonly ILogger<FiscalReceiptService> _logger;

    public FiscalReceiptService(
        ScopedXpoSession xpo,
        ICompanyTenantContext tenant,
        IFiscalAgent agent,
        FiscalQueueMonitor monitor,
        BusinessClock clock,
        ILogger<FiscalReceiptService> logger)
    {
        _xpo = xpo;
        _tenant = tenant;
        _agent = agent;
        _monitor = monitor;
        _clock = clock;
        _logger = logger;
    }

    public int CountPending(Guid? tillOid = null)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        return PendingQuery(uow, tillOid).Count();
    }

    public IReadOnlyList<FiscalReceiptItem> ListRecent(string? query, bool onlyPending, int take = 50)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        IQueryable<WebFinDocumentFinanceMaster> q = onlyPending
            ? PendingQuery(uow, null)
            : uow.Query<WebFinDocumentFinanceMaster>().Where(d => !d.Disabled && d.DocumentNumber.StartsWith(WebNumberPrefix));
        if (!string.IsNullOrWhiteSpace(query))
        {
            string term = query.Trim();
            q = q.Where(d => d.DocumentNumber.Contains(term));
        }

        List<WebFinDocumentFinanceMaster> docs = q.OrderByDescending(d => d.Date)
            .Take(Math.Clamp(take, 1, 200))
            .ToList();
        IReadOnlyDictionary<Guid, IReadOnlyList<PaymentPart>> payments = DocumentPayments.Of(uow, docs);
        return docs
            .Select(d => new FiscalReceiptItem(
                d.Oid,
                d.DocumentNumber,
                d.Date,
                IsReturn(d),
                d.DocumentStatusStatus == "A",
                d.TotalFinal,
                DocumentPayments.Label(payments[d.Oid]),
                d.CreatedWhere?.Designation,
                FiscalMark.Parse(d.Notes)))
            .ToList();
    }

    public async Task<FiscalResult> SendAsync(Guid documentOid, CancellationToken ct)
    {
        FiscalResult result = await SendCoreAsync(documentOid, null, ct);
        Notify();
        return result;
    }

    public async Task<FiscalBatchResult> SendPendingAsync(Guid? tillOid, bool force, CancellationToken ct)
    {
        List<(Guid Oid, FiscalMark Mark, DateTime Date)> queue;
        using (UnitOfWork uow = new(_xpo.Session.DataLayer))
        {
            // Oldest first: a return needs its sale to be registered.
            queue = PendingQuery(uow, tillOid)
                .OrderBy(d => d.Date)
                .Take(200)
                .ToList()
                .Select(d => (d.Oid, FiscalMark.Parse(d.Notes), d.Date))
                .ToList();
        }

        DateTime now = _clock.Now;
        int sent = 0, failed = 0;
        string? error = null;
        HashSet<Guid> silent = new();
        Stopwatch elapsed = Stopwatch.StartNew();
        foreach ((Guid oid, FiscalMark mark, DateTime date) in queue)
        {
            ct.ThrowIfCancellationRequested();
            if (elapsed.Elapsed > MaxBatchTime)
            {
                break;
            }

            if (mark.State != FiscalState.Pending || (!force && !IsDue(mark, date, now)))
            {
                continue;
            }

            FiscalResult r = await SendCoreAsync(oid, silent, ct);
            if (r.Ok)
            {
                sent++;
            }
            else
            {
                failed++;
                error ??= r.Message;
            }
        }

        if (sent + failed > 0)
        {
            Notify();
        }

        return new FiscalBatchResult(sent, failed, error);
    }

    public ReceiptDocument? BuildReceipt(Guid documentOid, string company, bool copy)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        WebFinDocumentFinanceMaster? doc = uow.GetObjectByKey<WebFinDocumentFinanceMaster>(documentOid);
        if (doc == null)
        {
            return null;
        }

        bool isReturn = IsReturn(doc);
        (string paidBy, decimal? cardPart) = PaidBy(uow, doc);
        bool isCard = paidBy == "card";
        List<WebFinDocumentFinanceDetail> details = Details(uow, documentOid);
        WebFinWarehouse? warehouse = details
            .Select(d => Guid.TryParse(d.Warehouse, out Guid w) ? uow.GetObjectByKey<WebFinWarehouse>(w) : null)
            .FirstOrDefault(w => w != null);
        FiscalMark mark = FiscalMark.Parse(doc.Notes);
        Match rrn = RrnRegex().Match(doc.Notes ?? string.Empty);
        return new ReceiptDocument(
            company,
            warehouse?.Designation,
            doc.DocumentNumber,
            doc.Date,
            isReturn,
            isReturn ? doc.DocumentParent?.DocumentNumber : null,
            details.Select(d => new ReceiptLine(d.Designation, d.Quantity, d.Price, d.TotalFinal, UnitLabel(d), d.TotalDiscount)).ToList(),
            doc.TotalFinal,
            isReturn
                ? isCard ? "Возврат на карту" : "Возврат наличными"
                : isCard ? "Карта" : "Наличные",
            rrn.Success ? rrn.Groups[1].Value : null,
            mark.Number,
            mark.Number != null ? mark.QrUrl : null,
            mark.Number != null ? null : "Чек не фискализирован",
            doc.CreatedBy != null ? PosOperatorGate.DisplayName(doc.CreatedBy) : null,
            copy,
            Received(doc, cardPart),
            cardPart);
    }

    /// <summary>1, 2, 4 … 60 minutes after the previous attempt.</summary>
    internal static bool IsDue(FiscalMark mark, DateTime documentDate, DateTime now) =>
        mark.LastAttempt is DateTime last
            ? now >= last.AddMinutes(Math.Min(60, Math.Pow(2, Math.Clamp(mark.Attempts - 1, 0, 6))))
            : now >= documentDate + FirstAttemptGrace;

    /// <param name="silent">Tills that did not answer in this batch: each receipt would wait for the full timeout.</param>
    private async Task<FiscalResult> SendCoreAsync(Guid oid, HashSet<Guid>? silent, CancellationToken ct)
    {
        if (!InFlight.TryAdd(oid, 0))
        {
            return Fail("Чек уже отправляется.");
        }

        try
        {
            (FiscalRequest? request, bool isReturn, Guid device, FiscalResult? stop) = Prepare(oid);
            if (request == null)
            {
                return stop!;
            }

            if (silent?.Contains(device) == true)
            {
                return Fail(NoAnswer);
            }

            // Written before the call: if the server dies while waiting, the resend still goes to the same till.
            DateTime now = _clock.Now;
            UpdateMark(oid, m => m with
            {
                State = FiscalState.Pending,
                DeviceId = device,
                Attempts = m.Attempts + 1,
                LastAttempt = now
            });

            FiscalResult? answer = await _agent.SendFiscalAsync(device, request, isReturn, ct);
            if (answer == null)
            {
                silent?.Add(device);
            }

            FiscalResult result = answer ?? Fail(NoAnswer);
            if (result is { Ok: true, Skipped: false } && string.IsNullOrWhiteSpace(result.FiscalNumber))
            {
                result = Fail("ОФД не вернул номер чека.");
            }

            UpdateMark(oid, m => result switch
            {
                { Ok: true, Skipped: true } => new FiscalMark(FiscalState.Skipped) { DeviceId = device },
                { Ok: true } => new FiscalMark(FiscalState.Done)
                {
                    Number = result.FiscalNumber!.Trim(),
                    RegistrationNumber = result.RegistrationNumber,
                    CheckDate = result.CheckDate,
                    Offline = result.Offline,
                    QrUrl = result.QrUrl,
                    DeviceId = device
                },
                _ => m with { Error = result.Message }
            });
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The receipt stays in the queue; nothing here may break a sale that is already saved.
            _logger.LogError(ex, "Fiscalization of {Oid} failed", oid);
            return Fail(ex.Message);
        }
        finally
        {
            InFlight.TryRemove(oid, out _);
        }
    }

    private (FiscalRequest? Request, bool IsReturn, Guid Device, FiscalResult? Stop) Prepare(Guid oid)
    {
        using UnitOfWork uow = new(_xpo.Session.DataLayer);
        WebFinDocumentFinanceMaster? doc = uow.GetObjectByKey<WebFinDocumentFinanceMaster>(oid);
        if (doc == null || doc.Disabled || doc.DocumentStatusStatus == "A")
        {
            return Stop(Fail("Документ не найден или аннулирован."));
        }

        FiscalMark mark = FiscalMark.Parse(doc.Notes);
        if (mark.State == FiscalState.Done)
        {
            return Stop(new FiscalResult(true, false, "Чек уже в ОФД.", mark.Number, mark.QrUrl,
                mark.RegistrationNumber, mark.CheckDate, mark.Offline));
        }

        if (mark.State == FiscalState.Unknown)
        {
            return Stop(Fail("Документ создан не веб-кассой или до появления очереди ОФД."));
        }

        (Guid? device, string? offline) = ChooseDevice(mark, doc.CreatedWhere);
        if (device == null)
        {
            return Stop(Fail(offline!));
        }

        bool isReturn = IsReturn(doc);
        FiscalReturnBasis? basis = null;
        if (isReturn && doc.DocumentParent is WebFinDocumentFinanceMaster sale)
        {
            FiscalMark saleMark = FiscalMark.Parse(sale.Notes);
            if (saleMark.NeedsSending)
            {
                return Stop(Fail($"Сначала должен уйти в ОФД чек продажи {sale.DocumentNumber}."));
            }

            // Sales registered before the queue have only a number; older cash registers accept that.
            if (saleMark is { State: FiscalState.Done, RegistrationNumber: not null })
            {
                basis = new FiscalReturnBasis(saleMark.CheckDate ?? sale.Date, sale.TotalFinal, saleMark.Number!,
                    saleMark.RegistrationNumber, saleMark.Offline);
            }
        }

        (string paidBy, decimal? cardPart) = PaidBy(uow, doc);
        FiscalRequest request = new(
            doc.DocumentNumber,
            paidBy,
            doc.TotalFinal,
            Details(uow, oid).Select(d => new FiscalLine(d.Designation, d.Quantity, d.Price, d.TotalFinal, d.Vat, PosUnit.From(d.UnitMeasure).OkeiCode)).ToList(),
            basis,
            Received(doc, cardPart),
            cardPart);
        return (request, isReturn, device.Value, null);

        static (FiscalRequest?, bool, Guid, FiscalResult?) Stop(FiscalResult r) => (null, false, default, r);
    }

    /// <summary>
    /// The agent already used for this receipt, else the agent of the till that sold it. Only a sale of the shared
    /// browser till may go through any agent: the one selected in the POS, or the only one online.
    /// </summary>
    private (Guid? Device, string? Problem) ChooseDevice(FiscalMark mark, WebPosTerminal? till)
    {
        IReadOnlyList<AgentConnectionInfo> online = _agent.OnlineAgents;
        if (mark.DeviceId is Guid used)
        {
            return online.Any(a => a.DeviceId == used)
                ? (used, null)
                : (null, $"Агент кассы, через которую отправлялся чек, не подключён{(till != null ? $" ({till.Designation})" : string.Empty)}.");
        }

        if (till != null && till.HardwareId != ShiftAppService.BrowserHardwareId)
        {
            AgentConnectionInfo? own = online.FirstOrDefault(a => ShiftAppService.DeviceHardwareId(a.DeviceId) == till.HardwareId);
            return own != null ? (own.DeviceId, null) : (null, $"Агент кассы «{till.Designation}» не подключён.");
        }

        AgentConnectionInfo? any = _agent.Current ?? (online.Count == 1 ? online[0] : null);
        return any != null
            ? (any.DeviceId, null)
            : (null, online.Count == 0 ? "Агент не подключён." : "Подключено несколько касс — отправьте чек из нужной.");
    }

    private void UpdateMark(Guid oid, Func<FiscalMark, FiscalMark> change)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using UnitOfWork uow = new(_xpo.Session.DataLayer);
                WebFinDocumentFinanceMaster doc = uow.GetObjectByKey<WebFinDocumentFinanceMaster>(oid)
                                                  ?? throw new InvalidOperationException("Документ не найден.");
                doc.Notes = change(FiscalMark.Parse(doc.Notes)).WriteTo(doc.Notes);
                uow.CommitChanges();
                return;
            }
            catch (LockingException) when (attempt < MaxSaveAttempts)
            {
                // A return is touching the sale at the same moment.
            }
        }
    }

    private static IQueryable<WebFinDocumentFinanceMaster> PendingQuery(UnitOfWork uow, Guid? tillOid)
    {
        IQueryable<WebFinDocumentFinanceMaster> q = uow.Query<WebFinDocumentFinanceMaster>()
            .Where(d => !d.Disabled &&
                        d.DocumentStatusStatus != "A" &&
                        d.DocumentNumber.StartsWith(WebNumberPrefix) &&
                        (d.Notes!.Contains(FiscalMark.PendingText) || d.Notes!.Contains(FiscalMark.HeldText)));
        return tillOid is Guid till ? q.Where(d => d.CreatedWhere != null && d.CreatedWhere.Oid == till) : q;
    }

    private static List<WebFinDocumentFinanceDetail> Details(UnitOfWork uow, Guid oid) =>
        uow.Query<WebFinDocumentFinanceDetail>()
            .Where(d => d.DocumentMaster != null && d.DocumentMaster.Oid == oid && !d.Disabled)
            .OrderBy(d => d.Ord)
            .ToList();

    /// <summary>"card", "cash" or "mixed" with the sum by card.</summary>
    private static (string PaidBy, decimal? CardPart) PaidBy(UnitOfWork uow, WebFinDocumentFinanceMaster doc)
    {
        IReadOnlyList<PaymentPart> parts = DocumentPayments.Of(uow, doc);
        return parts.All(p => p.IsCard) ? ("card", null)
            : parts.Any(p => p.IsCard) ? ("mixed", DocumentPayments.CardAmount(parts))
            : ("cash", null);
    }

    /// <summary>Cash handed over, when there was change; null for exact payment, cards, returns and older documents.</summary>
    private static decimal? Received(WebFinDocumentFinanceMaster d, decimal? cardPart) =>
        !IsReturn(d) && d.TotalChange > 0 && d.TotalDelivery - d.TotalChange == d.TotalFinal ? d.TotalDelivery - (cardPart ?? 0m) : null;

    private static string? UnitLabel(WebFinDocumentFinanceDetail d) =>
        PosUnit.From(d.UnitMeasure) is { OkeiCode: not 796 } unit ? unit.Label : null;

    private static bool IsReturn(WebFinDocumentFinanceMaster d) => d.DocumentType?.Oid == ReturnAppService.CreditNoteTypeOid;

    private static FiscalResult Fail(string message) => new(false, false, message, null, null);

    private void Notify()
    {
        if (_tenant.LicenseId is Guid license)
        {
            _monitor.Notify(license);
        }
    }

    [GeneratedRegex(@"RRN\s+(\S+)")]
    private static partial Regex RrnRegex();
}
