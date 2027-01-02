using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Model;
using static ArgoBooks.Core.EInvoicing.Syntax.EInvoiceXml;

namespace ArgoBooks.Core.EInvoicing.Syntax;

/// <summary>The UBL 2.1 namespaces EN 16931 uses (CEN/TS 16931-3-2), and the Croatian extension's.</summary>
internal static class Ubl
{
    public static readonly XNamespace Invoice = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    public static readonly XNamespace CreditNote = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
    public static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    public static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    public static readonly XNamespace Ext = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";
    public static readonly XNamespace HrExt = "urn:mfin.gov.hr:schema:xsd:HRExtensionAggregateComponents-1";

    /// <summary>The Croatian category names of supplies outside the tax base, which HRFISK20Data has to carry.</summary>
    public static readonly HashSet<string> CroatianOutOfBase = ["HR:POVNAK", "HR:PP", "HR:PPMV", "HR:N"];
}

/// <summary>Writes an EN 16931 document as a UBL 2.1 Invoice, or a CreditNote when its type code is a credit note's.</summary>
public static class UblWriter
{
    private static readonly XNamespace Cac = Ubl.Cac;
    private static readonly XNamespace Cbc = Ubl.Cbc;

    public static byte[] Write(EInvoiceDocument document, EInvoiceProfile profile) => Save(ToXml(document, profile));

