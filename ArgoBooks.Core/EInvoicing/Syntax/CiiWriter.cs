using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Model;
using static ArgoBooks.Core.EInvoicing.Syntax.EInvoiceXml;

namespace ArgoBooks.Core.EInvoicing.Syntax;

/// <summary>The UN/CEFACT Cross Industry Invoice D16B namespaces EN 16931 uses (CEN/TS 16931-3-3).</summary>
internal static class Cii
{
    public static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    public static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    public static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
    public static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
}

/// <summary>Writes an EN 16931 document as a CII D16B CrossIndustryInvoice, the XML that XRechnung CII and ZUGFeRD carry.</summary>
public static partial class CiiWriter
{
    private static readonly XNamespace Ram = Cii.Ram;
    private static readonly XNamespace Udt = Cii.Udt;

    [GeneratedRegex("^[A-Z]{2}[0-9]{2}[A-Z0-9]{8,30}$")]
    private static partial Regex Iban();

    public static byte[] Write(EInvoiceDocument document, EInvoiceProfile profile) => Save(ToXml(document, profile));

    /// <summary>BT-8 in CII takes UNTDID 2475 (5, 29, 72) where the model keeps UNTDID 2005 (3, 35, 432), per CEN/TS 16931-3-3.</summary>
    public static string? DueDateTypeCode(string? taxPointCode) => taxPointCode?.Trim() switch
    {
        "3" => "5",
        "35" => "29",
        "432" => "72",
        var other => other
    };

    /// <summary>The model's UNTDID 2005 code for a CII DueDateTypeCode.</summary>
    public static string? TaxPointDateCode(string? dueDateTypeCode) => dueDateTypeCode?.Trim() switch
    {
        "5" => "3",
        "29" => "35",
        "72" => "432",
        var other => other
    };

