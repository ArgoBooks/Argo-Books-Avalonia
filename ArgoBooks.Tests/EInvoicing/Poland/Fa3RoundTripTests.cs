using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Poland;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Poland.PolandTestData;

namespace ArgoBooks.Tests.EInvoicing.Poland;

/// <summary>What Poland's module writes reads back through the FA(3) reader with nothing lost.</summary>
public sealed class Fa3RoundTripTests
{
    private static EInvoiceDocument ReadBack(CompanyData data, EInvoiceDocument document)
    {
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Poland, Format = EInvoiceFormat.KsefFa3, Environment = EInvoiceEnvironment.Test,
            IssuedAt = new DateTime(2027, 3, 10, 9, 0, 0, DateTimeKind.Utc)
        };
        var file = new PolandModule().Write(data, document, record);
        Assert.Empty(SchemaErrors(file.Content));
        return new Fa3Reader().Read(file.Content);
    }

    [Fact]
    public void AnInvoice_KeepsItsPartiesLinesUnitsVatRowsAndTotals()
    {
        var (data, invoice) = Company();
        invoice.LineItems.Add(new LineItem { Description = "Opakowanie zbiorcze", Quantity = 3, UnitPrice = 12.5m, TaxCodeId = "PL:standard", Unit = "Pack" });
        var written = Document(data, invoice);

        var read = ReadBack(data, written);

        Assert.Equal((written.Number, written.IssueDate, written.Currency), (read.Number, read.IssueDate, read.Currency));
        Assert.Equal(written.DueDate, read.DueDate);
        Assert.Equal(("Wisła Usługi Sp. z o.o.", "PL" + SellerNip, SellerNip), (read.Seller.Name, read.Seller.VatId, read.Seller.TaxRegistrationId));
        Assert.Equal(("ul. Marszałkowska 10", "00-590 Warszawa", "PL"), (read.Seller.Address.Line1, read.Seller.Address.Line2, read.Seller.Address.CountryCode));
        Assert.Equal(("faktury@wisla.example", "+48 22 1234567"), (read.Seller.Contact!.Email, read.Seller.Contact.Phone));
        Assert.Equal(("Kowalski Sp. z o.o.", "PL" + BuyerNip, false), (read.Buyer.Name, read.Buyer.VatId, read.Buyer.IsConsumer));
        Assert.Equal(("ul. Długa 5", "31-147 Kraków", "PL"), (read.Buyer.Address.Line1, read.Buyer.Address.Line2, read.Buyer.Address.CountryCode));
        Assert.Equal("ksiegowosc@kowalski.example", read.Buyer.Contact!.Email);

        Assert.Equal(["HUR", "C62", "XPK"], read.Lines.Select(l => l.UnitCode));
        Assert.Equal(written.Lines.Select(l => (l.Name, l.Quantity, l.UnitCode, l.NetPrice, l.NetAmount, l.VatCategory, l.VatRate)),
            read.Lines.Select(l => (l.Name, l.Quantity, l.UnitCode, l.NetPrice, l.NetAmount, l.VatCategory, l.VatRate)));
        Assert.Equal(written.VatBreakdown.Select(v => (v.Category, v.Rate, v.TaxableAmount, v.TaxAmount)),
            read.VatBreakdown.Select(v => (v.Category, v.Rate, v.TaxableAmount, v.TaxAmount)));
        Assert.Equal((written.Totals.LineNetTotal, written.Totals.TaxExclusive, written.Totals.TaxTotal, written.Totals.TaxInclusive, written.Totals.Payable),
            (read.Totals.LineNetTotal, read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.TaxInclusive, read.Totals.Payable));
        Assert.Equal(("PL61109010140000071219812874", "WBKPPLPP"),
            (read.PaymentInstructions.Single().CreditTransfers.Single().AccountId, read.PaymentInstructions.Single().CreditTransfers.Single().ProviderId));
    }

    [Fact]
    public void ACorrectionRestatingTheInvoice_KeepsWhatItCitesAndWhatChanged()
    {
        var (data, invoice) = Company();
        var after = new List<LineItem>
        {
            new() { Description = "Usługi doradcze", Quantity = 3, UnitPrice = 150m, TaxCodeId = "PL:standard", Unit = "hr" },
            new() { Description = "Książka fachowa", Quantity = 1, UnitPrice = 40m, TaxCodeId = "PL:reduced-8" }
        };
        var written = Correction(data, invoice, after, EInvoiceTypeCodes.Corrected);

        var read = ReadBack(data, written);

        Assert.Equal((written.Number, written.IssueDate), (read.Number, read.IssueDate));
        Assert.Equal(("KOR", "Błędna cena"), (read.Country.Poland!.Kind, read.CorrectionReason));
        Assert.Equal(EInvoiceTypeCodes.DebitNote, read.TypeCode);
        var cited = Assert.Single(read.PrecedingInvoices);
        Assert.Equal(("FV/2027/03/12", OriginalKsefNumber), (cited.Number, cited.SystemId));
        Assert.Equal(new DateOnly(2027, 3, 10), cited.IssueDate);
        Assert.Equal(("Wisła Usługi Sp. z o.o.", "PL" + SellerNip), (read.Seller.Name, read.Seller.VatId));
        Assert.Equal(("Kowalski Sp. z o.o.", "PL" + BuyerNip), (read.Buyer.Name, read.Buyer.VatId));

        Assert.Equal([(EInvoiceVatCategories.Standard, 23m, 150m, 34.5m), (EInvoiceVatCategories.Standard, 8m, 0m, 0m)],
            read.VatBreakdown.Select(v => (v.Category, v.Rate, v.TaxableAmount, v.TaxAmount)));
        Assert.Equal([150m, 0m], read.Lines.Select(l => l.NetAmount));
        Assert.Equal((150m, 34.5m, 184.5m), (read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.TaxInclusive));
    }
}
