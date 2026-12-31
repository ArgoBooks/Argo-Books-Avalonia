using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.German;

/// <summary>One line of "Checked before saving": an English text with its values, which the window translates and fills.</summary>
public sealed record GermanCheckLine(string Text, params string[] Values);

/// <summary>The files the invoice email carries for a German e-invoice.</summary>
public sealed record GermanEmailFiles(byte[]? Pdf, string? PdfName, byte[]? Xml, string? XmlName);

/// <summary>What changing an invoice's format did.</summary>
public sealed record GermanFormatChange(bool Done, IReadOnlyList<EInvoiceProblem> Problems, string? Refused = null);

/// <summary>What the "Save as e-invoice" window does with a German invoice: change its format, list its checks, open and email its files.</summary>
public static class GermanEInvoices
{
    // The texts are constants because the window translates them when it shows them, and the translation tool reads constants.
    public const string AlreadyEmailedText = "This e-invoice was already emailed, so its format can't change now. Make a corrected invoice instead.";
    public const string NotGermanText = "This invoice isn't a German e-invoice.";
    public const string ChangedToPdfText = "Changed to PDF only, which isn't an e-invoice";
    public const string EmailedText = "Emailed to the customer";
    public const string RulesEn16931 = "EN 16931 business rules: no errors";
    public const string RulesXRechnung = "XRechnung 3.0 rules: no errors";
    public const string SellerBoth = "Seller: USt-IdNr {0} and Steuernummer {1}";
    public const string SellerVat = "Seller: USt-IdNr {0}";
    public const string SellerTaxNumber = "Seller: Steuernummer {0}";
    public const string BuyerVat = "Buyer: USt-IdNr {0}";
    public const string BuyerReference = "Buyer reference (BT-10): {0}";
    public const string DeliveryAndDue = "Delivery date {0}, and payment due {1}";
    public const string DeliveryOnly = "Delivery date {0}";
    public const string ServicePeriod = "Service period {0} to {1}";
    public const string VatToTheCent = "USt {0}% worked out to the cent: {1} on {2}";
    public const string NoVat = "{0}: no USt on {1}";
    public const string BankDetails = "Bank details: IBAN {0}";

    /// <summary>The invoice's model as its e-invoice was or would be made, for the format given or the one it was made in.</summary>
    public static EInvoiceDocument Document(CompanyData data, Invoice invoice, GermanEInvoiceFormat? format = null)
    {
        var document = EInvoiceBuilder.FromInvoice(data, invoice);
        var chosen = format ?? (invoice.EInvoice is { Country: EInvoiceCountry.Germany } record ? GermanFormats.FromRecord(record.Format) : null);
        if (chosen != null)
            (document.Country.Germany ??= new EInvoiceGermanyData()).Format = chosen;
        EInvoiceModules.For(EInvoiceCountry.Germany)?.Prepare(data, document);
        return document;
    }

    /// <summary>
    /// Makes the invoice again in another format under the same number, replacing the saved file, and keeps the choice for
    /// the customer. Refused once the e-invoice was emailed, since the customer already holds it.
    /// </summary>
    public static GermanFormatChange ChangeFormat(CompanyData data, Invoice invoice, GermanEInvoiceFormat format)
    {
        if (invoice.EInvoice is not { Country: EInvoiceCountry.Germany } record || EInvoiceModules.For(EInvoiceCountry.Germany) is not { } module)
            return new GermanFormatChange(false, [], NotGermanText);
        if (record.SentAt != null)
            return new GermanFormatChange(false, [], AlreadyEmailedText);
        if (GermanFormats.FromRecord(record.Format) == format)
            return new GermanFormatChange(true, []);

        var document = Document(data, invoice, format);
        if (GermanyModule.ProfileFor(format) is { } profile)
        {
            var problems = EInvoiceChecks.Run(document, profile).Concat(module.Check(data, document)).ToList();
            if (problems.Count > 0)
                return new GermanFormatChange(false, problems);
        }

        var now = EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime;
        var previous = record.FileName;
        if (format == GermanEInvoiceFormat.PdfOnly)
        {
            Delete(data, previous);
            record.File = null;
            record.FileName = null;
            record.Format = EInvoiceFormat.PdfOnly;
            record.Status = EInvoiceStatus.NotNeeded;
            record.DecidedAt = null;
            record.Log(now, ChangedToPdfText);
        }
        else
        {
            record.FileCount++;
            var file = module.Write(data, document, record);
            record.File = file.Content;
            record.FileName = file.FileName;
            record.Format = file.Format;
            record.Status = EInvoiceStatus.Accepted;
            record.DecidedAt = now;
            record.Log(now, EInvoiceResults.FileMade);
            var saved = GermanFiles.Save(data, record, previous);
            record.Log(now, saved ? GermanFiles.SavedText : GermanFiles.NotSavedText, saved ? EInvoiceHistoryState.Done : EInvoiceHistoryState.Failed);
        }

        if (data.GetCustomer(invoice.CustomerId) is { } customer)
            (customer.EInvoicing ??= new CustomerEInvoiceDetails()).GermanFormat = format;
        if (invoice.EInvoiceDetails is { GermanFormat: not null } details)
            details.GermanFormat = format;
        data.MarkAsModified();
        return new GermanFormatChange(true, []);
    }

