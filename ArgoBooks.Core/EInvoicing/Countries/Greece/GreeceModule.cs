using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using EInvoiceProfile = ArgoBooks.Core.EInvoicing.Checks.EInvoiceProfile;

namespace ArgoBooks.Core.EInvoicing.Greek;

/// <summary>
/// Greece: every invoice is reported to AADE's myDATA and gets its MARK. Argo writes it as GOBL for the business's Invopop workspace, which sends it
/// through ILYDA, or as a myDATA InvoicesDoc for a business that saves files.
/// </summary>
public sealed class GreeceModule : IEInvoiceCountryModule, IEInvoiceCoreProfile
{
    public EInvoiceCountry Country => EInvoiceCountry.Greece;

    public void Prepare(CompanyData data, EInvoiceDocument document)
    {
        var settings = Settings(data);
        var greece = document.Country.Greece ??= new EInvoiceGreeceData { InvoiceType = string.Empty };
        if (greece.Branch == 0)
            greece.Branch = settings?.Branch ?? 0;
        if (document.IsCorrection)
            greece.CorrelatedMark ??= document.PrecedingInvoices.FirstOrDefault()?.SystemId;
        var greek = GreekInvoice.From(data, document);
        greece.InvoiceType = greek.InvoiceType;
        greece.Series ??= greek.Series;
    }

    /// <summary>EN 16931's rules for an invoice to a business; none for a retail receipt (11.x), which has no buyer details to check.</summary>
    public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => document.Buyer.IsConsumer ? null : EInvoiceProfile.En16931;

