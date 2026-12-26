using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class SalesTaxRulesAssemblerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("argo-sales-tax-").FullName;

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
        GC.SuppressFinalize(this);
    }

    private void WriteRules(string json) => File.WriteAllText(Path.Combine(_folder, "rules.json"), json);

    [Fact]
    public void Assemble_SkipsStubAndDropped()
    {
        WriteRules("""{ "country": "FR", "name": "France", "implemented": false }""");
        Assert.Null(SalesTaxRulesAssembler.Assemble(_folder));
        Assert.Equal(("FR", "France", "stub", null), SalesTaxRulesAssembler.Status(_folder));

        WriteRules("""{ "country": "FR", "name": "France", "dropped": true, "reason": "No longer checked" }""");
        Assert.Null(SalesTaxRulesAssembler.Assemble(_folder));
        Assert.Equal(("FR", "France", "dropped", "No longer checked"), SalesTaxRulesAssembler.Status(_folder));
    }

    [Fact]
    public void Assemble_MergesRegionFiles()
    {
        WriteRules("""{ "country": "US", "name": "United States", "revision": 1, "currency": "USD" }""");
        Directory.CreateDirectory(Path.Combine(_folder, "regions"));
        File.WriteAllText(Path.Combine(_folder, "regions", "TX.json"),
            """{ "agencies": [ { "id": "us-tx", "name": "Texas Comptroller", "currency": "USD" } ] }""");

        SalesTaxRules? rules = SalesTaxRulesAssembler.Assemble(_folder);

        Assert.NotNull(rules);
        Assert.NotNull(rules.Agency("us-tx"));
        Assert.Equal("ready", SalesTaxRulesAssembler.Status(_folder).State);
    }

    [Fact]
    public void Assemble_RefusesUnknownFields()
    {
        WriteRules("""{ "country": "US", "name": "United States", "revison": 1 }""");
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => SalesTaxRulesAssembler.Assemble(_folder));
    }

    [Fact]
    public void Assemble_ReadsReadyFileWithLeftoverDropFields()
    {
        WriteRules("""{ "country": "US", "name": "United States", "dropped": false, "reason": "old", "implemented": true }""");
        Assert.NotNull(SalesTaxRulesAssembler.Assemble(_folder));
    }

    [Fact]
    public void Assemble_NamesTheFieldOfTheWrongType()
    {
        WriteRules("""{ "country": "US", "implemented": "no" }""");
        var ex = Assert.Throws<System.Text.Json.JsonException>(() => SalesTaxRulesAssembler.Assemble(_folder));
        Assert.Contains("implemented", ex.Message);
        Assert.Contains("rules.json", ex.Message);
    }

    [Fact]
    public void IndexBuilder_DescribesParts()
    {
        SalesTaxRules zz = SalesTaxTestRules.Fixture("ZZ");

        SalesTaxIndex index = SalesTaxIndexBuilder.Build([zz], [new SalesTaxDropped("QQ", "Qland", "Gone")], new DateTime(2027, 7, 1));

        SalesTaxIndexEntry entry = Assert.Single(index.Countries);
        Assert.Equal(["VAT 21%"], entry.Parts);
        Assert.Contains("Cash basis", entry.Schemes);
        Assert.Contains("Flat rate scheme", entry.Schemes);
        Assert.Contains("Deemed purchases scheme", entry.Schemes);
        Assert.DoesNotContain("Regular", entry.Schemes);
        Assert.True(entry.ReverseCharge);
        Assert.Contains("VAT 21% (meals)", entry.PartlyClaimable);
        Assert.Equal(["Quarterly"], entry.Frequencies);
        Assert.True(entry.Oss);
        Assert.Equal("QQ", Assert.Single(index.Dropped).Code);
        Assert.Equal(new DateTime(2027, 7, 1), index.GeneratedOn);
    }

    // Ghana's levies before the 2026 reform are parts of their own at 0% now, so the page lists each levy once at today's rate.
    [Fact]
    public void IndexBuilder_ListsATaxSplitByDateOnce()
    {
        SalesTaxIndex index = SalesTaxIndexBuilder.Build([SalesTaxTestRules.Load("GH")], [], new DateTime(2027, 7, 1));

        SalesTaxIndexEntry entry = Assert.Single(index.Countries);
        Assert.Equal(["COVID-19 Health Recovery Levy 0%", "VAT 15%", "NHIL 2.5%", "GETFund Levy 2.5%"], entry.Parts);
        Assert.DoesNotContain(entry.PartlyClaimable, name => name.StartsWith("VAT 15% + NHIL", StringComparison.Ordinal));
        Assert.Equal(4, entry.PartlyClaimable.Count); // meals, entertainment, vehicles and imported services
    }
}
