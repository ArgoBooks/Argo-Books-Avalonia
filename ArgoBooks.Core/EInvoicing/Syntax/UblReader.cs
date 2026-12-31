using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;
using static ArgoBooks.Core.EInvoicing.Syntax.EInvoiceXml;

namespace ArgoBooks.Core.EInvoicing.Syntax;

/// <summary>Reads a UBL 2.1 Invoice or CreditNote into the EN 16931 model, Peppol, XRechnung, CIUS-RO and HR-CIUS files included.</summary>
public sealed class UblReader : IEInvoiceReader
{
    private static readonly XNamespace Cac = Ubl.Cac;
    private static readonly XNamespace Cbc = Ubl.Cbc;

    public EInvoiceSourceFormat Format => EInvoiceSourceFormat.Ubl;

    public bool CanRead(byte[] content, string? fileName) =>
        RootName(content) is { } root && (root == Ubl.Invoice + "Invoice" || root == Ubl.CreditNote + "CreditNote");

    public EInvoiceDocument Read(byte[] content)
    {
        var root = Load(content).Root ?? throw new FormatException("The file has no root element.");
        var credit = root.Name == Ubl.CreditNote + "CreditNote";
        var d = new EInvoiceDocument
        {
            Specification = root.Element(Cbc + "CustomizationID").Value(),
            BusinessProcess = root.Element(Cbc + "ProfileID").Value(),
            Number = root.Element(Cbc + "ID").Value() ?? string.Empty,
            IssueDate = ParseDate(root.Element(Cbc + "IssueDate").Value()) ?? default,
            IssueTime = ParseTime(root.Element(Cbc + "IssueTime").Value()),
            TypeCode = root.Element(Cbc + (credit ? "CreditNoteTypeCode" : "InvoiceTypeCode")).Value() ?? string.Empty,
            Currency = root.Element(Cbc + "DocumentCurrencyCode").Value() ?? string.Empty,
            TaxCurrency = root.Element(Cbc + "TaxCurrencyCode").Value(),
            TaxPointDate = ParseDate(root.Element(Cbc + "TaxPointDate").Value()),
            DueDate = ParseDate(root.Element(Cbc + "DueDate").Value())
                      ?? root.Elements(Cac + "PaymentMeans").Select(p => ParseDate(p.Element(Cbc + "PaymentDueDate").Value())).FirstOrDefault(x => x != null),
            BuyerReference = root.Element(Cbc + "BuyerReference").Value(),
            BuyerAccountingReference = root.Element(Cbc + "AccountingCost").Value(),
            OrderReference = root.Element(Cac + "OrderReference")?.Element(Cbc + "ID").Value(),
            SalesOrderReference = root.Element(Cac + "OrderReference")?.Element(Cbc + "SalesOrderID").Value(),
            ContractReference = root.Element(Cac + "ContractDocumentReference")?.Element(Cbc + "ID").Value(),
            ProjectReference = root.Element(Cac + "ProjectReference")?.Element(Cbc + "ID").Value()
                               ?? root.Elements(Cac + "AdditionalDocumentReference").FirstOrDefault(a => a.Element(Cbc + "DocumentTypeCode").Value() == "50")?.Element(Cbc + "ID").Value(),
            PaymentTerms = root.Element(Cac + "PaymentTerms")?.Element(Cbc + "Note").Value(),
            Source = new EInvoiceSource { Format = EInvoiceSourceFormat.Ubl, Original = content }
        };
        d.Source.Profile = d.Specification;

        foreach (var note in root.Elements(Cbc + "Note").Select(n => n.Value()).OfType<string>())
        {
            var (subject, text) = SplitNote(note);
            if (subject == "ACD" && d.CorrectionReason == null)
                d.CorrectionReason = text;
            else
                d.Notes.Add(new EInvoiceNote { SubjectCode = subject, Text = text });
        }

        if (root.Element(Cac + "InvoicePeriod") is { } period)
        {
            d.TaxPointDateCode = period.Element(Cbc + "DescriptionCode").Value();
            d.InvoicePeriod = ReadPeriod(period);
        }

        foreach (var billing in root.Elements(Cac + "BillingReference").Select(b => b.Element(Cac + "InvoiceDocumentReference")).OfType<XElement>())
            d.PrecedingInvoices.Add(new EInvoicePrecedingInvoice
            {
                Number = billing.Element(Cbc + "ID").Value() ?? string.Empty,
                IssueDate = ParseDate(billing.Element(Cbc + "IssueDate").Value())
            });

        foreach (var reference in root.Elements(Cac + "AdditionalDocumentReference").Where(a => a.Element(Cbc + "DocumentTypeCode").Value() is not ("50" or "130")))
        {
            var binary = reference.Element(Cac + "Attachment")?.Element(Cbc + "EmbeddedDocumentBinaryObject");
            d.Attachments.Add(new EInvoiceAttachment
            {
                Id = reference.Element(Cbc + "ID").Value() ?? string.Empty,
                Description = reference.Element(Cbc + "DocumentDescription").Value(),
                ExternalUri = reference.Element(Cac + "Attachment")?.Element(Cac + "ExternalReference")?.Element(Cbc + "URI").Value(),
                Content = binary.Value() is { } base64 ? Convert.FromBase64String(base64) : null,
                MimeCode = binary.AttributeValue("mimeCode"),
                FileName = binary.AttributeValue("filename")
            });
        }

        var supplier = root.Element(Cac + "AccountingSupplierParty");
        d.Seller = ReadParty(supplier?.Element(Cac + "Party"), seller: true);
        if (supplier?.Element(Cac + "SellerContact") is { } operatorContact)
            d.Country.Croatia = new EInvoiceCroatiaData
            {
                OperatorOib = operatorContact.Element(Cbc + "ID").Value() ?? string.Empty,
                OperatorMark = operatorContact.Element(Cbc + "Name").Value() ?? string.Empty,
                ProcessType = d.BusinessProcess ?? "P1"
            };
        d.Buyer = ReadParty(root.Element(Cac + "AccountingCustomerParty")?.Element(Cac + "Party"), seller: false);

        if (root.Element(Cac + "PayeeParty") is { } payee)
            d.Payee = new EInvoiceParty
            {
                Name = payee.Element(Cac + "PartyName")?.Element(Cbc + "Name").Value() ?? string.Empty,
                Identifiers = payee.Elements(Cac + "PartyIdentification").Select(i => Id(i.Element(Cbc + "ID"))).OfType<EInvoiceId>().ToList(),
                LegalRegistrationId = Id(payee.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "CompanyID"))
            };

