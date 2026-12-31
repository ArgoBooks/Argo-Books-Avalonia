using System.Text;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Model;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>Suppliers' CFDI 4.0 and 3.3 files read into the shared model.</summary>
public class RecvCfdiReaderTests
{
    private static readonly CfdiReader Reader = new();

    [Fact]
    public void Cfdi40_ReadsTheHeaderPartiesLineAndTotals_PastTheByteOrderMarkAndTheAddenda()
    {
        var content = RecvKit.File(RecvKit.FibraFile);
        Assert.Equal(0xEF, content[0]);

        Assert.True(Reader.CanRead(content, "F-20931.xml"));
        var document = Reader.Read(content);

        Assert.Equal("F-20931", document.Number);
        Assert.Equal(EInvoiceTypeCodes.Invoice, document.TypeCode);
        Assert.Equal(new DateOnly(2026, 12, 28), document.IssueDate);
        Assert.Equal(new DateOnly(2027, 1, 12), document.DueDate);
        Assert.Equal("PUE, transferencia (03)", document.PaymentTerms);
        Assert.Equal("MXN", document.Currency);
        Assert.Null(document.TaxCurrency);
        Assert.Equal(("Fibra Occidente, S.A. de C.V.", RecvKit.FibraRfc, "44100"), (document.Seller.Name, document.Seller.VatId, document.Seller.Address?.PostCode));
        Assert.StartsWith("601 ", document.Seller.AdditionalLegalInfo);
        Assert.Equal((RecvKit.CompanyRfc, "26015"), (document.Buyer.VatId, document.Buyer.Address?.PostCode));
        Assert.Equal((EInvoiceSourceFormat.Cfdi, "CFDI 4.0"), (document.Source!.Format, document.Source.Profile));

        var line = Assert.Single(document.Lines);
        Assert.Equal("Servicio de internet empresarial 200 Mbps, diciembre", line.Name);
        Assert.Equal((1m, "E48", 1450m, 1450m), (line.Quantity, line.UnitCode, line.NetPrice, line.NetAmount));
        Assert.Equal((EInvoiceVatCategories.Standard, (decimal?)16m), (line.VatCategory, line.VatRate));
        Assert.Equal("INT-200", line.SellerItemId);
        Assert.Equal(("81161700", "SAT"), (line.Classifications[0].Value, line.Classifications[0].Scheme));

        var vat = Assert.Single(document.VatBreakdown);
        Assert.Equal((EInvoiceVatCategories.Standard, 16m, 1450m, 232m), (vat.Category, vat.Rate, vat.TaxableAmount, vat.TaxAmount));
        var totals = document.Totals;
        Assert.Equal((1450m, 232m, 1682m, 0m, 1682m), (totals.LineNetTotal, totals.TaxTotal, totals.TaxInclusive, totals.Rounding, totals.Payable));
    }

    [Fact]
    public void Facts_KeepTheStampAndSealTail()
    {
        var facts = CfdiReader.Facts(RecvKit.File(RecvKit.FibraFile))!;

        Assert.Equal(RecvKit.FibraUuid, facts.Uuid);
        Assert.Equal(new DateTime(2026, 12, 28, 10, 16, 3), facts.StampedAt);
        Assert.Equal("rH8/bw==", facts.SealTail);
        Assert.Equal(("F", "20931"), (facts.Series, facts.Folio));
        Assert.Equal(("601", "G03"), (facts.IssuerRegimen, facts.ReceiverUse));
    }

    [Fact]
    public void Cfdi33_ReadsEachRate_AndTheExemptLine_FromTheConcepts()
    {
        var content = RecvKit.File("cfdi33-abarrotes.xml");

        var document = Reader.Read(content);
        var facts = CfdiReader.Facts(content)!;

        Assert.Equal(("3.3", "CFDI 3.3"), (facts.Version, document.Source!.Profile));
        Assert.Equal("4F7C2D1A-8B3E-4C5D-9E6F-A1B2C3D4E5F6", facts.Uuid);
        Assert.Equal("A-1187", document.Number);
        Assert.Equal("PUE, efectivo (01)", document.PaymentTerms);
        Assert.Null(document.DueDate);
        Assert.Equal([(EInvoiceVatCategories.Zero, (decimal?)0m), (EInvoiceVatCategories.Standard, 16m), (EInvoiceVatCategories.Exempt, 0m)],
            document.Lines.Select(l => (l.VatCategory, l.VatRate)));
        Assert.Equal([(EInvoiceVatCategories.Zero, 0m, 1200m, 0m), (EInvoiceVatCategories.Standard, 16m, 500m, 80m), (EInvoiceVatCategories.Exempt, 0m, 700m, 0m)],
            document.VatBreakdown.Select(v => (v.Category, v.Rate, v.TaxableAmount, v.TaxAmount)));
        Assert.Equal((2400m, 80m, 2480m, 2480m), (document.Totals.LineNetTotal, document.Totals.TaxTotal, document.Totals.TaxInclusive, document.Totals.Payable));
    }

