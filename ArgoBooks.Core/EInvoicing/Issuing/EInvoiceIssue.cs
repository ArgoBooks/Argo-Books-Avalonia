using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Issuing;

/// <summary>An invoice or corrective document part way through being issued: checked, numbered and written, waiting to be completed once it has gone out, or abandoned.</summary>
public sealed class EInvoiceIssue
{
    private readonly string _numberBefore;
    private readonly SeriesNumber? _seriesBefore;
    private readonly EInvoiceRecord? _recordBefore;

    internal EInvoiceIssue(CompanyData data, EInvoiceCountry country, Invoice invoice, CorrectionNote? note, string numberBefore, SeriesNumber? seriesBefore)
    {
        Data = data;
        Country = country;
        Invoice = invoice;
        Note = note;
        _numberBefore = numberBefore;
        _seriesBefore = seriesBefore;
        _recordBefore = note != null ? note.EInvoice : invoice.EInvoice;
    }

    public CompanyData Data { get; }
    public EInvoiceCountry Country { get; }

    /// <summary>The invoice being issued, or the one a corrective document corrects.</summary>
    public Invoice Invoice { get; }

    /// <summary>The corrective document being issued, or null for an invoice.</summary>
    public CorrectionNote? Note { get; }

    public EInvoiceDocument? Document { get; internal set; }

    /// <summary>The record the document will carry; on a stopped issue it holds the problems.</summary>
    public EInvoiceRecord? Record { get; internal set; }

    public EInvoiceFile? File { get; internal set; }

    /// <summary>What stops the document going out. Empty when it can go.</summary>
    public IReadOnlyList<EInvoiceProblem> Problems { get; internal set; } = [];

    public bool Stopped => Problems.Count > 0;

    /// <summary>True when the tax system's answer has to be printed on the document, so <see cref="SendBeforePrintingAsync"/> runs before it is shown or sent.</summary>
    public bool NeedsAnswerBeforePrinting { get; internal set; }

    /// <summary>True once the tax system has recorded the document, such as a JIR from CIS, so its number can never be given back.</summary>
    public bool KeepsNumber { get; private set; }

    /// <summary>True when this issue took a new number from the series, such as a Chilean folio.</summary>
    public bool TookNumber => Claimed != null;

    internal SeriesNumber? Claimed { get; set; }
    internal string? DraftId { get; set; }
    internal DateTime IssuedOn => Note?.Date ?? Invoice.IssueDate;

    /// <summary>The day the limit to send counts from: the issue date, or for a UAE invoice its date of supply when it has one (Article 67).</summary>
    internal DateTime DeadlineFrom => Country == EInvoiceCountry.UnitedArabEmirates && Note == null && Invoice.SupplyDate is { } supplied ? supplied : IssuedOn;

    private EInvoiceDocumentKind Kind => Note != null ? EInvoiceDocumentKind.CorrectionNote : EInvoiceDocumentKind.Invoice;
    private string DocumentId => Note?.Id ?? Invoice.Id;

    /// <summary>Puts the record on the document so it prints with the tax system's details, before it is shown or sent.</summary>
    public void Attach()
    {
        if (Stopped || Record == null)
            throw new InvalidOperationException("A stopped issue can't be attached.");
        if (Note != null)
            Note.EInvoice = Record;
        else
            Invoice.EInvoice = Record;
    }

    /// <summary>Puts the record on the document and queues it to send. Call once the document has gone out in Argo.</summary>
    public void Complete()
    {
        Attach();
        var record = Record!;
        var now = EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime;

        if (record.Status is EInvoiceStatus.WaitingToSend or EInvoiceStatus.Sending && !record.AwaitsOwner)
        {
            EInvoiceIssuer.Queue(Data, Kind, DocumentId, record, now);
            if (record.Status == EInvoiceStatus.Sending)
                Data.EInvoiceOutbox!.Last().Action = EInvoiceOutboxAction.Poll;
        }
        if (EInvoiceModules.For(Country) is IEInvoiceAfterIssue after)
            after.Issued(Data, Invoice, Note, record);
        if (Country == EInvoiceCountry.Peru && _recordBefore != null && Claimed != null)
            PeruChileNumbers.Renumbered(Data, Invoice, Note, _numberBefore);
        Data.MarkAsModified();
    }