    /// <summary>The "Checked before saving" lines for a made e-invoice.</summary>
    public static IReadOnlyList<GermanCheckLine> CheckLines(EInvoiceDocument document, GermanEInvoiceFormat format)
    {
        var lines = new List<GermanCheckLine> { new(GermanFormats.IsXRechnung(format) ? RulesXRechnung : RulesEn16931) };

        var (vat, number) = (Trimmed(document.Seller.VatId), Trimmed(document.Seller.TaxRegistrationId));
        if (vat != null && number != null)
            lines.Add(new GermanCheckLine(SellerBoth, vat, number));
        else if (vat != null)
            lines.Add(new GermanCheckLine(SellerVat, vat));
        else if (number != null)
            lines.Add(new GermanCheckLine(SellerTaxNumber, number));

        if (Trimmed(document.Buyer.VatId) is { } buyerVat)
            lines.Add(new GermanCheckLine(BuyerVat, buyerVat));
        if (GermanFormats.IsXRechnung(format) && Trimmed(document.BuyerReference) is { } reference)
            lines.Add(new GermanCheckLine(BuyerReference, reference));

        if (document.InvoicePeriod is { Start: { } start, End: { } end })
            lines.Add(new GermanCheckLine(ServicePeriod, Day(start), Day(end)));
        else if (document.Delivery?.Date is { } delivered)
            lines.Add(document.DueDate is { } due
                ? new GermanCheckLine(DeliveryAndDue, Day(delivered), Day(due))
                : new GermanCheckLine(DeliveryOnly, Day(delivered)));

        var currency = CurrencyInfo.GetByCode(string.IsNullOrWhiteSpace(document.Currency) ? "EUR" : document.Currency);
        foreach (var breakdown in document.VatBreakdown)
        {
            lines.Add(breakdown.Rate > 0
                ? new GermanCheckLine(VatToTheCent, breakdown.Rate.ToString("0.##", CultureInfo.InvariantCulture),
                    currency.Format(breakdown.TaxAmount), currency.Format(breakdown.TaxableAmount))
                : new GermanCheckLine(NoVat, Codes.EInvoiceCodeLists.CategoryName(breakdown.Category), currency.Format(breakdown.TaxableAmount)));
        }

        if (document.PaymentInstructions.SelectMany(p => p.CreditTransfers).FirstOrDefault() is { } transfer)
            lines.Add(new GermanCheckLine(BankDetails, Iban(transfer.AccountId)));
        return lines;
    }

    /// <summary>The files to email: a ZUGFeRD PDF alone, or an XRechnung with a readable PDF beside it; null for PDF only.</summary>
    public static GermanEmailFiles? EmailFiles(CompanyData data, Invoice invoice)
    {
        if (invoice.EInvoice is not { Country: EInvoiceCountry.Germany, File: { } file } record)
            return null;
        return record.Format switch
        {
            EInvoiceFormat.Zugferd => new GermanEmailFiles(file, record.FileName, null, null),
            EInvoiceFormat.XRechnungUbl or EInvoiceFormat.XRechnungCii =>
                new GermanEmailFiles(ReadablePdf(data, invoice), Path.ChangeExtension(record.FileName ?? "E-Rechnung.xml", ".pdf"), file, record.FileName),
            _ => null
        };
    }

    /// <summary>A readable PDF of the invoice drawn from its e-invoice data, for an XRechnung or a PDF-only invoice.</summary>
    public static byte[] ReadablePdf(CompanyData data, Invoice invoice)
    {
        var document = Document(data, invoice);
        return GermanInvoicePdf.Render(document, GermanyModule.LookFor(data, document), pdfA: false);
    }

    /// <summary>Notes on the record that the e-invoice reached the customer, which fixes its format.</summary>
    public static void MarkEmailed(CompanyData data, Invoice invoice)
    {
        if (invoice.EInvoice is not { Country: EInvoiceCountry.Germany } record)
            return;
        var now = EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime;
        record.SentAt ??= now;
        record.Log(now, EmailedText);
        data.MarkAsModified();
    }

    /// <summary>A size such as "212 KB" or "1.4 MB".</summary>
    public static string Size(long bytes) => bytes < 1024 * 1024
        ? $"{Math.Max(1, (bytes + 512) / 1024).ToString(CultureInfo.InvariantCulture)} KB"
        : $"{(bytes / (1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture)} MB";

    private static void Delete(CompanyData data, string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return;
        try
        {
            var path = Path.Combine(GermanFiles.FolderFor(data), fileName);
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A file another program holds stays; the record no longer points to it.
        }
    }

    private static string Day(DateOnly date) => date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private static string Iban(string value)
    {
        var compact = new string(value.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return string.Join(" ", compact.Chunk(4).Select(c => new string(c)));
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
