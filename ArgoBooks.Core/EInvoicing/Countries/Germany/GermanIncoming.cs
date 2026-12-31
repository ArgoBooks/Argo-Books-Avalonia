using System.Security.Cryptography;
using System.Xml;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.German;

/// <summary>Turns a supplier's XRechnung, ZUGFeRD or Factur-X file, dropped in or read from the mailbox, into an incoming invoice.</summary>
public static class GermanIncoming
{
    // The note is a constant because the incoming window translates it when it shows it.
    public const string PlainPdfNote = "This PDF has no invoice data inside, so it isn't an e-invoice. Enter it as an expense by hand, or ask the supplier for an XRechnung or ZUGFeRD file.";

    /// <summary>What adding files found.</summary>
    public sealed record AddResult(int Added, int AlreadyThere, int NotInvoices);

    /// <summary>
    /// Reads one file. A plain PDF the business dropped in becomes an item that needs a look; any other file that isn't an
    /// e-invoice gives null.
    /// </summary>
    public static IncomingEInvoice? FromFile(byte[] content, string fileName, IncomingEInvoiceSource source, DateTime receivedAt,
        string? sender = null)
    {
        EInvoiceDocument? document;
        try
        {
            document = EInvoiceModules.TryRead(content, fileName);
        }
        catch (Exception e) when (e is XmlException or FormatException or InvalidDataException or InvalidOperationException)
        {
            document = null;
        }

        if (document == null)
        {
            if (source != IncomingEInvoiceSource.File || !PdfEmbeddedFiles.IsPdf(content))
                return null;
            return new IncomingEInvoice
            {
                Country = EInvoiceCountry.Germany,
                Source = source,
                ReceivedAt = receivedAt,
                SupplierName = sender ?? string.Empty,
                Number = fileName,
                Format = EInvoiceSourceFormat.Unknown,
                FileName = fileName,
                File = content,
                Status = IncomingEInvoiceStatus.NeedsALook,
                Note = PlainPdfNote
            };
        }

        return new IncomingEInvoice
        {
            Country = EInvoiceCountry.Germany,
            Source = source,
            ReceivedAt = receivedAt,
            SupplierName = document.Seller.Name,
            SupplierTaxId = Trimmed(document.Seller.VatId) ?? Trimmed(document.Seller.TaxRegistrationId),
            Number = document.Number,
            IssueDate = document.IssueDate == default ? null : document.IssueDate.ToDateTime(TimeOnly.MinValue),
            DueDate = document.DueDate?.ToDateTime(TimeOnly.MinValue),
            Total = document.Totals.Payable != 0 ? document.Totals.Payable : document.Totals.TaxInclusive,
            Currency = string.IsNullOrWhiteSpace(document.Currency) ? "EUR" : document.Currency,
            Format = document.Source?.Format ?? EInvoiceSourceFormat.Unknown,
            Profile = document.Source?.Profile ?? document.Specification,
            FileName = fileName,
            File = content
        };
    }

    /// <summary>Adds files the business dropped in, skipping any already listed.</summary>
    public static AddResult AddFiles(CompanyData data, IEnumerable<(string FileName, byte[] Content)> files, DateTime receivedAt)
    {
        int added = 0, already = 0, notInvoices = 0;
        foreach (var (fileName, content) in files)
        {
            if (FromFile(content, fileName, IncomingEInvoiceSource.File, receivedAt) is not { } item)
                notInvoices++;
            else if (Add(data, item))
                added++;
            else
                already++;
        }
        if (added > 0)
            data.MarkAsModified();
        return new AddResult(added, already, notInvoices);
    }

    /// <summary>Lists the invoice unless the same file, or the same supplier's same number, is already there.</summary>
    public static bool Add(CompanyData data, IncomingEInvoice item)
    {
        var incoming = data.IncomingEInvoices ??= [];
        if (IsKnown(incoming, item))
            return false;
        incoming.Add(item);
        return true;
    }

    public static bool IsKnown(IEnumerable<IncomingEInvoice> incoming, IncomingEInvoice item)
    {
        var hash = Hash(item.File);
        return incoming.Any(i => Hash(i.File).SequenceEqual(hash)
                                 || (item.Status != IncomingEInvoiceStatus.NeedsALook && i.Status != IncomingEInvoiceStatus.NeedsALook
                                     && i.SystemId == null && item.SystemId == null && i.Number.Length > 0
                                     && i.Number == item.Number && i.SupplierTaxId == item.SupplierTaxId));
    }

    /// <summary>True for a document the company issued itself, such as its own copy of a sent invoice in the mailbox.</summary>
    public static bool IsOwn(CompanyData data, IncomingEInvoice item)
    {
        var own = SalesTaxRegistrations.Of(data).Where(r => r.IsHome).Select(r => Normal(r.Number))
            .Append(Normal(data.Settings.Company.EInvoicing?.NationalTaxId))
            .Where(n => n.Length > 0)
            .ToHashSet();
        return own.Contains(Normal(item.SupplierTaxId));
    }

    private static byte[] Hash(byte[]? content) => SHA256.HashData(content ?? []);

    private static string Normal(string? id) => new((id ?? string.Empty).Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
