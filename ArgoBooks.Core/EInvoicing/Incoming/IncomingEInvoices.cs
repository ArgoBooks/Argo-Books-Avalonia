using System.Xml;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Incoming;

/// <summary>How a supplier's e-invoice found its supplier among the company's.</summary>
public enum IncomingSupplierMatch
{
    /// <summary>A supplier with the same VAT ID or tax number.</summary>
    TaxNumber,
    /// <summary>A supplier with the same name, when the invoice gave no tax number that matched.</summary>
    Name,
    /// <summary>No supplier matched, so one is made from the invoice.</summary>
    New
}

/// <summary>What the incoming window's tiles count.</summary>
/// <param name="ReceivedThisMonth">The total of this month's invoices in the company's currency.</param>
public sealed record IncomingEInvoiceSummary(int All, int New, int AddedThisMonth, int Added, int Matched, int NeedALook, int Rejected,
    decimal ReceivedThisMonth);

/// <summary>What adding files found.</summary>
public sealed record IncomingFilesAdded(int Added, int AlreadyThere, int NotInvoices);

/// <summary>Lists, reads, matches and refuses the supplier e-invoices in <see cref="CompanyData.IncomingEInvoices"/>.</summary>
public static class IncomingEInvoices
{
    /// <summary>The country whose incoming invoices the company keeps, once that country is released; Mexico's received CFDIs are released on their own.</summary>
    public static EInvoiceCountry? CountryOf(CompanyData? data) =>
        EInvoiceCountries.For(data) ?? (EInvoicingRelease.MexicoReceived && EInvoiceCountries.Of(data) == EInvoiceCountry.Mexico ? EInvoiceCountry.Mexico : null);

    /// <summary>Whether the company has an incoming window: its country is one of the e-invoicing countries and released.</summary>
    public static bool Shows(CompanyData? data) => CountryOf(data) != null;

    /// <summary>The supplier invoices, newest first.</summary>
    public static List<IncomingEInvoice> All(CompanyData data) =>
        [.. (data.IncomingEInvoices ?? []).OrderByDescending(i => i.ReceivedAt)];

    /// <summary>The invoice in the shared model, or null when the file is not one Argo reads.</summary>
    public static EInvoiceDocument? Read(IncomingEInvoice item) => Read(item.File, item.FileName, item.Part);

    /// <param name="part">Which invoice of a file holding several, counted from 0.</param>
    public static EInvoiceDocument? Read(byte[]? content, string? fileName, int? part = null)
    {
        var all = ReadAll(content, fileName);
        return (part ?? 0) < all.Count ? all[part ?? 0] : null;
    }

    /// <summary>Every invoice in the file, or none when it is not one Argo reads.</summary>
    public static IReadOnlyList<EInvoiceDocument> ReadAll(byte[]? content, string? fileName)
    {
        if (content is not { Length: > 0 })
            return [];
        try
        {
            return EInvoiceModules.TryReadAll(content, fileName);
        }
        catch (Exception e) when (e is XmlException or FormatException or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            return [];
        }
    }

    /// <summary>Reads one file the business added, giving each invoice it holds; none when it is not an e-invoice. A German PDF without data is listed to look at.</summary>
    public static List<IncomingEInvoice> FromFile(EInvoiceCountry country, byte[] content, string fileName, DateTime receivedAt)
    {
        if (country == EInvoiceCountry.Germany)
            return GermanIncoming.FromFile(content, fileName, IncomingEInvoiceSource.File, receivedAt) is { } german ? [german] : [];
        if (country == EInvoiceCountry.Mexico && MexicoIncoming.FromFile(content, fileName, receivedAt) is { } cfdi)
            return [cfdi];
        var documents = ReadAll(content, fileName);
        return documents.Select((document, part) => new IncomingEInvoice
        {
            Country = country,
            Source = IncomingEInvoiceSource.File,
            ReceivedAt = receivedAt,
            SupplierName = document.Seller.Name,
            SupplierTaxId = Trimmed(document.Seller.VatId) ?? Trimmed(document.Seller.TaxRegistrationId),
            Number = document.Number,
            IssueDate = document.IssueDate == default ? null : document.IssueDate.ToDateTime(TimeOnly.MinValue),
            DueDate = document.DueDate?.ToDateTime(TimeOnly.MinValue),
            Total = Payable(document),
            Currency = string.IsNullOrWhiteSpace(document.Currency) ? "EUR" : document.Currency,
            SystemId = document.Country.Poland?.KsefNumber ?? document.Country.Greece?.Mark,
            Format = document.Source?.Format ?? EInvoiceSourceFormat.Unknown,
            Profile = document.Source?.Profile ?? document.Specification,
            FileName = fileName,
            File = content,
            Part = documents.Count > 1 ? part : null
        }).ToList();
    }

