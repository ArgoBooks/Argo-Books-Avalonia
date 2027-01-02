using System.Globalization;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Syntax;
using static ArgoBooks.Core.EInvoicing.Syntax.EInvoiceXml;

namespace ArgoBooks.Core.EInvoicing.Emirati;

/// <summary>What a PINT AE file carries beyond the shared document: its UUID, the eight flags and how each party is registered.</summary>
public sealed class PintAeFacts
{
    public required string Uuid { get; init; }

    /// <summary>BTAE-02, eight 1s and 0s.</summary>
    public string Flags { get; init; } = "00000000";

    /// <summary>False for a business not registered for VAT, which issues commercial invoices (480) and credit notes (81).</summary>
    public bool SellerHasVat { get; init; } = true;

    public UaeRegistrationType SellerRegistration { get; init; } = UaeRegistrationType.TradeLicence;
    public string? SellerIssuingAuthority { get; init; }
    public UaeRegistrationType? BuyerRegistration { get; init; }
    public string? BuyerIssuingAuthority { get; init; }

    /// <summary>BTAE-03 on a credit note.</summary>
    public string? CreditReason { get; init; }

    /// <summary>G, S or B for each line, in the document's order.</summary>
    public IReadOnlyList<string> ItemTypes { get; init; } = [];
}

/// <summary>
/// Writes PINT AE 1.0.5, the UAE's Peppol invoice: the shared UBL 2.1 writer's EN 16931 document with the UAE's identifiers,
/// transaction flags, registrations, emirates, AED amounts and item types put in their schema places.
/// </summary>
public static class PintAeWriter
{
    public const string ProfileId = "urn:peppol:bis:billing";
    public const string CommercialInvoice = "480";
    public const string CommercialCreditNote = "81";
    public const string AedTotalCode = "aedtotal-incl-vat";

    private static readonly XNamespace Cac = Ubl.Cac;
    private static readonly XNamespace Cbc = Ubl.Cbc;

    private static readonly string[] InvoiceOrder =
    [
        "UBLExtensions", "UBLVersionID", "CustomizationID", "ProfileID", "ProfileExecutionID", "ID", "CopyIndicator", "UUID", "IssueDate", "IssueTime",
        "DueDate", "InvoiceTypeCode", "Note", "TaxPointDate", "DocumentCurrencyCode", "TaxCurrencyCode", "PricingCurrencyCode", "PaymentCurrencyCode",
        "PaymentAlternativeCurrencyCode", "AccountingCostCode", "AccountingCost", "LineCountNumeric", "BuyerReference", "InvoicePeriod", "OrderReference",
        "BillingReference", "DespatchDocumentReference", "ReceiptDocumentReference", "StatementDocumentReference", "OriginatorDocumentReference",
        "ContractDocumentReference", "AdditionalDocumentReference", "ProjectReference", "Signature", "AccountingSupplierParty", "AccountingCustomerParty",
        "PayeeParty", "BuyerCustomerParty", "SellerSupplierParty", "TaxRepresentativeParty", "Delivery", "DeliveryTerms", "PaymentMeans", "PaymentTerms",
        "PrepaidPayment", "AllowanceCharge", "TaxExchangeRate", "PricingExchangeRate", "PaymentExchangeRate", "PaymentAlternativeExchangeRate", "TaxTotal",
        "WithholdingTaxTotal", "LegalMonetaryTotal", "InvoiceLine"
    ];

    private static readonly string[] CreditNoteOrder =
    [
        "UBLExtensions", "UBLVersionID", "CustomizationID", "ProfileID", "ProfileExecutionID", "ID", "CopyIndicator", "UUID", "IssueDate", "IssueTime",
        "TaxPointDate", "CreditNoteTypeCode", "Note", "DocumentCurrencyCode", "TaxCurrencyCode", "PricingCurrencyCode", "PaymentCurrencyCode",
        "PaymentAlternativeCurrencyCode", "AccountingCostCode", "AccountingCost", "LineCountNumeric", "BuyerReference", "InvoicePeriod", "DiscrepancyResponse",
        "OrderReference", "BillingReference", "DespatchDocumentReference", "ReceiptDocumentReference", "ContractDocumentReference", "AdditionalDocumentReference",
        "StatementDocumentReference", "OriginatorDocumentReference", "Signature", "AccountingSupplierParty", "AccountingCustomerParty", "PayeeParty",
        "BuyerCustomerParty", "SellerSupplierParty", "TaxRepresentativeParty", "Delivery", "DeliveryTerms", "PaymentMeans", "PaymentTerms",
        "TaxExchangeRate", "PricingExchangeRate", "PaymentExchangeRate", "PaymentAlternativeExchangeRate", "AllowanceCharge", "TaxTotal", "LegalMonetaryTotal",
        "CreditNoteLine"
    ];

