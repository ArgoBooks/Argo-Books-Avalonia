using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>CFDI 4.0's rules that Argo can check before Facturapi and the SAT see the document.</summary>
public static class MexicoChecks
{
    public static IReadOnlyList<EInvoiceProblem> Run(CompanyData data, EInvoiceDocument document)
    {
        var kind = MexicoDocuments.KindOf(data, document);
        if (kind is CfdiKind.Cancellation or CfdiKind.PaymentComplement)
            return [];

        var problems = new List<EInvoiceProblem>(document.BuildProblems);
        void Fail(string code, string meaning, string step, EInvoiceFieldTarget target, string name, int? line = null)
        {
            if (!problems.Any(p => p.Code == code && p.Field?.LineIndex == line))
                problems.Add(Problem(code, meaning, step, target, name, line));
        }

        var settings = CfdiPayload.Settings(data);
        var companyRfc = CfdiPayload.Rfc(EInvoiceSettingsDraft.HomeRegistration(data)?.Number);
        var issuedOn = document.IssueDate;
        if (!CfdiPayload.IsRfc(companyRfc))
            Fail("ARGO-MX-COMPANY-RFC", CompanyRfcWrong, CompanyRfcStep, EInvoiceFieldTarget.Settings, "SalesTaxRegistrations");
        if (string.IsNullOrWhiteSpace(settings?.LegalName))
            Fail("ARGO-MX-LEGAL-NAME", LegalNameMissing, LegalNameStep, EInvoiceFieldTarget.Settings, "MexicoLegalName");
        if (CfdiPayload.IsRfc(companyRfc) && !SatCatalogs.RegimenesFor(companyRfc, issuedOn).Any(r => r.Code == settings?.RegimenFiscal?.Trim()))
            Fail("ARGO-MX-COMPANY-REGIMEN", CompanyRegimenWrong, CompanyRegimenStep, EInvoiceFieldTarget.Settings, "MexicoRegimen");
        if (!IsPostalCode(settings?.PostalCode))
            Fail("ARGO-MX-COMPANY-POSTAL-CODE", CompanyPostalCodeWrong, CompanyPostalCodeStep, EInvoiceFieldTarget.Settings, "MexicoPostalCode");
        CheckKey(data, settings, Fail);

        var (invoice, note) = CfdiPayload.Origin(data, document);
        var customer = CfdiPayload.CustomerOf(data, invoice, note);
        var credit = kind == CfdiKind.CreditNote;
        if (customer != null)
        {
            var receiver = CfdiPayload.Receiver(data, document, customer);
            if (receiver.IsNamed)
            {
                if (!CfdiPayload.IsRfc(receiver.Rfc))
                    Fail("ARGO-MX-CUSTOMER-RFC", CustomerRfcWrong, CustomerRfcStep, EInvoiceFieldTarget.Customer, "TaxNumber");
                else if (!SatCatalogs.RegimenesFor(receiver.Rfc, issuedOn).Any(r => r.Code == receiver.Regimen))
                    Fail("ARGO-MX-CUSTOMER-REGIMEN", CustomerRegimenWrong, CustomerRegimenStep, EInvoiceFieldTarget.Customer, "MexicoRegimenFiscal");
                else if (!SatCatalogs.UsesFor(receiver.Regimen).Any(u => u.Code == CfdiPayload.Use(receiver, invoice?.EInvoiceDetails, customer, credit)))
                    Fail("ARGO-MX-USE", UseNotAllowed, UseStep, EInvoiceFieldTarget.Invoice, "MexicoUsoCfdi");
                if (!IsPostalCode(receiver.PostalCode))
                    Fail("ARGO-MX-CUSTOMER-POSTAL-CODE", CustomerPostalCodeWrong, CustomerPostalCodeStep, EInvoiceFieldTarget.Customer, "MexicoPostalCode");
            }
        }

        if (!credit)
            CheckPayment(invoice?.EInvoiceDetails, Fail);

        if (document.Currency != "MXN" && (document.TaxCurrency != "MXN" || document.TaxCurrencyRate is not > 0)
            && !problems.Any(p => p.Code == EInvoiceRules.RateMissing))
            Fail("ARGO-MX-EXCHANGE-RATE", ExchangeRateMissing, ExchangeRateStep, EInvoiceFieldTarget.Invoice, "ExchangeRate");

        var (series, folio) = CfdiPayload.Numbering(document.Number);
        if (folio == null || series?.Length > 25)
            Fail("ARGO-MX-FOLIO", NumberWrong, NumberStep, EInvoiceFieldTarget.Settings, "Numbering");

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(EInvoiceIssuer.Clock.GetUtcNow(), TimeZoneInfo.Local).DateTime);
        if (issuedOn > today)
            Fail("ARGO-MX-DATE-FUTURE", DateFuture, DateFutureStep, EInvoiceFieldTarget.Invoice, "IssueDate");
        else if (issuedOn < today.AddDays(-2))
            Fail("ARGO-MX-DATE-OLD", DateOld, DateOldStep, EInvoiceFieldTarget.Invoice, "IssueDate");

