using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Syntax;
using EInvoiceProfile = ArgoBooks.Core.EInvoicing.Checks.EInvoiceProfile;

namespace ArgoBooks.Core.EInvoicing.Slovak;

/// <summary>Slovakia: an invoice to a Slovak business is Peppol BIS Billing 3.0, sent through the business's own B2Brouter account; others get the PDF only (§ 85o).</summary>
public sealed class SlovakiaModule : IEInvoiceCountryModule
{
    public EInvoiceCountry Country => EInvoiceCountry.Slovakia;

    public void Prepare(CompanyData data, EInvoiceDocument document)
    {
        // Slovak Peppol addresses every participant by its DIČ; the IČ DPH is not a valid Peppol identifier there.
        if (SellerDic(document) is { } seller)
            document.Seller.ElectronicAddress = new EInvoiceId(seller, SlovakIds.DicScheme);
        if (!document.Buyer.IsConsumer && !HasOwnPeppolAddress(document.Buyer) && BuyerDic(document) is { } buyer)
            document.Buyer.ElectronicAddress = new EInvoiceId(buyer, SlovakIds.DicScheme);

        FoldNotes(document);
        if (string.IsNullOrWhiteSpace(document.BuyerReference) && string.IsNullOrWhiteSpace(document.OrderReference))
            document.BuyerReference = document.Number;

        var slovakia = document.Country.Slovakia ??= new EInvoiceSlovakiaData();
        slovakia.Uuid = document.Seller.ElectronicAddress is { Scheme: { Length: > 0 } scheme, Value: { Length: > 0 } value } && document.Number.Length > 0
            ? SlovakIds.InvoiceUuid(scheme, value, document.TypeCode, document.Number, document.IssueDate).ToString()
            : null;
    }

    public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => NeedsEInvoice(document) ? EInvoiceFormat.UblPeppol : EInvoiceFormat.PdfOnly;

    /// <summary>Whether § 85o asks for an e-invoice: a supply to a Slovak business or legal person that isn't wholly exempt.</summary>
    public static bool NeedsEInvoice(EInvoiceDocument document) =>
        !document.Buyer.IsConsumer && BuyerCountry(document) == "SK"
        && !(document.VatBreakdown.Count > 0 && document.VatBreakdown.All(r => r.Category.Trim() is "E" or "G" or "K" or "O"));

    public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
    {
        var problems = new List<EInvoiceProblem>();
        if (!NeedsEInvoice(document))
            return problems;
        if (SlovakIds.IcDph(document.Seller.VatId) == null)
            problems.Add(Problem("ARGO-SK-IC-DPH", SellerVatMissing, SellerVatStep, EInvoiceFieldTarget.Settings, "VatNumber"));
        if (document.Seller.ElectronicAddress is not { Scheme: SlovakIds.DicScheme })
            problems.Add(Problem("ARGO-SK-DIC", SellerDicMissing, SellerDicStep, EInvoiceFieldTarget.Settings, "Dic"));
        if (!HasOwnPeppolAddress(document.Buyer) && document.Buyer.ElectronicAddress is not { Scheme: SlovakIds.DicScheme })
            problems.Add(Problem("ARGO-SK-BUYER-DIC", BuyerDicMissing, BuyerDicStep, EInvoiceFieldTarget.Customer, "NationalTaxId"));
        if (document.TypeCode is EInvoiceTypeCodes.CreditNote or EInvoiceTypeCodes.Corrected && document.PrecedingInvoices.Count == 0)
            problems.Add(Problem("ARGO-SK-ORIGINAL", OriginalMissing, OriginalStep, EInvoiceFieldTarget.Invoice, "PrecedingInvoiceId"));
        if (Settings(data) is { Route: not EInvoiceRouteChoice.FileExport } && string.IsNullOrWhiteSpace(data.Settings.EInvoicing?.Credentials.B2BrouterApiKey))
            problems.Add(Problem("ARGO-SK-API-KEY", ApiKeyMissing, ApiKeyStep, EInvoiceFieldTarget.Settings, "B2BrouterApiKey"));
        return problems;
    }

