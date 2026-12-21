using System.IO.Compression;
using System.Text;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class SalesTaxRulesFileTests
{
    [Fact]
    public void WriteThenRead_KeepsDatedRates()
    {
        byte[] bytes = SalesTaxRulesFile.Write(SalesTaxTestRules.Fixture("ZZ"));

        SalesTaxRules? read = SalesTaxRulesFile.Read(new MemoryStream(bytes));

        TaxPartRule vat = read!.Part("zz-vat")!;
        Assert.Equal(20m, vat.PercentOn(new DateTime(2027, 6, 30)));
        Assert.Equal(21m, vat.PercentOn(new DateTime(2027, 7, 1)));
        Assert.Null(vat.PercentOn(new DateTime(2019, 12, 31)));
    }

    [Fact]
    public void WriteThenRead_KeepsTheShapes()
    {
        SalesTaxRules read = SalesTaxRulesFile.Read(new MemoryStream(SalesTaxRulesFile.Write(SalesTaxTestRules.Fixture("ZZ"))))!;

        Assert.Equal("ZB", read.MemberOf);
        Assert.True(read.PricesIncludeTax);
        Assert.Equal(TaxTreatment.PartlyClaimable, read.Code("meals")!.Treatment);
        Assert.Equal(0m, read.Code("meals")!.Parts[0].ClaimableShare);
        Assert.Equal("Reverse charge", read.Code("reverse-charge-sale")!.InvoiceNote);
        Assert.Equal(FilingMethodKind.PercentOfSales, read.FilingMethods.Single(m => m.Id == "flat").Kind);
        Assert.Equal(16.5m, read.FilingMethods.Single(m => m.Id == "flat").Rates[0].Percent);
        Assert.Equal(7, read.Agency("zz-tax")!.Due[0].Days);
    }

    [Fact]
    public void Read_NotGzip_IsNull() =>
        Assert.Null(SalesTaxRulesFile.Read(new MemoryStream("not gzip"u8.ToArray())));

    [Fact]
    public void Read_UnknownKey_IsIgnored()
    {
        byte[] bytes = Gzip("""{"formatVersion":1,"country":"ZZ","laterField":true}""");

        Assert.Equal("ZZ", SalesTaxRulesFile.Read(new MemoryStream(bytes))?.Country);
    }

    [Fact]
    public void Write_LeavesOutEmptyOptionalMembers()
    {
        string json = Gunzip(SalesTaxRulesFile.Write(SalesTaxTestRules.Fixture("ZY")));

        Assert.DoesNotContain("\"bloc\"", json);
        Assert.DoesNotContain("\"invoiceNote\"", json);
    }

    private static byte[] Gzip(string json)
    {
        using var buffer = new MemoryStream();
        using (var zip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        {
            zip.Write(Encoding.UTF8.GetBytes(json));
        }

        return buffer.ToArray();
    }

    private static string Gunzip(byte[] bytes)
    {
        using var zip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var reader = new StreamReader(zip);
        return reader.ReadToEnd();
    }
}