    /// <summary>Adds files the business picked or dropped, skipping any already listed.</summary>
    public static IncomingFilesAdded AddFiles(CompanyData data, IEnumerable<(string FileName, byte[] Content)> files, DateTime receivedAt)
    {
        if (CountryOf(data) is not { } country)
            return new IncomingFilesAdded(0, 0, files.Count());
        if (country == EInvoiceCountry.Germany)
        {
            var german = GermanIncoming.AddFiles(data, files, receivedAt);
            return new IncomingFilesAdded(german.Added, german.AlreadyThere, german.NotInvoices);
        }

        int added = 0, already = 0, notInvoices = 0;
        foreach (var (fileName, content) in files)
        {
            var items = FromFile(country, content, fileName, receivedAt);
            if (items.Count == 0)
                notInvoices++;
            foreach (var item in items)
            {
                if (MexicoIncoming.IsKnown(data, item))
                    already++;
                else if (GermanIncoming.Add(data, item))
                    added++;
                else
                    already++;
            }
        }
        if (added > 0)
            data.MarkAsModified();
        return new IncomingFilesAdded(added, already, notInvoices);
    }

    /// <summary>What the tiles show at <paramref name="now"/>; the month's total counts invoices in <paramref name="currency"/>.</summary>
    public static IncomingEInvoiceSummary Summarize(CompanyData data, DateTime now, string currency)
    {
        var items = data.IncomingEInvoices ?? [];
        bool ThisMonth(DateTime when) => when.Year == now.Year && when.Month == now.Month;
        var addedThisMonth = items.Count(i => i.Status == IncomingEInvoiceStatus.AddedAsExpense
                                              && data.Expenses.FirstOrDefault(e => e.Id == i.ExpenseId) is { } expense
                                              && ThisMonth(expense.CreatedAt.ToLocalTime()));
        var received = items.Where(i => ThisMonth(i.ReceivedAt.ToLocalTime()) && i.Status != IncomingEInvoiceStatus.Rejected
                                        && string.Equals(i.Currency, currency, StringComparison.OrdinalIgnoreCase))
            .Sum(i => i.Total);
        return new IncomingEInvoiceSummary(
            items.Count,
            items.Count(i => i.Status == IncomingEInvoiceStatus.New),
            addedThisMonth,
            items.Count(i => i.Status == IncomingEInvoiceStatus.AddedAsExpense),
            items.Count(i => i.Status == IncomingEInvoiceStatus.MatchedToExpense),
            items.Count(i => i.Status == IncomingEInvoiceStatus.NeedsALook),
            items.Count(i => i.Status == IncomingEInvoiceStatus.Rejected),
            received);
    }

    /// <summary>The supplier an invoice is from: by VAT ID or tax number first, then by name, or none.</summary>
    public static (Supplier? Supplier, IncomingSupplierMatch How) MatchSupplier(CompanyData data, string? taxId, string? name)
    {
        var wanted = TaxKey(taxId);
        if (wanted.Length > 0 && data.Suppliers.FirstOrDefault(s => SameTaxNumber(TaxKey(s.TaxNumber), wanted)) is { } byNumber)
            return (byNumber, IncomingSupplierMatch.TaxNumber);
        var trimmed = name?.Trim();
        if (!string.IsNullOrEmpty(trimmed)
            && data.Suppliers.FirstOrDefault(s => string.Equals(s.Name.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)
                                                  || string.Equals(s.TaxLegalName.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)) is { } byName)
            return (byName, IncomingSupplierMatch.Name);
        return (null, IncomingSupplierMatch.New);
    }