    public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        var content = UblWriter.Write(document, EInvoiceProfile.PeppolBis);
        if (document.Country.Slovakia?.Uuid is { } uuid)
            record.Ids.Uuid = uuid;
        return new EInvoiceFile { Content = content, FileName = FileName(document.Number) + ".xml", Format = EInvoiceFormat.UblPeppol };
    }

    public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) =>
        context.Settings.Route == EInvoiceRouteChoice.FileExport ? null : new B2BrouterRoute(context);

    /// <summary>The buyer's country as Peppol's rule P0112 reads it: the VAT number's prefix first, then the address.</summary>
    public static string BuyerCountry(EInvoiceDocument document) =>
        document.Buyer.VatId?.Trim() is { Length: >= 2 } vat && char.IsAsciiLetter(vat[0]) && char.IsAsciiLetter(vat[1])
            ? vat[..2].ToUpperInvariant()
            : document.Buyer.Address.CountryCode.Trim().ToUpperInvariant();

    /// <summary>The seller's DIČ: from its Peppol address, its tax registration, or the ten digits of its IČ DPH.</summary>
    public static string? SellerDic(EInvoiceDocument document) =>
        (document.Seller.ElectronicAddress is { Scheme: SlovakIds.DicScheme } address ? SlovakIds.Dic(address.Value) : null)
        ?? SlovakIds.Dic(document.Seller.TaxRegistrationId) ?? SlovakIds.Dic(SlovakIds.IcDph(document.Seller.VatId));

    /// <summary>The buyer's DIČ: from its Peppol address, its tax number, or the ten digits of a Slovak IČ DPH.</summary>
    public static string? BuyerDic(EInvoiceDocument document) =>
        (document.Buyer.ElectronicAddress is { Scheme: SlovakIds.DicScheme } address ? SlovakIds.Dic(address.Value) : null)
        ?? SlovakIds.Dic(document.Buyer.TaxRegistrationId) ?? SlovakIds.Dic(SlovakIds.IcDph(document.Buyer.VatId));

    // A Peppol address the customer chose under another real scheme, such as a GLN, is kept as it is.
    private static bool HasOwnPeppolAddress(EInvoiceParty party) =>
        party.ElectronicAddress is { Scheme: { Length: > 0 } scheme, Value.Length: > 0 } && scheme.Trim() is not ("EM" or "9950" or SlovakIds.DicScheme);

    /// <summary>Peppol allows one document note (rule R002), so every note and the correction reason become one.</summary>
    internal static void FoldNotes(EInvoiceDocument document)
    {
        document.Notes.RemoveAll(n => string.IsNullOrWhiteSpace(n.Text));
        var reason = document.CorrectionReason?.Trim();
        if (document.Notes.Count + (string.IsNullOrEmpty(reason) ? 0 : 1) <= 1)
            return;
        var texts = document.Notes.Select(n => n.Text.Trim()).ToList();
        if (!string.IsNullOrEmpty(reason))
            texts.Insert(0, reason);
        document.Notes = [new EInvoiceNote { Text = string.Join("\n", texts) }];
        document.CorrectionReason = null;
    }

    internal static SlovakiaEInvoiceSettings? Settings(CompanyData data) => data.Settings.EInvoicing?.Slovakia;

    private static string FileName(string number)
    {
        var safe = new string(number.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' ? c : '_').ToArray()).Trim('_');
        return safe.Length == 0 ? "faktura" : safe;
    }

    private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name) => new()
    {
        Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = target, Name = name }
    };

    // The problem texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string SellerVatMissing = "Your company's IČ DPH is missing or isn't SK followed by 10 digits.";
    public const string SellerVatStep = "In Settings, E-invoicing, enter your IČ DPH, such as SK2023456787.";
    public const string SellerDicMissing = "Your company's DIČ is missing. Slovak e-invoices are sent from your DIČ.";
    public const string SellerDicStep = "In Settings, E-invoicing, enter your DIČ, 10 digits.";
    public const string BuyerDicMissing = "Your customer's DIČ is missing. Slovak e-invoices reach a business at its DIČ.";
    public const string BuyerDicStep = "Open the customer and enter their IČ DPH, or their DIČ of 10 digits if they don't pay VAT.";
    public const string OriginalMissing = "A Slovak credit note or corrected invoice must name the invoice it corrects.";
    public const string OriginalStep = "Make the correction from the original invoice, so Argo adds its number and date.";
    public const string ApiKeyMissing = "The B2Brouter API key is missing, so the invoice can't be sent.";
    public const string ApiKeyStep = "In Settings, E-invoicing, enter your B2Brouter API key and press Test connection.";
}
