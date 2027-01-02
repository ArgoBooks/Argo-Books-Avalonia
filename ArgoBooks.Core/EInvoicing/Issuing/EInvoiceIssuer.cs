using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Issuing;

/// <summary>A country module that must hear back from the tax system before the document prints, as Croatia's consumer invoices must carry CIS's JIR.</summary>
public interface IEInvoiceAnswersBeforePrinting
{
    bool NeedsAnswerBeforePrinting(CompanyData data, EInvoiceDocument document);
}

/// <summary>A country module that acts once a document has gone out, as Germany saves its file to the company's e-invoice folder.</summary>
public interface IEInvoiceAfterIssue
{
    void Issued(CompanyData data, Invoice invoice, CorrectionNote? note, EInvoiceRecord record);
}

/// <summary>A country module whose saved files go through the tax system's validator before the owner uploads them, as Romania's go through ANAF's.</summary>
public interface IEInvoiceValidatesFiles
{
    bool ValidatesFiles(CompanyData data);
}

/// <summary>A country module that checks and writes from the invoice or note itself, as Pakistan's posts carry fields EN 16931 has no place for.</summary>
public interface IEInvoiceReadsSource
{
    /// <summary>Told before the checks which invoice, and which note if any, the document was built from; the invoice may not be saved yet.</summary>
    void BuiltFrom(EInvoiceDocument document, Invoice invoice, CorrectionNote? note);
}

/// <summary>
/// Issues invoices and corrective documents in an e-invoicing country: at the moment a document stops
/// being a draft it is built, checked, numbered, written to its country's file and queued to send.
/// </summary>
public static partial class EInvoiceIssuer
{
    /// <summary>The clock issuing reads, which tests replace.</summary>
    internal static TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>The e-invoicing country a document issued on <paramref name="issueDate"/> goes through, or null when it keeps today's behaviour.</summary>
    public static EInvoiceCountry? CountryFor(CompanyData data, DateTime issueDate) =>
        EInvoiceCountries.For(data) is { } country && data.Settings.EInvoicing?.For(country) is { } settings && settings.Covers(issueDate)
            ? country
            : null;

    /// <summary>Whether issuing the invoice now goes through e-invoicing: its country is on, its date is covered, and it hasn't already gone (or went and was rejected).</summary>
    public static bool Applies(CompanyData data, Invoice invoice) =>
        CountryFor(data, invoice.IssueDate) != null
        && invoice.EInvoice is null or { Status: EInvoiceStatus.Rejected };

    /// <summary>How the country's documents reach its tax system with the company's settings.</summary>
    public static EInvoiceRouteKind RouteKindFor(EInvoiceCountry country, EInvoiceCountrySettings settings)
    {
        if (country == EInvoiceCountry.Germany || settings.Route == EInvoiceRouteChoice.FileExport)
            return EInvoiceRouteKind.FileExport;
        return country switch
        {
            EInvoiceCountry.Italy => EInvoicingRelease.ItalyPec ? EInvoiceRouteKind.Mailbox : EInvoiceRouteKind.FileExport,
            EInvoiceCountry.Romania => EInvoicingRelease.RomaniaCertificate ? EInvoiceRouteKind.Direct : EInvoiceRouteKind.FileExport,
            EInvoiceCountry.Greece or EInvoiceCountry.Croatia or EInvoiceCountry.Slovakia or EInvoiceCountry.Mexico or EInvoiceCountry.Colombia or EInvoiceCountry.France or EInvoiceCountry.Singapore
                or EInvoiceCountry.Peru or EInvoiceCountry.Chile or EInvoiceCountry.UnitedArabEmirates => EInvoiceRouteKind.Provider,
            _ => EInvoiceRouteKind.Direct
        };
    }

    /// <summary>
    /// Starts issuing an invoice that is leaving Draft: claims its number (a rejected invoice keeps its
    /// own), builds and checks it, and writes its file. Returns null when e-invoicing doesn't apply. The
    /// caller finishes with <see cref="EInvoiceIssue.Complete"/> once the invoice has gone out, or
    /// <see cref="EInvoiceIssue.Abandon"/> when it didn't; a stopped issue has claimed nothing.
    /// </summary>
    public static EInvoiceIssue? Begin(CompanyData data, Invoice invoice)
    {
        if (!Applies(data, invoice) || CountryFor(data, invoice.IssueDate) is not { } country)
            return null;

        var settings = data.Settings.EInvoicing!.Ensure(country);
        var issue = new EInvoiceIssue(data, country, invoice, null, invoice.InvoiceNumber, invoice.Series);
        var rejected = invoice.EInvoice;

        if (country == EInvoiceCountry.Croatia && !FillCroatianPlace(data, invoice, issue))
            return issue.Stop(rejected);

        // A rejected invoice never existed for the tax system, so it goes again under the same number and date.
        if (invoice.Series == null || PeruChileNumbers.TakesNewNumber(rejected))
        {
            if (ClaimNumber(data, country, invoice, null) is not { } claimed)
                return issue.Stop(rejected, NoNumber(country));
            invoice.InvoiceNumber = claimed.Number;
            invoice.Series = claimed.Series;
            issue.Claimed = claimed.Series;
        }

        return Finish(issue, settings, rejected, () => EInvoiceBuilder.FromInvoice(data, invoice),
            invoice.EInvoiceDetails?.ItalyHealthToPatient == true && country == EInvoiceCountry.Italy);
    }

