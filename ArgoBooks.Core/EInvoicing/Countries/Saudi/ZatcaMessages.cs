using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Saudi;

/// <summary>What ZATCA's rule codes mean for the owner, and where in Argo each is put right.</summary>
public static class ZatcaMessages
{
    private sealed record Known(string Meaning, string Step, EInvoiceFieldTarget Target, string Field);

    private static readonly Dictionary<string, Known> Rules = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BR-KSA-63"] = new(BuyerAddress, BuyerAddressStep, EInvoiceFieldTarget.Customer, nameof(CustomerEInvoiceDetails.BuildingNumber)),
        ["BR-KSA-10"] = new(BuyerAddress, BuyerAddressStep, EInvoiceFieldTarget.Customer, "Address"),
        ["BR-KSA-67"] = new(BuyerPostalCode, BuyerPostalCodeStep, EInvoiceFieldTarget.Customer, "ZipCode"),
        ["BR-KSA-42"] = new(BuyerName, BuyerNameStep, EInvoiceFieldTarget.Customer, "Name"),
        ["BR-KSA-44"] = new(BuyerVat, BuyerVatStep, EInvoiceFieldTarget.Customer, "TaxNumber"),
        ["BR-KSA-81"] = new(BuyerId, BuyerIdStep, EInvoiceFieldTarget.Customer, nameof(CustomerEInvoiceDetails.SaudiIdScheme)),
        ["BR-KSA-14"] = new(BuyerId, BuyerIdStep, EInvoiceFieldTarget.Customer, nameof(CustomerEInvoiceDetails.SaudiIdScheme)),
        ["BR-KSA-37"] = new(SellerAddress, SellerAddressStep, EInvoiceFieldTarget.Settings, nameof(CompanyEInvoiceIdentity.BuildingNumber)),
        ["BR-KSA-09"] = new(SellerAddress, SellerAddressStep, EInvoiceFieldTarget.Settings, nameof(CompanyEInvoiceIdentity.District)),
        ["BR-KSA-66"] = new(SellerPostalCode, SellerAddressStep, EInvoiceFieldTarget.Settings, "PostalCode"),
        ["BR-KSA-39"] = new(SellerVat, SellerVatStep, EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"),
        ["BR-KSA-40"] = new(SellerVat, SellerVatStep, EInvoiceFieldTarget.Settings, "SalesTaxRegistrations"),
        ["BR-KSA-08"] = new(SellerCr, SellerCrStep, EInvoiceFieldTarget.Settings, nameof(CompanyEInvoiceIdentity.LegalRegistrationId)),
        ["BR-KSA-15"] = new(SupplyDate, SupplyDateStep, EInvoiceFieldTarget.Invoice, "SupplyDate"),
        ["BR-KSA-04"] = new(IssueDate, IssueDateStep, EInvoiceFieldTarget.Invoice, "IssueDate"),
        ["BR-KSA-17"] = new(Reason, ReasonStep, EInvoiceFieldTarget.Invoice, "Reason"),
        ["BR-KSA-56"] = new(Reference, ReasonStep, EInvoiceFieldTarget.Invoice, ""),
        ["BR-KSA-69"] = new(Exemption, ExemptionStep, EInvoiceFieldTarget.TaxCode, ""),
        ["BR-KSA-83"] = new(Exemption, ExemptionStep, EInvoiceFieldTarget.TaxCode, "")
    };

    /// <summary>A rejection or warning ZATCA sent, in the owner's words, with ZATCA's own words kept beside them.</summary>
    public static EInvoiceProblem Problem(ZatcaMessage message)
    {
        var code = string.IsNullOrWhiteSpace(message.Code) ? "ZATCA" : message.Code.Trim();
        var known = Rules.GetValueOrDefault(code);
        return new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.TaxSystem,
            Code = code,
            SystemText = message.Message,
            Meaning = known?.Meaning ?? Unknown,
            WhatToDo = [known?.Step ?? UnknownStep],
            Field = known == null ? null : new EInvoiceFieldRef { Target = known.Target, Name = known.Field }
        };
    }

    // The texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string BuyerAddress = "A tax invoice to a Saudi business carries the customer's full national address: street, building number, district, city and postal code.";
    public const string BuyerAddressStep = "Open the customer and fill in their national address. The building number has 4 digits.";
    public const string BuyerPostalCode = "The customer's postal code needs 5 digits.";
    public const string BuyerPostalCodeStep = "Open the customer and correct the postal code.";
    public const string BuyerName = "A tax invoice needs the customer's name.";
    public const string BuyerNameStep = "Open the customer and fill in the name.";
    public const string BuyerVat = "The customer's VAT number needs 15 digits, starting and ending with 3.";
    public const string BuyerVatStep = "Open the customer and correct the VAT number, or clear it if they aren't registered.";
    public const string BuyerId = "A customer without a VAT number needs another ID on a tax invoice, such as a commercial registration.";
    public const string BuyerIdStep = "Open the customer, choose the kind of ID and fill in its number.";
    public const string SellerAddress = "Your national address is missing its building number or district.";
    public const string SellerAddressStep = "In Settings, E-invoicing, fill in your building number, district and additional number.";
    public const string SellerPostalCode = "Your postal code needs 5 digits.";
    public const string SellerVat = "Your VAT number needs 15 digits, starting and ending with 3.";
    public const string SellerVatStep = "In Sales tax settings, correct your VAT number.";
    public const string SellerCr = "Your commercial registration number is missing.";
    public const string SellerCrStep = "In Settings, E-invoicing, fill in your CR number.";
    public const string SupplyDate = "A tax invoice needs the date of supply.";
    public const string SupplyDateStep = "Open the invoice and fill in the supply date.";
    public const string IssueDate = "ZATCA takes invoices dated today or earlier.";
    public const string IssueDateStep = "Check the invoice date.";
    public const string Reason = "A credit or debit note needs one of ZATCA's reasons.";
    public const string ReasonStep = "Choose the reason in the correction window.";
    public const string Reference = "A credit or debit note needs the number of the invoice it corrects.";
    public const string Exemption = "A zero-rated, exempt or out-of-scope line needs ZATCA's reason code.";
    public const string ExemptionStep = "Open the tax code and choose ZATCA's reason, such as VATEX-SA-32 for an export of goods.";
    public const string Unknown = "ZATCA's checks stopped this document.";
    public const string UnknownStep = "Fix what ZATCA names, then send the document again.";
}
