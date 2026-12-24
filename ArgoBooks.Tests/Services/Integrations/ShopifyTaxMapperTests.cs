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

    private static ShopifyTaxMapper Mapper(CompanyData data, SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxTestRules.Service("CA");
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
    public void Texas_NoTax_Export_WithEveryFile()
    {
        ShopifyTaxResult result = Mapper(Ontario(), SalesTaxTestRules.Every()).Map(Load("texas"), Date, null);

        Assert.Equal("CA:export", result.CodeId);
        Assert.Equal(new string?[] { "CA:export" }, result.LineCodeIds);
        Assert.Equal("US", result.Place.Country);
        Assert.Equal("TX", result.Place.Region);
    }

    [Fact]
    public void HungarianStore_UsOrderWithHungarianVat_TakesHungarysStandardCode()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Hungary";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "HU", AgencyId = "hu-nav", IsHome = true });
        ShopifyOrder texas = Load("texas");
        ShopifyOrder order = texas with
        {
            Currency = "EUR", Tax = 2700, Total = 12700,
            Lines = [texas.Lines[0] with { TaxLines = [new ShopifyTaxLine("VAT", 27m, 2700)] }]
        };

        ShopifyTaxResult result = Mapper(data, SalesTaxTestRules.Every()).Map(order, Date, null);

        Assert.Equal("HU:standard", result.CodeId);
        AssertPart(Assert.Single(result.Parts), "hu-nav", "hu-vat-27", 100.00m, 27.00m);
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
        Assert.Equal("custom:CA", codePart.AgencyId);
        Assert.Equal(2m, codePart.Percent);
        Assert.Equal(new[] { code }, one.NewCodes);
        Assert.Empty(two.NewCodes);
        Assert.Equal(code.Id, one.CodeId);
        Assert.Equal(code.Id, two.CodeId);
        Assert.Equal(2.00m, TaxPartMath.Tax(one.Parts));
        Assert.Equal(0.75m, TaxPartMath.Tax(two.Parts));
        AssertPart(Assert.Single(two.Parts), "custom:CA", codePart.Id, 37.37m, 0.75m);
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

    private static ShopifyOrder Order(string country, string? region, params ShopifyTaxLine[] taxLines) =>
        Load("ontario") with
        {
            Country = country,
            Region = region,
            Lines = [new ShopifyLine("Mug", null, 1, 10000, 0, taxLines)],
            Tax = taxLines.Sum(t => t.Amount)
        };

    [Fact]
    public void Saskatchewan_GstPst_PstIsNotOwedToBc()
    {
        CompanyData data = BritishColumbia();

        ShopifyTaxResult result = Mapper(data).Map(Order("CA", "SK", new("GST", 5, 500), new("PST", 6, 600)), Date, null);

        Assert.Equal(2, result.Parts.Count);
        AssertPart(result.Parts[0], "ca-cra", "ca-gst", 100.00m, 5.00m);
        Assert.Equal("ca-sk", result.Parts[1].AgencyId);
        Assert.Equal(6.00m, result.Parts[1].Amount);
        Assert.Equal("CA:gst-pst-sk", result.CodeId);
        Assert.Empty(result.NewCodes);
    }

    [Fact]
    public void Manitoba_GstRst_RstIsNotOwedToBc()
    {
        ShopifyTaxResult result = Mapper(Ontario()).Map(Order("CA", "MB", new("GST", 5, 500), new("RST", 7, 700)), Date, null);

        Assert.Equal(new[] { "ca-cra", "ca-mb" }, result.Parts.Select(p => p.AgencyId));
        Assert.Equal("ca-gst", result.Parts[0].PartId);
        Assert.DoesNotContain(result.Parts, p => p.PartId == "ca-pst-bc");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AustralianGst_IsNotOwedToTheCra(bool australiaHasRules)
    {
        SalesTaxRulesService rules = australiaHasRules ? SalesTaxTestRules.Service("CA", "AU") : SalesTaxTestRules.Service("CA");

        ShopifyTaxResult result = Mapper(Ontario(), rules).Map(Order("AU", null, new ShopifyTaxLine("GST", 10, 1000)), Date, null);

        RecordedTaxPart part = Assert.Single(result.Parts);
        Assert.NotEqual("ca-gst", part.PartId);
        Assert.NotEqual("ca-cra", part.AgencyId);
    }

    [Fact]
    public void ForeignStateTax_IsNotOwedToTheCra()
    {
        ShopifyTaxResult result = Mapper(Ontario()).Map(Order("US", "WI", new ShopifyTaxLine("WI State Tax", 5, 500)), Date, null);

        RecordedTaxPart part = Assert.Single(result.Parts);
        Assert.Equal("custom:US", part.AgencyId);
        Assert.NotEqual("ca-gst", part.PartId);
        Assert.Equal(5.00m, part.Amount);
        TaxCode code = Assert.Single(result.NewCodes);
        Assert.Equal("US", code.Country);
        Assert.Equal("WI", code.Region);
    }

    private static CompanyData UsCompany(string state, string agencyId)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United States";
        data.Settings.Company.ProvinceState = state;
        data.Settings.Company.SalesTaxRegistrations.Add(
            new TaxRegistration { Id = Guid.NewGuid().ToString("N"), Country = "US", AgencyId = agencyId, IsHome = true });
        return data;
    }

    [Fact]
    public void Texas_AustinOrder_LocalLinesAreOwedToTexas()
    {
        ShopifyTaxResult result = Mapper(UsCompany("Texas", "us-tx"), SalesTaxTestRules.Service("US")).Map(
            Order("US", "TX", new("TX State Tax", 6.25m, 625), new("Austin City Tax", 1, 100), new("Austin MTA Transit Tax", 1, 100)), Date, null);

        Assert.Equal(3, result.Parts.Count);
        Assert.All(result.Parts, p => Assert.Equal("us-tx", p.AgencyId));
        Assert.Single(result.Parts, p => p.PartId == "us-tx-state");
        Assert.Equal(8.25m, result.Parts.Sum(p => p.Amount));
    }

    [Fact]
    public void California_StateLineBelowTheFilesRate_IsOwedToCalifornia()
    {
        ShopifyTaxResult result = Mapper(UsCompany("California", "us-ca"), SalesTaxTestRules.Service("US")).Map(
            Order("US", "CA", new("CA State Tax", 6, 600), new("Los Angeles County Tax", 0.25m, 25), new("Los Angeles District Tax", 3.5m, 350)), Date, null);

        Assert.Equal(3, result.Parts.Count);
        Assert.All(result.Parts, p => Assert.Equal("us-ca", p.AgencyId));
        Assert.Equal(9.75m, result.Parts.Sum(p => p.Amount));
    }

    [Fact]
    public void Bc_GstPstAndLevy_EachPartKeepsItsAgency()
    {
        CompanyData data = BritishColumbia();
        ShopifyTaxMapper mapper = Mapper(data);
        ShopifyOrder order = Order("CA", "BC", new("GST", 5, 500), new("PST", 7, 700), new("Eco levy", 1, 100));

        ShopifyTaxResult one = mapper.Map(order, Date, null);
        ShopifyTaxResult two = mapper.Map(order with { Id = "gid://shopify/Order/2020" }, Date, null);

        Assert.Equal(3, one.Parts.Count);
        AssertPart(one.Parts.Single(p => p.PartId == "ca-gst"), "ca-cra", "ca-gst", 100.00m, 5.00m);
        AssertPart(one.Parts.Single(p => p.PartId == "ca-pst-bc"), "ca-bc", "ca-pst-bc", 100.00m, 7.00m);
        Assert.Equal("custom:CA", one.Parts.Single(p => p.Name == "Eco levy").AgencyId);
        TaxCode code = Assert.Single(one.NewCodes);
        Assert.Equal(new[] { "custom:CA", "ca-cra", "ca-bc" }, code.Parts.Select(p => p.AgencyId));
        Assert.Empty(two.NewCodes);
        Assert.Equal(code.Id, two.CodeId);
        Assert.Equal(one.Parts.Select(p => (p.AgencyId, p.PartId)), two.Parts.Select(p => (p.AgencyId, p.PartId)));
    }

    [Fact]
    public void NovaScotia_Hst_IsOwedToTheCra()
    {
        ShopifyTaxResult result = Mapper(Ontario()).Map(Order("CA", "NS", new ShopifyTaxLine("HST", 14, 1400)), Date, null);

        RecordedTaxPart part = Assert.Single(result.Parts);
        AssertPart(part, "ca-cra", "ca-hst-ns", 100.00m, 14.00m);
        Assert.Equal(14m, part.Percent);
        Assert.Equal("CA:hst-ns", result.CodeId);
    }

    [Fact]
    public void BlocConsumerUnderTheThreshold_HomeVatIsOwedAtHome()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Zedland";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "reg-1", Country = "ZZ", AgencyId = "zz-tax", IsHome = true });

        ShopifyTaxResult result = Mapper(data).Map(Order("ZY", null, new ShopifyTaxLine("VAT", 20, 2000)), Date, null);

        Assert.Equal("ZZ:standard", result.CodeId);
        AssertPart(Assert.Single(result.Parts), "zz-tax", "zz-vat", 100.00m, 20.00m);
        Assert.Empty(result.NewCodes);
        Assert.Equal("ZY", result.Place.Country);
    }

    private static CompanyData Egypt(params TaxRegistration[] registrations)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Egypt";
        data.Settings.Company.SalesTaxRegistrations.AddRange(registrations);
        return data;
    }

    [Fact]
    public void UntaxedShipping_MakesNoNoTaxCode()
    {
        CompanyData data = Egypt();
        ShopifyOrder order = Order("EG", null, new ShopifyTaxLine("VAT", 14, 1400)) with { Shipping = 1000 };

        ShopifyTaxResult result = Mapper(data).Map(order, Date, null);

        TaxCode code = Assert.Single(result.NewCodes);
        Assert.Equal("Shopify: VAT 14%", code.Name);
        Assert.Equal(new[] { code }, data.TaxCodes);
        Assert.Equal(code.Id, result.CodeId);
    }

    [Fact]
    public void UntaxedLine_ReusesTheCompanysNoTaxCode()
    {
        CompanyData data = Egypt(new TaxRegistration { Id = "reg-1", Country = "EG", AgencyId = "custom:EG", IsHome = true });
        data.TaxCodes.Add(new TaxCode
        {
            Id = "custom:vat", Name = "VAT 14%", Treatment = TaxTreatment.Standard, Country = "EG", IsDefault = true,
            Parts = [new TaxCodePart { Id = "vat", AgencyId = "custom:EG", Name = "VAT", Percent = 14 }]
        });
        data.TaxCodes.Add(new TaxCode { Id = "custom:no-tax-1", Name = "No tax", Treatment = TaxTreatment.OutOfScope, Country = "EG" });

        ShopifyTaxResult result = Mapper(data).Map(Order("EG", null), Date, null);

        Assert.Equal(new string?[] { "custom:no-tax-1" }, result.LineCodeIds);
        Assert.Equal("custom:no-tax-1", result.CodeId);
        Assert.Empty(result.NewCodes);
        Assert.Equal(2, data.TaxCodes.Count);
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
