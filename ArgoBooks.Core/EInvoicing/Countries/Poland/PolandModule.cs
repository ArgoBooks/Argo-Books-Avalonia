using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using EInvoiceProfile = ArgoBooks.Core.EInvoicing.Checks.EInvoiceProfile;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Poland.Ksef;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Poland;

/// <summary>
/// Poland's KSeF: every invoice, consumers' included, is written as FA(3) and sent to KSeF at issue, which numbers it; a
/// change is a corrective invoice (KOR) citing the original's KSeF number.
/// </summary>
public sealed class PolandModule : IEInvoiceCountryModule, IEInvoiceCoreProfile
{
    public const string SplitPaymentCode = "PL:split-payment";

    public EInvoiceCountry Country => EInvoiceCountry.Poland;

    public void Prepare(CompanyData data, EInvoiceDocument document)
    {
        var poland = document.Country.Poland ??= new EInvoicePolandData();
        if (document.IsCorrection && poland.Kind == "VAT")
            poland.Kind = "KOR";
        poland.CorrectionReason ??= document.CorrectionReason;
        if (document.Lines.Any(l => l.TaxCodeId == SplitPaymentCode))
            poland.SplitPayment = true;
    }

    /// <summary>None: FA(3) has rules of its own, which KSeF checks, and EN 16931's would refuse what FA(3) allows, such as a consumer with no address.</summary>
    public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

    public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.KsefFa3;

    public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
    {
        var problems = new List<EInvoiceProblem>();
        if (!PolishNip.IsValid(document.Seller.VatId))
            problems.Add(Problem("ARGO-PL-NIP", SellerNip, SellerNipStep, EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"));
        if (Fa3Writer.BuyerId(document.Buyer) is ("NIP", _, var nip) && !PolishNip.IsValid(nip))
            problems.Add(Problem("ARGO-PL-BUYER-NIP", BuyerNip, BuyerNipStep, EInvoiceFieldTarget.Customer, "TaxNumber"));

        var rate = RateCode(data, document);
        foreach (var (line, index) in document.Lines.Select((l, i) => (l, i)))
        {
            var code = rate(line.TaxCodeId, line.VatCategory, line.VatRate);
            if (!EInvoiceCodeLists.Contains(EInvoiceCodeLists.KsefRates, code))
            {
                var problem = Problem("ARGO-PL-P12", RateMissing, RateMissingStep, EInvoiceFieldTarget.TaxCode, "EInvoice");
                problem.Field!.LineIndex = index;
                problems.Add(problem);
            }
        }

        if (!document.Currency.Equals("PLN", StringComparison.OrdinalIgnoreCase) && document.Totals.TaxTotal != 0 && document.Totals.TaxTotalInTaxCurrency == null)
            problems.Add(Problem("ARGO-PL-PLN", PlnTax, PlnTaxStep, EInvoiceFieldTarget.Invoice, "OriginalCurrency"));

        if (document.IsCorrection && document.PrecedingInvoices.FirstOrDefault() is { SystemId: null } cited
            && Original(data, cited)?.EInvoice is { Country: EInvoiceCountry.Poland, Status: not EInvoiceStatus.Accepted } waiting
            && waiting.Status is not EInvoiceStatus.NotNeeded)
            problems.Add(Problem("ARGO-PL-ORIGINAL", OriginalWaiting, OriginalWaitingStep, EInvoiceFieldTarget.Invoice, string.Empty));
        return problems;
    }

    public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        var settings = data.Settings.EInvoicing?.Poland;
        var options = new Fa3WriteOptions
        {
            CreatedAt = record.IssuedAt ?? DateTime.UtcNow,
            RateCode = RateCode(data, document),
            Before = document.IsCorrection && document.TypeCode is not (EInvoiceTypeCodes.CreditNote or EInvoiceTypeCodes.DebitNote)
                && document.PrecedingInvoices.FirstOrDefault() is { } cited && Original(data, cited) is { } original
                ? EInvoiceBuilder.FromInvoice(data, original)
                : null,
            Annex15 = taxCode => taxCode == SplitPaymentCode
        };
        var content = Fa3Writer.Write(document, options);

        var hash = KsefQr.FileHash(content);
        var system = KsefEnvironments.For(record.Environment, settings);
        var nip = PolishNip.Clean(document.Seller.VatId) ?? string.Empty;
        record.Ids.FileHash = hash;
        record.Ids.QrUrl = KsefQr.InvoiceUrl(system, nip, document.IssueDate, hash);
        record.Ids.QrUrl2 = null;
        record.Ids.KsefReference = null;
        record.Ids.KsefSession = null;
        return new EInvoiceFile { Content = content, FileName = FileName(document.Number), Format = EInvoiceFormat.KsefFa3 };
    }

    public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) =>
        context.Settings.Route == EInvoiceRouteChoice.FileExport ? null : new KsefRoute(context);