    /// <summary>A supplier made from the invoice's seller, not yet added to the company.</summary>
    public static Supplier NewSupplier(CompanyData data, IncomingEInvoice item, EInvoiceDocument? document)
    {
        var seller = document?.Seller;
        var address = seller?.Address;
        return new Supplier
        {
            Id = new IdGenerator(data).NextSupplierId(),
            Name = string.IsNullOrWhiteSpace(item.SupplierName) ? seller?.Name ?? string.Empty : item.SupplierName.Trim(),
            TaxNumber = item.SupplierTaxId ?? string.Empty,
            Email = seller?.Contact?.Email ?? (seller?.ElectronicAddress is { Scheme: "EM" } email ? email.Value : string.Empty),
            Phone = seller?.Contact?.Phone ?? string.Empty,
            Address = new Models.Common.Address
            {
                Street = string.Join(", ", new[] { address?.Line1, address?.Line2 }.Where(l => !string.IsNullOrWhiteSpace(l))),
                City = address?.City ?? string.Empty,
                ZipCode = address?.PostCode ?? string.Empty,
                Country = Countries.Find(address?.CountryCode)?.Name ?? address?.CountryCode ?? string.Empty
            },
            CreatedAt = Issuing.EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime,
            UpdatedAt = Issuing.EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime
        };
    }

    /// <summary>Expenses the invoice could be for: the matched supplier's first, then the nearest in amount and date. Expenses another invoice already names are left out.</summary>
    public static List<Expense> MatchCandidates(CompanyData data, IncomingEInvoice item)
    {
        var taken = (data.IncomingEInvoices ?? []).Where(i => i != item && i.ExpenseId != null).Select(i => i.ExpenseId!).ToHashSet();
        var supplierId = MatchSupplier(data, item.SupplierTaxId, item.SupplierName).Supplier?.Id;
        var date = item.IssueDate ?? item.ReceivedAt;
        return data.Expenses
            .Where(e => !taken.Contains(e.Id))
            .OrderByDescending(e => supplierId != null && e.SupplierId == supplierId)
            .ThenBy(e => Math.Abs(e.Total - item.Total))
            .ThenBy(e => Math.Abs((e.Date.Date - date.Date).TotalDays))
            .Take(50)
            .ToList();
    }

    /// <summary>Marks the invoice as the one behind an expense already entered, keeping its file on the expense. Returns the receipt added.</summary>
    public static Receipt MatchToExpense(CompanyData data, IncomingEInvoice item, Expense expense)
    {
        var receipt = ReceiptFor(data, item, expense);
        data.Receipts.Add(receipt);
        expense.ReceiptId ??= receipt.Id;
        if (string.IsNullOrWhiteSpace(expense.ReferenceNumber))
            expense.ReferenceNumber = item.Number;
        item.Status = IncomingEInvoiceStatus.MatchedToExpense;
        item.ExpenseId = expense.Id;
        data.MarkAsModified();
        return receipt;
    }

    /// <summary>Takes a match back: the invoice is new again and the file it added leaves the expense.</summary>
    public static void Unmatch(CompanyData data, IncomingEInvoice item, Expense expense, Receipt receipt, string? previousReference)
    {
        data.Receipts.RemoveRecord(receipt);
        if (expense.ReceiptId == receipt.Id)
            expense.ReceiptId = data.ReceiptsFor(expense, "Expense").FirstOrDefault()?.Id;
        expense.ReferenceNumber = previousReference ?? expense.ReferenceNumber;
        item.Status = IncomingEInvoiceStatus.New;
        item.ExpenseId = null;
        data.MarkAsModified();
    }