    public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) =>
        Settings(data) is { Route: EInvoiceRouteChoice.FileExport } ? EInvoiceFormat.MyData : EInvoiceFormat.Gobl;

    public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document)
    {
        var problems = new List<EInvoiceProblem>();
        var settings = Settings(data);
        if (!GreekTaxNumber.IsValid(document.Seller.VatId) && !GreekTaxNumber.IsValid(document.Seller.TaxRegistrationId))
            problems.Add(Problem("ARGO-GR-AFM", SellerTaxMissing, SellerTaxStep, EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"));
        if (FormatFor(data, document) == EInvoiceFormat.Gobl)
        {
            if (string.IsNullOrWhiteSpace(data.Settings.EInvoicing?.Credentials.InvopopApiKey))
                problems.Add(Problem("ARGO-GR-INVOPOP-KEY", GreekMessages.ApiKeyMissing, GreekMessages.ApiKeyStep, EInvoiceFieldTarget.Settings, "InvopopApiKey"));
            else if (string.IsNullOrWhiteSpace(settings?.WorkflowId))
                problems.Add(Problem("ARGO-GR-WORKFLOW", GreekMessages.WorkflowMissing, GreekMessages.WorkflowStep, EInvoiceFieldTarget.Settings, "InvopopApiKey"));
        }

        var greek = GreekInvoice.From(data, document);
        if (greek.Lines.Count == 0)
            problems.Add(Problem("ARGO-GR-NO-LINES", NoLines, NoLinesStep, EInvoiceFieldTarget.Invoice, "LineItems"));
        foreach (var index in greek.NegativeLines)
            problems.Add(Problem("ARGO-GR-NEGATIVE", NegativeLine, NegativeLineStep, EInvoiceFieldTarget.Line, "Amount", index));
        foreach (var index in greek.MissingExemptions)
            problems.Add(Problem("ARGO-GR-EXEMPTION", ExemptionMissing, ExemptionStep, EInvoiceFieldTarget.TaxCode, "MyDataExemption",
                index < document.Lines.Count ? index : null));

        if (GreekCodes.NeedsCounterpart(greek.InvoiceType))
        {
            var country = string.IsNullOrEmpty(document.Buyer.Address.CountryCode) ? "GR" : document.Buyer.Address.CountryCode;
            var code = GoblWriter.TaxCode(document.Buyer, country);
            if (code == null)
                problems.Add(Problem("ARGO-GR-CUSTOMER-TAX", country == "GR" && !string.IsNullOrWhiteSpace(document.Buyer.VatId) ? CustomerTaxInvalid : CustomerTaxMissing,
                    CustomerTaxStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
            else if (country == "GR" && !GreekTaxNumber.IsValid(code))
                problems.Add(Problem("ARGO-GR-CUSTOMER-TAX", CustomerTaxInvalid, CustomerTaxStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
            if (string.IsNullOrWhiteSpace(document.Buyer.Address.PostCode) || string.IsNullOrWhiteSpace(document.Buyer.Address.City))
                problems.Add(Problem("ARGO-GR-CUSTOMER-ADDRESS", CustomerAddressMissing, CustomerAddressStep, EInvoiceFieldTarget.Customer, "Address"));
        }
        if (GreekCodes.Correlates(greek.InvoiceType) && string.IsNullOrWhiteSpace(greek.CorrelatedMark))
            problems.Add(Problem("ARGO-GR-MARK", MarkMissing, MarkStep, EInvoiceFieldTarget.Invoice, "Original"));
        if (document.Currency != "EUR" && (document.TaxCurrency != "EUR" || document.TaxCurrencyRate is not > 0))
            problems.Add(Problem("ARGO-GR-RATE", RateMissing, RateStep, EInvoiceFieldTarget.Invoice, "Currency"));
        return problems;
    }

    public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        var greek = GreekInvoice.From(data, document);
        var name = FileName(document.Number);
        if (FormatFor(data, document) == EInvoiceFormat.MyData)
            return new EInvoiceFile { Content = MyDataWriter.Bytes(MyDataWriter.InvoicesDoc(document, greek)), FileName = name + ".xml", Format = EInvoiceFormat.MyData };

        // Each written file is a new silo entry, so a corrected invoice sent again is never mistaken for the one Invopop already holds.
        var uuid = Guid.CreateVersion7(EInvoiceIssuer.Clock.GetUtcNow()).ToString();
        record.Ids.Uuid = uuid;
        record.Ids.InvopopId = uuid;
        record.Ids.InvopopJobId = null;
        return new EInvoiceFile { Content = GoblWriter.Write(document, greek, uuid), FileName = name + ".json", Format = EInvoiceFormat.Gobl, MediaType = "application/json" };
    }

    public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) =>
        context.Settings.Route == EInvoiceRouteChoice.FileExport ? null : new GreeceRoute(context);

    internal static GreeceEInvoiceSettings? Settings(CompanyData data) => data.Settings.EInvoicing?.Greece;

    private static string FileName(string number)
    {
        var safe = new string(number.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' ? c : '_').ToArray()).Trim('_');
        return safe.Length == 0 ? "timologio" : safe;
    }

    private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name, int? line = null) => new()
    {
        Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = target, Name = name, LineIndex = line }
    };

    // The problem texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string SellerTaxMissing = "Your company's ΑΦΜ is missing or isn't a valid Greek tax number.";
    public const string SellerTaxStep = "In Sales tax settings, enter your Greek VAT number, EL and 9 digits.";
    public const string CustomerTaxMissing = "An invoice to a business needs the customer's tax number.";
    public const string CustomerTaxInvalid = "The customer's ΑΦΜ isn't a valid Greek tax number.";
    public const string CustomerTaxStep = "Open the customer and enter their VAT number, the 9 digit ΑΦΜ for a Greek business.";
    public const string CustomerAddressMissing = "An invoice to a business needs the customer's postal code and city.";
    public const string CustomerAddressStep = "Open the customer and fill in their postal code and city.";
    public const string MarkMissing = "This document cites the original invoice by its MARK, and the original has no MARK yet.";
    public const string MarkStep = "Wait until myDATA gives the original invoice its MARK, then issue this one.";
    public const string RateMissing = "An invoice in another currency needs the exchange rate to euro.";
    public const string RateStep = "Check that Argo has an exchange rate to euro for the invoice date.";
    public const string NegativeLine = "myDATA takes only positive amounts on an invoice.";
    public const string NegativeLineStep = "Take the negative amount off the invoice and issue a credit note for it instead.";
    public const string ExemptionMissing = "A line without VAT needs the reason it has none, its myDATA exemption category.";
    public const string ExemptionStep = "Open the line's tax code and pick its myDATA exemption category.";
    public const string NoLines = "The invoice has no line with an amount.";
    public const string NoLinesStep = "Add at least one line with an amount.";
}

/// <summary>Sends a Greek supplier invoice's expense classification to myDATA when it becomes an expense, as AADE asks of every invoice received.</summary>
public static class GreekExpenses
{
    /// <summary>Whether the item is a Greek supplier invoice with a MARK, in a Greek company.</summary>
    public static bool Applies(CompanyData data, IncomingEInvoice item) =>
        item.Country == EInvoiceCountry.Greece && !string.IsNullOrWhiteSpace(item.SystemId) && EInvoiceCountries.For(data) == EInvoiceCountry.Greece;

    /// <summary>Marks the classification pending and sends it; one that fails stays pending and goes with the next fetch of supplier invoices.</summary>
    public static async Task<EInvoiceConnectionResult?> ClassifyAsync(CompanyData data, IncomingEInvoice item, HttpClient? http = null, CancellationToken cancellationToken = default)
    {
        if (!Applies(data, item))
            return null;
        item.ClassificationPending = true;
        data.MarkAsModified();
        if (EInvoiceModules.For(EInvoiceCountry.Greece)?.CreateRoute(EInvoiceRouteContext.For(data, EInvoiceCountry.Greece, http)) is not GreeceRoute route)
            return null;
        try
        {
            return await route.ClassifyExpenseAsync(item, cancellationToken);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or FormatException)
        {
            return new EInvoiceConnectionResult { Summary = GreekMessages.ExpenseRefused };
        }
    }
}