    /// <summary>QR code II for an invoice issued offline, or null when no offline certificate is saved or it can't sign.</summary>
    public static string? OfflineQr(EInvoiceCredentials credentials, KsefSystem system, string nip, string fileHash)
    {
        if (credentials.KsefOfflineCertificate is not { Length: > 0 } file)
            return null;
        try
        {
            using var certificate = X509CertificateLoader.LoadPkcs12(file, credentials.KsefOfflineCertificatePassword, X509KeyStorageFlags.EphemeralKeySet);
            return KsefQr.CertificateUrl(system, nip, nip, certificate, fileHash);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>The P_12 rate a line takes: its tax code's own KSeF rate, or the one its VAT category and rate stand for.</summary>
    internal static Func<string?, string, decimal?, string> RateCode(CompanyData data, EInvoiceDocument document)
    {
        var date = (document.TaxPointDate ?? document.IssueDate).ToDateTime(TimeOnly.MinValue);
        var known = new Dictionary<string, string?>();
        return (taxCodeId, category, rate) =>
        {
            string? code = null;
            if (!string.IsNullOrWhiteSpace(taxCodeId) && !known.TryGetValue(taxCodeId, out code))
                known[taxCodeId] = code = TaxCodeEInvoices.For(data, taxCodeId, date)?.KsefP12;
            return string.IsNullOrWhiteSpace(code) ? Fa3Codes.RateFor(category, rate) : code.Trim();
        };
    }

    private static Models.Transactions.Invoice? Original(CompanyData data, EInvoicePrecedingInvoice cited) =>
        data.Invoices.FirstOrDefault(i => EInvoiceBuilder.CleanNumber(i.InvoiceNumber) == cited.Number);

    private static string FileName(string number)
    {
        var safe = new string(number.Select(c => char.IsLetterOrDigit(c) || c is '-' ? c : '_').ToArray()).Trim('_');
        return (safe.Length == 0 ? "faktura" : safe) + ".xml";
    }

    private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name) => new()
    {
        Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = target, Name = name }
    };

    public const string SellerNip = "Your company's NIP is missing or isn't a valid Polish NIP.";
    public const string SellerNipStep = "In Sales tax settings, enter your Polish VAT registration with its 10-digit NIP.";
    public const string BuyerNip = "The customer's NIP isn't a valid Polish NIP.";
    public const string BuyerNipStep = "Check the customer's tax number: a Polish NIP has 10 digits.";
    public const string RateMissing = "A line's tax code has no KSeF VAT rate (P_12).";
    public const string RateMissingStep = "Open the tax code and choose its KSeF rate, such as 23, 8, 5 or zw.";
    public const string PlnTax = "An invoice in another currency must show its VAT in złoty, and no exchange rate to PLN is known.";
    public const string PlnTaxStep = "Check the exchange rates in Settings, or issue the invoice in PLN.";
    public const string OriginalWaiting = "The original invoice doesn't have its KSeF number yet, and a corrective invoice has to cite it.";
    public const string OriginalWaitingStep = "Wait until KSeF accepts the original invoice, then issue the correction.";
}