        if (root.Element(Cac + "TaxRepresentativeParty") is { } rep)
            d.SellerTaxRepresentative = new EInvoiceParty
            {
                Name = rep.Element(Cac + "PartyName")?.Element(Cbc + "Name").Value() ?? string.Empty,
                Address = ReadAddress(rep.Element(Cac + "PostalAddress")) ?? new EInvoiceAddress(),
                VatId = rep.Elements(Cac + "PartyTaxScheme").FirstOrDefault()?.Element(Cbc + "CompanyID").Value()
            };

        if (root.Element(Cac + "Delivery") is { } delivery)
            d.Delivery = new EInvoiceDelivery
            {
                Date = ParseDate(delivery.Element(Cbc + "ActualDeliveryDate").Value()),
                LocationId = Id(delivery.Element(Cac + "DeliveryLocation")?.Element(Cbc + "ID")),
                Address = ReadAddress(delivery.Element(Cac + "DeliveryLocation")?.Element(Cac + "Address")),
                PartyName = delivery.Element(Cac + "DeliveryParty")?.Element(Cac + "PartyName")?.Element(Cbc + "Name").Value()
            };

        ReadPayments(root, d);

        foreach (var ac in root.Elements(Cac + "AllowanceCharge"))
            d.AllowancesCharges.Add(ReadAllowanceCharge(ac));