    /// <summary>Gives back the number this issue claimed and the record the document had, for a document that didn't go out after all.</summary>
    public void Abandon()
    {
        if (KeepsNumber)
            return;
        if (Note != null)
            Note.EInvoice = _recordBefore;
        else
            Invoice.EInvoice = _recordBefore;
        if (Claimed == null)
            return;
        new DocumentNumbering(Data, Country).Release(Claimed);
        Claimed = null;
        if (Note != null)
        {
            Note.Id = DraftId ?? Note.Id;
            Note.Number = _numberBefore;
            Note.Series = _seriesBefore;
        }
        else
        {
            Invoice.InvoiceNumber = _numberBefore;
            Invoice.Series = _seriesBefore;
        }
    }

    /// <summary>Keeps a stopped issue's problems on the document, so the windows can show what to fix.</summary>
    public void KeepProblems()
    {
        if (!Stopped || Record == null)
            return;
        if (Note != null)
            Note.EInvoice = Record;
        else
            Invoice.EInvoice = Record;
    }

    /// <summary>
    /// Sends the document straight away and waits up to <paramref name="wait"/> for the answer it has to
    /// print. Without an answer in time it is issued offline and the outbox sends it within the country's catch-up window.
    /// </summary>
    public async Task SendBeforePrintingAsync(TimeSpan wait, HttpClient? http = null, CancellationToken cancellationToken = default)
    {
        if (!await TryAnswerBeforePrintingAsync(wait, http, cancellationToken))
            IssueOffline();
    }

    /// <summary>Sends the document once and waits up to <paramref name="wait"/> for the answer it has to print. False when none came in time, leaving the record waiting.</summary>
    public async Task<bool> TryAnswerBeforePrintingAsync(TimeSpan wait, HttpClient? http = null, CancellationToken cancellationToken = default)
    {
        if (!NeedsAnswerBeforePrinting || Record == null || Document == null || File == null
            || EInvoiceModules.For(Country)?.CreateRoute(EInvoiceRouteContext.For(Data, Country, http)) is not { } route)
            return true;

        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timer.CancelAfter(wait);
        EInvoiceRouteResult result;
        try
        {
            result = await route.SendAsync(new EInvoiceSubmission { Kind = Kind, DocumentId = DocumentId, Record = Record, Document = Document, File = File },
                timer.Token);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            result = EInvoiceRouteResult.Retry(ex.Message);
        }
        finally
        {
            // ZATCA may hold a Saudi document from the moment it is sent, so its number and its place in the chain are never given back.
            KeepsNumber |= Country == EInvoiceCountry.SaudiArabia;
        }

        if (result.TryAgain && !Record.AwaitsOwner)
            return false;
        EInvoiceResults.Apply(Record, result, EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime, IssuedOn);
        KeepsNumber |= Record.Status is EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered || EInvoiceIssuer.HoldsNumber(Record) || Record.AwaitsOwner;
        return true;
    }

    /// <summary>Issues the document without the answer it would print; the outbox sends it within the country's catch-up window.</summary>
    public void IssueOffline()
    {
        if (Record == null)
            return;
        Record.Offline = true;
        Record.Deadline = EInvoiceDeadlines.ToSend(Country, DeadlineFrom, offline: true) ?? EInvoiceIssuer.OwnDeadline(Record, IssuedOn);
        Record.Log(EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime, EInvoiceResults.IssuedOffline, EInvoiceHistoryState.Waiting);
    }

    internal EInvoiceIssue Stop(EInvoiceRecord? rejected, EInvoiceProblem[]? problems = null)
    {
        if (problems != null)
            Problems = problems;
        Abandon();
        var record = rejected ?? new EInvoiceRecord { Country = Country };
        record.Status = EInvoiceStatus.Rejected;
        record.Problems = [.. Problems];
        record.Log(EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime, EInvoiceResults.StoppedByChecks, EInvoiceHistoryState.Failed);
        Record = record;
        return this;
    }
}