    /// <summary>
    /// Starts issuing a corrective document against an invoice that went through e-invoicing: numbers
    /// it from the invoice's series and builds, checks and writes it the way the invoice was.
    /// </summary>
    public static EInvoiceIssue? BeginCorrection(CompanyData data, Invoice invoice, CorrectionNote note)
    {
        if (invoice.EInvoice is not { } original)
            return null;

        var country = original.Country;
        var settings = (data.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(country);
        var issue = new EInvoiceIssue(data, country, invoice, note, note.Number, note.Series);
        var rejected = note.EInvoice;
        note.OriginalSystemId ??= CorrectionNotes.SystemIdOf(invoice);

        if (note.Series == null || PeruChileNumbers.TakesNewNumber(rejected))
        {
            if (ClaimNumber(data, country, invoice, note) is not { } claimed)
                return issue.Stop(rejected, NoNumber(country));
            issue.DraftId = note.Id;
            note.Id = country == EInvoiceCountry.Peru ? PeruChileNumbers.NoteId(data, note, claimed.Number) : claimed.Number;
            note.Number = claimed.Number;
            note.Series = claimed.Series;
            issue.Claimed = claimed.Series;
        }

        return Finish(issue, settings, rejected, () => BuildCorrection(data, invoice, note, country), notNeeded: false);
    }

    /// <summary>Sends a rejected invoice again after it was fixed, keeping its number and date.</summary>
    public static EInvoiceIssue? Resubmit(CompanyData data, Invoice invoice)
    {
        if (invoice.EInvoice is not { Status: EInvoiceStatus.Rejected })
            return null;
        var issue = Begin(data, invoice);
        if (issue is { Stopped: false })
            issue.Complete();
        return issue;
    }

    private static EInvoiceIssue Finish(EInvoiceIssue issue, EInvoiceCountrySettings settings, EInvoiceRecord? rejected,
        Func<EInvoiceDocument> build, bool notNeeded)
    {
        var data = issue.Data;
        var country = issue.Country;
        var now = Clock.GetUtcNow().UtcDateTime;
        var module = EInvoiceModules.For(country);
        if (module == null)
            return issue.Stop(rejected, NotReady(country));

        var document = build();
        if (module is IEInvoiceReadsSource reads)
            reads.BuiltFrom(document, issue.Invoice, issue.Note);
        module.Prepare(data, document);
        var format = module.FormatFor(data, document);
        // A plain PDF, as a German consumer gets, is not an e-invoice, so nothing is checked, written or locked.
        notNeeded |= format == EInvoiceFormat.PdfOnly;
        var problems = new List<EInvoiceProblem>();
        if (format != EInvoiceFormat.PdfOnly)
        {
            RunCoreChecks(data, document, country, problems);
            problems.AddRange(module.Check(data, document));
        }
        if (problems.Count > 0)
            return issue.Stop(rejected, [.. problems]);

        var route = RouteKindFor(country, settings);
        var record = new EInvoiceRecord
        {
            Country = country,
            Format = format,
            Route = route,
            Environment = settings.Environment,
            IssuedAt = now,
            FileCount = rejected?.FileCount ?? 0,
            Receipts = rejected?.Receipts ?? [],
            History = rejected?.History ?? [],
            Ids = rejected?.Ids ?? new EInvoiceIdentifiers()
        };
        TrackOwnNumber(issue, record, rejected, now);

        if (notNeeded)
        {
            record.Status = EInvoiceStatus.NotNeeded;
            record.Log(now, EInvoiceResults.NotNeededText);
        }
        else
        {
            record.FileCount++;
            var file = module.Write(data, document, record);
            record.File = file.Content;
            record.FileName = file.FileName;
            issue.File = file;
            var validates = route == EInvoiceRouteKind.FileExport && module is IEInvoiceValidatesFiles validator && validator.ValidatesFiles(data);
            if (route == EInvoiceRouteKind.FileExport && !validates)
            {
                record.Status = country == EInvoiceCountry.Germany ? EInvoiceStatus.Accepted : EInvoiceStatus.Exported;
                record.DecidedAt = record.Status == EInvoiceStatus.Accepted ? now : null;
                record.Log(now, record.Status == EInvoiceStatus.Accepted ? EInvoiceResults.FileMade : EInvoiceResults.SavedForUpload);
            }
            else
            {
                record.Status = EInvoiceStatus.WaitingToSend;
                record.Log(now, validates ? EInvoiceResults.WaitingForCheck : rejected == null ? EInvoiceResults.Issued : EInvoiceResults.SentAgain,
                    EInvoiceHistoryState.Waiting);
            }
            record.Deadline = EInvoiceDeadlines.ToSend(country, issue.DeadlineFrom, offline: false) ?? OwnDeadline(record, issue.IssuedOn);
        }

        issue.Document = document;
        issue.Record = record;
        issue.NeedsAnswerBeforePrinting = route != EInvoiceRouteKind.FileExport && !notNeeded
                                          && module is IEInvoiceAnswersBeforePrinting answers && answers.NeedsAnswerBeforePrinting(data, document);
        return issue;
    }

    /// <summary>EN 16931's own rules, which the shared core adds; with none added nothing is stopped here.</summary>
    static partial void RunCoreChecks(CompanyData data, EInvoiceDocument document, EInvoiceCountry country, List<EInvoiceProblem> problems);

    /// <summary>The shared core's model of a corrective document, when it builds one; the fallback below is used otherwise.</summary>
    static partial void BuildCorrectionDocument(CompanyData data, Invoice invoice, CorrectionNote note, EInvoiceCountry country, ref EInvoiceDocument? document);

    /// <summary>The prepared model of a document already issued, which the outbox hands its route with the stored file.</summary>
    internal static EInvoiceDocument DocumentFor(CompanyData data, EInvoiceCountry country, Invoice invoice, CorrectionNote? note)
    {
        var document = note == null ? EInvoiceBuilder.FromInvoice(data, invoice) : BuildCorrection(data, invoice, note, country);
        EInvoiceModules.For(country)?.Prepare(data, document);
        return document;
    }

    private static EInvoiceDocument BuildCorrection(CompanyData data, Invoice invoice, CorrectionNote note, EInvoiceCountry country)
    {
        EInvoiceDocument? built = null;
        BuildCorrectionDocument(data, invoice, note, country, ref built);
        return built ?? CorrectionFallback(data, invoice, note, country);
    }

    // Built from a copy of the invoice carrying the note's lines, so whatever the shared builder fills for an invoice it fills here too.
    private static EInvoiceDocument CorrectionFallback(CompanyData data, Invoice invoice, CorrectionNote note, EInvoiceCountry country)
    {
        var kind = note.Correction ?? (note.Kind == DocumentKind.CreditNote ? CorrectionKind.CreditPart : CorrectionKind.ChargeMore);
        var target = CorrectionDocuments.For(country, kind);
        var copy = new Invoice
        {
            Id = note.Id,
            InvoiceNumber = note.Number,
            CustomerId = invoice.CustomerId,
            IssueDate = note.Date,
            DueDate = note.Date,
            OriginalCurrency = invoice.OriginalCurrency,
            PricesIncludeTax = invoice.PricesIncludeTax,
            LineItems = note.After?.Select(l => l.Clone()).ToList() ?? [],
            Subtotal = note.Taxable,
            TaxAmount = note.Tax,
            Total = note.Total,
            EInvoiceDetails = invoice.EInvoiceDetails
        };
        var document = EInvoiceBuilder.FromInvoice(data, copy);
        document.TypeCode = target.TypeCode;
        if (target.CitesOriginal)
        {
            document.PrecedingInvoices.Add(new EInvoicePrecedingInvoice
            {
                Number = invoice.InvoiceNumber,
                IssueDate = DateOnly.FromDateTime(invoice.IssueDate),
                SystemId = note.OriginalSystemId
            });
        }
        if (!string.IsNullOrWhiteSpace(note.ReasonText))
            document.Notes.Add(new EInvoiceNote { Text = note.ReasonText.Trim() });

        switch (country)
        {
            case EInvoiceCountry.Poland:
                document.Country.Poland ??= new EInvoicePolandData();
                document.Country.Poland.Kind = "KOR";
                document.Country.Poland.CorrectionReason = note.ReasonText;
                break;
            case EInvoiceCountry.Hungary:
                document.Country.Hungary ??= new EInvoiceHungaryData();
                document.Country.Hungary.Operation = target.CountryType;
                document.Country.Hungary.ModificationIndex = CorrectionNotes.For(data, invoice.Id)
                    .Count(n => n.EInvoice != null && n.Id != note.Id) + 1;
                break;
            case EInvoiceCountry.Italy:
                document.Country.Italy ??= new EInvoiceItalyData();
                document.Country.Italy.DocumentType = target.CountryType;
                break;
            case EInvoiceCountry.Greece:
                document.Country.Greece ??= new EInvoiceGreeceData();
                document.Country.Greece.InvoiceType = target.CountryType;
                document.Country.Greece.CorrelatedMark = invoice.EInvoice?.Ids.Mark;
                break;
        }
        return document;
    }

    /// <summary>The number an invoice issued on <paramref name="issueDate"/> would take, for previews, or null when e-invoicing doesn't number it.</summary>
    public static string? PeekNumber(CompanyData data, Invoice? invoice, DateTime issueDate)
    {
        if (invoice?.EInvoice != null && invoice.Series != null)
            return invoice.InvoiceNumber;
        if (CountryFor(data, issueDate) is not { } country)
            return null;
        if (country is EInvoiceCountry.Peru or EInvoiceCountry.Chile)
            return PeruChileNumbers.ForInvoice(data, invoice, issueDate);
        var place = invoice != null ? PlaceOf(invoice) : null;
        if (place == null && country == EInvoiceCountry.Croatia
            && data.Settings.EInvoicing!.Ensure(country) is CroatiaEInvoiceSettings { CurrentPremises: { Length: > 0 } premises, CurrentDevice: { Length: > 0 } device })
            place = new SeriesPlace(premises, device);
        return new DocumentNumbering(data, country).Peek(DocumentKind.Invoice, issueDate, place);
    }

    /// <summary>Where a Croatian invoice is numbered, from the marks saved on it.</summary>
    private static SeriesPlace? PlaceOf(Invoice invoice) =>
        invoice.EInvoiceDetails is { CroatiaPremises: { Length: > 0 } premises, CroatiaDevice: { Length: > 0 } device }
            ? new SeriesPlace(premises, device)
            : null;

    // A Croatian invoice carries the premises, device and operator it was issued from and the time of issue (Fiscalisation Act article 9).
    private static bool FillCroatianPlace(CompanyData data, Invoice invoice, EInvoiceIssue issue)
    {
        var settings = (CroatiaEInvoiceSettings)data.Settings.EInvoicing!.Ensure(EInvoiceCountry.Croatia);
        var details = invoice.EInvoiceDetails ??= new InvoiceEInvoiceDetails();
        details.CroatiaPremises ??= settings.CurrentPremises;
        details.CroatiaDevice ??= settings.CurrentDevice;
        details.CroatiaOperatorOib ??= settings.CurrentOperatorOib;
        if (string.IsNullOrWhiteSpace(details.CroatiaPremises) || string.IsNullOrWhiteSpace(details.CroatiaDevice))
        {
            issue.Problems = [NoPremises()];
            return false;
        }
        details.IssueTime ??= TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(Clock.GetUtcNow(), TimeZoneInfo.Local).DateTime);
        return true;
    }

