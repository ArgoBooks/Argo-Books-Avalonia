using System.Globalization;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Syntax;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.German;

/// <summary>FeRD's ZUGFeRD 2.2 sample PDFs from the ZUGFeRD corpus, read as a supplier's invoice dropped in and checked against the XML inside them.</summary>
public class GermanSampleTests
{
    private static readonly DateTime Received = new(2027, 3, 10, 8, 0, 0, DateTimeKind.Utc);

    private static byte[] Sample(string name) => File.ReadAllBytes(EInvoiceTestData.Fixture("Germany", name));

    private static EInvoiceDocument Read(string pdf) => EInvoiceModules.TryRead(Sample(pdf), pdf)!;

    [Theory]
    [InlineData("EN16931_Einfach", EInvoiceTypeCodes.Invoice, "2018-03-05", 2, "529.87")]
    [InlineData("EN16931_Gutschrift", EInvoiceTypeCodes.SelfBilled, "2018-03-05", 2, "529.87")]
    [InlineData("EN16931_Rabatte", EInvoiceTypeCodes.Invoice, "2018-06-05", 4, "165.07")]
    public void ASamplePdf_ReadsAsTheXmlInsideIt(string name, string typeCode, string issued, int lines, string payable)
    {
        var pdf = Sample(name + ".pdf");

        var item = GermanIncoming.FromFile(pdf, name + ".pdf", IncomingEInvoiceSource.File, Received)!;
        var read = EInvoiceModules.TryRead(pdf, name + ".pdf")!;
        var xml = new CiiReader().Read(Sample(name + ".cii.xml"));

        Assert.Equal((EInvoiceSourceFormat.Zugferd, IncomingEInvoiceStatus.New, "471102", "Lieferant GmbH", "DE123456789", "EUR"),
            (item.Format, item.Status, item.Number, item.SupplierName, item.SupplierTaxId, item.Currency));
        Assert.Equal(DateTime.Parse(issued, CultureInfo.InvariantCulture), item.IssueDate);
        Assert.Equal(decimal.Parse(payable, CultureInfo.InvariantCulture), item.Total);
        Assert.Equal((typeCode, lines), (read.TypeCode, read.Lines.Count));
        Assert.Equal(ReadBackLines.Of(xml, withSpecification: true), ReadBackLines.Of(read, withSpecification: true));
        var embedded = Assert.Single(PdfEmbeddedFiles.Read(pdf));
        Assert.Equal(("factur-x.xml", "Alternative", true), (embedded.Name, embedded.Relationship, embedded.IsDocumentLevel));
        Assert.Empty(EInvoiceSchemas.Cii(embedded.Content));
    }

    [Fact]
    public void TheSimpleSample_GivesItsPartiesLinesAndVat()
    {
        var read = Read("EN16931_Einfach.pdf");

        Assert.Equal(("Lieferant GmbH", "DE123456789", "201/113/40209", "Lieferantenstraße 20", "München", "80333", "DE"),
            (read.Seller.Name, read.Seller.VatId, read.Seller.TaxRegistrationId, read.Seller.Address.Line1, read.Seller.Address.City, read.Seller.Address.PostCode, read.Seller.Address.CountryCode));
        Assert.Equal(("Kunden AG Mitte", "Kundenstraße 15", "Frankfurt", "69876", "DE"),
            (read.Buyer.Name, read.Buyer.Address.Line1, read.Buyer.Address.City, read.Buyer.Address.PostCode, read.Buyer.Address.CountryCode));
        Assert.Equal([("Trennblätter A4", 20m, "H87", 9.9m, 198m, "S", 19m), ("Joghurt Banane", 50m, "H87", 5.5m, 275m, "S", 7m)],
            read.Lines.Select(l => (l.Name, l.Quantity, l.UnitCode, l.NetPrice, l.NetAmount, l.VatCategory, l.VatRate ?? 0m)));
        Assert.Equal([("S", 7m, 275m, 19.25m), ("S", 19m, 198m, 37.62m)], read.VatBreakdown.Select(v => (v.Category, v.Rate, v.TaxableAmount, v.TaxAmount)));
        Assert.Equal((473m, 56.87m, 529.87m, 529.87m), (read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.TaxInclusive, read.Totals.Payable));
    }

    [Fact]
    public void TheDiscountSample_KeepsItsAllowancesChargeAndPrepaidAmount()
    {
        var read = Read("EN16931_Rabatte.pdf");

        Assert.Equal("2013-471331", read.OrderReference);
        Assert.Equal([(false, 1m, "Sondernachlass", 19m), (false, 13.73m, "Sondernachlass", 7m), (true, 5.8m, "Versandkosten", 7m)],
            read.AllowancesCharges.Select(a => (a.IsCharge, a.Amount, a.Reason, a.VatRate ?? 0m)));
        Assert.Equal([("S", 7m, 129.37m, 9.06m), ("S", 19m, 64.4m, 12.24m)], read.VatBreakdown.Select(v => (v.Category, v.Rate, v.TaxableAmount, v.TaxAmount)));
        Assert.Equal((202.7m, 14.73m, 5.8m, 193.77m, 21.3m, 215.07m, 50m, 165.07m),
            (read.Totals.LineNetTotal, read.Totals.AllowanceTotal, read.Totals.ChargeTotal, read.Totals.TaxExclusive, read.Totals.TaxTotal,
                read.Totals.TaxInclusive, read.Totals.Prepaid, read.Totals.Payable));
    }

    [Fact]
    public void TheXRechnungSample_IsReadWithItsLeitwegId()
    {
        var pdf = Sample("XRECHNUNG_Einfach.pdf");

        var item = GermanIncoming.FromFile(pdf, "XRECHNUNG_Einfach.pdf", IncomingEInvoiceSource.File, Received)!;
        var read = EInvoiceModules.TryRead(pdf, "XRECHNUNG_Einfach.pdf")!;
        var embedded = Assert.Single(PdfEmbeddedFiles.Read(pdf));

        Assert.Equal(("xrechnung.xml", "Source", true), (embedded.Name, embedded.Relationship, embedded.IsDocumentLevel));
        Assert.Empty(EInvoiceSchemas.Cii(embedded.Content));
        Assert.Equal((EInvoiceSourceFormat.Zugferd, "urn:cen.eu:en16931:2017#compliant#urn:xoev-de:kosit:standard:xrechnung_2.1", 529.87m),
            (item.Format, item.Profile, item.Total));
        Assert.Equal("04011000-12345-34", read.BuyerReference);
        Assert.Equal(ReadBackLines.Of(new CiiReader().Read(embedded.Content), withSpecification: true), ReadBackLines.Of(read, withSpecification: true));
    }
}