    [Fact]
    public void Egreso_IsACreditNoteCitingTheCfdiItCredits_InTheDefaultNamespace()
    {
        var content = RecvKit.File("cfdi40-egreso.xml");

        Assert.True(Reader.CanRead(content, null));
        var document = Reader.Read(content);

        Assert.Equal(EInvoiceTypeCodes.CreditNote, document.TypeCode);
        Assert.Equal("NC-311", document.Number);
        var preceding = Assert.Single(document.PrecedingInvoices);
        Assert.Equal((RecvKit.FibraUuid, RecvKit.FibraUuid), (preceding.Number, preceding.SystemId));
        Assert.Equal(("01", RecvKit.FibraUuid), (CfdiReader.Facts(content)!.Relations[0].Relationship, CfdiReader.Facts(content)!.Relations[0].Uuids[0]));
        Assert.Equal((250m, 40m, 290m), (document.Totals.LineNetTotal, document.Totals.TaxTotal, document.Totals.Payable));
    }

    [Fact]
    public void Withholdings_ComeOffWhatIsPayable_NotOffTheInvoiceTotal()
    {
        var content = RecvKit.File("cfdi40-honorarios.xml");

        var document = Reader.Read(content);
        var facts = CfdiReader.Facts(content)!;

        Assert.Equal("57", document.Number);
        Assert.Equal("GORA800101AB1", document.Seller.VatId);
        Assert.StartsWith("612 ", document.Seller.AdditionalLegalInfo);
        Assert.Equal([(CfdiTax.Isr, 1000m), (CfdiTax.Iva, 1066.67m)], facts.Withheld.Select(w => (w.Tax, w.Amount)));
        Assert.Equal(2066.67m, facts.WithheldTotal);
        Assert.Equal((10000m, 1600m, 11600m, 0m, 9533.33m),
            (document.Totals.LineNetTotal, document.Totals.TaxTotal, document.Totals.TaxInclusive, document.Totals.Rounding, document.Totals.Payable));
        Assert.Equal("PPD, transferencia (03)", document.PaymentTerms);
    }

    [Fact]
    public void Ieps_JoinsTheLineCost_AndIvaIsChargedOnTop()
    {
        var content = RecvKit.File("cfdi40-ieps.xml");

        var document = Reader.Read(content);

        var line = Assert.Single(document.Lines);
        Assert.Equal((15000m, 16200m), (line.Quantity * line.NetPrice, line.NetAmount));
        var ieps = Assert.Single(line.AllowancesCharges);
        Assert.Equal((true, 1200m, "IEPS"), (ieps.IsCharge, ieps.Amount, ieps.Reason));
        var vat = Assert.Single(document.VatBreakdown);
        Assert.Equal((16m, 16200m, 2592m), (vat.Rate, vat.TaxableAmount, vat.TaxAmount));
        Assert.Equal((16200m, 2592m, 18792m, 0m), (document.Totals.LineNetTotal, document.Totals.TaxTotal, document.Totals.TaxInclusive, document.Totals.Rounding));
        Assert.Equal(new DateOnly(2027, 3, 5), document.DueDate);
        Assert.Equal([(CfdiTax.Ieps, 1200m), (CfdiTax.Iva, 2592m)], CfdiReader.Facts(content)!.Transferred.Select(t => (t.Tax, t.Amount)));
    }

    [Theory]
    [InlineData("P")]
    [InlineData("T")]
    [InlineData("N")]
    public void PaymentTransferAndPayrollCfdis_AreNoBills(string type)
    {
        var content = type == "P" ? RecvKit.File("cfdi40-pago.xml") : RecvKit.Cfdi(type, "11111111-2222-4333-8444-555555555555");

        Assert.False(Reader.CanRead(content, null));
        Assert.Throws<InvalidDataException>(() => Reader.Read(content));
        Assert.Equal(type, CfdiReader.Facts(content)!.Type);
    }

    [Fact]
    public void Pago_GivesThePaymentsTotal()
    {
        var facts = CfdiReader.Facts(RecvKit.File("cfdi40-pago.xml"))!;

        Assert.Equal((1682m, "MXN"), (facts.PaymentsTotal, facts.PaymentsCurrency));
        Assert.Equal("XXX", facts.Currency);
    }

    [Fact]
    public void OtherXml_IsNoCfdi()
    {
        var ubl = Encoding.UTF8.GetBytes("""<?xml version="1.0"?><Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"/>""");
        var oldCfdi = Encoding.UTF8.GetBytes("""<?xml version="1.0"?><cfdi:Comprobante xmlns:cfdi="http://www.sat.gob.mx/cfd/3" Version="3.2"/>""");

        Assert.Null(CfdiReader.Facts(ubl));
        Assert.Null(CfdiReader.Facts(oldCfdi));
        Assert.Null(CfdiReader.Facts("not xml"u8.ToArray()));
        Assert.False(Reader.CanRead(ubl, "invoice.xml"));
    }
}
