using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Colombian;

/// <summary>What a Colombian document is for DIAN.</summary>
public enum DianDocumentKind
{
    Invoice,
    CreditNote,
    DebitNote,

    /// <summary>The documento soporte a buyer issues for a purchase from someone not required to invoice.</summary>
    SupportDocument
}

/// <summary>Finds what a Colombian document is, the Argo records it came from and the company as DIAN knows it.</summary>
public static class ColombiaDocuments
{
    /// <summary>DIAN's document type of a documento soporte, which the expense keeps as its self-invoice type.</summary>
    public const string SupportDocumentType = "05";

    /// <summary>Colombia keeps one offset all year, with no summer time.</summary>
    public static readonly TimeSpan BogotaOffset = TimeSpan.FromHours(-5);

    public static ColombiaEInvoiceSettings? Settings(CompanyData data) => data.Settings.EInvoicing?.Colombia;

    /// <summary>The company's NIT: the one on the DIAN tab, or the Colombian tax registration's number.</summary>
    public static string? Nit(CompanyData data)
    {
        var nit = Settings(data)?.Nit is { Length: > 0 } own ? own
            : EInvoiceSettingsDraft.HomeRegistration(data)?.Number is { Length: > 0 } home ? home
            : data.Settings.Company.SalesTaxRegistrations?.FirstOrDefault(r => r.Country == "CO")?.Number;
        return DianIds.Digits(nit) is { Length: > 0 } digits ? digits : null;
    }

    /// <summary>The company's name as its RUT gives it.</summary>
    public static string LegalName(CompanyData data) =>
        Settings(data)?.LegalName is { Length: > 0 } legal ? legal.Trim() : data.Settings.Company.Name ?? string.Empty;

    public static DateTimeOffset Bogota(DateTime utc) =>
        new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToOffset(BogotaOffset);

    public static CorrectionNote? NoteOf(CompanyData data, EInvoiceDocument document) =>
        document.TypeCode == EInvoiceTypeCodes.Invoice ? null : CorrectionNotes.All(data).FirstOrDefault(n => n.Number == document.Number);

    public static DianDocumentKind KindOf(CompanyData data, EInvoiceDocument document)
    {
        if (document.TypeCode == SupportDocumentType)
            return DianDocumentKind.SupportDocument;
        if (document.TypeCode == EInvoiceTypeCodes.Invoice)
            return DianDocumentKind.Invoice;
        return NoteOf(data, document)?.Kind == DocumentKind.DebitNote || document.TypeCode == EInvoiceTypeCodes.DebitNote
            ? DianDocumentKind.DebitNote
            : DianDocumentKind.CreditNote;
    }

    public static DianDocumentKind KindOf(CompanyData data, EInvoiceSubmission submission) =>
        submission.Kind == EInvoiceDocumentKind.SelfInvoice ? DianDocumentKind.SupportDocument : KindOf(data, submission.Document);

    /// <summary>The invoice a document came from: itself, or the one a note corrects.</summary>
    public static (Invoice? Invoice, CorrectionNote? Note) Origin(CompanyData data, EInvoiceDocument document)
    {
        var note = NoteOf(data, document);
        var invoice = note != null
            ? data.Invoices.FirstOrDefault(i => i.Id == note.InvoiceId)
            : data.Invoices.FirstOrDefault(i => Building.EInvoiceBuilder.CleanNumber(i.InvoiceNumber) == document.Number);
        return (invoice, note);
    }

    public static Customer? CustomerOf(CompanyData data, Invoice? invoice, CorrectionNote? note)
    {
        var id = note?.CustomerId is { Length: > 0 } noteCustomer ? noteCustomer : invoice?.CustomerId;
        return string.IsNullOrEmpty(id) ? null : data.Customers.FirstOrDefault(c => c.Id == id);
    }

    /// <summary>The expense a documento soporte belongs to, found by its number.</summary>
    public static Expense? PurchaseOf(CompanyData data, string number) =>
        data.Expenses.FirstOrDefault(e => e.SelfInvoice is { DocumentType: SupportDocumentType } self && self.Number == number);

    /// <summary>The medio de pago of table 13.3.4.2 that an Argo payment method stands for.</summary>
    public static string MeansOf(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "10",
        PaymentMethod.Check => "20",
        PaymentMethod.CreditCard => "48",
        PaymentMethod.DebitCard => "49",
        PaymentMethod.BankTransfer => "42",
        _ => "47"
    };

    /// <summary>
    /// The resolution a number belongs to: the longest prefix it starts with and, when a prefix has had more than one resolution,
    /// the one whose range holds the number, valid on <paramref name="on"/> when given.
    /// </summary>
    public static DianResolution? ResolutionOf(CompanyData data, DianResolutionKind kind, string number, DateTime? on = null) =>
        ResolutionOf(Settings(data)?.Resolutions ?? [], kind, number, on);

    public static DianResolution? ResolutionOf(IEnumerable<DianResolution> resolutions, DianResolutionKind kind, string number, DateTime? on = null)
    {
        var candidates = resolutions.Where(r => r.Document == kind && number.StartsWith(r.Prefix, StringComparison.Ordinal)
                                                && long.TryParse(number[r.Prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out _)).ToList();
        if (candidates.Count == 0)
            return null;
        var longest = candidates.Max(r => r.Prefix.Length);
        var consecutive = long.Parse(number[longest..], NumberStyles.None, CultureInfo.InvariantCulture);
        return candidates.Where(r => r.Prefix.Length == longest)
            .OrderByDescending(r => r.Holds(consecutive))
            .ThenByDescending(r => on is { } day && r.ValidOn(day))
            .ThenByDescending(r => r.ValidTo)
            .First();
    }

    /// <summary>A document number split into the prefix of letters DIAN keeps apart and the consecutive, such as FEHL and 1287.</summary>
    public static (string Prefix, string Consecutive) Split(string number)
    {
        var end = number.Length;
        while (end > 0 && char.IsAsciiDigit(number[end - 1]))
            end--;
        return (number[..end], number[end..]);
    }
}
