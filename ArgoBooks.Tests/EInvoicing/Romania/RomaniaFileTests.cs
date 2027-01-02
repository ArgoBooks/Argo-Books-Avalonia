using System.Globalization;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Romanian;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Romania.RomaniaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Romania;

/// <summary>The Ministry of Finance's CIUS-RO samples read in full, and Argo's own CIUS-RO files checked against the UBL schema and read back.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class RomaniaFileTests : IDisposable
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private readonly EInvoicingScope _scope = new();

    public RomaniaFileTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Romania, true);
        EInvoiceModules.Override(EInvoiceCountry.Romania, new RomaniaModule(new FakeCertificates(Certificate()), (_, context) => context.Http));
    }

    public void Dispose()
    {
        EInvoiceModules.Override(EInvoiceCountry.Romania, null);
        _scope.Dispose();
    }

    [Theory]
    [InlineData("eInvoice_ex.xml", 35, "41340576.71")]
    [InlineData("creditNote_ex.xml", 1, "500")]
    public void TheMinistrysSamples_ReadWithEverythingTheirFilesHold(string name, int lines, string payable)
    {
        var bytes = File.ReadAllBytes(EInvoiceTestData.Fixture("Romania", name));
        Assert.Empty(EInvoiceSchemas.Ubl(bytes));
        var root = XDocument.Load(new MemoryStream(bytes)).Root!;
        var credit = root.Name.LocalName == "CreditNote";

        var read = EInvoiceModules.TryRead(bytes, name)!;

        Assert.Equal((Text(root, Cbc + "CustomizationID"), Text(root, Cbc + "ID"), Text(root, Cbc + (credit ? "CreditNoteTypeCode" : "InvoiceTypeCode"))),
            (read.Specification, read.Number, read.TypeCode));
        Assert.Equal((Text(root, Cbc + "IssueDate"), Text(root, Cbc + "DueDate")), (Day(read.IssueDate), read.DueDate is { } due ? Day(due) : null));
        Assert.Equal((Text(root, Cbc + "DocumentCurrencyCode"), Text(root, Cbc + "TaxCurrencyCode")), (read.Currency, read.TaxCurrency));
        SameParty(root.Element(Cac + "AccountingSupplierParty")!.Element(Cac + "Party")!, read.Seller);
        SameParty(root.Element(Cac + "AccountingCustomerParty")!.Element(Cac + "Party")!, read.Buyer);
        Assert.Equal(root.Elements(Cac + "PaymentMeans").Select(p => (Text(p, Cbc + "PaymentMeansCode"), Text(p, Cac + "PayeeFinancialAccount", Cbc + "ID"))),
            read.PaymentInstructions.Select(p => ((string?)p.MeansCode, p.CreditTransfers.FirstOrDefault()?.AccountId)));

        var fileLines = root.Elements(Cac + (credit ? "CreditNoteLine" : "InvoiceLine")).ToList();
        Assert.Equal((lines, lines), (fileLines.Count, read.Lines.Count));
        for (var i = 0; i < lines; i++)
            SameLine(fileLines[i], read.Lines[i], credit);

        var subtotals = root.Elements(Cac + "TaxTotal").SelectMany(t => t.Elements(Cac + "TaxSubtotal")).ToList();
        Assert.Equal(subtotals.Select(s => (Text(s, Cac + "TaxCategory", Cbc + "ID"), Amount(s, Cac + "TaxCategory", Cbc + "Percent"),
                Amount(s, Cbc + "TaxableAmount"), Amount(s, Cbc + "TaxAmount"))),
            read.VatBreakdown.Select(v => ((string?)v.Category, v.Rate, v.TaxableAmount, v.TaxAmount)));

        var totals = root.Element(Cac + "LegalMonetaryTotal")!;
        Assert.Equal(decimal.Parse(payable, CultureInfo.InvariantCulture), read.Totals.Payable);
        Assert.Equal((Amount(totals, Cbc + "LineExtensionAmount"), Amount(totals, Cbc + "TaxExclusiveAmount"), Amount(totals, Cbc + "TaxInclusiveAmount"), Amount(totals, Cbc + "PayableAmount")),
            (read.Totals.LineNetTotal, read.Totals.TaxExclusive, read.Totals.TaxInclusive, read.Totals.Payable));
        Assert.Equal(TaxAmountIn(root, read.Currency), read.Totals.TaxTotal);
        Assert.Equal(read.TaxCurrency == null ? null : TaxAmountIn(root, read.TaxCurrency), read.Totals.TaxTotalInTaxCurrency);

        // ANAF hands a supplier's invoice over inside a ZIP with its signature, which reads as the file inside it.
        var zipped = EInvoiceModules.TryRead(SignedZip("5001120366", bytes), "3001474424.zip")!;
        Assert.Equal((read.Number, read.Seller.VatId, read.Buyer.Name, read.Lines.Count, read.VatBreakdown.Count, read.Totals.Payable),
            (zipped.Number, zipped.Seller.VatId, zipped.Buyer.Name, zipped.Lines.Count, zipped.VatBreakdown.Count, zipped.Totals.Payable));
    }

    [Fact]
    public void AnInvoiceAConsumerInvoiceAndACreditNote_PassTheUblSchema()
    {
        var data = Company();
        var invoice = Issued(data);
        var note = CreditPart(data, invoice);
        var consumerData = Company();
        MakeConsumer(consumerData);
        var consumer = Issued(consumerData);

        NoSchemaErrors("invoice", invoice.EInvoice!.File!);
        NoSchemaErrors("consumer invoice", consumer.EInvoice!.File!);
        NoSchemaErrors("credit note", note.EInvoice!.File!);
        Assert.Equal("CreditNote", XDocument.Load(new MemoryStream(note.EInvoice.File!)).Root!.Name.LocalName);
    }

    [Fact]
    public void ArgosOwnInvoiceAndCreditNote_ReadBackWithNothingLost()
    {
        var data = Company();
        var invoice = Invoice(data);
        var issue = EInvoicingKit.Issue(data, invoice);

        var read = ReadsBack(issue.Document!, invoice.EInvoice!.File!);
        Assert.Equal(("RO12345678", "87654321", "RO87654321"), (read.Seller.VatId, read.Buyer.LegalRegistrationId?.Value, read.Buyer.VatId));
        Assert.Equal(("RO-CJ", "RO-B", "SECTOR3"), (read.Seller.Address.Subdivision, read.Buyer.Address.Subdivision, read.Buyer.Address.City));
        Assert.Equal(1573m, read.Totals.Payable);

        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay.AddDays(1));
        note.After![0].Quantity = 1;
        var corrected = EInvoiceCorrections.Issue(data, invoice, note);

        var credit = ReadsBack(corrected.Issue.Document!, note.EInvoice!.File!);
        Assert.Equal(EInvoiceTypeCodes.CreditNote, credit.TypeCode);
        var cited = Assert.Single(credit.PrecedingInvoices);
        Assert.Equal((invoice.InvoiceNumber, (DateOnly?)new DateOnly(2027, 3, 10)), (cited.Number, cited.IssueDate));
        Assert.Equal(605m, credit.Totals.Payable);
    }

    private static Invoice Issued(Core.Data.CompanyData data)
    {
        var invoice = Invoice(data);
        EInvoicingKit.Issue(data, invoice);
        return invoice;
    }

    private static CorrectionNote CreditPart(Core.Data.CompanyData data, Invoice invoice)
    {
        invoice.EInvoice!.Status = EInvoiceStatus.Accepted;
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay.AddDays(1));
        note.After![0].Quantity = 1;
        Assert.False(EInvoiceCorrections.Issue(data, invoice, note).Issue.Stopped);
        return note;
    }

    private static void NoSchemaErrors(string what, byte[] file)
    {
        var errors = EInvoiceSchemas.Ubl(file);
        Assert.True(errors.Count == 0, what + ": " + string.Join("; ", errors));
    }

    /// <summary>Reads the file Argo wrote and checks it holds everything the document it was written from held.</summary>
    private static EInvoiceDocument ReadsBack(EInvoiceDocument written, byte[] file)
    {
        var read = EInvoiceModules.TryRead(file, "factura.xml")!;
        Assert.Equal((written.Number, written.TypeCode, written.IssueDate, written.DueDate, written.Currency),
            (read.Number, read.TypeCode, read.IssueDate, read.DueDate, read.Currency));
        SameParty(written.Seller, read.Seller, seller: true);
        SameParty(written.Buyer, read.Buyer, seller: false);

        Assert.Equal(written.Lines.Count, read.Lines.Count);
        for (var i = 0; i < written.Lines.Count; i++)
        {
            var (w, r) = (written.Lines[i], read.Lines[i]);
            Assert.Equal((w.Id, w.Name, w.Quantity, w.UnitCode, w.NetPrice, w.NetAmount, w.VatCategory, w.VatRate),
                (r.Id, r.Name, r.Quantity, r.UnitCode, r.NetPrice, r.NetAmount, r.VatCategory, r.VatRate));
            Assert.Equal(w.Classifications.Select(c => (c.Value, c.Scheme)), r.Classifications.Select(c => (c.Value, c.Scheme)));
        }

        var (wt, rt) = (written.Totals, read.Totals);
        Assert.Equal((wt.LineNetTotal, wt.AllowanceTotal, wt.ChargeTotal, wt.TaxExclusive, wt.TaxTotal, wt.TaxInclusive, wt.Prepaid, wt.Rounding),
            (rt.LineNetTotal, rt.AllowanceTotal, rt.ChargeTotal, rt.TaxExclusive, rt.TaxTotal, rt.TaxInclusive, rt.Prepaid, rt.Rounding));
        Assert.Equal(wt.Payable, rt.Payable);
        Assert.Equal(written.VatBreakdown.Select(v => (v.Category, v.Rate, v.TaxableAmount, v.TaxAmount, v.ExemptionReasonCode, v.ExemptionReason)),
            read.VatBreakdown.Select(v => (v.Category, v.Rate, v.TaxableAmount, v.TaxAmount, v.ExemptionReasonCode, v.ExemptionReason)));
        Assert.Equal(written.PrecedingInvoices.Select(p => (p.Number, p.IssueDate)), read.PrecedingInvoices.Select(p => (p.Number, p.IssueDate)));
        Assert.Equal(written.PaymentInstructions.Select(p => (p.MeansCode, p.RemittanceInformation, string.Join(",", p.CreditTransfers.Select(t => t.AccountId)))),
            read.PaymentInstructions.Select(p => (p.MeansCode, p.RemittanceInformation, string.Join(",", p.CreditTransfers.Select(t => t.AccountId)))));
        return read;
    }

    private static void SameParty(EInvoiceParty written, EInvoiceParty read, bool seller)
    {
        Assert.Equal((written.Name, written.VatId, written.LegalRegistrationId?.Value), (read.Name, read.VatId, read.LegalRegistrationId?.Value));
        if (seller)
            Assert.Equal(written.TaxRegistrationId, read.TaxRegistrationId);
        Assert.Equal((written.ElectronicAddress?.Value, written.ElectronicAddress?.Scheme), (read.ElectronicAddress?.Value, read.ElectronicAddress?.Scheme));
        var (a, b) = (written.Address, read.Address);
        Assert.Equal((a.Line1, a.Line2, a.City, a.PostCode, a.Subdivision, a.CountryCode), (b.Line1, b.Line2, b.City, b.PostCode, b.Subdivision, b.CountryCode));
    }

    private static void SameParty(XElement party, EInvoiceParty read)
    {
        var address = party.Element(Cac + "PostalAddress");
        var vat = party.Elements(Cac + "PartyTaxScheme").FirstOrDefault(s => Text(s, Cac + "TaxScheme", Cbc + "ID") == "VAT");
        Assert.Equal((Text(party, Cac + "PartyLegalEntity", Cbc + "RegistrationName"), Text(party, Cac + "PartyName", Cbc + "Name"), Text(vat, Cbc + "CompanyID")),
            (read.Name, read.TradingName, read.VatId));
        Assert.Equal((Text(party, Cac + "PartyLegalEntity", Cbc + "CompanyID"), Text(party, Cbc + "EndpointID"), party.Element(Cbc + "EndpointID")?.Attribute("schemeID")?.Value),
            (read.LegalRegistrationId?.Value, read.ElectronicAddress?.Value, read.ElectronicAddress?.Scheme));
        Assert.Equal(party.Elements(Cac + "PartyIdentification").Select(i => Text(i, Cbc + "ID")), read.Identifiers.Select(i => (string?)i.Value));
        Assert.Equal((Text(address, Cbc + "StreetName"), Text(address, Cbc + "CityName"), Text(address, Cbc + "PostalZone"), Text(address, Cbc + "CountrySubentity"),
                Text(address, Cac + "Country", Cbc + "IdentificationCode")),
            (read.Address.Line1, read.Address.City, read.Address.PostCode, read.Address.Subdivision, (string?)read.Address.CountryCode));
    }

    private static void SameLine(XElement line, EInvoiceLine read, bool credit)
    {
        var quantity = line.Element(Cbc + (credit ? "CreditedQuantity" : "InvoicedQuantity"))!;
        var item = line.Element(Cac + "Item");
        Assert.Equal((Text(line, Cbc + "ID"), Amount(quantity), quantity.Attribute("unitCode")?.Value, Amount(line, Cbc + "LineExtensionAmount"), Text(item, Cbc + "Name")),
            ((string?)read.Id, read.Quantity, (string?)read.UnitCode, read.NetAmount, (string?)read.Name));
        Assert.Equal((Text(item, Cac + "ClassifiedTaxCategory", Cbc + "ID"), Number(item, Cac + "ClassifiedTaxCategory", Cbc + "Percent")),
            ((string?)read.VatCategory, read.VatRate));
        Assert.Equal((Amount(line, Cac + "Price", Cbc + "PriceAmount"), Number(line, Cac + "Price", Cbc + "BaseQuantity")), (read.NetPrice, read.BaseQuantity));
        Assert.Equal(item!.Elements(Cac + "CommodityClassification").Select(c => (Text(c, Cbc + "ItemClassificationCode"), c.Element(Cbc + "ItemClassificationCode")?.Attribute("listID")?.Value)),
            read.Classifications.Select(c => ((string?)c.Value, c.Scheme)));
        Assert.Equal(line.Elements(Cac + "AllowanceCharge").Select(a => (Text(a, Cbc + "ChargeIndicator") == "true", Amount(a, Cbc + "Amount"), Text(a, Cbc + "AllowanceChargeReasonCode"))),
            read.AllowancesCharges.Select(a => (a.IsCharge, a.Amount, a.ReasonCode)));
    }

    private static decimal? TaxAmountIn(XElement root, string currency) =>
        root.Elements(Cac + "TaxTotal").Select(t => t.Element(Cbc + "TaxAmount")!).Where(a => a.Attribute("currencyID")?.Value == currency).Select(a => (decimal?)Amount(a)).FirstOrDefault();

    private static string? Text(XElement? element, params XName[] path)
    {
        foreach (var name in path)
            element = element?.Element(name);
        return element?.Value.Trim();
    }

    private static decimal Amount(XElement element, params XName[] path) => Number(element, path) ?? throw new InvalidOperationException("No amount at " + string.Join("/", path));

    private static decimal? Number(XElement? element, params XName[] path) =>
        Text(element, path) is { } text ? decimal.Parse(text, CultureInfo.InvariantCulture) : null;

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