    // The problem texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string NotReadyMeaning = "E-invoicing for this country isn't ready in this version of Argo Books.";
    public const string NotReadyStep = "Turn e-invoicing off in Settings to send this invoice as before.";
    public const string NoPremisesMeaning = "A Croatian invoice needs the business premises and device it is issued from.";
    public const string NoPremisesStep = "In Settings, E-invoicing, choose the premises and device this computer issues invoices from.";

    private static EInvoiceProblem[] NotReady(EInvoiceCountry country) =>
    [
        new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.Check, Code = "ARGO-" + EInvoiceCountries.IsoCode(country) + "-MODULE", Meaning = NotReadyMeaning,
            WhatToDo = [NotReadyStep], Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Settings }
        }
    ];

    private static EInvoiceProblem NoPremises() => new()
    {
        Source = EInvoiceProblemSource.Check, Code = "ARGO-HR-PREMISES", Meaning = NoPremisesMeaning, WhatToDo = [NoPremisesStep],
        Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Settings, Name = nameof(CroatiaEInvoiceSettings.CurrentPremises) }
    };

    /// <summary>Puts an outbox item for the document in place of any it had.</summary>
    internal static void Queue(CompanyData data, EInvoiceDocumentKind kind, string id, EInvoiceRecord record, DateTime now)
    {
        var outbox = data.EInvoiceOutbox ??= [];
        outbox.RemoveAll(i => i.DocumentKind == kind && i.DocumentId == id);
        outbox.Add(new EInvoiceOutboxItem
        {
            DocumentKind = kind,
            DocumentId = id,
            Country = record.Country,
            Action = EInvoiceOutboxAction.Send,
            CreatedAt = now,
            NextAttemptAt = now,
            Deadline = record.Deadline
        });
    }
}