    public static XDocument ToXml(EInvoiceDocument d, EInvoiceProfile profile)
    {
        if (profile == EInvoiceProfile.HrCius)
            throw new ArgumentException("HR-CIUS is defined for UBL only.", nameof(profile));

        var process = d.BusinessProcess ?? EInvoiceProfiles.BusinessProcess(profile);
        var notes = d.Notes.Select(n => Note(n.SubjectCode, n.Text)).ToList();
        if (!string.IsNullOrWhiteSpace(d.CorrectionReason))
            notes.Add(Note("ACD", d.CorrectionReason));

        var root = new XElement(Cii.Rsm + "CrossIndustryInvoice",
            new XAttribute(XNamespace.Xmlns + "rsm", Cii.Rsm),
            new XAttribute(XNamespace.Xmlns + "ram", Ram),
            new XAttribute(XNamespace.Xmlns + "qdt", Cii.Qdt),
            new XAttribute(XNamespace.Xmlns + "udt", Udt),
            new XElement(Cii.Rsm + "ExchangedDocumentContext",
                Group(Ram + "BusinessProcessSpecifiedDocumentContextParameter", Text(Ram + "ID", process)),
                new XElement(Ram + "GuidelineSpecifiedDocumentContextParameter", new XElement(Ram + "ID", EInvoiceProfiles.SpecificationId(profile)))),
            new XElement(Cii.Rsm + "ExchangedDocument",
                Text(Ram + "ID", d.Number),
                Text(Ram + "TypeCode", d.TypeCode),
                DateTime(Ram + "IssueDateTime", d.IssueDate),
                notes),
            new XElement(Cii.Rsm + "SupplyChainTradeTransaction",
                d.Lines.Select(Line),
                Agreement(d),
                Delivery(d),
                Settlement(d, profile)));

        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    private static XElement Note(string? subject, string text) =>
        new(Ram + "IncludedNote", new XElement(Ram + "Content", text.Trim()), Text(Ram + "SubjectCode", subject));

    private static XElement DateTime(XName name, DateOnly date) =>
        new(name, new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), Date102(date)));

    private static XElement? DateTime(XName name, DateOnly? date) => date is { } value ? DateTime(name, value) : null;

    private static XElement Indicator(bool value) => new(Ram + "ChargeIndicator", new XElement(Udt + "Indicator", value ? "true" : "false"));

    private static XElement? Period(EInvoicePeriod? period) => period == null ? null : Group(Ram + "BillingSpecifiedPeriod",
        DateTime(Ram + "StartDateTime", period.Start), DateTime(Ram + "EndDateTime", period.End));

    private static XElement? Address(EInvoiceAddress? a) => a == null ? null : Group(Ram + "PostalTradeAddress",
        Text(Ram + "PostcodeCode", a.PostCode),
        Text(Ram + "LineOne", a.Line1),
        Text(Ram + "LineTwo", a.Line2),
        Text(Ram + "LineThree", a.Line3),
        Text(Ram + "CityName", a.City),
        Text(Ram + "CountryID", a.CountryCode),
        Text(Ram + "CountrySubDivisionName", a.Subdivision));

    private static IEnumerable<XElement?> Identifiers(IEnumerable<EInvoiceId> ids) =>
        ids.Where(i => i.Scheme != "SEPA").Select(i => i.Scheme == null ? Text(Ram + "ID", i.Value) : Text(Ram + "GlobalID", i.Value, Attribute("schemeID", i.Scheme)));

    private static XElement Party(XName name, EInvoiceParty p, bool seller) => new(name,
        Identifiers(p.Identifiers),
        Text(Ram + "Name", p.Name),
        seller ? Text(Ram + "Description", p.AdditionalLegalInfo) : null,
        Group(Ram + "SpecifiedLegalOrganization",
            Text(Ram + "ID", p.LegalRegistrationId?.Value, Attribute("schemeID", p.LegalRegistrationId?.Scheme)),
            Text(Ram + "TradingBusinessName", p.TradingName)),
        p.Contact is { } c
            ? Group(Ram + "DefinedTradeContact",
                Text(Ram + "PersonName", c.Name),
                Group(Ram + "TelephoneUniversalCommunication", Text(Ram + "CompleteNumber", c.Phone)),
                Group(Ram + "EmailURIUniversalCommunication", Text(Ram + "URIID", c.Email)))
            : null,
        Address(p.Address),
        Group(Ram + "URIUniversalCommunication", Text(Ram + "URIID", p.ElectronicAddress?.Value, Attribute("schemeID", p.ElectronicAddress?.Scheme))),
        Group(Ram + "SpecifiedTaxRegistration", Text(Ram + "ID", p.VatId, new XAttribute("schemeID", "VA"))),
        seller ? Group(Ram + "SpecifiedTaxRegistration", Text(Ram + "ID", p.TaxRegistrationId, new XAttribute("schemeID", "FC"))) : null);

    private static XElement Agreement(EInvoiceDocument d) => new(Ram + "ApplicableHeaderTradeAgreement",
        Text(Ram + "BuyerReference", d.BuyerReference),
        Party(Ram + "SellerTradeParty", d.Seller, seller: true),
        Party(Ram + "BuyerTradeParty", d.Buyer, seller: false),
        d.SellerTaxRepresentative is { } rep
            ? new XElement(Ram + "SellerTaxRepresentativeTradeParty",
                Text(Ram + "Name", rep.Name),
                Address(rep.Address),
                Group(Ram + "SpecifiedTaxRegistration", Text(Ram + "ID", rep.VatId, new XAttribute("schemeID", "VA"))))
            : null,
        Group(Ram + "SellerOrderReferencedDocument", Text(Ram + "IssuerAssignedID", d.SalesOrderReference)),
        Group(Ram + "BuyerOrderReferencedDocument", Text(Ram + "IssuerAssignedID", d.OrderReference)),
        Group(Ram + "ContractReferencedDocument", Text(Ram + "IssuerAssignedID", d.ContractReference)),
        d.Attachments.Select(a => new XElement(Ram + "AdditionalReferencedDocument",
            Text(Ram + "IssuerAssignedID", a.Id),
            Text(Ram + "URIID", a.ExternalUri),
            new XElement(Ram + "TypeCode", "916"),
            Text(Ram + "Name", a.Description),
            a.Content is { } content
                ? new XElement(Ram + "AttachmentBinaryObject", Attribute("mimeCode", a.MimeCode), Attribute("filename", a.FileName), Convert.ToBase64String(content))
                : null)),
        Group(Ram + "SpecifiedProcuringProject", Text(Ram + "ID", d.ProjectReference), string.IsNullOrWhiteSpace(d.ProjectReference) ? null : new XElement(Ram + "Name", "Project reference")));

    private static XElement Delivery(EInvoiceDocument d) => new(Ram + "ApplicableHeaderTradeDelivery",
        d.Delivery is { } delivery
            ? Group(Ram + "ShipToTradeParty",
                delivery.LocationId is { } location ? Identifiers([location]) : null,
                Text(Ram + "Name", delivery.PartyName),
                Address(delivery.Address))
            : null,
        d.Delivery?.Date is { } date ? new XElement(Ram + "ActualDeliverySupplyChainEvent", DateTime(Ram + "OccurrenceDateTime", date)) : null);

    private static XElement Settlement(EInvoiceDocument d, EInvoiceProfile profile)
    {
        var t = d.Totals;
        var creditor = d.Seller.Identifiers.Concat(d.Payee?.Identifiers ?? []).FirstOrDefault(i => i.Scheme == "SEPA")?.Value;
        var first = d.PaymentInstructions.FirstOrDefault();
        var mandate = d.PaymentInstructions.Select(p => p.DirectDebitMandate).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));
        var allowances = d.AllowancesCharges.Any(a => !a.IsCharge);
        var charges = d.AllowancesCharges.Any(a => a.IsCharge);

        return new XElement(Ram + "ApplicableHeaderTradeSettlement",
            Text(Ram + "CreditorReferenceID", creditor),
            Text(Ram + "PaymentReference", first?.RemittanceInformation),
            Text(Ram + "TaxCurrencyCode", d.TaxCurrency),
            Text(Ram + "InvoiceCurrencyCode", d.Currency),
            d.Payee is { } payee
                ? new XElement(Ram + "PayeeTradeParty",
                    Identifiers(payee.Identifiers),
                    Text(Ram + "Name", payee.Name),
                    Group(Ram + "SpecifiedLegalOrganization", Text(Ram + "ID", payee.LegalRegistrationId?.Value, Attribute("schemeID", payee.LegalRegistrationId?.Scheme))))
                : null,
            d.PaymentInstructions.SelectMany(PaymentMeans),
            d.VatBreakdown.Select(v => new XElement(Ram + "ApplicableTradeTax",
                new XElement(Ram + "CalculatedAmount", Amount(v.TaxAmount)),
                new XElement(Ram + "TypeCode", "VAT"),
                Text(Ram + "ExemptionReason", v.ExemptionReason),
                new XElement(Ram + "BasisAmount", Amount(v.TaxableAmount)),
                new XElement(Ram + "CategoryCode", v.Category),
                Text(Ram + "ExemptionReasonCode", v.ExemptionReasonCode),
                d.TaxPointDate is { } taxPoint ? new XElement(Ram + "TaxPointDate", new XElement(Udt + "DateString", new XAttribute("format", "102"), Date102(taxPoint))) : null,
                Text(Ram + "DueDateTypeCode", DueDateTypeCode(d.TaxPointDateCode)),
                v.Category == EInvoiceVatCategories.OutOfScope && profile != EInvoiceProfile.XRechnung ? null : new XElement(Ram + "RateApplicablePercent", Percent(v.Rate)))),
            Period(d.InvoicePeriod),
            d.AllowancesCharges.Select(a => AllowanceCharge(a, withCategory: true)),
            Group(Ram + "SpecifiedTradePaymentTerms",
                Text(Ram + "Description", d.PaymentTerms),
                DateTime(Ram + "DueDateDateTime", d.DueDate),
                Text(Ram + "DirectDebitMandateID", mandate)),
            new XElement(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation",
                new XElement(Ram + "LineTotalAmount", Amount(t.LineNetTotal)),
                charges ? new XElement(Ram + "ChargeTotalAmount", Amount(t.ChargeTotal)) : null,
                allowances ? new XElement(Ram + "AllowanceTotalAmount", Amount(t.AllowanceTotal)) : null,
                new XElement(Ram + "TaxBasisTotalAmount", Amount(t.TaxExclusive)),
                new XElement(Ram + "TaxTotalAmount", new XAttribute("currencyID", d.Currency), Amount(t.TaxTotal)),
                !string.IsNullOrWhiteSpace(d.TaxCurrency) && t.TaxTotalInTaxCurrency is { } converted
                    ? new XElement(Ram + "TaxTotalAmount", new XAttribute("currencyID", d.TaxCurrency!), Amount(converted))
                    : null,
                t.Rounding != 0 ? new XElement(Ram + "RoundingAmount", Amount(t.Rounding)) : null,
                new XElement(Ram + "GrandTotalAmount", Amount(t.TaxInclusive)),
                t.Prepaid != 0 ? new XElement(Ram + "TotalPrepaidAmount", Amount(t.Prepaid)) : null,
                new XElement(Ram + "DuePayableAmount", Amount(t.Payable))),
            d.PrecedingInvoices.Select(p => new XElement(Ram + "InvoiceReferencedDocument",
                Text(Ram + "IssuerAssignedID", p.Number),
                p.IssueDate is { } issued
                    ? new XElement(Ram + "FormattedIssueDateTime", new XElement(Cii.Qdt + "DateTimeString", new XAttribute("format", "102"), Date102(issued)))
                    : null)),
            Group(Ram + "ReceivableSpecifiedTradeAccountingAccount", Text(Ram + "ID", d.BuyerAccountingReference)));
    }

    private static IEnumerable<XElement> PaymentMeans(EInvoicePaymentInstruction p)
    {
        var accounts = p.CreditTransfers.Count == 0 ? [null] : p.CreditTransfers.Cast<EInvoiceCreditTransfer?>().ToList();
        foreach (var account in accounts)
        {
            var iban = account != null && Iban().IsMatch(account.AccountId.Replace(" ", "", StringComparison.Ordinal));
            yield return new XElement(Ram + "SpecifiedTradeSettlementPaymentMeans",
                Text(Ram + "TypeCode", p.MeansCode),
                Text(Ram + "Information", p.MeansText),
                Group(Ram + "ApplicableTradeSettlementFinancialCard", Text(Ram + "ID", p.CardLastDigits)),
                Group(Ram + "PayerPartyDebtorFinancialAccount", Text(Ram + "IBANID", p.DebitedAccount)),
                account == null ? null : new XElement(Ram + "PayeePartyCreditorFinancialAccount",
                    iban ? Text(Ram + "IBANID", account.AccountId) : null,
                    Text(Ram + "AccountName", account.AccountName),
                    iban ? null : Text(Ram + "ProprietaryID", account.AccountId)),
                account == null ? null : Group(Ram + "PayeeSpecifiedCreditorFinancialInstitution", Text(Ram + "BICID", account.ProviderId)));
        }
    }

    private static XElement AllowanceCharge(EInvoiceAllowanceCharge a, bool withCategory) => new(Ram + "SpecifiedTradeAllowanceCharge",
        Indicator(a.IsCharge),
        a.Percent is { } percent ? new XElement(Ram + "CalculationPercent", Percent(percent)) : null,
        a.BaseAmount is { } baseAmount ? new XElement(Ram + "BasisAmount", Amount(baseAmount)) : null,
        new XElement(Ram + "ActualAmount", Amount(a.Amount)),
        Text(Ram + "ReasonCode", a.ReasonCode),
        Text(Ram + "Reason", a.Reason),
        withCategory
            ? new XElement(Ram + "CategoryTradeTax",
                new XElement(Ram + "TypeCode", "VAT"),
                new XElement(Ram + "CategoryCode", a.VatCategory ?? EInvoiceVatCategories.Standard),
                a.VatRate is { } rate ? new XElement(Ram + "RateApplicablePercent", Percent(rate)) : null)
            : null);

    private static XElement Line(EInvoiceLine l) => new(Ram + "IncludedSupplyChainTradeLineItem",
        new XElement(Ram + "AssociatedDocumentLineDocument",
            Text(Ram + "LineID", l.Id),
            Group(Ram + "IncludedNote", Text(Ram + "Content", l.Note))),
        new XElement(Ram + "SpecifiedTradeProduct",
            Text(Ram + "GlobalID", l.StandardItemId?.Value, Attribute("schemeID", l.StandardItemId?.Scheme)),
            Text(Ram + "SellerAssignedID", l.SellerItemId),
            Text(Ram + "BuyerAssignedID", l.BuyerItemId),
            Text(Ram + "Name", l.Name),
            Text(Ram + "Description", l.Description),
            l.Attributes.Select(a => new XElement(Ram + "ApplicableProductCharacteristic", new XElement(Ram + "Description", a.Name), new XElement(Ram + "Value", a.Value))),
            l.Classifications.Select(c => new XElement(Ram + "DesignatedProductClassification", new XElement(Ram + "ClassCode", Attribute("listID", c.Scheme), c.Value))),
            Group(Ram + "OriginTradeCountry", Text(Ram + "ID", l.OriginCountry))),
        new XElement(Ram + "SpecifiedLineTradeAgreement",
            Group(Ram + "BuyerOrderReferencedDocument", Text(Ram + "LineID", l.OrderLineReference)),
            l.GrossPrice is { } gross
                ? new XElement(Ram + "GrossPriceProductTradePrice",
                    new XElement(Ram + "ChargeAmount", Price(gross)),
                    l.BaseQuantity is { } grossBase ? new XElement(Ram + "BasisQuantity", Attribute("unitCode", l.BaseQuantityUnitCode ?? l.UnitCode), Quantity(grossBase)) : null,
                    l.PriceDiscount is { } discount
                        ? new XElement(Ram + "AppliedTradeAllowanceCharge", Indicator(false), new XElement(Ram + "ActualAmount", Price(discount)))
                        : null)
                : null,
            new XElement(Ram + "NetPriceProductTradePrice",
                new XElement(Ram + "ChargeAmount", Price(l.NetPrice)),
                l.BaseQuantity is { } netBase ? new XElement(Ram + "BasisQuantity", Attribute("unitCode", l.BaseQuantityUnitCode ?? l.UnitCode), Quantity(netBase)) : null)),
        new XElement(Ram + "SpecifiedLineTradeDelivery",
            new XElement(Ram + "BilledQuantity", new XAttribute("unitCode", l.UnitCode), Quantity(l.Quantity))),
        new XElement(Ram + "SpecifiedLineTradeSettlement",
            new XElement(Ram + "ApplicableTradeTax",
                new XElement(Ram + "TypeCode", "VAT"),
                new XElement(Ram + "CategoryCode", l.VatCategory),
                l.VatRate is { } rate ? new XElement(Ram + "RateApplicablePercent", Percent(rate)) : null),
            Period(l.Period),
            l.AllowancesCharges.Select(a => AllowanceCharge(a, withCategory: false)),
            new XElement(Ram + "SpecifiedTradeSettlementLineMonetarySummation", new XElement(Ram + "LineTotalAmount", Amount(l.NetAmount))),
            l.ObjectId is { } objectId && !string.IsNullOrWhiteSpace(objectId.Value)
                ? new XElement(Ram + "AdditionalReferencedDocument", new XElement(Ram + "IssuerAssignedID", objectId.Value), new XElement(Ram + "TypeCode", "130"),
                    Text(Ram + "ReferenceTypeCode", objectId.Scheme))
                : null,
            Group(Ram + "ReceivableSpecifiedTradeAccountingAccount", Text(Ram + "ID", l.AccountingCost))));
}
