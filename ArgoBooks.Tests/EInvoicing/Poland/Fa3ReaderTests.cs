using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Poland;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Poland.PolandTestData;

namespace ArgoBooks.Tests.EInvoicing.Poland;

/// <summary>A supplier's FA(3) invoice reads back into the same parties, amounts and references it was written with.</summary>
public class Fa3ReaderTests
{
    private readonly Fa3Reader _reader = new();

    [Fact]
    public void Invoice_ReadsBackItsPartiesLinesAndTotals()
    {
        var (data, invoice) = Company();
        var written = Document(data, invoice);
        var file = Write(data, written);

        Assert.True(_reader.CanRead(file, "faktura.xml"));
        var read = _reader.Read(file);

        Assert.Equal("FV/2027/03/12", read.Number);
        Assert.Equal(new DateOnly(2027, 3, 10), read.IssueDate);
        Assert.Equal(new DateOnly(2027, 3, 24), read.DueDate);
        Assert.Equal(EInvoiceTypeCodes.Invoice, read.TypeCode);
        Assert.Equal("PLN", read.Currency);
        Assert.Equal("PL" + SellerNip, read.Seller.VatId);
        Assert.Equal("Wisła Usługi Sp. z o.o.", read.Seller.Name);
        Assert.Equal("PL" + BuyerNip, read.Buyer.VatId);
        Assert.Equal(2, read.Lines.Count);
        Assert.Equal(["23", "8"], read.Lines.Select(l => l.VatRate?.ToString("0", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(written.Totals.TaxInclusive, read.Totals.TaxInclusive);
        Assert.Equal(written.Totals.TaxTotal, read.Totals.TaxTotal);
        Assert.Equal(written.Totals.TaxExclusive, read.Totals.TaxExclusive);
        Assert.Equal(EInvoiceSourceFormat.KsefFa3, read.Source!.Format);
        Assert.Equal("PL61109010140000071219812874", read.PaymentInstructions.Single().CreditTransfers.Single().AccountId);
    }

    [Fact]
    public void CreditNote_ReadsAsACreditNoteCitingTheOriginal()
    {
        var (data, invoice) = Company();
        var after = new List<LineItem>
        {
            new() { Description = "Usługi doradcze", Quantity = 2, UnitPrice = 120m, TaxCodeId = "PL:standard", Unit = "hr" },
            new() { Description = "Książka fachowa", Quantity = 1, UnitPrice = 40m, TaxCodeId = "PL:reduced-8" }
        };
        var file = Write(data, Correction(data, invoice, after, EInvoiceTypeCodes.CreditNote));

        var read = _reader.Read(file);

        Assert.Equal(EInvoiceTypeCodes.CreditNote, read.TypeCode);
        Assert.Equal("KOR", read.Country.Poland!.Kind);
        Assert.Equal("Błędna cena", read.CorrectionReason);
        Assert.Equal(OriginalKsefNumber, read.PrecedingInvoices.Single().SystemId);
        Assert.Equal("FV/2027/03/12", read.PrecedingInvoices.Single().Number);
        Assert.Equal(73.8m, read.Totals.TaxInclusive);
        Assert.Equal(60m, read.VatBreakdown.Single().TaxableAmount);
    }

    [Fact]
    public void Consumer_ReadsAsAConsumer()
    {
        var (data, invoice) = Company();
        data.Customers[0].TaxNumber = null;
        var read = _reader.Read(Write(data, Document(data, invoice)));

        Assert.True(read.Buyer.IsConsumer);
        Assert.Null(read.Buyer.VatId);
    }

    [Fact]
    public void OtherXml_IsNotAnFa3Invoice()
    {
        Assert.False(_reader.CanRead("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\"/>"u8.ToArray(), "x.xml"));
        Assert.False(_reader.CanRead("<Faktura xmlns=\"http://crd.gov.pl/wzor/2023/06/29/12648/\"/>"u8.ToArray(), "fa2.xml"));
    }
}