        var taxTotals = root.Elements(Cac + "TaxTotal").ToList();
        var main = taxTotals.FirstOrDefault(t => t.Elements(Cac + "TaxSubtotal").Any())
                   ?? taxTotals.FirstOrDefault(t => t.Element(Cbc + "TaxAmount").AttributeValue("currencyID") == d.Currency);
        foreach (var subtotal in main?.Elements(Cac + "TaxSubtotal") ?? [])
        {
            var category = subtotal.Element(Cac + "TaxCategory");
            d.VatBreakdown.Add(new EInvoiceVatBreakdown
            {
                TaxableAmount = Number(subtotal.Element(Cbc + "TaxableAmount")),
                TaxAmount = Number(subtotal.Element(Cbc + "TaxAmount")),
                Category = category?.Element(Cbc + "ID").Value() ?? string.Empty,
                Rate = ParseDecimal(category?.Element(Cbc + "Percent").Value()) ?? 0m,
                ExemptionReason = category?.Element(Cbc + "TaxExemptionReason").Value(),
                ExemptionReasonCode = category?.Element(Cbc + "TaxExemptionReasonCode").Value(),
                CategoryName = category?.Element(Cbc + "Name").Value()
            });
        }

        var totals = root.Element(Cac + "LegalMonetaryTotal");
        d.Totals = new EInvoiceTotals
        {
            LineNetTotal = Number(totals?.Element(Cbc + "LineExtensionAmount")),
            TaxExclusive = Number(totals?.Element(Cbc + "TaxExclusiveAmount")),
            TaxInclusive = Number(totals?.Element(Cbc + "TaxInclusiveAmount")),
            AllowanceTotal = Number(totals?.Element(Cbc + "AllowanceTotalAmount")),
            ChargeTotal = Number(totals?.Element(Cbc + "ChargeTotalAmount")),
            Prepaid = Number(totals?.Element(Cbc + "PrepaidAmount")),
            Rounding = Number(totals?.Element(Cbc + "PayableRoundingAmount")),
            Payable = Number(totals?.Element(Cbc + "PayableAmount")),
            TaxTotal = Number(main?.Element(Cbc + "TaxAmount")),
            TaxTotalInTaxCurrency = d.TaxCurrency == null ? null
                : taxTotals.Select(t => t.Element(Cbc + "TaxAmount")).FirstOrDefault(a => a.AttributeValue("currencyID") == d.TaxCurrency) is { } converted
                    ? ParseDecimal(converted.Value())
                    : null
        };

        foreach (var line in root.Elements(Cac + (credit ? "CreditNoteLine" : "InvoiceLine")))
            d.Lines.Add(ReadLine(line, credit));

