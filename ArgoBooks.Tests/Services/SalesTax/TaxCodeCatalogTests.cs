using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class TaxCodeCatalogTests
{
    private static readonly DateTime Date = new(2027, 1, 15);

    private static CompanyData Company(string country, string? province)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = province;
        return data;
    }

    [Theory]
    [InlineData("US", 0)]
    [InlineData("United States", 0)]
    [InlineData("PR", 0)]
    [InlineData("CA", 1)]
    [InlineData("Germany", 1)]
    [InlineData(null, 1)]
    public void DefaultClaimableShare(string? country, int expected) =>
        Assert.Equal((decimal)expected, TaxCodeCatalog.DefaultClaimableShare(country));

    [Fact]
    public void Resolve_UsesRateOnDate()
    {
        var catalog = new TaxCodeCatalog(Company("Zedland", null), SalesTaxTestRules.Service());

        ResolvedTaxCode? before = catalog.Resolve("ZZ:standard", new DateTime(2027, 6, 30));
        ResolvedTaxCode? after = catalog.Resolve("ZZ:standard", new DateTime(2027, 7, 1));

        Assert.Equal(20m, before!.Percent);
        Assert.Equal(21m, after!.Percent);
        Assert.Equal("VAT 21%", after.Name);
        Assert.Equal("ZZ:standard", after.Id);
        Assert.Equal("zz-tax", Assert.Single(after.Parts).AgencyId);
    }

    [Fact]
    public void Resolve_QuebecCompany_OwesItsPartsToTheHomeRegionsAgency()
    {
        SalesTaxRules ca = SalesTaxTestRules.Load("CA");
        var catalog = new TaxCodeCatalog(Company("Canada", "QC"), SalesTaxTestRules.Service("CA"));

        ResolvedTaxCode code = catalog.Resolve("CA:gst-qst", Date)!;

        foreach (ResolvedPart part in code.Parts)
        {
            TaxPartRule rule = ca.Part(part.PartId)!;
            Assert.Equal(rule.AgencyForHomeRegion?.GetValueOrDefault("QC") ?? rule.AgencyId, part.AgencyId);
        }
    }

    [Theory]
    [InlineData("QC")]
    [InlineData("Quebec")]
    [InlineData("Québec")]
    [InlineData(" quebec ")]
    public void Resolve_QuebecByCodeOrName_OwesGstQstToRevenuQuebec(string province)
    {
        var catalog = new TaxCodeCatalog(Company("Canada", province), SalesTaxTestRules.Service("CA"));

        ResolvedTaxCode code = catalog.Resolve("CA:gst-qst", Date)!;

        Assert.Equal(2, code.Parts.Count);
        Assert.All(code.Parts, p => Assert.Equal("ca-rq", p.AgencyId));
    }

    [Fact]
    public void Resolve_CustomCode()
    {
        CompanyData data = Company("Egypt", null);
        data.TaxCodes.Add(new TaxCode
        {
            Id = "custom:tax-14",
            Name = "Tax at 14%",
            Treatment = TaxTreatment.Standard,
            Country = "EG",
            Parts = [new TaxCodePart { Id = "part-14", AgencyId = "custom:EG", Name = "Tax", Percent = 14 }]
        });

        ResolvedTaxCode code = new TaxCodeCatalog(data, SalesTaxTestRules.Service()).Resolve("custom:tax-14", Date)!;

        Assert.Equal("Tax at 14%", code.Name);
        Assert.Equal(14m, code.Percent);
        ResolvedPart part = Assert.Single(code.Parts);
        Assert.Equal("custom:EG", part.AgencyId);
        Assert.Equal("part-14", part.PartId);
        Assert.Null(new TaxCodeCatalog(data, SalesTaxTestRules.Service()).Resolve("custom:missing", Date));
    }

    [Fact]
    public void ForSalesAndPurchases_ListHomeCodesAndCustomCodes()
    {
        CompanyData data = Company("Canada", "ON");
        data.TaxCodes.Add(new TaxCode { Id = "custom:mine", Name = "Mine", Country = "CA", Parts = [new TaxCodePart { AgencyId = "ca-cra", Name = "Mine", Percent = 1 }] });
        var catalog = new TaxCodeCatalog(data, SalesTaxTestRules.Service("CA"));

        List<string> sales = catalog.ForSales(Date).Select(c => c.Id).ToList();
        List<string> purchases = catalog.ForPurchases(Date).Select(c => c.Id).ToList();

        Assert.Contains("CA:hst-on", sales);
        Assert.Contains("CA:export", sales);
        Assert.DoesNotContain("CA:meals-gst", sales);
        Assert.Contains("custom:mine", sales);
        Assert.Contains("CA:meals-gst", purchases);
        Assert.DoesNotContain("CA:export", purchases);
        Assert.Contains("custom:mine", purchases);
    }
}
