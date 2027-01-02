using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Syntax;
using EInvoiceProfile = ArgoBooks.Core.EInvoicing.Checks.EInvoiceProfile;

namespace ArgoBooks.Core.EInvoicing.Singapore;

/// <summary>Singapore: a sale to a business on InvoiceNow goes out as PINT SG through the business's own access point account, which also passes its data to IRAS.</summary>
public sealed class SingaporeModule : IEInvoiceCountryModule, IEInvoiceCoreProfile
{
    public EInvoiceCountry Country => EInvoiceCountry.Singapore;

    public void Prepare(CompanyData data, EInvoiceDocument document)
    {
        if (SingaporeIds.Uen(document.Seller.LegalRegistrationId?.Value ?? data.Settings.Company.EInvoicing?.LegalRegistrationId) is { } uen)
        {
            document.Seller.LegalRegistrationId = new EInvoiceId(uen, null);
            document.Seller.ElectronicAddress = new EInvoiceId(SingaporeIds.PeppolValue(uen), SingaporeIds.PeppolScheme);
        }

        // A customer is on InvoiceNow only with a Peppol ID they gave under IMDA's scheme; a UEN alone doesn't say they can receive.
        if (document.Buyer.ElectronicAddress is { } address && address.Scheme != SingaporeIds.PeppolScheme)
            document.Buyer.ElectronicAddress = null;

        // PINT SG names GST categories by IRAS's own codes, such as SR and ZR, in place of EN 16931's letters.
        foreach (EInvoiceVatBreakdown row in document.VatBreakdown)
            row.Category = SingaporeIds.SalesCode(row.Category);
        foreach (EInvoiceLine line in document.Lines)
            line.VatCategory = SingaporeIds.SalesCode(line.VatCategory);
        foreach (EInvoiceAllowanceCharge charge in document.AllowancesCharges.Where(c => c.VatCategory != null))
            charge.VatCategory = SingaporeIds.SalesCode(charge.VatCategory!);

        if (string.IsNullOrWhiteSpace(document.BuyerReference) && string.IsNullOrWhiteSpace(document.OrderReference))
            document.BuyerReference = document.Number;
        (document.Country.Singapore ??= new EInvoiceSingaporeData()).Uuid ??= SingaporeIds.NameGuid(SingaporeIds.CompanyKey(data), document.TypeCode, document.Number);
    }

    public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => OnNetwork(document) ? EInvoiceFormat.UblPeppol : EInvoiceFormat.PdfOnly;

    /// <summary>True for a sale to a business with a Peppol ID, which goes over InvoiceNow; any other sale stays a printed tax invoice whose data goes to IRAS as a sale outside the network.</summary>
    public static bool OnNetwork(EInvoiceDocument document) =>
        !document.Buyer.IsConsumer && document.Buyer.ElectronicAddress is { Value.Length: > 0, Scheme: SingaporeIds.PeppolScheme };

    // PINT SG's category codes are outside EN 16931's list, so the module's own checks replace the shared ones.
    public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

    public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
    {
        var problems = new List<EInvoiceProblem>();
        if (document.Seller.LegalRegistrationId == null)
            problems.Add(Problem("BR-112-GST-SG", UenMissing, UenStep, EInvoiceFieldTarget.Settings, "LegalRegistrationId"));
        if (string.IsNullOrWhiteSpace(document.Seller.VatId) && document.VatBreakdown.Any(r => r.Category != "NG" && r.Category != "OS"))
            problems.Add(Problem("BR-105-GST-SG", GstNumberMissing, GstNumberStep, EInvoiceFieldTarget.Settings, "VatNumber"));
        if (string.IsNullOrWhiteSpace(document.Seller.Address.Line1) || string.IsNullOrWhiteSpace(document.Seller.Address.PostCode))
            problems.Add(Problem("BR-106-GST-SG", SellerAddressMissing, SellerAddressStep, EInvoiceFieldTarget.Company, "Address"));
        if (OnNetwork(document) && (string.IsNullOrWhiteSpace(document.Buyer.Address.Line1) || string.IsNullOrWhiteSpace(document.Buyer.Address.PostCode)))
            problems.Add(Problem("BR-107-GST-SG", BuyerAddressMissing, BuyerAddressStep, EInvoiceFieldTarget.Customer, "Address"));
        if (document.TypeCode == EInvoiceTypeCodes.CreditNote && string.IsNullOrWhiteSpace(document.CorrectionReason) && document.Notes.Count == 0)
            problems.Add(Problem("BR-111-GST-SG", ReasonMissing, ReasonStep, EInvoiceFieldTarget.Invoice, "CorrectionReason"));
        if (Settings(data) is { Route: not EInvoiceRouteChoice.FileExport } && string.IsNullOrWhiteSpace(data.Settings.EInvoicing?.Credentials.AccessPointApiKey))
            problems.Add(Problem("ARGO-SG-API-KEY", ApiKeyMissing, ApiKeyStep, EInvoiceFieldTarget.Settings, "AccessPointApiKey"));
        return problems;
    }

    public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        var content = UblWriter.Write(document, EInvoiceProfile.PintSg);
        if (document.Country.Singapore?.Uuid is { } uuid)
            record.Ids.Uuid = uuid;
        return new EInvoiceFile { Content = content, FileName = FileName(document.Number) + ".xml", Format = EInvoiceFormat.UblPeppol };
    }

    public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) =>
        context.Settings.Route == EInvoiceRouteChoice.FileExport ? null : new StorecoveRoute(context);

    internal static SingaporeEInvoiceSettings? Settings(CompanyData data) => data.Settings.EInvoicing?.Singapore;

    private static string FileName(string number)
    {
        var safe = new string(number.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' ? c : '_').ToArray()).Trim('_');
        return safe.Length == 0 ? "invoice" : safe;
    }

    private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name) => new()
    {
        Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = target, Name = name }
    };

    // The problem texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string UenMissing = "Your company's UEN is missing or isn't a valid UEN. InvoiceNow sends from your UEN.";
    public const string UenStep = "In Settings, E-invoicing, enter your UEN, such as 202415877K.";
    public const string GstNumberMissing = "Your GST registration number is missing, so the invoice can't be a tax invoice.";
    public const string GstNumberStep = "In Settings, Tax, enter your GST registration number.";
    public const string SellerAddressMissing = "Your company's street address or postal code is missing.";
    public const string SellerAddressStep = "In Settings, Company, enter your street address and postal code.";
    public const string BuyerAddressMissing = "Your customer's street address or postal code is missing.";
    public const string BuyerAddressStep = "Open the customer and enter their street address and postal code.";
    public const string ReasonMissing = "An InvoiceNow credit note must say why it was issued.";
    public const string ReasonStep = "Add the reason to the credit note, such as the goods returned.";
    public const string ApiKeyMissing = "The access point API key is missing, so the invoice can't be sent.";
    public const string ApiKeyStep = "In Settings, E-invoicing, enter the API key from your access point account and press Test connection.";
}
