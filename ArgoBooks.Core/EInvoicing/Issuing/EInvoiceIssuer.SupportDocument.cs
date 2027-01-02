using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Issuing;

public static partial class EInvoiceIssuer
{
    /// <summary>Whether a documento soporte can be issued for the expense now: Colombian e-invoicing covers its date, and none has gone, or the one that did was rejected.</summary>
    public static bool SupportDocumentApplies(CompanyData data, Expense expense) =>
        CountryFor(data, expense.Date) == EInvoiceCountry.Colombia
        && (expense.SelfInvoice is null
            || expense.SelfInvoice is { DocumentType: ColombiaDocuments.SupportDocumentType, Record: null or { Status: EInvoiceStatus.Rejected } });

    /// <summary>The support-document resolution the next documento soporte takes its number from on the day: valid then, with numbers left.</summary>
    public static DianResolution? SupportResolution(CompanyData data, DateTime on) =>
        ColombiaDocuments.Settings(data)?.Resolutions
            .Where(r => r.Document == DianResolutionKind.SupportDocument && r.Left > 0 && r.ValidFrom.Date <= on.Date && on.Date <= r.ValidTo.Date)
            .MaxBy(r => r.ValidTo);

    /// <summary>
    /// Issues the documento soporte for a purchase from someone not required to invoice: numbers it from the support-document resolution,
    /// builds, checks and writes it, keeps its record on the expense and queues it for DIAN. A rejected one goes again under its number and date.
    /// </summary>
    public static EInvoiceSelfInvoiceIssue? IssueSupportDocument(CompanyData data, Expense expense, DateTime issueDate)
    {
        if (!SupportDocumentApplies(data, expense))
            return null;

        const EInvoiceCountry country = EInvoiceCountry.Colombia;
        var settings = data.Settings.EInvoicing!.Ensure(country);
        var now = Clock.GetUtcNow().UtcDateTime;
        var previous = expense.SelfInvoice;
        var rejected = previous?.Record;
        var self = new EInvoiceSelfInvoice
        {
            DocumentType = ColombiaDocuments.SupportDocumentType,
            Number = previous?.Number ?? string.Empty,
            IssueDate = previous is { Number.Length: > 0 } ? previous.IssueDate : issueDate.Date
        };

        if (EInvoiceModules.For(country) is not { } module)
            return StopSupportDocument(data, expense, self, rejected, NotReady(country), now);
        DianResolution? resolution = null;
        if (self.Number.Length == 0)
        {
            if ((resolution = SupportResolution(data, self.IssueDate)) == null)
                return StopSupportDocument(data, expense, self, rejected, [NoSupportResolution()], now);
            if (!resolution.Confirmed || resolution.Next is not { } next)
                return StopSupportDocument(data, expense, self, rejected, [ColombiaChecks.UnconfirmedProblem()], now);
            self.Number = resolution.Prefix + next.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        // The payload finds the purchase by the document's number, so the expense carries it while it is written.
        expense.SelfInvoice = self;
        var document = ColombiaSupportDocuments.FromPurchase(data, expense, self.Number, self.IssueDate);
        module.Prepare(data, document);
        var problems = new List<EInvoiceProblem>();
        RunCoreChecks(data, document, country, problems);
        problems.AddRange(module.Check(data, document));
        if (problems.Count > 0)
        {
            if (resolution != null)
                self.Number = string.Empty;
            return StopSupportDocument(data, expense, self, rejected, [.. problems], now);
        }

        var record = new EInvoiceRecord
        {
            Country = country,
            Format = module.FormatFor(data, document),
            Route = RouteKindFor(country, settings),
            Environment = settings.Environment,
            IssuedAt = now,
            FileCount = (rejected?.FileCount ?? 0) + 1,
            Receipts = rejected?.Receipts ?? [],
            History = rejected?.History ?? [],
            Ids = rejected?.Ids ?? new EInvoiceIdentifiers()
        };
        var file = module.Write(data, document, record);
        record.File = file.Content;
        record.FileName = file.FileName;
        record.Status = EInvoiceStatus.WaitingToSend;
        record.Log(now, rejected?.Status == EInvoiceStatus.Rejected && rejected.SentAt != null ? EInvoiceResults.SentAgain : EInvoiceResults.Issued,
            EInvoiceHistoryState.Waiting);

        self.Record = record;
        if (resolution != null)
            resolution.Next = resolution.Next + 1;
        Queue(data, EInvoiceDocumentKind.SelfInvoice, expense.Id, record, now);
        data.MarkAsModified();
        return new EInvoiceSelfInvoiceIssue(self, file, []);
    }

    private static EInvoiceSelfInvoiceIssue StopSupportDocument(CompanyData data, Expense expense, EInvoiceSelfInvoice self, EInvoiceRecord? rejected,
        EInvoiceProblem[] problems, DateTime now)
    {
        // A document that never had a number stays unissued, so the card offers it again once the problem is fixed.
        if (self.Number.Length == 0)
        {
            expense.SelfInvoice = rejected == null ? null : self;
            if (rejected == null)
                return new EInvoiceSelfInvoiceIssue(self, null, problems);
        }
        var record = rejected ?? new EInvoiceRecord { Country = EInvoiceCountry.Colombia };
        record.Status = EInvoiceStatus.Rejected;
        record.Problems = [.. problems];
        record.Log(now, EInvoiceResults.StoppedByChecks, EInvoiceHistoryState.Failed);
        self.Record = record;
        expense.SelfInvoice = self;
        data.MarkAsModified();
        return new EInvoiceSelfInvoiceIssue(self, null, problems);
    }

    private static EInvoiceProblem NoSupportResolution() => new()
    {
        Source = EInvoiceProblemSource.Check, Code = "ARGO-CO-RESOLUTION", Meaning = ColombiaChecks.NoResolution, WhatToDo = [ColombiaChecks.NoResolutionStep],
        Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Settings, Name = "ColombiaResolutions" }
    };
}