    private static readonly string[] LineOrder =
    [
        "ID", "UUID", "Note", "InvoicedQuantity", "CreditedQuantity", "LineExtensionAmount", "TaxPointDate", "AccountingCostCode", "AccountingCost",
        "PaymentPurposeCode", "FreeOfChargeIndicator", "InvoicePeriod", "OrderLineReference", "DespatchLineReference", "ReceiptLineReference",
        "BillingReference", "DocumentReference", "PricingReference", "OriginatorParty", "Delivery", "PaymentTerms", "AllowanceCharge", "TaxTotal",
        "WithholdingTaxTotal", "Item", "Price", "DeliveryTerms", "SubInvoiceLine", "ItemPriceExtension"
    ];

    private static readonly string[] ItemOrder =
    [
        "Description", "PackQuantity", "PackSizeNumeric", "CatalogueIndicator", "Name", "HazardousRiskIndicator", "AdditionalInformation", "Keyword",
        "BrandName", "ModelName", "BuyersItemIdentification", "SellersItemIdentification", "ManufacturersItemIdentification", "StandardItemIdentification",
        "CatalogueItemIdentification", "AdditionalItemIdentification", "CatalogueDocumentReference", "ItemSpecificationDocumentReference", "OriginCountry",
        "CommodityClassification", "TransactionConditions", "HazardousItem", "ClassifiedTaxCategory", "AdditionalItemProperty"
    ];

    public static byte[] Write(EInvoiceDocument document, PintAeFacts facts) => Save(ToXml(document, facts));