    public static XDocument ToXml(EInvoiceDocument d, EInvoiceProfile profile)
    {
        var credit = EInvoiceCodeLists.CreditNoteTypes.Contains(d.TypeCode.Trim());
        var croatia = profile == EInvoiceProfile.HrCius;
        var root = credit ? Ubl.CreditNote : Ubl.Invoice;
        var currency = d.Currency.Trim();
        var process = d.BusinessProcess ?? (croatia ? d.Country.Croatia?.ProcessType ?? "P1" : EInvoiceProfiles.BusinessProcess(profile));
        XAttribute Cur() => new("currencyID", currency);

        var notes = d.Notes.Select(n => Text(Cbc + "Note", Has(n.SubjectCode) ? $"#{n.SubjectCode!.Trim()}#{n.Text.Trim()}" : n.Text)).ToList();
        if (Has(d.CorrectionReason))
            notes.Add(Text(Cbc + "Note", "#ACD#" + d.CorrectionReason!.Trim()));

        var element = new XElement(root + (credit ? "CreditNote" : "Invoice"),
            new XAttribute(XNamespace.Xmlns + "cac", Cac),
            new XAttribute(XNamespace.Xmlns + "cbc", Cbc),
            croatia ? new XAttribute(XNamespace.Xmlns + "ext", Ubl.Ext) : null,
            croatia ? new XAttribute(XNamespace.Xmlns + "hrextac", Ubl.HrExt) : null,
            croatia ? CroatianExtension(d, Cur) : null,
            Text(Cbc + "CustomizationID", EInvoiceProfiles.SpecificationId(profile)),
            Text(Cbc + "ProfileID", process),
            Text(Cbc + "ID", d.Number),
            profile == EInvoiceProfile.PintSg && d.Country.Singapore?.Uuid is { } uuid ? Text(Cbc + "UUID", uuid) : null,
            Text(Cbc + "IssueDate", Date(d.IssueDate)),
            croatia && d.IssueTime is { } time ? Text(Cbc + "IssueTime", Time(time)) : null,
            !credit && d.DueDate is { } due ? Text(Cbc + "DueDate", Date(due)) : null,
            credit ? DateText(Cbc + "TaxPointDate", d.TaxPointDate) : null,
            Text(Cbc + (credit ? "CreditNoteTypeCode" : "InvoiceTypeCode"), d.TypeCode),
            notes,
            credit ? null : DateText(Cbc + "TaxPointDate", d.TaxPointDate),
            Text(Cbc + "DocumentCurrencyCode", currency),
            Text(Cbc + "TaxCurrencyCode", d.TaxCurrency),
            Text(Cbc + "AccountingCost", d.BuyerAccountingReference),
            Text(Cbc + "BuyerReference", d.BuyerReference),
            Period(d.InvoicePeriod, d.TaxPointDateCode),
            Group(Cac + "OrderReference", Text(Cbc + "ID", d.OrderReference ?? (Has(d.SalesOrderReference) ? "NA" : null)), Text(Cbc + "SalesOrderID", d.SalesOrderReference)),
            d.PrecedingInvoices.Select(p => Group(Cac + "BillingReference",
                Group(Cac + "InvoiceDocumentReference", Text(Cbc + "ID", p.Number), DateText(Cbc + "IssueDate", p.IssueDate)))),
            Group(Cac + "ContractDocumentReference", Text(Cbc + "ID", d.ContractReference)),
            d.Attachments.Select(Attachment),
            credit && Has(d.ProjectReference)
                ? new XElement(Cac + "AdditionalDocumentReference", Text(Cbc + "ID", d.ProjectReference), Text(Cbc + "DocumentTypeCode", "50"))
                : null,
            credit ? null : Group(Cac + "ProjectReference", Text(Cbc + "ID", d.ProjectReference)),
            new XElement(Cac + "AccountingSupplierParty", Party(d.Seller, seller: true, croatia),
                croatia ? Group(Cac + "SellerContact", Text(Cbc + "ID", d.Country.Croatia?.OperatorOib), Text(Cbc + "Name", d.Country.Croatia?.OperatorMark)) : null),
            new XElement(Cac + "AccountingCustomerParty", Party(d.Buyer, seller: false, croatia)),
            d.Payee is { } payee
                ? Group(Cac + "PayeeParty",
                    payee.Identifiers.Select(i => Group(Cac + "PartyIdentification", Text(Cbc + "ID", i.Value, Attribute("schemeID", i.Scheme)))),
                    Group(Cac + "PartyName", Text(Cbc + "Name", payee.Name)),
                    Group(Cac + "PartyLegalEntity", Text(Cbc + "CompanyID", payee.LegalRegistrationId?.Value, Attribute("schemeID", payee.LegalRegistrationId?.Scheme))))
                : null,
            d.SellerTaxRepresentative is { } rep
                ? Group(Cac + "TaxRepresentativeParty",
                    Group(Cac + "PartyName", Text(Cbc + "Name", rep.Name)),
                    Address(Cac + "PostalAddress", rep.Address),
                    TaxScheme(rep.VatId, "VAT"))
                : null,
            Delivery(d.Delivery),
            Payments(d, credit),
            Group(Cac + "PaymentTerms", Text(Cbc + "Note", d.PaymentTerms)),
            d.AllowancesCharges.Select(a => AllowanceCharge(a, Cur, withCategory: true, croatia)),
            new XElement(Cac + "TaxTotal",
                new XElement(Cbc + "TaxAmount", Cur(), Amount(d.Totals.TaxTotal)),
                d.VatBreakdown.Select(v => new XElement(Cac + "TaxSubtotal",
                    new XElement(Cbc + "TaxableAmount", Cur(), Amount(v.TaxableAmount)),
                    new XElement(Cbc + "TaxAmount", Cur(), Amount(v.TaxAmount)),
                    TaxCategory(Cac + "TaxCategory", v.Category, BreakdownRate(v, profile), null, v.ExemptionReasonCode, v.ExemptionReason)))),
            Has(d.TaxCurrency) && d.Totals.TaxTotalInTaxCurrency is { } converted
                ? new XElement(Cac + "TaxTotal", new XElement(Cbc + "TaxAmount", new XAttribute("currencyID", d.TaxCurrency!.Trim()), Amount(converted)))
                : null,
            Totals(d, Cur),
            d.Lines.Select(l => Line(d, l, credit, croatia, Cur)));

        return new XDocument(new XDeclaration("1.0", "UTF-8", null), element);
    }

