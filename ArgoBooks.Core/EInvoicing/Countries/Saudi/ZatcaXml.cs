using System.Globalization;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Model;

namespace ArgoBooks.Core.EInvoicing.Saudi;

/// <summary>A document's place in its unit's chain, and the time it is issued, which the writer puts in the XML.</summary>
public sealed class ZatcaChainFacts
{
    public required string Uuid { get; init; }
    public required long Counter { get; init; }
    public required string PreviousHash { get; init; }
    public required bool Simplified { get; init; }

    /// <summary>The date and time of issue in Saudi time, as cbc:IssueDate and cbc:IssueTime carry them.</summary>
    public required DateTime IssuedAt { get; init; }

    /// <summary>A credit or debit note's reason (KSA-10), in the words ZATCA lists.</summary>
    public string? Reason { get; init; }
}

/// <summary>Writes ZATCA's UBL 2.1 invoice, credit note and debit note, unsigned, as the XML implementation standard lays them out.</summary>
public static class ZatcaXml
{
    public static readonly XNamespace Inv = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    public static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    public static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    public static readonly XNamespace Ext = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";

    /// <summary>Stands where the QR code goes until the stamp fills it in; the QR is not part of the hash.</summary>
    public const string QrMarker = "ZATCA-QR";

    /// <summary>388 for an invoice, 381 for a credit note and 383 for a debit note, all in the Invoice root.</summary>
    public static string TypeCode(string typeCode) => typeCode switch
    {
        EInvoiceTypeCodes.CreditNote => "381",
        EInvoiceTypeCodes.DebitNote => "383",
        _ => "388"
    };

    /// <summary>KSA-2's seven flags: the subtype, then third party, nominal, export, summary and self-billed.</summary>
    public static string Subtype(EInvoiceDocument document, bool simplified) =>
        (simplified ? "02" : "01") + "00" + (!simplified && IsExport(document) ? "1" : "0") + "00";

    /// <summary>A tax invoice to a buyer abroad without a Saudi VAT number.</summary>
    public static bool IsExport(EInvoiceDocument document) =>
        document.Buyer.Address.CountryCode is { Length: > 0 } country && country != "SA" && Digits(document.Buyer.VatId) == null;