    public static XDocument ToXml(EInvoiceDocument d, PintAeFacts facts)
    {
        var xml = UblWriter.ToXml(d, EInvoiceProfile.PeppolBis);
        var root = xml.Root!;
        var credit = root.Name.LocalName == "CreditNote";
        var order = credit ? CreditNoteOrder : InvoiceOrder;
        var aed = d.Currency.Trim() == UaeFacts.Currency;

        root.Element(Cbc + "CustomizationID")!.Value = UaeFacts.CustomizationId;
        root.Element(Cbc + "ProfileID")!.Value = ProfileId;
        Insert(root, new XElement(Cbc + "ProfileExecutionID", facts.Flags), order);
        Insert(root, new XElement(Cbc + "UUID", facts.Uuid), order);
        root.Element(Cbc + (credit ? "CreditNoteTypeCode" : "InvoiceTypeCode"))!.Value = TypeCode(credit, facts.SellerHasVat);

        if (credit && facts.CreditReason is { Length: > 0 } reason)
            Insert(root, new XElement(Cac + "DiscrepancyResponse",
                new XElement(Cbc + "ResponseCode", reason),
                Text(Cbc + "Description", UaeFacts.CreditReasons.FirstOrDefault(r => r.Code == reason)?.Name)), order);

        if (!aed && d.TaxCurrencyRate is { } rate)
        {
            var totalInAed = Round(d.Totals.TaxInclusive * rate);
            Insert(root, new XElement(Cac + "AdditionalDocumentReference",
                new XElement(Cbc + "ID", AedTotalCode),
                new XElement(Cbc + "DocumentTypeCode", AedTotalCode),
                new XElement(Cbc + "DocumentDescription", Amount(totalInAed))), order, after: true);
            Insert(root, new XElement(Cac + "TaxExchangeRate",
                new XElement(Cbc + "SourceCurrencyCode", d.Currency.Trim()),
                new XElement(Cbc + "TargetCurrencyCode", UaeFacts.Currency),
                new XElement(Cbc + "CalculationRate", Math.Round(rate, 6, MidpointRounding.AwayFromZero).ToString("0.######", CultureInfo.InvariantCulture)),
                new XElement(Cbc + "MathematicOperatorCode", "Multiply")), order);
        }

        Party(root.Element(Cac + "AccountingSupplierParty")?.Element(Cac + "Party"), facts.SellerRegistration, facts.SellerIssuingAuthority);
        Party(root.Element(Cac + "AccountingCustomerParty")?.Element(Cac + "Party"), facts.BuyerRegistration, facts.BuyerIssuingAuthority);

        // A supply in a free trade zone names its beneficiary (BTAE-01), which is the buyer's TIN.
        if (facts.Flags.Length == 8 && facts.Flags[0] == '1' && UaeFacts.Tin(d.Buyer.VatId ?? d.Buyer.TaxRegistrationId) is { } beneficiary)
            Insert(root, new XElement(Cac + "BuyerCustomerParty", new XElement(Cac + "Party",
                new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", UaeFacts.Scheme), beneficiary)))), order);

        var lines = root.Elements(Cac + (credit ? "CreditNoteLine" : "InvoiceLine")).ToList();
        for (var i = 0; i < lines.Count && i < d.Lines.Count; i++)
            Line(lines[i], d.Lines[i], ItemType(facts, d.Lines[i], i), aed ? 1m : d.TaxCurrencyRate ?? 1m);

        return xml;
    }

    public static string TypeCode(bool credit, bool sellerHasVat) => (credit, sellerHasVat) switch
    {
        (true, true) => EInvoiceTypeCodes.CreditNote,
        (true, false) => CommercialCreditNote,
        (false, true) => EInvoiceTypeCodes.Invoice,
        _ => CommercialInvoice
    };

    /// <summary>A line's VAT as PINT AE reads it: the net amount at the line's rate, to two decimals.</summary>
    public static decimal LineVat(EInvoiceLine line) => Round(line.NetAmount * (line.VatRate ?? 0m) / 100m);

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static string ItemType(PintAeFacts facts, EInvoiceLine line, int index)
    {
        var position = int.TryParse(line.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id >= 1 ? id - 1 : index;
        var type = position < facts.ItemTypes.Count ? facts.ItemTypes[position] : index < facts.ItemTypes.Count ? facts.ItemTypes[index] : null;
        return type is "G" or "S" or "B" ? type : "S";
    }

    /// <summary>The TRN without the country prefix the shared model adds, the registration's type and its issuer.</summary>
    private static void Party(XElement? party, UaeRegistrationType? type, string? authority)
    {
        if (party == null)
            return;
        foreach (var taxId in party.Elements(Cac + "PartyTaxScheme").Select(s => s.Element(Cbc + "CompanyID")).OfType<XElement>())
            taxId.Value = Digits(taxId.Value);
        if (party.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "CompanyID") is { } legal && type is { } kind)
        {
            legal.SetAttributeValue("schemeID", null);
            legal.SetAttributeValue("schemeAgencyID", UaeFacts.RegistrationCode(kind));
            if (kind == UaeRegistrationType.TradeLicence && !string.IsNullOrWhiteSpace(authority))
                legal.SetAttributeValue("schemeAgencyName", authority.Trim());
        }
    }

    private static void Line(XElement line, EInvoiceLine model, string itemType, decimal rate)
    {
        if (line.Element(Cac + "Item") is { } item)
            Insert(item, new XElement(Cac + "CommodityClassification", new XElement(Cbc + "CommodityCode", itemType)), ItemOrder, after: true);
        var vat = LineVat(model);
        var vatInAed = Round(vat * rate);
        var payableInAed = Round((model.NetAmount + vat) * rate);
        Insert(line, new XElement(Cac + "ItemPriceExtension",
            new XElement(Cbc + "Amount", new XAttribute("currencyID", UaeFacts.Currency), Amount(payableInAed)),
            new XElement(Cac + "TaxTotal", new XElement(Cbc + "TaxAmount", new XAttribute("currencyID", UaeFacts.Currency), Amount(vatInAed)))), LineOrder);
    }

    /// <summary>Puts an element where the schema's sequence places it: after the last present sibling that comes before it, or after others of its own name.</summary>
    private static void Insert(XElement parent, XElement child, IReadOnlyList<string> order, bool after = false)
    {
        var place = IndexOf(order, child.Name.LocalName);
        var anchor = parent.Elements().LastOrDefault(e => IndexOf(order, e.Name.LocalName) is var i && (i < place || after && i == place));
        if (anchor != null)
            anchor.AddAfterSelf(child);
        else
            parent.AddFirst(child);
    }

    private static int IndexOf(IReadOnlyList<string> order, string name)
    {
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i] == name)
                return i;
        }
        return int.MaxValue;
    }

    private static string Digits(string value) => new(value.Where(char.IsAsciiDigit).ToArray());
}