    private static bool Has(string? value) => !string.IsNullOrWhiteSpace(value);

    private static XElement? DateText(XName name, DateOnly? date) => date is { } value ? new XElement(name, Date(value)) : null;

    /// <summary>BT-119 as written: none for a sale not subject to VAT, except under XRechnung, whose BR-DE-14 asks for it.</summary>
    private static decimal? BreakdownRate(EInvoiceVatBreakdown row, EInvoiceProfile profile) =>
        row.Category.Trim() == EInvoiceVatCategories.OutOfScope && profile != EInvoiceProfile.XRechnung ? null : row.Rate;

    private static XElement? Period(EInvoicePeriod? period, string? descriptionCode) =>
        Group(Cac + "InvoicePeriod", DateText(Cbc + "StartDate", period?.Start), DateText(Cbc + "EndDate", period?.End), Text(Cbc + "DescriptionCode", descriptionCode));

    private static XElement Attachment(EInvoiceAttachment a) => new(Cac + "AdditionalDocumentReference",
        Text(Cbc + "ID", a.Id),
        Text(Cbc + "DocumentDescription", a.Description),
        Group(Cac + "Attachment",
            a.Content is { } content
                ? new XElement(Cbc + "EmbeddedDocumentBinaryObject", Attribute("mimeCode", a.MimeCode), Attribute("filename", a.FileName), Convert.ToBase64String(content))
                : null,
            Group(Cac + "ExternalReference", Text(Cbc + "URI", a.ExternalUri))));

    private static XElement Party(EInvoiceParty p, bool seller, bool croatia) => new(Cac + "Party",
        Text(Cbc + "EndpointID", p.ElectronicAddress?.Value, Attribute("schemeID", p.ElectronicAddress?.Scheme)),
        p.Identifiers.Select(i => Group(Cac + "PartyIdentification", Text(Cbc + "ID", i.Value, Attribute("schemeID", i.Scheme)))),
        Group(Cac + "PartyName", Text(Cbc + "Name", p.TradingName)),
        Address(Cac + "PostalAddress", p.Address),
        TaxScheme(p.VatId, "VAT"),
        seller ? TaxScheme(p.TaxRegistrationId, croatia ? "FRE" : "FC") : null,
        new XElement(Cac + "PartyLegalEntity",
            Text(Cbc + "RegistrationName", p.Name),
            Text(Cbc + "CompanyID", p.LegalRegistrationId?.Value, Attribute("schemeID", p.LegalRegistrationId?.Scheme)),
            seller ? Text(Cbc + "CompanyLegalForm", p.AdditionalLegalInfo) : null),
        croatia && seller ? null : Group(Cac + "Contact", Text(Cbc + "Name", p.Contact?.Name), Text(Cbc + "Telephone", p.Contact?.Phone), Text(Cbc + "ElectronicMail", p.Contact?.Email)));