        return d;
    }

    /// <summary>A note's UNCL 4451 subject code, which UBL writes in front of its text as #CODE#.</summary>
    internal static (string? Subject, string Text) SplitNote(string note)
    {
        if (note.Length > 2 && note[0] == '#' && note.IndexOf('#', 1) is var end and > 1 && end - 1 <= 3 && note[1..end].All(char.IsAsciiLetterUpper))
            return (note[1..end], note[(end + 1)..].Trim());
        return (null, note);
    }

    private static decimal Number(XElement? element) => ParseDecimal(element.Value()) ?? 0m;

    private static EInvoiceId? Id(XElement? element) => element.Value() is { } value ? new EInvoiceId(value, element.AttributeValue("schemeID")) : null;

    private static EInvoicePeriod? ReadPeriod(XElement? period)
    {
        if (period == null)
            return null;
        var start = ParseDate(period.Element(Cbc + "StartDate").Value());
        var end = ParseDate(period.Element(Cbc + "EndDate").Value());
        return start == null && end == null ? null : new EInvoicePeriod { Start = start, End = end };
    }

    private static EInvoiceAddress? ReadAddress(XElement? a) => a == null ? null : new EInvoiceAddress
    {
        Line1 = a.Element(Cbc + "StreetName").Value(),
        Line2 = a.Element(Cbc + "AdditionalStreetName").Value(),
        Line3 = a.Element(Cac + "AddressLine")?.Element(Cbc + "Line").Value(),
        City = a.Element(Cbc + "CityName").Value(),
        PostCode = a.Element(Cbc + "PostalZone").Value(),
        Subdivision = a.Element(Cbc + "CountrySubentity").Value(),
        CountryCode = a.Element(Cac + "Country")?.Element(Cbc + "IdentificationCode").Value() ?? string.Empty
    };

    private static EInvoiceParty ReadParty(XElement? p, bool seller)
    {
        if (p == null)
            return new EInvoiceParty();

        var schemes = p.Elements(Cac + "PartyTaxScheme").ToList();
        var vat = schemes.FirstOrDefault(s => s.Element(Cac + "TaxScheme")?.Element(Cbc + "ID").Value()?.ToUpperInvariant() == "VAT");
        var other = schemes.FirstOrDefault(s => s != vat);
        var legal = p.Element(Cac + "PartyLegalEntity");
        var contact = p.Element(Cac + "Contact");
        return new EInvoiceParty
        {
            Name = legal?.Element(Cbc + "RegistrationName").Value() ?? p.Element(Cac + "PartyName")?.Element(Cbc + "Name").Value() ?? string.Empty,
            TradingName = p.Element(Cac + "PartyName")?.Element(Cbc + "Name").Value(),
            Identifiers = p.Elements(Cac + "PartyIdentification").Select(i => Id(i.Element(Cbc + "ID"))).OfType<EInvoiceId>().ToList(),
            ElectronicAddress = Id(p.Element(Cbc + "EndpointID")),
            Address = ReadAddress(p.Element(Cac + "PostalAddress")) ?? new EInvoiceAddress(),
            VatId = vat?.Element(Cbc + "CompanyID").Value(),
            TaxRegistrationId = seller ? other?.Element(Cbc + "CompanyID").Value() : null,
            LegalRegistrationId = Id(legal?.Element(Cbc + "CompanyID")),
            AdditionalLegalInfo = seller ? legal?.Element(Cbc + "CompanyLegalForm").Value() : null,
            Contact = contact == null ? null : new EInvoiceContact
            {
                Name = contact.Element(Cbc + "Name").Value(),
                Phone = contact.Element(Cbc + "Telephone").Value(),
                Email = contact.Element(Cbc + "ElectronicMail").Value()
            }
        };
    }

    private static void ReadPayments(XElement root, EInvoiceDocument d)
    {
        EInvoicePaymentInstruction? last = null;
        foreach (var means in root.Elements(Cac + "PaymentMeans"))
        {
            var code = means.Element(Cbc + "PaymentMeansCode");
            var account = means.Element(Cac + "PayeeFinancialAccount");
            var transfer = account?.Element(Cbc + "ID").Value() is { } accountId
                ? new EInvoiceCreditTransfer
                {
                    AccountId = accountId,
                    AccountName = account.Element(Cbc + "Name").Value(),
                    ProviderId = account.Element(Cac + "FinancialInstitutionBranch")?.Element(Cbc + "ID").Value()
                }
                : null;
            var instruction = new EInvoicePaymentInstruction
            {
                MeansCode = code.Value() ?? string.Empty,
                MeansText = code.AttributeValue("name"),
                RemittanceInformation = means.Element(Cbc + "PaymentID").Value(),
                CardLastDigits = means.Element(Cac + "CardAccount")?.Element(Cbc + "PrimaryAccountNumberID").Value(),
                DirectDebitMandate = means.Element(Cac + "PaymentMandate")?.Element(Cbc + "ID").Value(),
                DebitedAccount = means.Element(Cac + "PaymentMandate")?.Element(Cac + "PayerFinancialAccount")?.Element(Cbc + "ID").Value()
            };

            // One instruction with several accounts is written as one PaymentMeans per account.
            if (last != null && transfer != null && last.CreditTransfers.Count > 0 && Same(last, instruction))
            {
                last.CreditTransfers.Add(transfer);
                continue;
            }

            if (transfer != null)
                instruction.CreditTransfers.Add(transfer);
            if (instruction.MeansCode == "1" && means.Elements().Count() <= 2 && means.Element(Cbc + "PaymentDueDate") != null)
                continue;
            d.PaymentInstructions.Add(instruction);
            last = instruction;
        }

        static bool Same(EInvoicePaymentInstruction a, EInvoicePaymentInstruction b) =>
            a.MeansCode == b.MeansCode && a.MeansText == b.MeansText && a.RemittanceInformation == b.RemittanceInformation && a.CardLastDigits == b.CardLastDigits
            && a.DirectDebitMandate == b.DirectDebitMandate && a.DebitedAccount == b.DebitedAccount;
    }

    private static EInvoiceAllowanceCharge ReadAllowanceCharge(XElement ac)
    {
        var category = ac.Element(Cac + "TaxCategory");
        return new EInvoiceAllowanceCharge
        {
            IsCharge = ac.Element(Cbc + "ChargeIndicator").Value()?.ToLowerInvariant() == "true",
            ReasonCode = ac.Element(Cbc + "AllowanceChargeReasonCode").Value(),
            Reason = ac.Element(Cbc + "AllowanceChargeReason").Value(),
            Percent = ParseDecimal(ac.Element(Cbc + "MultiplierFactorNumeric").Value()),
            Amount = Number(ac.Element(Cbc + "Amount")),
            BaseAmount = ParseDecimal(ac.Element(Cbc + "BaseAmount").Value()),
            VatCategory = category?.Element(Cbc + "ID").Value(),
            VatRate = ParseDecimal(category?.Element(Cbc + "Percent").Value()),
            VatCategoryName = category?.Element(Cbc + "Name").Value()
        };
    }

    private static EInvoiceLine ReadLine(XElement l, bool credit)
    {
        var quantity = l.Element(Cbc + (credit ? "CreditedQuantity" : "InvoicedQuantity"));
        var item = l.Element(Cac + "Item");
        var tax = item?.Element(Cac + "ClassifiedTaxCategory");
        var price = l.Element(Cac + "Price");
        var priceAllowance = price?.Element(Cac + "AllowanceCharge");
        var baseQuantity = price?.Element(Cbc + "BaseQuantity");
        var objectReference = l.Elements(Cac + "DocumentReference").FirstOrDefault(r => r.Element(Cbc + "DocumentTypeCode").Value() == "130");

        return new EInvoiceLine
        {
            Id = l.Element(Cbc + "ID").Value() ?? string.Empty,
            Note = l.Element(Cbc + "Note").Value(),
            ObjectId = Id(objectReference?.Element(Cbc + "ID")),
            Quantity = Number(quantity),
            UnitCode = quantity.AttributeValue("unitCode") ?? string.Empty,
            NetAmount = Number(l.Element(Cbc + "LineExtensionAmount")),
            OrderLineReference = l.Element(Cac + "OrderLineReference")?.Element(Cbc + "LineID").Value(),
            AccountingCost = l.Element(Cbc + "AccountingCost").Value(),
            Period = ReadPeriod(l.Element(Cac + "InvoicePeriod")),
            AllowancesCharges = l.Elements(Cac + "AllowanceCharge").Select(ReadAllowanceCharge).ToList(),
            NetPrice = Number(price?.Element(Cbc + "PriceAmount")),
            PriceDiscount = priceAllowance == null ? null : ParseDecimal(priceAllowance.Element(Cbc + "Amount").Value()),
            GrossPrice = priceAllowance == null ? null : ParseDecimal(priceAllowance.Element(Cbc + "BaseAmount").Value()),
            BaseQuantity = ParseDecimal(baseQuantity.Value()),
            BaseQuantityUnitCode = baseQuantity.AttributeValue("unitCode"),
            VatCategory = tax?.Element(Cbc + "ID").Value() ?? string.Empty,
            VatRate = ParseDecimal(tax?.Element(Cbc + "Percent").Value()),
            VatCategoryName = tax?.Element(Cbc + "Name").Value(),
            Name = item?.Element(Cbc + "Name").Value() ?? string.Empty,
            Description = item?.Element(Cbc + "Description").Value(),
            SellerItemId = item?.Element(Cac + "SellersItemIdentification")?.Element(Cbc + "ID").Value(),
            BuyerItemId = item?.Element(Cac + "BuyersItemIdentification")?.Element(Cbc + "ID").Value(),
            StandardItemId = Id(item?.Element(Cac + "StandardItemIdentification")?.Element(Cbc + "ID")),
            Classifications = item?.Elements(Cac + "CommodityClassification").Select(c => c.Element(Cbc + "ItemClassificationCode"))
                .Where(c => c.Value() != null).Select(c => new EInvoiceId(c.Value()!, c.AttributeValue("listID"))).ToList() ?? [],
            OriginCountry = item?.Element(Cac + "OriginCountry")?.Element(Cbc + "IdentificationCode").Value(),
            Attributes = item?.Elements(Cac + "AdditionalItemProperty")
                .Select(a => new EInvoiceItemAttribute { Name = a.Element(Cbc + "Name").Value() ?? string.Empty, Value = a.Element(Cbc + "Value").Value() ?? string.Empty })
                .ToList() ?? []
        };
    }
}
