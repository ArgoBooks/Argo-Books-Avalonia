using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Colombian;

/// <summary>What Argo checks before a Colombian document goes to Dataico, so DIAN's rules a small business trips over are caught first.</summary>
public static class ColombiaChecks
{
    public const string NitMissing = "Your NIT is missing, or the check digit typed after it is wrong.";
    public const string NitStep = "In Settings, E-invoicing, enter your NIT as your RUT gives it, such as 901.482.736-8.";
    public const string LegalNameMissing = "The company's name as the RUT gives it is missing.";
    public const string LegalNameStep = "In Settings, E-invoicing, enter the name exactly as box 35 of your RUT gives it.";
    public const string AccountMissing = "The Dataico account ID is missing or isn't one.";
    public const string AccountStep = "In Settings, E-invoicing, paste the account ID Dataico shows beside your API keys.";
    public const string TokenMissing = "The Dataico API key is missing.";
    public const string TokenStep = "In Settings, E-invoicing, paste the API key you created in Dataico under Opciones, Configuración, Llaves API.";
    public const string NoResolution = "No DIAN numbering resolution covers this number.";
    public const string NoResolutionStep = "In Settings, E-invoicing, add the resolution DIAN gave you for this prefix, or press Test connection to read it from Dataico.";
    public const string OutsideRange = "The number is outside the range of its numbering resolution.";
    public const string OutsideValidity = "The date is outside the dates its numbering resolution is valid for.";
    public const string Unconfirmed = "This numbering resolution was read from Dataico, and its next number hasn't been checked yet.";
    public const string UnconfirmedStep = "In Settings, E-invoicing, open the resolution, make the next number the one after the last document you issued with it, and save.";
    public const string CustomerMissing = "A Colombian invoice needs a customer.";
    public const string CustomerStep = "Choose the customer the invoice is for.";
    public const string CustomerIdMissing = "The customer's NIT or identity document is missing.";
    public const string CustomerIdStep = "Open the customer and enter the number on their RUT or identity document.";
    public const string CustomerCheckDigit = "The check digit typed after the customer's NIT is wrong.";
    public const string CustomerCheckDigitStep = "Check the customer's NIT against their RUT. The check digit is worked out for you.";
    public const string CustomerEmailMissing = "An invoice to a business needs the customer's invoicing email (DIAN rule FAK55).";
    public const string CustomerEmailStep = "Open the customer and add the email they receive electronic invoices at.";
    public const string NotValidated = "The invoice this note corrects hasn't been validated by DIAN, so it has no CUFE to cite yet.";
    public const string NotValidatedStep = "Wait for DIAN's answer on the invoice, or fix and send it again if it was rejected.";
    public const string CurrencyNoRate = "An invoice in another currency needs the exchange rate to pesos.";
    public const string CurrencyNoRateStep = "Enter the exchange rate on the invoice, or issue it in pesos.";
    public const string RateNotAllowed = "DIAN takes IVA at 0%, 5%, 16% or 19% only.";
    public const string RateNotAllowedStep = "Choose one of the Colombian IVA tax codes for the line.";
    public const string SellerIdMissing = "The seller's cédula or NIT is missing.";
    public const string SellerIdStep = "Open the supplier and enter the number on their identity document or RUT.";

    private static readonly decimal[] IvaRates = [0m, 5m, 16m, 19m];

    public static IReadOnlyList<EInvoiceProblem> Run(CompanyData data, EInvoiceDocument document)
    {
        var problems = new List<EInvoiceProblem>();
        var settings = ColombiaDocuments.Settings(data);
        var credentials = data.Settings.EInvoicing?.Credentials;

        var nit = ColombiaDocuments.Nit(data);
        var typed = DianIds.TypedCheckDigit(Settings(data)?.Nit ?? EInvoiceSettingsDraft.HomeRegistration(data)?.Number);
        if (nit == null || (typed != null && typed != DianIds.CheckDigit(nit)))
            problems.Add(Problem("ARGO-CO-NIT", NitMissing, NitStep, EInvoiceFieldTarget.Settings, "VatNumber"));
        if (string.IsNullOrWhiteSpace(settings?.LegalName))
            problems.Add(Problem("ARGO-CO-NAME", LegalNameMissing, LegalNameStep, EInvoiceFieldTarget.Settings, "ColombiaLegalName"));
        if (!Guid.TryParse(settings?.AccountId?.Trim(), out _))
            problems.Add(Problem("ARGO-CO-ACCOUNT", AccountMissing, AccountStep, EInvoiceFieldTarget.Settings, "DataicoAccountId"));
        if (string.IsNullOrWhiteSpace(credentials?.DataicoToken))
            problems.Add(Problem("ARGO-CO-TOKEN", TokenMissing, TokenStep, EInvoiceFieldTarget.Settings, "DataicoToken"));

        var kind = ColombiaDocuments.KindOf(data, document);
        if (kind is DianDocumentKind.Invoice or DianDocumentKind.SupportDocument)
            CheckResolution(data, document, kind, problems);
        if (kind == DianDocumentKind.SupportDocument)
            CheckSeller(document, problems);
        else
            CheckCustomer(data, document, kind, problems);

        if (!string.Equals(document.Currency, "COP", StringComparison.OrdinalIgnoreCase) && document.TaxCurrencyRate is null)
            problems.Add(Problem("ARGO-CO-CURRENCY", CurrencyNoRate, CurrencyNoRateStep, EInvoiceFieldTarget.Invoice, "ExchangeRate"));
        for (var i = 0; i < document.Lines.Count; i++)
        {
            if (DataicoPayload.Tax(document.Lines[i]) is ("IVA", var rate) && !IvaRates.Contains(rate))
                problems.Add(Problem("ARGO-CO-RATE", RateNotAllowed, RateNotAllowedStep, EInvoiceFieldTarget.Line, "TaxCode", i));
        }
        return problems;
    }