    private static XElement? TaxScheme(string? companyId, string scheme) =>
        Has(companyId) ? new XElement(Cac + "PartyTaxScheme", Text(Cbc + "CompanyID", companyId), new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", scheme))) : null;

    internal static XElement? Address(XName name, EInvoiceAddress? a) => a == null ? null : Group(name,
        Text(Cbc + "StreetName", a.Line1),
        Text(Cbc + "AdditionalStreetName", a.Line2),
        Text(Cbc + "CityName", a.City),
        Text(Cbc + "PostalZone", a.PostCode),
        Text(Cbc + "CountrySubentity", a.Subdivision),
        Group(Cac + "AddressLine", Text(Cbc + "Line", a.Line3)),
        Group(Cac + "Country", Text(Cbc + "IdentificationCode", a.CountryCode)));

    private static XElement? Delivery(EInvoiceDelivery? delivery) => delivery == null ? null : Group(Cac + "Delivery",
        DateText(Cbc + "ActualDeliveryDate", delivery.Date),
        Group(Cac + "DeliveryLocation", Text(Cbc + "ID", delivery.LocationId?.Value, Attribute("schemeID", delivery.LocationId?.Scheme)),
            Address(Cac + "Address", delivery.Address)),
        Group(Cac + "DeliveryParty", Group(Cac + "PartyName", Text(Cbc + "Name", delivery.PartyName))));

    private static IEnumerable<XElement> Payments(EInvoiceDocument d, bool credit)
    {
        var dueHere = credit && d.DueDate != null;
        foreach (var p in d.PaymentInstructions)
        {
            var accounts = p.CreditTransfers.Count == 0 ? [null] : p.CreditTransfers.Cast<EInvoiceCreditTransfer?>().ToList();
            foreach (var account in accounts)
            {
                yield return new XElement(Cac + "PaymentMeans",
                    Text(Cbc + "PaymentMeansCode", p.MeansCode, Attribute("name", p.MeansText)),
                    dueHere ? DateText(Cbc + "PaymentDueDate", d.DueDate) : null,
                    Text(Cbc + "PaymentID", p.RemittanceInformation),
                    Group(Cac + "CardAccount", Text(Cbc + "PrimaryAccountNumberID", p.CardLastDigits), Has(p.CardLastDigits) ? new XElement(Cbc + "NetworkID", "NA") : null),
                    account == null ? null : Group(Cac + "PayeeFinancialAccount",
                        Text(Cbc + "ID", account.AccountId),
                        Text(Cbc + "Name", account.AccountName),
                        Group(Cac + "FinancialInstitutionBranch", Text(Cbc + "ID", account.ProviderId))),
                    Group(Cac + "PaymentMandate", Text(Cbc + "ID", p.DirectDebitMandate), Group(Cac + "PayerFinancialAccount", Text(Cbc + "ID", p.DebitedAccount))));
            }

            dueHere = false;
        }

        if (dueHere)
            yield return new XElement(Cac + "PaymentMeans", new XElement(Cbc + "PaymentMeansCode", "1"), DateText(Cbc + "PaymentDueDate", d.DueDate));
    }

    private static XElement AllowanceCharge(EInvoiceAllowanceCharge a, Func<XAttribute> cur, bool withCategory, bool croatia) => new(Cac + "AllowanceCharge",
        new XElement(Cbc + "ChargeIndicator", a.IsCharge ? "true" : "false"),
        Text(Cbc + "AllowanceChargeReasonCode", a.ReasonCode),
        Text(Cbc + "AllowanceChargeReason", a.Reason),
        a.Percent is { } percent ? new XElement(Cbc + "MultiplierFactorNumeric", Percent(percent)) : null,
        new XElement(Cbc + "Amount", cur(), Amount(a.Amount)),
        a.BaseAmount is { } baseAmount ? new XElement(Cbc + "BaseAmount", cur(), Amount(baseAmount)) : null,
        withCategory ? TaxCategory(Cac + "TaxCategory", a.VatCategory ?? EInvoiceVatCategories.Standard, a.VatRate, croatia ? a.VatCategoryName : null, null, null) : null);

    private static XElement TaxCategory(XName name, string category, decimal? rate, string? categoryName, string? reasonCode, string? reason) => new(name,
        new XElement(Cbc + "ID", category.Trim()),
        Text(Cbc + "Name", categoryName),
        rate is { } r ? new XElement(Cbc + "Percent", Percent(r)) : null,
        Text(Cbc + "TaxExemptionReasonCode", reasonCode),
        Text(Cbc + "TaxExemptionReason", reason),
        new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", "VAT")));

    private static XElement Totals(EInvoiceDocument d, Func<XAttribute> cur)
    {
        var t = d.Totals;
        var allowances = d.AllowancesCharges.Any(a => !a.IsCharge);
        var charges = d.AllowancesCharges.Any(a => a.IsCharge);
        return new XElement(Cac + "LegalMonetaryTotal",
            new XElement(Cbc + "LineExtensionAmount", cur(), Amount(t.LineNetTotal)),
            new XElement(Cbc + "TaxExclusiveAmount", cur(), Amount(t.TaxExclusive)),
            new XElement(Cbc + "TaxInclusiveAmount", cur(), Amount(t.TaxInclusive)),
            allowances ? new XElement(Cbc + "AllowanceTotalAmount", cur(), Amount(t.AllowanceTotal)) : null,
            charges ? new XElement(Cbc + "ChargeTotalAmount", cur(), Amount(t.ChargeTotal)) : null,
            t.Prepaid != 0 ? new XElement(Cbc + "PrepaidAmount", cur(), Amount(t.Prepaid)) : null,
            t.Rounding != 0 ? new XElement(Cbc + "PayableRoundingAmount", cur(), Amount(t.Rounding)) : null,
            new XElement(Cbc + "PayableAmount", cur(), Amount(t.Payable)));
    }

    private static XElement Line(EInvoiceDocument d, EInvoiceLine l, bool credit, bool croatia, Func<XAttribute> cur)
    {
        var reason = croatia ? d.VatBreakdown.FirstOrDefault(v => v.Category == l.VatCategory && v.Rate == (l.VatRate ?? 0m)) : null;
        return new XElement(Cac + (credit ? "CreditNoteLine" : "InvoiceLine"),
            Text(Cbc + "ID", l.Id),
            Text(Cbc + "Note", l.Note),
            new XElement(Cbc + (credit ? "CreditedQuantity" : "InvoicedQuantity"), new XAttribute("unitCode", l.UnitCode), Quantity(l.Quantity)),
            new XElement(Cbc + "LineExtensionAmount", cur(), Amount(l.NetAmount)),
            Text(Cbc + "AccountingCost", l.AccountingCost),
            Period(l.Period, null),
            Group(Cac + "OrderLineReference", Text(Cbc + "LineID", l.OrderLineReference)),
            l.ObjectId is { } objectId && Has(objectId.Value)
                ? new XElement(Cac + "DocumentReference", Text(Cbc + "ID", objectId.Value, Attribute("schemeID", objectId.Scheme)), new XElement(Cbc + "DocumentTypeCode", "130"))
                : null,
            l.AllowancesCharges.Select(a => AllowanceCharge(a, cur, withCategory: false, croatia: false)),
            new XElement(Cac + "Item",
                Text(Cbc + "Description", l.Description),
                Text(Cbc + "Name", l.Name),
                Group(Cac + "BuyersItemIdentification", Text(Cbc + "ID", l.BuyerItemId)),
                Group(Cac + "SellersItemIdentification", Text(Cbc + "ID", l.SellerItemId)),
                Group(Cac + "StandardItemIdentification", Text(Cbc + "ID", l.StandardItemId?.Value, Attribute("schemeID", l.StandardItemId?.Scheme))),
                Group(Cac + "OriginCountry", Text(Cbc + "IdentificationCode", l.OriginCountry)),
                l.Classifications.Select(c => Group(Cac + "CommodityClassification", Text(Cbc + "ItemClassificationCode", c.Value, Attribute("listID", c.Scheme)))),
                TaxCategory(Cac + "ClassifiedTaxCategory", l.VatCategory, l.VatRate, croatia ? l.VatCategoryName : null,
                    reason?.ExemptionReasonCode is { } code && croatia && l.VatCategory is "E" or "O" ? code : null,
                    croatia && l.VatCategory is "E" or "O" ? reason?.ExemptionReason : null),
                l.Attributes.Select(a => new XElement(Cac + "AdditionalItemProperty", new XElement(Cbc + "Name", a.Name), new XElement(Cbc + "Value", a.Value)))),
            new XElement(Cac + "Price",
                new XElement(Cbc + "PriceAmount", cur(), Price(l.NetPrice)),
                l.BaseQuantity is { } baseQuantity
                    ? new XElement(Cbc + "BaseQuantity", Attribute("unitCode", l.BaseQuantityUnitCode ?? l.UnitCode), Quantity(baseQuantity))
                    : null,
                l.GrossPrice != null || l.PriceDiscount != null
                    ? new XElement(Cac + "AllowanceCharge",
                        new XElement(Cbc + "ChargeIndicator", "false"),
                        new XElement(Cbc + "Amount", cur(), Price(l.PriceDiscount ?? l.GrossPrice!.Value - l.NetPrice)),
                        l.GrossPrice is { } gross ? new XElement(Cbc + "BaseAmount", cur(), Price(gross)) : null)
                    : null));
    }

    /// <summary>HRFISK20Data, the Croatian VAT breakdown and totals the Tax Administration reads, which an invoice with exempt lines or supplies outside the tax base carries.</summary>
    private static XElement? CroatianExtension(EInvoiceDocument d, Func<XAttribute> cur)
    {
        var outOfBase = d.Lines.Any(l => l.VatCategoryName != null && Ubl.CroatianOutOfBase.Contains(l.VatCategoryName))
                        || d.AllowancesCharges.Any(a => a.VatCategoryName != null && Ubl.CroatianOutOfBase.Contains(a.VatCategoryName));
        var exempt = d.Lines.Any(l => l.VatCategory == EInvoiceVatCategories.Exempt) || d.AllowancesCharges.Any(a => a.VatCategory == EInvoiceVatCategories.Exempt);
        if (!exempt && !outOfBase)
            return null;

        var outOfScope = d.Lines.Where(l => l.VatCategoryName != null && Ubl.CroatianOutOfBase.Contains(l.VatCategoryName)).Sum(l => l.NetAmount)
                         + d.AllowancesCharges.Where(a => a.VatCategoryName != null && Ubl.CroatianOutOfBase.Contains(a.VatCategoryName)).Sum(a => a.IsCharge ? a.Amount : -a.Amount);
        return new XElement(Ubl.Ext + "UBLExtensions",
            new XElement(Ubl.Ext + "UBLExtension",
                new XElement(Ubl.Ext + "ExtensionContent",
                    new XElement(Ubl.HrExt + "HRFISK20Data",
                        new XElement(Ubl.HrExt + "HRTaxTotal",
                            new XElement(Cbc + "TaxAmount", cur(), Amount(d.Totals.TaxTotal)),
                            d.VatBreakdown.Select(v => new XElement(Ubl.HrExt + "HRTaxSubtotal",
                                new XElement(Cbc + "TaxableAmount", cur(), Amount(v.TaxableAmount)),
                                new XElement(Cbc + "TaxAmount", cur(), Amount(v.TaxAmount)),
                                new XElement(Ubl.HrExt + "HRTaxCategory",
                                    new XElement(Cbc + "ID", v.Category),
                                    Text(Cbc + "Name", v.CategoryName ?? (v.Category == EInvoiceVatCategories.Standard ? $"HR:PDV{decimal.Truncate(v.Rate)}" : "HR:" + v.Category)),
                                    new XElement(Cbc + "Percent", Percent(v.Rate)),
                                    Text(Cbc + "TaxExemptionReasonCode", v.ExemptionReasonCode),
                                    Text(Cbc + "TaxExemptionReason", v.ExemptionReason),
                                    new XElement(Ubl.HrExt + "HRTaxScheme", new XElement(Cbc + "ID", "VAT")))))),
                        new XElement(Ubl.HrExt + "HRLegalMonetaryTotal",
                            new XElement(Cbc + "TaxExclusiveAmount", cur(), Amount(d.Totals.TaxExclusive - outOfScope)),
                            new XElement(Ubl.HrExt + "OutOfScopeOfVATAmount", cur(), Amount(outOfScope)))))));
    }
}
