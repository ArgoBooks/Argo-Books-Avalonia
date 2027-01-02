using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Issuing;

/// <summary>What issuing a self-invoice did: the file it wrote, or the problems that stopped it.</summary>
public sealed record EInvoiceSelfInvoiceIssue(EInvoiceSelfInvoice SelfInvoice, EInvoiceFile? File, IReadOnlyList<EInvoiceProblem> Problems)
{
    public bool Stopped => Problems.Count > 0;
}

public static partial class EInvoiceIssuer
{
    public const string SelfInvoiceCurrencyMeaning = "A self-invoice is in euros, and this expense is in another currency.";
    public const string SelfInvoiceCurrencyStep = "Record the expense in euros, at the rate on the supplier's invoice, then issue the self-invoice.";

    private static readonly HashSet<string> EuCodes =
        ["AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "EL", "GR", "ES", "FI", "FR", "HR", "HU", "IE", "IT", "LT", "LU", "LV", "MT", "NL", "PL", "PT", "RO", "SE", "SI", "SK"];

    /// <summary>Whether the expense is from a supplier abroad and dated when the company's Italian e-invoicing is on, so a self-invoice belongs to it.</summary>
    public static bool SelfInvoiceShows(CompanyData data, Expense expense) =>
        expense.SelfInvoice is { Record.Country: not EInvoiceCountry.Colombia } || (CountryFor(data, expense.Date) == EInvoiceCountry.Italy && SupplierCountry(data, expense) is { } code && code != "IT");

    /// <summary>Whether a self-invoice can be issued for the expense now: none has gone yet, or the one that did was rejected.</summary>
    public static bool SelfInvoiceApplies(CompanyData data, Expense expense) =>
        CountryFor(data, expense.Date) == EInvoiceCountry.Italy && SelfInvoiceShows(data, expense)
        && expense.SelfInvoice?.Record is null or { Status: EInvoiceStatus.Rejected };

    /// <summary>TD18 for goods from another EU country, TD17 for everything else, which the owner can change to TD19 for goods already in Italy.</summary>
    public static string SuggestedSelfInvoiceType(CompanyData data, Expense expense)
    {
        if (expense.SelfInvoice is { DocumentType.Length: > 0 } issued)
            return issued.DocumentType;
        var goods = expense.LineItems.Count > 0 && expense.LineItems.All(l => l.ProductId != null && data.GetProduct(l.ProductId)?.ItemType == "Product");
        return goods && SupplierCountry(data, expense) is { } code && EuCodes.Contains(code) ? "TD18" : "TD17";
    }

    /// <summary>
    /// Issues the self-invoice for a purchase from abroad: numbers it from the company's own self-invoice series, builds, checks and
    /// writes it, keeps its record on the expense and queues it for SdI. A rejected one goes again under the same number and date.
    /// </summary>
    public static EInvoiceSelfInvoiceIssue? IssueSelfInvoice(CompanyData data, Expense expense, string documentType, SalesTaxRulesService? rules = null)
    {
        if (!SelfInvoiceApplies(data, expense))
            return null;

        const EInvoiceCountry country = EInvoiceCountry.Italy;
        var settings = data.Settings.EInvoicing!.Ensure(country);
        var now = Clock.GetUtcNow().UtcDateTime;
        var previous = expense.SelfInvoice;
        var rejected = previous?.Record;
        var self = new EInvoiceSelfInvoice
        {
            DocumentType = documentType,
            Number = previous?.Series != null ? previous.Number : string.Empty,
            IssueDate = previous?.Series != null ? previous.IssueDate : expense.Date.Date,
            Series = previous?.Series
        };

        if (EInvoiceModules.For(country) is not { } module)
            return StopSelfInvoice(data, expense, self, rejected, NotReady(country), now);
        if (!string.IsNullOrWhiteSpace(expense.OriginalCurrency) && !string.Equals(expense.OriginalCurrency, "EUR", StringComparison.OrdinalIgnoreCase))
            return StopSelfInvoice(data, expense, self, rejected, [CurrencyProblem()], now);

        var numbering = new DocumentNumbering(data, country);
        SeriesNumber? claimed = null;
        if (self.Series == null)
        {
            var number = numbering.Claim(DocumentKind.SelfInvoice, self.IssueDate);
            self.Number = number.Number;
            self.Series = claimed = number.Series;
        }

        var document = SelfInvoiceDocument(data, expense, self, rules);
        module.Prepare(data, document);
        var problems = new List<EInvoiceProblem>();
        RunCoreChecks(data, document, country, problems);
        problems.AddRange(module.Check(data, document));
        if (problems.Count > 0)
        {
            if (claimed != null)
            {
                numbering.Release(claimed);
                self.Series = null;
                self.Number = string.Empty;
            }
            return StopSelfInvoice(data, expense, self, rejected, [.. problems], now);
        }

        var route = RouteKindFor(country, settings);
        var record = new EInvoiceRecord
        {
            Country = country,
            Format = module.FormatFor(data, document),
            Route = route,
            Environment = settings.Environment,
            IssuedAt = now,
            FileCount = rejected?.FileCount ?? 0,
            Receipts = rejected?.Receipts ?? [],
            History = rejected?.History ?? [],
            Ids = rejected?.Ids ?? new EInvoiceIdentifiers()
        };
        record.FileCount++;
        var file = module.Write(data, document, record);
        record.File = file.Content;
        record.FileName = file.FileName;
        if (route == EInvoiceRouteKind.FileExport)
        {
            record.Status = EInvoiceStatus.Exported;
            record.Log(now, EInvoiceResults.SavedForUpload);
        }
        else
        {
            record.Status = EInvoiceStatus.WaitingToSend;
            record.Log(now, rejected?.Status == EInvoiceStatus.Rejected && rejected.SentAt != null ? EInvoiceResults.SentAgain : EInvoiceResults.Issued,
                EInvoiceHistoryState.Waiting);
        }
        record.Deadline = EInvoiceDeadlines.SelfInvoice(expense.Date);

        self.Record = record;
        expense.SelfInvoice = self;
        if (record.Status == EInvoiceStatus.WaitingToSend)
            Queue(data, EInvoiceDocumentKind.SelfInvoice, expense.Id, record, now);
        data.MarkAsModified();
        return new EInvoiceSelfInvoiceIssue(self, file, []);
    }

    /// <summary>The prepared model of a self-invoice already issued, which the outbox hands its route with the stored file.</summary>
    internal static EInvoiceDocument SelfInvoiceDocumentFor(CompanyData data, Expense expense)
    {
        var self = expense.SelfInvoice!;
        if (self.DocumentType == Colombian.ColombiaDocuments.SupportDocumentType)
            return Colombian.ColombiaSupportDocuments.FromPurchase(data, expense, self.Number, self.IssueDate);
        var document = SelfInvoiceDocument(data, expense, self, null);
        EInvoiceModules.For(EInvoiceCountry.Italy)?.Prepare(data, document);
        return document;
    }

    private static EInvoiceDocument SelfInvoiceDocument(CompanyData data, Expense expense, EInvoiceSelfInvoice self, SalesTaxRulesService? rules) =>
        ItalySelfInvoices.FromPurchase(data, WithLineCodes(expense), self.DocumentType, self.Number, self.IssueDate, rules);

    // The expense window keeps one tax code for the whole expense, so each line takes it when it has none of its own.
    private static Expense WithLineCodes(Expense expense) => new()
    {
        Id = expense.Id,
        Date = expense.Date,
        SupplierId = expense.SupplierId,
        Description = expense.Description,
        Amount = expense.Amount,
        TaxCodeId = expense.TaxCodeId,
        ReferenceNumber = expense.ReferenceNumber,
        OriginalCurrency = expense.OriginalCurrency,
        LineItems = [.. expense.LineItems.Select(l =>
        {
            var line = l.Clone();
            line.TaxCodeId ??= expense.TaxCodeId;
            return line;
        })]
    };

    private static EInvoiceSelfInvoiceIssue StopSelfInvoice(CompanyData data, Expense expense, EInvoiceSelfInvoice self, EInvoiceRecord? rejected,
        EInvoiceProblem[] problems, DateTime now)
    {
        var record = rejected ?? new EInvoiceRecord { Country = EInvoiceCountry.Italy };
        record.Status = EInvoiceStatus.Rejected;
        record.Problems = [.. problems];
        record.Deadline ??= EInvoiceDeadlines.SelfInvoice(expense.Date);
        record.Log(now, EInvoiceResults.StoppedByChecks, EInvoiceHistoryState.Failed);
        self.Record = record;
        expense.SelfInvoice = self;
        data.MarkAsModified();
        return new EInvoiceSelfInvoiceIssue(self, null, problems);
    }

    private static EInvoiceProblem CurrencyProblem() => new()
    {
        Source = EInvoiceProblemSource.Check, Code = "ARGO-IT-SELF-CURRENCY", Meaning = SelfInvoiceCurrencyMeaning, WhatToDo = [SelfInvoiceCurrencyStep],
        Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Invoice }
    };

    // The supplier's country from its address, or from the letters its VAT number starts with.
    private static string? SupplierCountry(CompanyData data, Expense expense)
    {
        if (expense.SupplierId == null || data.GetSupplier(expense.SupplierId) is not Supplier supplier)
            return null;
        if (Countries.Find(supplier.Address.Country)?.Code is { Length: 2 } code)
            return code.ToUpperInvariant();
        var tax = supplier.TaxNumber?.Trim().ToUpperInvariant();
        return tax is { Length: > 2 } && char.IsAsciiLetter(tax[0]) && char.IsAsciiLetter(tax[1]) ? tax[..2] : null;
    }
}