    private static ColombiaEInvoiceSettings? Settings(CompanyData data) => ColombiaDocuments.Settings(data);

    // DIAN rejects a number past the range (FAD05c) or dated after the resolution ends (FAB08a), so both are caught before sending.
    private static void CheckResolution(CompanyData data, EInvoiceDocument document, DianDocumentKind kind, List<EInvoiceProblem> problems)
    {
        var type = kind == DianDocumentKind.Invoice ? DianResolutionKind.Invoice : DianResolutionKind.SupportDocument;
        var day = document.IssueDate.ToDateTime(TimeOnly.MinValue);
        if (ColombiaDocuments.ResolutionOf(data, type, document.Number, day) is not { } resolution)
        {
            problems.Add(Problem("ARGO-CO-RESOLUTION", NoResolution, NoResolutionStep, EInvoiceFieldTarget.Settings, "ColombiaResolutions"));
            return;
        }
        if (!resolution.Confirmed || resolution.Next == null)
            problems.Add(UnconfirmedProblem());
        var consecutive = long.Parse(ColombiaDocuments.Split(document.Number).Consecutive, System.Globalization.CultureInfo.InvariantCulture);
        if (consecutive < resolution.From || consecutive > resolution.To)
            problems.Add(Problem("ARGO-CO-RANGE", OutsideRange, NoResolutionStep, EInvoiceFieldTarget.Settings, "ColombiaResolutions"));
        if (day < resolution.ValidFrom.Date || day > resolution.ValidTo.Date)
            problems.Add(Problem("ARGO-CO-VALIDITY", OutsideValidity, NoResolutionStep, EInvoiceFieldTarget.Settings, "ColombiaResolutions"));
    }

    /// <summary>The problem a resolution read from Dataico gives until the business confirms its next number.</summary>
    internal static EInvoiceProblem UnconfirmedProblem() =>
        Problem("ARGO-CO-CONFIRM", Unconfirmed, UnconfirmedStep, EInvoiceFieldTarget.Settings, "ColombiaResolutions");

    private static void CheckCustomer(CompanyData data, EInvoiceDocument document, DianDocumentKind kind, List<EInvoiceProblem> problems)
    {
        var (invoice, note) = ColombiaDocuments.Origin(data, document);
        var customer = ColombiaDocuments.CustomerOf(data, invoice, note);
        if (customer == null)
        {
            problems.Add(Problem("ARGO-CO-CUSTOMER", CustomerMissing, CustomerStep, EInvoiceFieldTarget.Invoice, "Customer"));
            return;
        }
        var details = customer.EInvoicing;
        var abroad = Countries.Find(customer.Address.Country)?.Code is { Length: 2 } code && code != "CO";
        if (DianIds.Digits(customer.TaxNumber).Length == 0 && !abroad)
            problems.Add(Problem("ARGO-CO-CUSTOMER-ID", CustomerIdMissing, CustomerIdStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
        else if ((details?.ColombiaIdType ?? "31") == "31" && !abroad && DianIds.TypedCheckDigit(customer.TaxNumber) is { } dv && dv != DianIds.CheckDigit(customer.TaxNumber))
            problems.Add(Problem("ARGO-CO-CUSTOMER-DV", CustomerCheckDigit, CustomerCheckDigitStep, EInvoiceFieldTarget.Customer, "TaxNumber"));
        if (details?.ColombiaPersonType != "2" && string.IsNullOrWhiteSpace(customer.Email))
            problems.Add(Problem("FAK55", CustomerEmailMissing, CustomerEmailStep, EInvoiceFieldTarget.Customer, "Email"));
        if (kind != DianDocumentKind.Invoice && invoice?.EInvoice is not { Status: EInvoiceStatus.Accepted })
            problems.Add(Problem("ARGO-CO-ORIGINAL", NotValidated, NotValidatedStep, EInvoiceFieldTarget.Invoice, ""));
    }

    private static void CheckSeller(EInvoiceDocument document, List<EInvoiceProblem> problems)
    {
        if (DianIds.Digits(document.Seller.TaxRegistrationId).Length == 0)
            problems.Add(Problem("ARGO-CO-SELLER-ID", SellerIdMissing, SellerIdStep, EInvoiceFieldTarget.Invoice, "Supplier"));
    }

    private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name, int? line = null) => new()
    {
        Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = target, Name = name, LineIndex = line }
    };
}