    public static string Write(EInvoiceDocument document, ZatcaChainFacts facts)
    {
        var sar = document.Currency == "SAR";
        var breakdown = Breakdown(document);
        var root = new XElement(Inv + "Invoice",
            new XAttribute(XNamespace.Xmlns + "cac", Cac.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "cbc", Cbc.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "ext", Ext.NamespaceName),
            new XElement(Cbc + "ProfileID", "reporting:1.0"),
            new XElement(Cbc + "ID", document.Number),
            new XElement(Cbc + "UUID", facts.Uuid),
            new XElement(Cbc + "IssueDate", facts.IssuedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new XElement(Cbc + "IssueTime", facts.IssuedAt.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
            new XElement(Cbc + "InvoiceTypeCode", new XAttribute("name", Subtype(document, facts.Simplified)), TypeCode(document.TypeCode)),
            document.Notes.Select(n => n.Text.Trim()).FirstOrDefault(n => n.Length > 0) is { } note ? new XElement(Cbc + "Note", Cut(note, 1000)) : null,
            new XElement(Cbc + "DocumentCurrencyCode", document.Currency),
            new XElement(Cbc + "TaxCurrencyCode", "SAR"),
            Text("OrderReference", document.OrderReference),
            document.PrecedingInvoices.Select(p => new XElement(Cac + "BillingReference",
                new XElement(Cac + "InvoiceDocumentReference", new XElement(Cbc + "ID", p.Number)))),
            Text("ContractDocumentReference", document.ContractReference),
            new XElement(Cac + "AdditionalDocumentReference",
                new XElement(Cbc + "ID", "ICV"),
                new XElement(Cbc + "UUID", facts.Counter.ToString(CultureInfo.InvariantCulture))),
            Attachment("PIH", facts.PreviousHash),
            Attachment("QR", QrMarker),
            new XElement(Cac + "Signature",
                new XElement(Cbc + "ID", "urn:oasis:names:specification:ubl:signature:Invoice"),
                new XElement(Cbc + "SignatureMethod", "urn:oasis:names:specification:ubl:dsig:enveloped:xades")),
            new XElement(Cac + "AccountingSupplierParty", Seller(document)),
            new XElement(Cac + "AccountingCustomerParty", Buyer(document)),
            new XElement(Cac + "Delivery",
                new XElement(Cbc + "ActualDeliveryDate", Date(document.Delivery?.Date ?? DateOnly.FromDateTime(facts.IssuedAt)))),
            PaymentMeans(document, facts.Reason),
            document.AllowancesCharges.Select(a => Charge(a, document.Currency, withTax: true)),
            new XElement(Cac + "TaxTotal",
                Money("TaxAmount", document.Totals.TaxTotal, document.Currency),
                breakdown.Select(b => new XElement(Cac + "TaxSubtotal",
                    Money("TaxableAmount", b.Taxable, document.Currency),
                    Money("TaxAmount", b.Tax, document.Currency),
                    Category(b.Category, b.Rate, b.Code, b.Reason)))),
            new XElement(Cac + "TaxTotal",
                Money("TaxAmount", sar ? document.Totals.TaxTotal : document.Totals.TaxTotalInTaxCurrency ?? 0m, "SAR")),
            new XElement(Cac + "LegalMonetaryTotal",
                Money("LineExtensionAmount", document.Totals.LineNetTotal, document.Currency),
                Money("TaxExclusiveAmount", document.Totals.TaxExclusive, document.Currency),
                Money("TaxInclusiveAmount", document.Totals.TaxInclusive, document.Currency),
                Money("AllowanceTotalAmount", document.Totals.AllowanceTotal, document.Currency),
                document.Totals.ChargeTotal != 0 ? Money("ChargeTotalAmount", document.Totals.ChargeTotal, document.Currency) : null,
                document.Totals.Prepaid != 0 ? Money("PrepaidAmount", document.Totals.Prepaid, document.Currency) : null,
                document.Totals.Rounding != 0 ? Money("PayableRoundingAmount", document.Totals.Rounding, document.Currency) : null,
                Money("PayableAmount", document.Totals.Payable, document.Currency)),
            document.Lines.Select((l, i) => Line(l, i, document.Currency)));

        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + root.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>One row per ZATCA category and rate: exports count as zero-rated, anything else without VAT as out of scope.</summary>
    public static IReadOnlyList<ZatcaVatRow> Breakdown(EInvoiceDocument document) =>
        document.VatBreakdown
            .GroupBy(r => (Category: ZatcaVatex.CategoryFor(r.Category), Rate: ZatcaVatex.CategoryFor(r.Category) == "S" ? r.Rate : 0m))
            .Select(g =>
            {
                var code = g.Select(r => ZatcaVatex.Find(r.ExemptionReasonCode)?.Code).FirstOrDefault(c => c != null);
                var reason = code == "VATEX-SA-OOS"
                    ? g.Select(r => r.ExemptionReason).FirstOrDefault(r => !string.IsNullOrWhiteSpace(r)) ?? "Not subject to VAT"
                    : ZatcaVatex.Find(code)?.English;
                return new ZatcaVatRow(g.Key.Category, g.Key.Rate, g.Sum(r => r.TaxableAmount), g.Sum(r => r.TaxAmount),
                    g.Key.Category == "S" ? null : code, g.Key.Category == "S" ? null : reason);
            })
            .ToList();

    /// <summary>A line's VAT (KSA-11): its net amount at its rate, rounded half up.</summary>
    public static decimal LineVat(EInvoiceLine line) =>
        ZatcaVatex.CategoryFor(line.VatCategory) == "S" ? Round(line.NetAmount * (line.VatRate ?? 0m) / 100m) : 0m;

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static string? Digits(string? value)
    {
        var digits = value == null ? string.Empty : new string(value.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 0 ? null : digits;
    }

    private static XElement Seller(EInvoiceDocument document)
    {
        var seller = document.Seller;
        var national = document.Country.Gulf?.Seller;
        return new XElement(Cac + "Party",
            seller.LegalRegistrationId is { Value.Length: > 0 } cr
                ? new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", "CRN"), cr.Value))
                : null,
            Address(seller.Address, national),
            new XElement(Cac + "PartyTaxScheme",
                new XElement(Cbc + "CompanyID", Digits(seller.VatId) ?? string.Empty),
                new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", "VAT"))),
            new XElement(Cac + "PartyLegalEntity", new XElement(Cbc + "RegistrationName", SellerName(document))));
    }

    /// <summary>The seller's name as the XML and QR code carry it: the Arabic legal name where the company has one.</summary>
    public static string SellerName(EInvoiceDocument document) =>
        document.Country.Gulf?.SellerNameArabic is { Length: > 0 } arabic ? arabic : document.Seller.Name;

    private static XElement? Buyer(EInvoiceDocument document)
    {
        var buyer = document.Buyer;
        if (string.IsNullOrWhiteSpace(buyer.Name) && string.IsNullOrWhiteSpace(buyer.Address.Line1))
            return null;
        var gulf = document.Country.Gulf;
        var vat = Digits(buyer.VatId);
        var otherId = vat == null ? OtherId(document) : null;
        return new XElement(Cac + "Party",
            otherId is { } id ? new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", id.Scheme), id.Value)) : null,
            string.IsNullOrWhiteSpace(buyer.Address.Line1) && string.IsNullOrWhiteSpace(buyer.Address.City) ? null : Address(buyer.Address, gulf?.Buyer),
            vat != null
                ? new XElement(Cac + "PartyTaxScheme",
                    new XElement(Cbc + "CompanyID", vat),
                    new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", "VAT")))
                : null,
            string.IsNullOrWhiteSpace(buyer.Name) ? null
                : new XElement(Cac + "PartyLegalEntity", new XElement(Cbc + "RegistrationName", gulf?.BuyerNameArabic is { Length: > 0 } arabic ? arabic : buyer.Name)));
    }

    /// <summary>The buyer's other ID (BT-46) with ZATCA's scheme, for a buyer without a VAT number (BR-KSA-81).</summary>
    public static (string Scheme, string Value)? OtherId(EInvoiceDocument document)
    {
        var buyer = document.Buyer;
        var value = buyer.LegalRegistrationId?.Value is { Length: > 0 } legal ? legal : buyer.TaxRegistrationId;
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var scheme = document.Country.Gulf?.BuyerIdScheme is { Length: > 0 } chosen ? chosen : "OTH";
        return (scheme, value.Trim());
    }

    private static XElement Address(EInvoiceAddress address, EInvoiceNationalAddress? national) =>
        new(Cac + "PostalAddress",
            Optional("StreetName", address.Line1),
            Optional("AdditionalStreetName", address.Line2),
            Optional("BuildingNumber", national?.BuildingNumber),
            Optional("PlotIdentification", national?.AdditionalNumber),
            Optional("CitySubdivisionName", national?.District),
            Optional("CityName", address.City),
            Optional("PostalZone", address.PostCode),
            Optional("CountrySubentity", address.Subdivision),
            new XElement(Cac + "Country", new XElement(Cbc + "IdentificationCode", string.IsNullOrEmpty(address.CountryCode) ? "SA" : address.CountryCode)));

    private static XElement PaymentMeans(EInvoiceDocument document, string? reason)
    {
        var payment = document.PaymentInstructions.FirstOrDefault();
        var iban = payment?.CreditTransfers.FirstOrDefault()?.AccountId;
        return new XElement(Cac + "PaymentMeans",
            new XElement(Cbc + "PaymentMeansCode", payment?.MeansCode ?? "1"),
            string.IsNullOrWhiteSpace(reason) ? null : new XElement(Cbc + "InstructionNote", Cut(reason.Trim(), 1000)),
            string.IsNullOrWhiteSpace(iban) ? null : new XElement(Cac + "PayeeFinancialAccount", new XElement(Cbc + "ID", iban)));
    }

    private static XElement Charge(EInvoiceAllowanceCharge charge, string currency, bool withTax) =>
        new(Cac + "AllowanceCharge",
            new XElement(Cbc + "ChargeIndicator", charge.IsCharge ? "true" : "false"),
            Optional("AllowanceChargeReasonCode", charge.ReasonCode),
            new XElement(Cbc + "AllowanceChargeReason", string.IsNullOrWhiteSpace(charge.Reason) ? (charge.IsCharge ? "Charge" : "Discount") : charge.Reason.Trim()),
            Money("Amount", charge.Amount, currency),
            charge.BaseAmount is { } baseAmount ? Money("BaseAmount", baseAmount, currency) : null,
            withTax ? Category(ZatcaVatex.CategoryFor(charge.VatCategory ?? "S"), ZatcaVatex.CategoryFor(charge.VatCategory ?? "S") == "S" ? charge.VatRate ?? 0m : 0m, null, null) : null);

    private static XElement Category(string category, decimal rate, string? code, string? reason) =>
        new(Cac + "TaxCategory",
            new XElement(Cbc + "ID", category),
            new XElement(Cbc + "Percent", Percent(rate)),
            Optional("TaxExemptionReasonCode", code),
            Optional("TaxExemptionReason", reason),
            new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", "VAT")));

    private static XElement Line(EInvoiceLine line, int index, string currency)
    {
        var vat = LineVat(line);
        var category = ZatcaVatex.CategoryFor(line.VatCategory);
        return new XElement(Cac + "InvoiceLine",
            new XElement(Cbc + "ID", (index + 1).ToString(CultureInfo.InvariantCulture)),
            new XElement(Cbc + "InvoicedQuantity", new XAttribute("unitCode", string.IsNullOrWhiteSpace(line.UnitCode) ? "C62" : line.UnitCode),
                Quantity(line.Quantity)),
            Money("LineExtensionAmount", line.NetAmount, currency),
            line.AllowancesCharges.Select(a => Charge(a, currency, withTax: false)),
            new XElement(Cac + "TaxTotal",
                Money("TaxAmount", vat, currency),
                Money("RoundingAmount", Round(line.NetAmount + vat), currency)),
            new XElement(Cac + "Item",
                new XElement(Cbc + "Name", Cut(string.IsNullOrWhiteSpace(line.Name) ? "Item" : line.Name.Trim(), 1000)),
                new XElement(Cac + "ClassifiedTaxCategory",
                    new XElement(Cbc + "ID", category),
                    new XElement(Cbc + "Percent", Percent(category == "S" ? line.VatRate ?? 0m : 0m)),
                    new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", "VAT")))),
            new XElement(Cac + "Price",
                new XElement(Cbc + "PriceAmount", new XAttribute("currencyID", currency), Quantity(line.NetPrice)),
                line.BaseQuantity is { } baseQuantity && baseQuantity != 1m
                    ? new XElement(Cbc + "BaseQuantity", new XAttribute("unitCode", line.BaseQuantityUnitCode ?? line.UnitCode), Quantity(baseQuantity))
                    : null,
                line.PriceDiscount is > 0 && line.GrossPrice is { } gross
                    ? new XElement(Cac + "AllowanceCharge",
                        new XElement(Cbc + "ChargeIndicator", "false"),
                        new XElement(Cbc + "AllowanceChargeReason", "discount"),
                        new XElement(Cbc + "Amount", new XAttribute("currencyID", currency), Quantity(line.PriceDiscount.Value)),
                        new XElement(Cbc + "BaseAmount", new XAttribute("currencyID", currency), Quantity(gross)))
                    : null));
    }

    private static XElement Attachment(string id, string value) =>
        new(Cac + "AdditionalDocumentReference",
            new XElement(Cbc + "ID", id),
            new XElement(Cac + "Attachment",
                new XElement(Cbc + "EmbeddedDocumentBinaryObject", new XAttribute("mimeCode", "text/plain"), value)));

    private static XElement? Text(string element, string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : new XElement(Cac + element, new XElement(Cbc + "ID", Cut(id.Trim(), 127)));

    private static XElement? Optional(string name, string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : new XElement(Cbc + name, value.Trim());

    private static XElement Money(string name, decimal amount, string currency) =>
        new(Cbc + name, new XAttribute("currencyID", currency), Round(amount).ToString("0.00", CultureInfo.InvariantCulture));

    private static string Percent(decimal rate) => Round(rate).ToString("0.00", CultureInfo.InvariantCulture);

    private static string Quantity(decimal value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];
}

/// <summary>One row of the VAT breakdown as ZATCA takes it.</summary>
public sealed record ZatcaVatRow(string Category, decimal Rate, decimal Taxable, decimal Tax, string? Code, string? Reason);
