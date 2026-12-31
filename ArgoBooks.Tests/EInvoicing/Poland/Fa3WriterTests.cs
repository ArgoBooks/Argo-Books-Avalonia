using System.Globalization;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Poland;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Poland.PolandTestData;

namespace ArgoBooks.Tests.EInvoicing.Poland;

/// <summary>Every kind of invoice Argo Books sends to KSeF is valid against the Ministry's FA(3) schema and carries the amounts it should.</summary>
public class Fa3WriterTests
{
    private static decimal Number(XElement fa, string name) =>
        decimal.Parse(fa.Element(Ns + name)!.Value, CultureInfo.InvariantCulture);

    private static void AssertValid(byte[] file)
    {
        var errors = SchemaErrors(file);
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors) + Environment.NewLine + System.Text.Encoding.UTF8.GetString(file));
    }

    [Fact]
    public void VatInvoice_IsValidAndCarriesTheVatByRate()
    {
        var (data, invoice) = Company();
        invoice.Notes = "Dziękujemy za współpracę.";
        var document = Document(data, invoice);
        var file = Write(data, document);

        AssertValid(file);
        var root = XDocument.Load(new MemoryStream(file)).Root!;
        var fa = root.Element(Ns + "Fa")!;
        Assert.Equal(SellerNip, root.Element(Ns + "Podmiot1")!.Element(Ns + "DaneIdentyfikacyjne")!.Element(Ns + "NIP")!.Value);
        Assert.Equal(BuyerNip, root.Element(Ns + "Podmiot2")!.Element(Ns + "DaneIdentyfikacyjne")!.Element(Ns + "NIP")!.Value);
        Assert.Equal("VAT", fa.Element(Ns + "RodzajFaktury")!.Value);
        Assert.Equal("FV/2027/03/12", fa.Element(Ns + "P_2")!.Value);
        Assert.Equal(300m, Number(fa, "P_13_1"));
        Assert.Equal(69m, Number(fa, "P_14_1"));
        Assert.Equal(40m, Number(fa, "P_13_2"));
        Assert.Equal(3.2m, Number(fa, "P_14_2"));
        Assert.Equal(412.2m, Number(fa, "P_15"));
        Assert.Equal(["23", "8"], fa.Elements(Ns + "FaWiersz").Select(r => r.Element(Ns + "P_12")!.Value));
        Assert.Equal("godz.", fa.Elements(Ns + "FaWiersz").First().Element(Ns + "P_8A")!.Value);
        Assert.Equal("2", fa.Element(Ns + "Adnotacje")!.Element(Ns + "P_18A")!.Value);
        Assert.NotNull(fa.Element(Ns + "Adnotacje")!.Element(Ns + "Zwolnienie")!.Element(Ns + "P_19N"));
        Assert.Equal("PL61109010140000071219812874", fa.Element(Ns + "Platnosc")!.Element(Ns + "RachunekBankowy")!.Element(Ns + "NrRB")!.Value);
        Assert.Equal("2027-03-24", fa.Element(Ns + "Platnosc")!.Element(Ns + "TerminPlatnosci")!.Element(Ns + "Termin")!.Value);
        Assert.Equal("Dziękujemy za współpracę.", root.Element(Ns + "Stopka")!.Element(Ns + "Informacje")!.Element(Ns + "StopkaFaktury")!.Value);
    }

    [Fact]
    public void DiscountAndShipping_AreRowsOfTheirOwnSoTheSumsMatchTheRows()
    {
        var (data, invoice) = Company();
        invoice.DiscountAmount = 20m;
        invoice.ShippingAmount = 15m;
        var document = Document(data, invoice);
        var file = Write(data, document);

        AssertValid(file);
        var fa = Fa(file);
        var rows = fa.Elements(Ns + "FaWiersz").ToList();
        Assert.True(rows.Count > 2);
        Assert.Equal(Enumerable.Range(1, rows.Count).Select(i => i.ToString(CultureInfo.InvariantCulture)), rows.Select(r => r.Element(Ns + "NrWierszaFa")!.Value));
        var rowNet = rows.Sum(r => decimal.Parse(r.Element(Ns + "P_11")!.Value, CultureInfo.InvariantCulture));
        var sumNet = fa.Elements().Where(e => e.Name.LocalName.StartsWith("P_13_", StringComparison.Ordinal)).Sum(e => decimal.Parse(e.Value, CultureInfo.InvariantCulture));
        Assert.Equal(sumNet, rowNet);
        Assert.Equal(document.Totals.TaxInclusive, Number(fa, "P_15"));
    }

    [Fact]
    public void Consumer_IsWrittenWithoutAnId()
    {
        var (data, invoice) = Company();
        var customer = data.Customers[0];
        customer.TaxNumber = null;
        customer.CompanyName = null;
        var file = Write(data, Document(data, invoice));

        AssertValid(file);
        var id = XDocument.Load(new MemoryStream(file)).Root!.Element(Ns + "Podmiot2")!.Element(Ns + "DaneIdentyfikacyjne")!;
        Assert.Equal("1", id.Element(Ns + "BrakID")!.Value);
        Assert.Equal("Jan Kowalski", id.Element(Ns + "Nazwa")!.Value);
    }

    [Fact]
    public void EuBuyer_IsWrittenWithTheirVatNumber()
    {
        var (data, invoice) = Company();
        var customer = data.Customers[0];
        customer.TaxNumber = "DE123456789";
        customer.Address = new Address { Street = "Marktplatz 5", City = "München", ZipCode = "80331", Country = "Germany" };
        var file = Write(data, Document(data, invoice));

        AssertValid(file);
        var id = XDocument.Load(new MemoryStream(file)).Root!.Element(Ns + "Podmiot2")!.Element(Ns + "DaneIdentyfikacyjne")!;
        Assert.Equal("DE", id.Element(Ns + "KodUE")!.Value);
        Assert.Equal("123456789", id.Element(Ns + "NrVatUE")!.Value);
    }

    [Fact]
    public void BuyerOutsideTheEu_IsWrittenWithTheirCountryAndNumber()
    {
        var (data, invoice) = Company();
        var customer = data.Customers[0];
        customer.TaxNumber = "123456789RT0001";
        customer.Address = new Address { Street = "1 Main St", City = "Toronto", ZipCode = "M5V 1A1", Country = "Canada" };
        var file = Write(data, Document(data, invoice));

        AssertValid(file);
        var id = XDocument.Load(new MemoryStream(file)).Root!.Element(Ns + "Podmiot2")!.Element(Ns + "DaneIdentyfikacyjne")!;
        Assert.Equal("CA", id.Element(Ns + "KodKraju")!.Value);
        Assert.Equal("123456789RT0001", id.Element(Ns + "NrID")!.Value);
    }

    [Fact]
    public void ExemptLine_NamesTheLegalBasis()
    {
        var (data, invoice) = Company();
        invoice.LineItems.Add(new LineItem { Description = "Szkolenie", Quantity = 1, UnitPrice = 500m, TaxCodeId = "PL:exempt" });
        var file = Write(data, Document(data, invoice));

        AssertValid(file);
        var fa = Fa(file);
        var exemption = fa.Element(Ns + "Adnotacje")!.Element(Ns + "Zwolnienie")!;
        Assert.Equal("1", exemption.Element(Ns + "P_19")!.Value);
        Assert.Contains("art. 43 ust. 1", exemption.Element(Ns + "P_19A")!.Value);
        Assert.Equal(500m, Number(fa, "P_13_7"));
        Assert.Contains(fa.Elements(Ns + "FaWiersz"), r => r.Element(Ns + "P_12")!.Value == "zw");
    }

    [Fact]
    public void SplitPayment_IsMarked()
    {
        var (data, invoice) = Company();
        invoice.LineItems[0].TaxCodeId = PolandModule.SplitPaymentCode;
        invoice.LineItems[0].UnitPrice = 8000m;
        var file = Write(data, Document(data, invoice));

        AssertValid(file);
        var fa = Fa(file);
        Assert.Equal("1", fa.Element(Ns + "Adnotacje")!.Element(Ns + "P_18A")!.Value);
        Assert.Equal("1", fa.Elements(Ns + "FaWiersz").First().Element(Ns + "P_12_Zal_15")!.Value);
    }

    [Fact]
    public void ForeignCurrency_ShowsTheVatInZloty()
    {
        var (data, invoice) = Company("EUR");
        var document = Document(data, invoice);
        var file = Write(data, document);

        AssertValid(file);
        var fa = Fa(file);
        Assert.Equal("EUR", fa.Element(Ns + "KodWaluty")!.Value);
        Assert.Equal(Math.Round(Number(fa, "P_14_1") * 4.25m, 2), Number(fa, "P_14_1W"));
        Assert.Equal(Math.Round(Number(fa, "P_14_2") * 4.25m, 2), Number(fa, "P_14_2W"));
    }

    [Fact]
    public void CreditNote_IsAKorCitingTheOriginalsKsefNumber()
    {
        var (data, invoice) = Company();
        var after = new List<LineItem>
        {
            new() { Description = "Usługi doradcze", Quantity = 2, UnitPrice = 120m, TaxCodeId = "PL:standard", Unit = "hr" },
            new() { Description = "Książka fachowa", Quantity = 1, UnitPrice = 40m, TaxCodeId = "PL:reduced-8" }
        };
        var document = Correction(data, invoice, after, EInvoiceTypeCodes.CreditNote);
        var file = Write(data, document);

        AssertValid(file);
        var fa = Fa(file);
        Assert.Equal("KOR", fa.Element(Ns + "RodzajFaktury")!.Value);
        Assert.Equal("Błędna cena", fa.Element(Ns + "PrzyczynaKorekty")!.Value);
        var cited = fa.Element(Ns + "DaneFaKorygowanej")!;
        Assert.Equal("FV/2027/03/12", cited.Element(Ns + "NrFaKorygowanej")!.Value);
        Assert.Equal(OriginalKsefNumber, cited.Element(Ns + "NrKSeFFaKorygowanej")!.Value);
        Assert.Equal(-60m, Number(fa, "P_13_1"));
        Assert.Equal(-13.8m, Number(fa, "P_14_1"));
        Assert.Equal(-73.8m, Number(fa, "P_15"));
    }

    [Fact]
    public void CorrectionOfAnOriginalWithoutAKsefNumber_SaysSo()
    {
        var (data, invoice) = Company();
        var after = new List<LineItem> { new() { Description = "Usługi doradcze", Quantity = 1, UnitPrice = 150m, TaxCodeId = "PL:standard" } };
        var file = Write(data, Correction(data, invoice, after, EInvoiceTypeCodes.CreditNote, ksefNumber: null));

        AssertValid(file);
        Assert.Equal("1", Fa(file).Element(Ns + "DaneFaKorygowanej")!.Element(Ns + "NrKSeFN")!.Value);
    }

    [Fact]
    public void DebitNote_AddsTheDifference()
    {
        var (data, invoice) = Company();
        var after = new List<LineItem>
        {
            new() { Description = "Usługi doradcze", Quantity = 3, UnitPrice = 150m, TaxCodeId = "PL:standard", Unit = "hr" },
            new() { Description = "Książka fachowa", Quantity = 1, UnitPrice = 40m, TaxCodeId = "PL:reduced-8" }
        };
        var file = Write(data, Correction(data, invoice, after, EInvoiceTypeCodes.DebitNote));

        AssertValid(file);
        var fa = Fa(file);
        Assert.Equal(150m, Number(fa, "P_13_1"));
        Assert.Equal(34.5m, Number(fa, "P_14_1"));
        Assert.Equal(184.5m, Number(fa, "P_15"));
    }

    [Fact]
    public void RestatedCorrection_ShowsTheRowsBeforeAndAfter()
    {
        var (data, invoice) = Company();
        var after = new List<LineItem>
        {
            new() { Description = "Usługi doradcze", Quantity = 2, UnitPrice = 100m, TaxCodeId = "PL:standard", Unit = "hr" },
            new() { Description = "Książka fachowa", Quantity = 1, UnitPrice = 40m, TaxCodeId = "PL:reduced-8" }
        };
        var before = EInvoiceBuilder.FromInvoice(data, invoice, Options);
        var document = Correction(data, invoice, after, EInvoiceTypeCodes.Corrected);
        var file = Write(data, document, before);

        AssertValid(file);
        var fa = Fa(file);
        var rows = fa.Elements(Ns + "FaWiersz").ToList();
        Assert.Equal(4, rows.Count);
        Assert.Equal(2, rows.Count(r => r.Element(Ns + "StanPrzed")?.Value == "1"));
        Assert.Equal(-100m, Number(fa, "P_13_1"));
        Assert.Equal(-23m, Number(fa, "P_14_1"));
        Assert.Equal(0m, Number(fa, "P_13_2"));
        Assert.Equal(-123m, Number(fa, "P_15"));
    }

    [Fact]
    public void RestatedCorrection_WithoutTheOriginal_UsesEachLinesStateBefore()
    {
        var (data, invoice) = Company();
        var after = new List<LineItem>
        {
            new() { Description = "Usługi doradcze", Quantity = 2, UnitPrice = 100m, TaxCodeId = "PL:standard", Unit = "hr" },
            new() { Description = "Książka fachowa", Quantity = 1, UnitPrice = 40m, TaxCodeId = "PL:reduced-8" }
        };
        var file = Write(data, Correction(data, invoice, after, EInvoiceTypeCodes.Corrected));

        AssertValid(file);
        var fa = Fa(file);
        Assert.Equal(2, fa.Elements(Ns + "FaWiersz").Count(r => r.Element(Ns + "StanPrzed")?.Value == "1"));
        Assert.Equal(-123m, Number(fa, "P_15"));
    }

    [Fact]
    public void LongTextAndOddCharacters_StayWithinTheSchema()
    {
        var (data, invoice) = Company();
        invoice.LineItems[0].Description = string.Concat(Enumerable.Repeat("Bardzo długi opis usługi ", 40));
        data.Settings.Company.Phone = "+48 (22) 123 456 789 000";
        data.Customers[0].Address = new Address { Country = "Poland" };
        var file = Write(data, Document(data, invoice));

        AssertValid(file);
        Assert.True(Fa(file).Elements(Ns + "FaWiersz").First().Element(Ns + "P_7")!.Value.Length <= 512);
    }

    [Fact]
    public void KsefNumber_FollowsTheSchemaPattern()
    {
        Assert.True(Fa3Writer.IsKsefNumber(OriginalKsefNumber));
        Assert.True(Fa3Writer.IsKsefNumber("5265877635-20250826-0100001AF629-AF"));
        Assert.False(Fa3Writer.IsKsefNumber("FV/2027/03/12"));
        Assert.False(Fa3Writer.IsKsefNumber(null));
    }
}