    /// <summary>The original file, kept against the expense the way a scanned receipt is.</summary>
    public static Receipt ReceiptFor(CompanyData data, IncomingEInvoice item, Expense expense) => new()
    {
        Id = new IdGenerator(data).NextReceiptId(),
        TransactionId = expense.Id,
        TransactionType = "Expense",
        FileName = string.IsNullOrWhiteSpace(item.FileName) ? "e-invoice.xml" : item.FileName,
        FileType = FileTypeOf(item),
        FileSize = item.File.Length,
        FileData = Convert.ToBase64String(item.File),
        Amount = item.Total,
        Date = item.IssueDate ?? item.ReceivedAt,
        Supplier = item.SupplierName,
        Source = ReceiptSource,
        CreatedAt = Issuing.EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime
    };

    /// <summary>The receipt source that marks a file kept from a supplier's e-invoice.</summary>
    public const string ReceiptSource = "E-invoice";

    /// <summary>Whether the company's route can tell the tax system it refuses a supplier's invoice, as Croatia and Greece allow.</summary>
    public static bool CanReject(CompanyData data, HttpClient? http = null) =>
        CountryOf(data) is { } country and not EInvoiceCountry.Mexico
        && EInvoiceModules.For(country)?.CreateRoute(EInvoiceRouteContext.For(data, country, http)) is IEInvoiceRejectsIncoming;

    /// <summary>Refuses a supplier's invoice through the tax system; on success it is listed as rejected with the reason.</summary>
    public static async Task<EInvoiceConnectionResult> RejectAsync(CompanyData data, IncomingEInvoice item, string reason, HttpClient? http = null,
        CancellationToken cancellationToken = default)
    {
        if (CountryOf(data) is not { } country
            || EInvoiceModules.For(country)?.CreateRoute(EInvoiceRouteContext.For(data, country, http)) is not IEInvoiceRejectsIncoming route)
            return new EInvoiceConnectionResult { Ok = false, Summary = CannotRejectText };

        var result = await route.RejectIncomingAsync(item, reason.Trim(), cancellationToken);
        if (result.Ok)
        {
            item.Status = IncomingEInvoiceStatus.Rejected;
            item.RejectedReason = reason.Trim();
            data.MarkAsModified();
        }
        return result;
    }

    // The text is a constant because the incoming window translates it when it shows it.
    public const string CannotRejectText = "This country's tax system doesn't take rejections from Argo Books.";

    /// <summary>The amount the invoice asks for: what is due, or the total with tax when nothing is said to be due.</summary>
    public static decimal Payable(EInvoiceDocument document) =>
        document.Totals.Payable != 0 ? document.Totals.Payable : document.Totals.TaxInclusive;

    private static string FileTypeOf(IncomingEInvoice item)
    {
        if (PdfEmbeddedFiles.IsPdf(item.File))
            return "application/pdf";
        var extension = Path.GetExtension(item.FileName).ToLowerInvariant();
        return extension is ".xml" or ".p7m" or "" ? "application/xml" : Services.MimeTypes.For(item.FileName);
    }

    // Letters and digits only, upper case, so "DE 147 258 365" and "de147258365" are the same number.
    private static string TaxKey(string? taxId) => new((taxId ?? string.Empty).Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    // A VAT ID carries its country's two letters and a national number may not, and a Hungarian tax number adds three digits to the eight a VAT ID has.
    private static bool SameTaxNumber(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0)
            return false;
        if (a == b)
            return true;
        var (bareA, bareB) = (Bare(a), Bare(b));
        if (bareA == bareB)
            return true;
        return bareA.Length >= 8 && bareB.Length >= 8 && bareA.All(char.IsAsciiDigit) && bareB.All(char.IsAsciiDigit)
               && (bareA.StartsWith(bareB, StringComparison.Ordinal) || bareB.StartsWith(bareA, StringComparison.Ordinal))
               && Math.Abs(bareA.Length - bareB.Length) == 3;
    }

    private static string Bare(string key) =>
        key.Length > 2 && char.IsAsciiLetter(key[0]) && char.IsAsciiLetter(key[1]) && char.IsAsciiDigit(key[2]) ? key[2..] : key;

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
