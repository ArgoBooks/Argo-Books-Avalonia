using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;
using static ArgoBooks.Core.EInvoicing.Syntax.EInvoiceXml;

namespace ArgoBooks.Core.EInvoicing.Syntax;

/// <summary>Reads a CII D16B CrossIndustryInvoice into the EN 16931 model: XRechnung CII and the XML inside a Factur-X or ZUGFeRD PDF.</summary>
public sealed class CiiReader : IEInvoiceReader
{
    private static readonly XNamespace Ram = Cii.Ram;
    private static readonly XNamespace Udt = Cii.Udt;

    public EInvoiceSourceFormat Format => EInvoiceSourceFormat.Cii;

    public bool CanRead(byte[] content, string? fileName) => RootName(content) == Cii.Rsm + "CrossIndustryInvoice";

    public EInvoiceDocument Read(byte[] content)
    {
        var root = Load(content).Root ?? throw new FormatException("The file has no root element.");
        var context = root.Element(Cii.Rsm + "ExchangedDocumentContext");
        var header = root.Element(Cii.Rsm + "ExchangedDocument");
        var transaction = root.Element(Cii.Rsm + "SupplyChainTradeTransaction");
        var agreement = transaction?.Element(Ram + "ApplicableHeaderTradeAgreement");
        var delivery = transaction?.Element(Ram + "ApplicableHeaderTradeDelivery");
        var settlement = transaction?.Element(Ram + "ApplicableHeaderTradeSettlement");
        var terms = settlement?.Element(Ram + "SpecifiedTradePaymentTerms");

        var d = new EInvoiceDocument
        {
            BusinessProcess = context?.Element(Ram + "BusinessProcessSpecifiedDocumentContextParameter")?.Element(Ram + "ID").Value(),
            Specification = context?.Element(Ram + "GuidelineSpecifiedDocumentContextParameter")?.Element(Ram + "ID").Value(),
            Number = header?.Element(Ram + "ID").Value() ?? string.Empty,
            TypeCode = header?.Element(Ram + "TypeCode").Value() ?? string.Empty,
            IssueDate = DateIn(header?.Element(Ram + "IssueDateTime")) ?? default,
            Currency = settlement?.Element(Ram + "InvoiceCurrencyCode").Value() ?? string.Empty,
            TaxCurrency = settlement?.Element(Ram + "TaxCurrencyCode").Value(),
            DueDate = DateIn(terms?.Element(Ram + "DueDateDateTime")),
            PaymentTerms = terms?.Element(Ram + "Description").Value(),
            BuyerReference = agreement?.Element(Ram + "BuyerReference").Value(),
            OrderReference = agreement?.Element(Ram + "BuyerOrderReferencedDocument")?.Element(Ram + "IssuerAssignedID").Value(),
            SalesOrderReference = agreement?.Element(Ram + "SellerOrderReferencedDocument")?.Element(Ram + "IssuerAssignedID").Value(),
            ContractReference = agreement?.Element(Ram + "ContractReferencedDocument")?.Element(Ram + "IssuerAssignedID").Value(),
            ProjectReference = agreement?.Element(Ram + "SpecifiedProcuringProject")?.Element(Ram + "ID").Value(),
            BuyerAccountingReference = settlement?.Element(Ram + "ReceivableSpecifiedTradeAccountingAccount")?.Element(Ram + "ID").Value(),
            InvoicePeriod = ReadPeriod(settlement?.Element(Ram + "BillingSpecifiedPeriod")),
            Source = new EInvoiceSource { Format = EInvoiceSourceFormat.Cii, Original = content }
        };
        d.Source.Profile = d.Specification;

        foreach (var note in header?.Elements(Ram + "IncludedNote") ?? [])
        {
            var text = note.Element(Ram + "Content").Value() ?? string.Empty;
            var subject = note.Element(Ram + "SubjectCode").Value();
            if (subject == "ACD" && d.CorrectionReason == null)
                d.CorrectionReason = text;
            else
                d.Notes.Add(new EInvoiceNote { SubjectCode = subject, Text = text });
        }

        d.Seller = ReadParty(agreement?.Element(Ram + "SellerTradeParty"), seller: true);
        d.Buyer = ReadParty(agreement?.Element(Ram + "BuyerTradeParty"), seller: false);
        if (settlement?.Element(Ram + "CreditorReferenceID").Value() is { } creditor)
            d.Seller.Identifiers.Add(new EInvoiceId(creditor, "SEPA"));

        if (agreement?.Element(Ram + "SellerTaxRepresentativeTradeParty") is { } rep)
            d.SellerTaxRepresentative = new EInvoiceParty
            {
                Name = rep.Element(Ram + "Name").Value() ?? string.Empty,
                Address = ReadAddress(rep.Element(Ram + "PostalTradeAddress")) ?? new EInvoiceAddress(),
                VatId = rep.Elements(Ram + "SpecifiedTaxRegistration").Select(r => r.Element(Ram + "ID")).FirstOrDefault(i => i.AttributeValue("schemeID") == "VA").Value()
            };

        if (settlement?.Element(Ram + "PayeeTradeParty") is { } payee)
            d.Payee = new EInvoiceParty
            {
                Name = payee.Element(Ram + "Name").Value() ?? string.Empty,
                Identifiers = Identifiers(payee),
                LegalRegistrationId = Id(payee.Element(Ram + "SpecifiedLegalOrganization")?.Element(Ram + "ID"))
            };

        foreach (var reference in agreement?.Elements(Ram + "AdditionalReferencedDocument").Where(r => r.Element(Ram + "TypeCode").Value() == "916") ?? [])
        {
            var binary = reference.Element(Ram + "AttachmentBinaryObject");
            d.Attachments.Add(new EInvoiceAttachment
            {
                Id = reference.Element(Ram + "IssuerAssignedID").Value() ?? string.Empty,
                Description = reference.Element(Ram + "Name").Value(),
                ExternalUri = reference.Element(Ram + "URIID").Value(),
                Content = binary.Value() is { } base64 ? Convert.FromBase64String(base64) : null,
                MimeCode = binary.AttributeValue("mimeCode"),
                FileName = binary.AttributeValue("filename")
            });
        }

        var shipTo = delivery?.Element(Ram + "ShipToTradeParty");
        var delivered = DateIn(delivery?.Element(Ram + "ActualDeliverySupplyChainEvent")?.Element(Ram + "OccurrenceDateTime"));
        var deliveryParty = new EInvoiceDelivery
        {
            Date = delivered,
            PartyName = shipTo?.Element(Ram + "Name").Value(),
            LocationId = shipTo == null ? null : Identifiers(shipTo).FirstOrDefault(),
            Address = ReadAddress(shipTo?.Element(Ram + "PostalTradeAddress"))
        };
        if (deliveryParty.Date != null || deliveryParty.PartyName != null || deliveryParty.LocationId != null || deliveryParty.Address != null)
            d.Delivery = deliveryParty;

        ReadPayments(settlement, terms, d);

        foreach (var ac in settlement?.Elements(Ram + "SpecifiedTradeAllowanceCharge") ?? [])
            d.AllowancesCharges.Add(ReadAllowanceCharge(ac));

        foreach (var tax in settlement?.Elements(Ram + "ApplicableTradeTax") ?? [])
        {
            d.TaxPointDate ??= ParseDate(tax.Element(Ram + "TaxPointDate")?.Element(Udt + "DateString").Value());
            d.TaxPointDateCode ??= tax.Element(Ram + "DueDateTypeCode").Value();
            d.VatBreakdown.Add(new EInvoiceVatBreakdown
            {
                TaxAmount = Number(tax.Element(Ram + "CalculatedAmount")),
                TaxableAmount = Number(tax.Element(Ram + "BasisAmount")),
                Category = tax.Element(Ram + "CategoryCode").Value() ?? string.Empty,
                Rate = ParseDecimal(tax.Element(Ram + "RateApplicablePercent").Value()) ?? 0m,
                ExemptionReason = tax.Element(Ram + "ExemptionReason").Value(),
                ExemptionReasonCode = tax.Element(Ram + "ExemptionReasonCode").Value()
            });
        }

        var sums = settlement?.Element(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation");
        var taxTotals = sums?.Elements(Ram + "TaxTotalAmount").ToList() ?? [];
        d.Totals = new EInvoiceTotals
        {
            LineNetTotal = Number(sums?.Element(Ram + "LineTotalAmount")),
            ChargeTotal = Number(sums?.Element(Ram + "ChargeTotalAmount")),
            AllowanceTotal = Number(sums?.Element(Ram + "AllowanceTotalAmount")),
            TaxExclusive = Number(sums?.Element(Ram + "TaxBasisTotalAmount")),
            TaxTotal = Number(taxTotals.FirstOrDefault(t => t.AttributeValue("currencyID") is null || t.AttributeValue("currencyID") == d.Currency)),
            TaxTotalInTaxCurrency = d.TaxCurrency != null && d.TaxCurrency != d.Currency
                ? ParseDecimal(taxTotals.FirstOrDefault(t => t.AttributeValue("currencyID") == d.TaxCurrency).Value())
                : null,
            Rounding = Number(sums?.Element(Ram + "RoundingAmount")),
            TaxInclusive = Number(sums?.Element(Ram + "GrandTotalAmount")),
            Prepaid = Number(sums?.Element(Ram + "TotalPrepaidAmount")),
            Payable = Number(sums?.Element(Ram + "DuePayableAmount"))
        };

        foreach (var reference in settlement?.Elements(Ram + "InvoiceReferencedDocument") ?? [])
            d.PrecedingInvoices.Add(new EInvoicePrecedingInvoice
            {
                Number = reference.Element(Ram + "IssuerAssignedID").Value() ?? string.Empty,
                IssueDate = ParseDate(reference.Element(Ram + "FormattedIssueDateTime")?.Elements().FirstOrDefault().Value())
            });

        foreach (var line in transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? [])
            d.Lines.Add(ReadLine(line));

        return d;
    }

    private static decimal Number(XElement? element) => ParseDecimal(element.Value()) ?? 0m;

    private static DateOnly? DateIn(XElement? holder) => ParseDate(holder?.Elements().FirstOrDefault().Value());

    private static EInvoiceId? Id(XElement? element) => element.Value() is { } value ? new EInvoiceId(value, element.AttributeValue("schemeID")) : null;

    private static List<EInvoiceId> Identifiers(XElement party) =>
        party.Elements(Ram + "ID").Concat(party.Elements(Ram + "GlobalID")).Select(Id).OfType<EInvoiceId>().ToList();

    private static EInvoicePeriod? ReadPeriod(XElement? period)
    {
        if (period == null)
            return null;
        var start = DateIn(period.Element(Ram + "StartDateTime"));
        var end = DateIn(period.Element(Ram + "EndDateTime"));
        return start == null && end == null ? null : new EInvoicePeriod { Start = start, End = end };
    }

    private static EInvoiceAddress? ReadAddress(XElement? a) => a == null ? null : new EInvoiceAddress
    {
        PostCode = a.Element(Ram + "PostcodeCode").Value(),
        Line1 = a.Element(Ram + "LineOne").Value(),
        Line2 = a.Element(Ram + "LineTwo").Value(),
        Line3 = a.Element(Ram + "LineThree").Value(),
        City = a.Element(Ram + "CityName").Value(),
        CountryCode = a.Element(Ram + "CountryID").Value() ?? string.Empty,
        Subdivision = a.Element(Ram + "CountrySubDivisionName").Value()
    };

    private static EInvoiceParty ReadParty(XElement? p, bool seller)
    {
        if (p == null)
            return new EInvoiceParty();

        var registrations = p.Elements(Ram + "SpecifiedTaxRegistration").Select(r => r.Element(Ram + "ID")).OfType<XElement>().ToList();
        var legal = p.Element(Ram + "SpecifiedLegalOrganization");
        var contact = p.Element(Ram + "DefinedTradeContact");
        return new EInvoiceParty
        {
            Name = p.Element(Ram + "Name").Value() ?? string.Empty,
            AdditionalLegalInfo = seller ? p.Element(Ram + "Description").Value() : null,
            Identifiers = Identifiers(p),
            LegalRegistrationId = Id(legal?.Element(Ram + "ID")),
            TradingName = legal?.Element(Ram + "TradingBusinessName").Value(),
            Contact = contact == null ? null : new EInvoiceContact
            {
                Name = contact.Element(Ram + "PersonName").Value() ?? contact.Element(Ram + "DepartmentName").Value(),
                Phone = contact.Element(Ram + "TelephoneUniversalCommunication")?.Element(Ram + "CompleteNumber").Value(),
                Email = contact.Element(Ram + "EmailURIUniversalCommunication")?.Element(Ram + "URIID").Value()
            },
            Address = ReadAddress(p.Element(Ram + "PostalTradeAddress")) ?? new EInvoiceAddress(),
            ElectronicAddress = Id(p.Element(Ram + "URIUniversalCommunication")?.Element(Ram + "URIID")),
            VatId = registrations.FirstOrDefault(r => r.AttributeValue("schemeID") == "VA").Value(),
            TaxRegistrationId = seller ? registrations.FirstOrDefault(r => r.AttributeValue("schemeID") == "FC").Value() : null
        };
    }

    private static void ReadPayments(XElement? settlement, XElement? terms, EInvoiceDocument d)
    {
        var reference = settlement?.Element(Ram + "PaymentReference").Value();
        var mandate = terms?.Element(Ram + "DirectDebitMandateID").Value();
        EInvoicePaymentInstruction? last = null;
        foreach (var means in settlement?.Elements(Ram + "SpecifiedTradeSettlementPaymentMeans") ?? [])
        {
            var account = means.Element(Ram + "PayeePartyCreditorFinancialAccount");
            var accountId = account?.Element(Ram + "IBANID").Value() ?? account?.Element(Ram + "ProprietaryID").Value();
            var transfer = accountId == null ? null : new EInvoiceCreditTransfer
            {
                AccountId = accountId,
                AccountName = account!.Element(Ram + "AccountName").Value(),
                ProviderId = means.Element(Ram + "PayeeSpecifiedCreditorFinancialInstitution")?.Element(Ram + "BICID").Value()
            };
            var instruction = new EInvoicePaymentInstruction
            {
                MeansCode = means.Element(Ram + "TypeCode").Value() ?? string.Empty,
                MeansText = means.Element(Ram + "Information").Value(),
                RemittanceInformation = reference,
                CardLastDigits = means.Element(Ram + "ApplicableTradeSettlementFinancialCard")?.Element(Ram + "ID").Value(),
                DebitedAccount = means.Element(Ram + "PayerPartyDebtorFinancialAccount")?.Element(Ram + "IBANID").Value(),
                DirectDebitMandate = mandate
            };

            // One instruction with several accounts is written as one payment means per account.
            if (last != null && transfer != null && last.CreditTransfers.Count > 0 && last.MeansCode == instruction.MeansCode && last.MeansText == instruction.MeansText)
            {
                last.CreditTransfers.Add(transfer);
                continue;
            }

            if (transfer != null)
                instruction.CreditTransfers.Add(transfer);
            d.PaymentInstructions.Add(instruction);
            last = instruction;
        }
    }

    private static EInvoiceAllowanceCharge ReadAllowanceCharge(XElement ac)
    {
        var tax = ac.Element(Ram + "CategoryTradeTax");
        return new EInvoiceAllowanceCharge
        {
            IsCharge = ac.Element(Ram + "ChargeIndicator")?.Element(Udt + "Indicator").Value()?.ToLowerInvariant() == "true",
            Percent = ParseDecimal(ac.Element(Ram + "CalculationPercent").Value()),
            BaseAmount = ParseDecimal(ac.Element(Ram + "BasisAmount").Value()),
            Amount = Number(ac.Element(Ram + "ActualAmount")),
            ReasonCode = ac.Element(Ram + "ReasonCode").Value(),
            Reason = ac.Element(Ram + "Reason").Value(),
            VatCategory = tax?.Element(Ram + "CategoryCode").Value(),
            VatRate = ParseDecimal(tax?.Element(Ram + "RateApplicablePercent").Value())
        };
    }

    private static EInvoiceLine ReadLine(XElement l)
    {
        var document = l.Element(Ram + "AssociatedDocumentLineDocument");
        var product = l.Element(Ram + "SpecifiedTradeProduct");
        var agreement = l.Element(Ram + "SpecifiedLineTradeAgreement");
        var gross = agreement?.Element(Ram + "GrossPriceProductTradePrice");
        var net = agreement?.Element(Ram + "NetPriceProductTradePrice");
        var quantity = l.Element(Ram + "SpecifiedLineTradeDelivery")?.Element(Ram + "BilledQuantity");
        var settlement = l.Element(Ram + "SpecifiedLineTradeSettlement");
        var tax = settlement?.Element(Ram + "ApplicableTradeTax");
        var basis = net?.Element(Ram + "BasisQuantity") ?? gross?.Element(Ram + "BasisQuantity");
        var objectReference = settlement?.Elements(Ram + "AdditionalReferencedDocument").FirstOrDefault(r => r.Element(Ram + "TypeCode").Value() == "130");

        return new EInvoiceLine
        {
            Id = document?.Element(Ram + "LineID").Value() ?? string.Empty,
            Note = document?.Element(Ram + "IncludedNote")?.Element(Ram + "Content").Value(),
            StandardItemId = Id(product?.Element(Ram + "GlobalID")),
            SellerItemId = product?.Element(Ram + "SellerAssignedID").Value(),
            BuyerItemId = product?.Element(Ram + "BuyerAssignedID").Value(),
            Name = product?.Element(Ram + "Name").Value() ?? string.Empty,
            Description = product?.Element(Ram + "Description").Value(),
            Attributes = product?.Elements(Ram + "ApplicableProductCharacteristic")
                .Select(a => new EInvoiceItemAttribute { Name = a.Element(Ram + "Description").Value() ?? string.Empty, Value = a.Element(Ram + "Value").Value() ?? string.Empty })
                .ToList() ?? [],
            Classifications = product?.Elements(Ram + "DesignatedProductClassification").Select(c => c.Element(Ram + "ClassCode"))
                .Where(c => c.Value() != null).Select(c => new EInvoiceId(c.Value()!, c.AttributeValue("listID"))).ToList() ?? [],
            OriginCountry = product?.Element(Ram + "OriginTradeCountry")?.Element(Ram + "ID").Value(),
            OrderLineReference = agreement?.Element(Ram + "BuyerOrderReferencedDocument")?.Element(Ram + "LineID").Value(),
            GrossPrice = ParseDecimal(gross?.Element(Ram + "ChargeAmount").Value()),
            PriceDiscount = ParseDecimal(gross?.Element(Ram + "AppliedTradeAllowanceCharge")?.Element(Ram + "ActualAmount").Value()),
            NetPrice = Number(net?.Element(Ram + "ChargeAmount")),
            BaseQuantity = ParseDecimal(basis.Value()),
            BaseQuantityUnitCode = basis.AttributeValue("unitCode"),
            Quantity = Number(quantity),
            UnitCode = quantity.AttributeValue("unitCode") ?? string.Empty,
            VatCategory = tax?.Element(Ram + "CategoryCode").Value() ?? string.Empty,
            VatRate = ParseDecimal(tax?.Element(Ram + "RateApplicablePercent").Value()),
            Period = ReadPeriod(settlement?.Element(Ram + "BillingSpecifiedPeriod")),
            AllowancesCharges = settlement?.Elements(Ram + "SpecifiedTradeAllowanceCharge").Select(ReadAllowanceCharge).ToList() ?? [],
            NetAmount = Number(settlement?.Element(Ram + "SpecifiedTradeSettlementLineMonetarySummation")?.Element(Ram + "LineTotalAmount")),
            ObjectId = objectReference?.Element(Ram + "IssuerAssignedID").Value() is { } objectId
                ? new EInvoiceId(objectId, objectReference.Element(Ram + "ReferenceTypeCode").Value())
                : null,
            AccountingCost = settlement?.Element(Ram + "ReceivableSpecifiedTradeAccountingAccount")?.Element(Ram + "ID").Value()
        };
    }
}