        var items = invoice?.LineItems;
        for (var i = 0; i < document.Lines.Count; i++)
        {
            var line = document.Lines[i];
            if (line.Quantity <= 0 || line.NetPrice < 0)
                Fail("ARGO-MX-LINE-AMOUNT", LineAmountWrong, LineAmountStep, EInvoiceFieldTarget.Line, "Quantity", i);
            // A line typed in without a product goes as 01010101, the SAT's key for what its catalogue lacks, so only a product without its key is stopped.
            if (!credit && note == null && CfdiPayload.ProductKeyOf(line) == null && items?.ElementAtOrDefault(i)?.ProductId is { Length: > 0 })
                Fail("ARGO-MX-PRODUCT-KEY", ProductKeyMissing, ProductKeyStep, EInvoiceFieldTarget.Product, "SatProductKey", i);
        }

        return problems;
    }

    private static void CheckKey(CompanyData data, MexicoEInvoiceSettings? settings, Action<string, string, string, EInvoiceFieldTarget, string, int?> fail)
    {
        var key = data.Settings.EInvoicing?.Credentials.FacturapiKey?.Trim();
        if (string.IsNullOrEmpty(key))
            fail("ARGO-MX-KEY", KeyMissing, KeyStep, EInvoiceFieldTarget.Settings, "FacturapiKey", null);
        else if (FacturapiClient.IsUserKey(key))
            fail("ARGO-MX-USER-KEY", UserKey, UserKeyStep, EInvoiceFieldTarget.Settings, "FacturapiKey", null);
        else if (!FacturapiClient.IsTestKey(key) && !FacturapiClient.IsLiveKey(key))
            fail("ARGO-MX-KEY", KeyMissing, KeyStep, EInvoiceFieldTarget.Settings, "FacturapiKey", null);
        else if (FacturapiClient.IsLiveKey(key) != (settings?.Environment == EInvoiceEnvironment.Production))
            fail("ARGO-MX-KEY-MODE", KeyModeWrong, KeyModeStep, EInvoiceFieldTarget.Settings, "FacturapiKey", null);
    }

    private static void CheckPayment(Details.InvoiceEInvoiceDetails? details, Action<string, string, string, EInvoiceFieldTarget, string, int?> fail)
    {
        var method = CfdiPayload.PaymentMethod(details);
        var form = details?.MexicoFormaPago?.Trim();
        if (SatCatalogs.PaymentMethodName(method) == null)
            fail("ARGO-MX-PAYMENT-METHOD", PaymentMethodWrong, PaymentMethodStep, EInvoiceFieldTarget.Invoice, "MexicoMetodoPago", null);
        else if (method == SatCatalogs.PaidLater && form is { Length: > 0 } && form != SatCatalogs.NotYetKnown)
            fail("ARGO-MX-PPD-FORM", PaidLaterForm, PaidLaterFormStep, EInvoiceFieldTarget.Invoice, "MexicoFormaPago", null);
        else if (method == SatCatalogs.PaidInOne && form == SatCatalogs.NotYetKnown)
            fail("ARGO-MX-PUE-FORM", PaidInOneForm, PaidInOneFormStep, EInvoiceFieldTarget.Invoice, "MexicoFormaPago", null);
        else if (method == SatCatalogs.PaidInOne && SatCatalogs.PaymentFormName(form) == null)
            fail("ARGO-MX-PAYMENT-FORM", PaymentFormMissing, PaymentFormStep, EInvoiceFieldTarget.Invoice, "MexicoFormaPago", null);
    }

    private static bool IsPostalCode(string? value) => value?.Trim() is { Length: 5 } code && code.All(char.IsAsciiDigit);

    private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string name, int? line) => new()
    {
        Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = target, Name = name, LineIndex = line }
    };

    // The problem texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string CompanyRfcWrong = "Your RFC is missing or isn't in the SAT's form.";
    public const string CompanyRfcStep = "In Sales tax settings, enter your RFC as your Constancia de Situación Fiscal gives it: 12 characters for a company, 13 for a person.";
    public const string LegalNameMissing = "Your legal name for CFDI is missing.";
    public const string LegalNameStep = "In Settings, E-invoicing, enter your name as your Constancia de Situación Fiscal gives it, without S.A. de C.V. or a similar company type.";
    public const string CompanyRegimenWrong = "Your régimen fiscal doesn't fit your RFC.";
    public const string CompanyRegimenStep = "In Settings, E-invoicing, choose the régimen your Constancia de Situación Fiscal gives.";
    public const string CompanyPostalCodeWrong = "Your fiscal postal code needs 5 digits.";
    public const string CompanyPostalCodeStep = "In Settings, E-invoicing, enter the postal code of the fiscal address on your Constancia de Situación Fiscal.";
    public const string KeyMissing = "There is no Facturapi key to stamp with.";
    public const string KeyStep = "In Settings, E-invoicing, paste your organization's test or live key from Facturapi and connect.";
    public const string UserKey = "The Facturapi key is your account's user key, which can't stamp invoices.";
    public const string UserKeyStep = "In Settings, E-invoicing, paste the organization's own test or live key instead.";
    public const string KeyModeWrong = "The Facturapi key is for the other mode: a test key while e-invoicing is live, or a live key while it is in test mode.";
    public const string KeyModeStep = "In Settings, E-invoicing, paste the key for the mode you use and connect again.";
    public const string CustomerRfcWrong = "The customer's RFC isn't in the SAT's form.";
    public const string CustomerRfcStep = "Enter the customer's RFC as their Constancia de Situación Fiscal gives it: 12 characters for a company, 13 for a person.";
    public const string CustomerRegimenWrong = "The customer's régimen fiscal is missing or doesn't fit their RFC.";
    public const string CustomerRegimenStep = "In the customer's e-invoicing details, choose the régimen their Constancia de Situación Fiscal gives.";
    public const string CustomerPostalCodeWrong = "The customer's fiscal postal code needs 5 digits.";
    public const string CustomerPostalCodeStep = "In the customer's e-invoicing details, enter the postal code their Constancia de Situación Fiscal gives.";
    public const string UseNotAllowed = "The SAT doesn't allow this CFDI use for the customer's régimen.";
    public const string UseStep = "On the invoice, choose one of the uses the list offers for this customer.";
    public const string PaymentMethodWrong = "The invoice's payment method isn't PUE or PPD.";
    public const string PaymentMethodStep = "On the invoice, choose whether it is paid in full (PUE) or later (PPD).";
    public const string PaidLaterForm = "An invoice paid later (PPD) takes forma de pago 99, Por definir.";
    public const string PaidLaterFormStep = "On the invoice, choose forma de pago 99, or mark it as paid in full (PUE).";
    public const string PaidInOneForm = "An invoice paid in full (PUE) needs the forma de pago it was paid with, not 99.";
    public const string PaidInOneFormStep = "On the invoice, choose how it was paid, or mark it as paid later (PPD).";
    public const string PaymentFormMissing = "The invoice doesn't say how it was paid.";
    public const string PaymentFormStep = "On the invoice, choose the forma de pago.";
    public const string ExchangeRateMissing = "An invoice in another currency needs the exchange rate to pesos for its date.";
    public const string ExchangeRateStep = "Add the exchange rate to MXN for the invoice date, or issue the invoice in MXN.";
    public const string NumberWrong = "The invoice number has to end in digits, which become the CFDI's folio, with at most 25 characters of series before them.";
    public const string NumberStep = "In Settings, E-invoicing, use a numbering pattern that ends in the number, such as A-0001.";
    public const string DateFuture = "Facturapi doesn't stamp an invoice dated in the future.";
    public const string DateFutureStep = "Change the invoice date to today.";
    public const string DateOld = "Facturapi only stamps an invoice dated within the last 72 hours.";
    public const string DateOldStep = "Change the invoice date to today, then issue it again.";
    public const string LineAmountWrong = "A line has no quantity or a price below zero, which a CFDI can't carry.";
    public const string LineAmountStep = "Give the line a quantity above zero and a positive price. To take money off, add a discount or issue a credit note.";
    public const string ProductKeyMissing = "A line's product has no SAT product key (clave de producto o servicio).";
    public const string ProductKeyStep = "Open the product and pick its SAT product key.";
}
