using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

public class ShopifyTaxMapperTests
{
    private static readonly DateTime Date = new(2027, 3, 15);

    private static CompanyData Company(string province, params string[] agencies)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = province;
        data.Settings.Company.SalesTaxRegistrations.AddRange(agencies.Select(a =>
            new TaxRegistration { Id = Guid.NewGuid().ToString("N"), Country = "CA", AgencyId = a, IsHome = true }));
        return data;
    }

    private static CompanyData Ontario() => Company("Ontario", "ca-cra");

    private static CompanyData Quebec() => Company("Quebec", "ca-rq");

    private static CompanyData BritishColumbia() => Company("British Columbia", "ca-cra", "ca-bc");

    private static ShopifyTaxMapper Mapper(CompanyData data)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("CA");
        var catalog = new TaxCodeCatalog(data, rules);
        return new ShopifyTaxMapper(data, catalog, new TaxCodeChooser(data, catalog, rules), rules);
    }

    private static ShopifyOrder Load(string name)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Shopify", $"{name}.json");
        return JsonSerializer.Deserialize<ShopifyOrder>(File.ReadAllText(path))
               ?? throw new InvalidOperationException($"Fixture {name} is empty.");
    }

    private static ShopifyTaxResult Map(CompanyData data, string fixture) => Mapper(data).Map(Load(fixture), Date, null);

    private static void AssertPart(RecordedTaxPart part, string agencyId, string partId, decimal taxable, decimal amount)
    {
        Assert.Equal(agencyId, part.AgencyId);
        Assert.Equal(partId, part.PartId);
        Assert.Equal(taxable, part.Taxable);
        Assert.Equal(amount, part.Amount);
        Assert.Equal(1m, part.ClaimableShare);
    }

    [Fact]
    public void Ontario_Hst()
    {
        ShopifyTaxResult result = Map(Ontario(), "ontario");

        Assert.Equal("CA:hst-on", result.CodeId);
        RecordedTaxPart part = Assert.Single(result.Parts);
        AssertPart(part, "ca-cra", "ca-hst-on", 100.00m, 13.00m);
        Assert.Equal(13m, part.Percent);
        Assert.Equal(new string?[] { "CA:hst-on" }, result.LineCodeIds);
        Assert.Equal("CA", result.Place.Country);
        Assert.Equal("ON", result.Place.Region);
        Assert.Empty(result.NewCodes);
    }

    [Fact]
    public void Quebec_GstQst()
    {
        ShopifyTaxResult result = Map(Quebec(), "quebec");

        Assert.Equal("CA:gst-qst", result.CodeId);
        Assert.Equal(2, result.Parts.Count);
        AssertPart(result.Parts[0], "ca-rq", "ca-gst", 100.00m, 5.00m);
        AssertPart(result.Parts[1], "ca-rq", "ca-qst", 100.00m, 9.98m);
        Assert.Equal(9.975m, result.Parts[1].Percent);
    }

    [Theory]
    [InlineData(9.975, 998)]
    [InlineData(10, 1000)]
    public void Quebec_FrenchTitles_PairByAlias(decimal qstRate, long qstAmount)
    {
        ShopifyOrder order = Load("quebec-fr");
        ShopifyLine line = order.Lines[0];
        order = order with
        {
            Lines = [line with { TaxLines = [line.TaxLines[0], new ShopifyTaxLine("TVQ", qstRate, qstAmount)] }],
            Tax = 500 + qstAmount
        };

        ShopifyTaxResult result = Mapper(Quebec()).Map(order, Date, null);

        Assert.Equal("CA:gst-qst", result.CodeId);
        Assert.Empty(result.NewCodes);
        Assert.Equal(new[] { "ca-gst", "ca-qst" }, result.Parts.Select(p => p.PartId));
        Assert.Equal(qstRate, result.Parts[1].Percent);
        Assert.Equal(qstAmount / 100m, result.Parts[1].Amount);
    }

    [Fact]
    public void Bc_GstPst()
    {
        ShopifyTaxResult result = Map(BritishColumbia(), "bc");

        Assert.Equal("CA:gst-pst-bc", result.CodeId);
        Assert.Equal(2, result.Parts.Count);
        AssertPart(result.Parts[0], "ca-cra", "ca-gst", 100.00m, 5.00m);
        AssertPart(result.Parts[1], "ca-bc", "ca-pst-bc", 100.00m, 7.00m);
    }

    [Fact]
    public void Alberta_GstOnly()
    {
        ShopifyTaxResult result = Map(Ontario(), "alberta");

        Assert.Equal("CA:gst", result.CodeId);
        AssertPart(Assert.Single(result.Parts), "ca-cra", "ca-gst", 100.00m, 5.00m);
        Assert.Equal("AB", result.Place.Region);
    }

    [Fact]
    public void Texas_NoTax_Export()
    {
        ShopifyTaxResult result = Map(Ontario(), "texas");

        Assert.Equal("CA:export", result.CodeId);
        Assert.DoesNotContain(result.Parts, p => p.Amount != 0);
        Assert.Equal(new string?[] { "CA:export" }, result.LineCodeIds);
        Assert.Equal("US", result.Place.Country);
        Assert.Equal("TX", result.Place.Region);
    }

    [Fact]
    public void BcNotRegistered_ShopifyChargedGstOnly()
    {
        ShopifyOrder order = Load("alberta") with { Region = "BC" };

        ShopifyTaxResult result = Mapper(Ontario()).Map(order, Date, null);

        Assert.Equal("CA:gst", result.CodeId);
        AssertPart(Assert.Single(result.Parts), "ca-cra", "ca-gst", 100.00m, 5.00m);
        Assert.Equal("CA", result.Place.Country);
        Assert.Equal("BC", result.Place.Region);
    }

    [Fact]
    public void Levy_MakesOneCustomCodeAndReusesIt()
    {
        CompanyData data = Ontario();
        ShopifyTaxMapper mapper = Mapper(data);
        ShopifyOrder first = Load("levy");
        ShopifyOrder second = first with
        {
            Id = "gid://shopify/Order/2007",
            Lines = [first.Lines[0] with { UnitPrice = 3737, TaxLines = [new ShopifyTaxLine("Special levy", 2, 75)] }],
            Tax = 75
        };

        ShopifyTaxResult one = mapper.Map(first, Date, null);
        ShopifyTaxResult two = mapper.Map(second, Date, null);

        TaxCode code = Assert.Single(data.TaxCodes, c => c.Name == "Shopify: Special levy 2%");
        Assert.Single(data.TaxCodes);
        Assert.StartsWith(TaxCodeCatalog.CustomPrefix, code.Id);
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal("CA", code.Country);
        Assert.Equal("ON", code.Region);
        TaxCodePart codePart = Assert.Single(code.Parts);
        Assert.Equal("ca-cra", codePart.AgencyId);
        Assert.Equal(2m, codePart.Percent);
        Assert.Equal(new[] { code }, one.NewCodes);
        Assert.Empty(two.NewCodes);
        Assert.Equal(code.Id, one.CodeId);
        Assert.Equal(code.Id, two.CodeId);
        Assert.Equal(2.00m, TaxPartMath.Tax(one.Parts));
        Assert.Equal(0.75m, TaxPartMath.Tax(two.Parts));
        AssertPart(Assert.Single(two.Parts), "ca-cra", codePart.Id, 37.37m, 0.75m);
    }

    [Fact]
    public void Mixed_LinesKeepTheirOwnCodes()
    {
        ShopifyTaxResult result = Map(Ontario(), "mixed");

        Assert.Equal(new string?[] { "CA:hst-on", "CA:none" }, result.LineCodeIds);
        Assert.Equal("CA:hst-on", result.CodeId);
        AssertPart(Assert.Single(result.Parts), "ca-cra", "ca-hst-on", 100.00m, 13.00m);
    }

    [Fact]
    public void ShippingTaxJoinsParts()
    {
        ShopifyTaxResult result = Map(Ontario(), "shipping");

        Assert.Equal("CA:gst", result.CodeId);
        AssertPart(Assert.Single(result.Parts), "ca-cra", "ca-gst", 110.00m, 5.50m);
    }

    [Fact]
    public void FreeShipping_DiscountTakesShippingOutOfTheTaxable()
    {
        ShopifyTaxResult result = Map(Ontario(), "free-shipping");

        Assert.Equal("CA:hst-on", result.CodeId);
        Assert.Equal(new string?[] { "CA:hst-on" }, result.LineCodeIds);
        AssertPart(Assert.Single(result.Parts), "ca-cra", "ca-hst-on", 90.00m, 11.70m);
    }

    [Fact]
    public void TaxesIncluded_TaxableExcludesTax()
    {
        ShopifyTaxResult result = Map(Ontario(), "included");

        AssertPart(Assert.Single(result.Parts), "ca-cra", "ca-hst-on", 100.00m, 13.00m);
    }

    [Theory]
    [InlineData("ontario")]
    [InlineData("quebec")]
    [InlineData("quebec-fr")]
    [InlineData("bc")]
    [InlineData("alberta")]
    [InlineData("texas")]
    [InlineData("levy")]
    [InlineData("mixed")]
    [InlineData("included")]
    [InlineData("shipping")]
    [InlineData("free-shipping")]
    public void PartsAlwaysSumToShopifyTax(string fixture)
    {
        ShopifyOrder order = Load(fixture);

        ShopifyTaxResult result = Mapper(Ontario()).Map(order, Date, null);

        Assert.Equal(ArgoMoney.ToDecimal(order.Tax, order.Currency), TaxPartMath.Tax(result.Parts));
        Assert.Equal(order.Lines.Count, result.LineCodeIds.Count);
    }
}
