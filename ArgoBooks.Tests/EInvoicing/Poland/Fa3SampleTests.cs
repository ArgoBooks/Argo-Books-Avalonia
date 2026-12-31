using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Poland;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Poland.PolandTestData;

namespace ArgoBooks.Tests.EInvoicing.Poland;

/// <summary>The Ministry of Finance's own FA(3) sample invoices pass the schema and read into the parties, lines, VAT rows and totals each file states.</summary>
public sealed partial class Fa3SampleTests
{
    private readonly Fa3Reader _reader = new();

    public static TheoryData<string> Samples() =>
        [.. Directory.EnumerateFiles(EInvoiceTestData.Fixture("Poland", "Samples"), "*.xml").Select(f => Path.GetFileName(f)).Order()];

    private static byte[] Sample(string name) => File.ReadAllBytes(EInvoiceTestData.Fixture("Poland", "Samples", name));

    [GeneratedRegex(@"^P_13_(\d+(_\d)?)$")]
    private static partial Regex NetField();

    private static XElement? E(XElement? parent, string name) => parent?.Element(Ns + name);

    private static string? Text(XElement? parent, string name) => E(parent, name)?.Value;

    private static decimal? Number(XElement? parent, string name) =>
        Text(parent, name) is { } text ? decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture) : null;

    [Fact]
    public void TheMinistrysSamples_AreAllHere()
    {
        Assert.Equal(26, Directory.EnumerateFiles(EInvoiceTestData.Fixture("Poland", "Samples"), "*.xml").Count());
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void EachSample_IsValidAndReadsAsTheFileStates(string name)
    {
        var bytes = Sample(name);
        Assert.Empty(SchemaErrors(bytes));
        Assert.True(_reader.CanRead(bytes, name));
        var read = _reader.Read(bytes);

        var root = XDocument.Load(new MemoryStream(bytes)).Root!;
        var fa = E(root, "Fa")!;
        var kind = Text(fa, "RodzajFaktury")!;
        var correction = kind.StartsWith("KOR", StringComparison.Ordinal);
        var total = Number(fa, "P_15")!.Value;
        // A corrective invoice that lowers the amount reads as a credit note with positive amounts.
        var sign = correction && total < 0 ? -1m : 1m;

        Assert.Equal(Text(fa, "P_2"), read.Number);
        Assert.Equal(DateOnly.ParseExact(Text(fa, "P_1")!, "yyyy-MM-dd", CultureInfo.InvariantCulture), read.IssueDate);
        Assert.Equal(Text(fa, "KodWaluty"), read.Currency);
        Assert.Equal(kind, read.Country.Poland!.Kind);
        Assert.Equal(correction, read.IsCorrection);

        var seller = E(root, "Podmiot1")!;
        Assert.Equal(Text(E(seller, "DaneIdentyfikacyjne"), "Nazwa"), read.Seller.Name);
        Assert.Equal("PL" + Text(E(seller, "DaneIdentyfikacyjne"), "NIP"), read.Seller.VatId);
        Assert.Equal((Text(E(seller, "Adres"), "AdresL1"), Text(E(seller, "Adres"), "AdresL2"), Text(E(seller, "Adres"), "KodKraju")),
            (read.Seller.Address.Line1, read.Seller.Address.Line2, read.Seller.Address.CountryCode));
        var buyer = E(root, "Podmiot2")!;
        Assert.Equal(Text(E(buyer, "DaneIdentyfikacyjne"), "Nazwa") ?? string.Empty, read.Buyer.Name);
        Assert.Equal(BuyerIds(E(buyer, "DaneIdentyfikacyjne")!), (read.Buyer.VatId, read.Buyer.TaxRegistrationId, read.Buyer.IsConsumer));
        Assert.Equal(Text(E(buyer, "Adres"), "AdresL1"), read.Buyer.Address.Line1);

        var fields = fa.Elements().Where(e => NetField().IsMatch(e.Name.LocalName)).Select(e => e.Name.LocalName["P_13_".Length..]).ToList();
        Assert.Equal(fields.Select(f => sign * Number(fa, "P_13_" + f)!.Value), read.VatBreakdown.Select(v => v.TaxableAmount));
        Assert.Equal(fields.Select(f => sign * (Number(fa, "P_14_" + f) ?? 0m)), read.VatBreakdown.Select(v => v.TaxAmount));
        Assert.Equal(fields.Select(FieldCategory), read.VatBreakdown.Select(v => (v.Category, v.Rate)));
        Assert.Equal(read.VatBreakdown.Sum(v => v.TaxableAmount), read.Totals.TaxExclusive);
        Assert.Equal(read.VatBreakdown.Sum(v => v.TaxAmount), read.Totals.TaxTotal);
        Assert.Equal(sign * total, read.Totals.TaxInclusive);
        Assert.Equal(sign * (Number(E(fa, "Rozliczenie"), "DoZaplaty") ?? total), read.Totals.Payable);

        Assert.Equal(fa.Elements(Ns + "DaneFaKorygowanej").Select(d => (Text(d, "NrFaKorygowanej"), Text(d, "NrKSeFFaKorygowanej"), Text(d, "DataWystFaKorygowanej"))),
            read.PrecedingInvoices.Select(p => ((string?)p.Number, p.SystemId, p.IssueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
        Assert.Equal(E(fa, "Platnosc")?.Elements(Ns + "RachunekBankowy").Select(a => Text(a, "NrRB")!) ?? [],
            read.PaymentInstructions.SelectMany(p => p.CreditTransfers).Select(t => t.AccountId));

        var rows = fa.Elements(Ns + "FaWiersz").Where(r => Text(r, "StanPrzed") != "1").ToList();
        var priced = rows.Any(r => E(r, "P_11") != null || E(r, "P_11A") != null || E(r, "P_9A") != null);
        if (correction || (!priced && fields.Count > 0))
        {
            Assert.Equal(read.VatBreakdown.Select(v => (v.TaxableAmount, v.Category)), read.Lines.Select(l => (l.NetAmount, l.VatCategory)));
            Assert.Equal(read.Totals.TaxExclusive, read.Totals.LineNetTotal);
            return;
        }

        Assert.Equal(rows.Select(r => Text(r, "P_7") ?? string.Empty), read.Lines.Select(l => l.Name));
        foreach (var (row, line) in rows.Zip(read.Lines))
        {
            Assert.Equal(Number(row, "P_8B") ?? 1m, line.Quantity);
            // Every sample counts in szt. or names no unit, both of which are one piece.
            Assert.Equal("C62", line.UnitCode);
            if (Number(row, "P_9A") is { } price)
                Assert.Equal(price, line.NetPrice);
            if (Number(row, "P_11") is { } net)
                Assert.Equal(net, line.NetAmount);
            else if (Number(row, "P_11A") is { } gross)
                Assert.Equal(gross, line.NetAmount * (1m + (line.VatRate ?? 0m) / 100m), 2);
            if (Text(row, "P_12") is { } rate)
                Assert.Equal(RowCategory(rate), (line.VatCategory, line.VatRate));
        }
        Assert.Equal(read.Lines.Sum(l => l.NetAmount), read.Totals.LineNetTotal);
    }

    [Fact]
    public void Sample01_ReadsItsPartiesLinesAndTotals()
    {
        var read = _reader.Read(Sample("FA3-Przyklad-01.xml"));

        Assert.Equal(("FV2026/02/150", EInvoiceTypeCodes.Invoice), (read.Number, read.TypeCode));
        Assert.Equal(("ABC AGD sp. z o. o.", "PL9999999999", "ul. Kwiatowa 1 m. 2", "00-001 Warszawa"),
            (read.Seller.Name, read.Seller.VatId, read.Seller.Address.Line1, read.Seller.Address.Line2));
        Assert.Equal(("abc@abc.pl", "667444555"), (read.Seller.Contact!.Email, read.Seller.Contact.Phone));
        Assert.Equal(("F.H.U. Jan Kowalski", "PL1111111111"), (read.Buyer.Name, read.Buyer.VatId));
        Assert.Equal(["lodówka Zimnotech mk1", "wniesienie sprzętu", "promocja lodówka pełna mleka"], read.Lines.Select(l => l.Name));
        Assert.Equal([1626.01m, 40.65m, 0.95m], read.Lines.Select(l => l.NetAmount));
        Assert.Equal([23m, 23m, 5m], read.Lines.Select(l => l.VatRate!.Value));
        Assert.Equal([(1666.66m, 383.33m), (0.95m, 0.05m)], read.VatBreakdown.Select(v => (v.TaxableAmount, v.TaxAmount)));
        Assert.Equal((1667.61m, 383.38m, 2051m), (read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.TaxInclusive));
    }

    [Fact]
    public void Sample02_IsACreditNoteCitingTheOriginalsKsefNumber()
    {
        var read = _reader.Read(Sample("FA3-Przyklad-02.xml"));

        Assert.Equal(EInvoiceTypeCodes.CreditNote, read.TypeCode);
        Assert.Equal("obniżka ceny o 200 zł z uwagi na uszkodzenia estetyczne", read.CorrectionReason);
        var cited = Assert.Single(read.PrecedingInvoices);
        Assert.Equal(("FV2026/02/150", "9999999999-20230908-8BEF280C8D35-4D", (DateOnly?)new DateOnly(2026, 2, 15)), (cited.Number, cited.SystemId, cited.IssueDate));
        var line = Assert.Single(read.Lines);
        Assert.Equal(("Korekta FV2026/02/150", 162.60m, (decimal?)23m), (line.Name, line.NetAmount, line.VatRate));
        Assert.Equal((162.60m, 37.40m, 200m), (read.Totals.TaxExclusive, read.Totals.TaxTotal, read.Totals.TaxInclusive));
    }

    [Fact]
    public void AnAdvanceInvoiceWithoutRows_ReadsAsOneLineForItsVatRow()
    {
        var read = _reader.Read(Sample("FA3-Przyklad-10.xml"));

        var line = Assert.Single(read.Lines);
        Assert.Equal(("Zaliczka FZ2026/02/150", 16260.16m, (decimal?)23m), (line.Name, line.NetAmount, line.VatRate));
        Assert.Equal((16260.16m, 3739.84m, 20000m), (read.Totals.LineNetTotal, read.Totals.TaxTotal, read.Totals.TaxInclusive));
    }

    private static (string? VatId, string? TaxId, bool Consumer) BuyerIds(XElement id)
    {
        if (Text(id, "NIP") is { } nip)
            return ("PL" + nip, null, false);
        if (Text(id, "NrVatUE") is { } vat)
            return (Text(id, "KodUE") + vat, null, false);
        if (Text(id, "NrID") is { } other)
            return (null, other, false);
        return (null, null, true);
    }

    /// <summary>The VAT row each P_13 field the samples use stands for, with the rate the Ministry's notes give it.</summary>
    private static (string Category, decimal Rate) FieldCategory(string field) => field switch
    {
        "1" => (EInvoiceVatCategories.Standard, 23m),
        "2" => (EInvoiceVatCategories.Standard, 8m),
        "3" => (EInvoiceVatCategories.Standard, 5m),
        "6_2" => (EInvoiceVatCategories.IntraCommunity, 0m),
        "6_3" => (EInvoiceVatCategories.Export, 0m),
        "7" => (EInvoiceVatCategories.Exempt, 0m),
        "11" => (EInvoiceVatCategories.OutOfScope, 0m),
        _ => throw new InvalidOperationException("No sample uses P_13_" + field)
    };

    private static (string Category, decimal? Rate) RowCategory(string p12) => p12 switch
    {
        "23" or "8" or "5" => (EInvoiceVatCategories.Standard, decimal.Parse(p12, CultureInfo.InvariantCulture)),
        "zw" => (EInvoiceVatCategories.Exempt, 0m),
        "0 WDT" => (EInvoiceVatCategories.IntraCommunity, 0m),
        "0 EX" => (EInvoiceVatCategories.Export, 0m),
        _ => throw new InvalidOperationException("No sample uses the rate " + p12)
    };
}
