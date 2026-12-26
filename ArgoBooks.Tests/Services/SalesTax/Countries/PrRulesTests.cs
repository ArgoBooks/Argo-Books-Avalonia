using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class PrRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("PR");

    private static decimal Tax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part(partId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static List<(string PartId, string AgencyId, decimal Amount)> Parts(string codeId, decimal amount, DateTime date) =>
        Rules.Code(codeId)!.Parts.Select(p => (p.PartId, Rules.Part(p.PartId)!.AgencyId, Tax(p.PartId, amount, date))).ToList();

    private static DateTime Due(string agencyId, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, agencyId, periodEnd, SalesTaxFrequency.Monthly)!.Value;

    [Theory]
    [InlineData("Puerto Rico")]
    [InlineData("PR")]
    public void ACompanyInPuertoRico_FindsTheseRules(string country)
    {
        Assert.Equal("PR", SalesTaxTestRules.Service("PR").For(country)?.Country);
        Assert.Equal(0m, TaxCodeCatalog.DefaultClaimableShare(country));
    }

    [Fact(DisplayName = "Standard sale of 100.00: 10.5% state + 1% municipal (Hacienda DA 15-10 and CC RI 26-13)")]
    public void StandardSale()
    {
        var parts = Parts("standard", 100.00m, new DateTime(2027, 2, 15));

        Assert.Equal(2, parts.Count);
        Assert.Equal(("pr-ivu-state", "pr-hacienda", 10.50m), parts.Single(p => p.PartId == "pr-ivu-state"));
        Assert.Equal(("pr-ivu-municipal", "pr-municipal", 1.00m), parts.Single(p => p.PartId == "pr-ivu-municipal"));
    }

    [Fact(DisplayName = "Standard sale of 250.00 totals 11.5% = 28.75 (DA 15-17: 11.5%)")]
    public void StandardSale_Total()
    {
        Assert.Equal(28.75m, Parts("standard", 250.00m, new DateTime(2027, 6, 1)).Sum(p => p.Amount));
    }

    [Fact(DisplayName = "Services to merchants: 4% state only, no municipal part (CC Politica Contributiva 15-11, DA 15-17)")]
    public void BusinessServices_FourPercentStateOnly()
    {
        var parts = Parts("b2b-services", 100.00m, new DateTime(2027, 2, 15));

        var part = Assert.Single(parts);
        Assert.Equal(("pr-ivu-b2b", "pr-hacienda", 4.00m), part);
    }

    [Fact(DisplayName = "Certified restaurant prepared food: 7% = 6% state + 1% municipal from 2019-10-01 (DA 19-03, DA 19-06)")]
    public void CertifiedRestaurant_ReducedRate()
    {
        TaxCodeRule code = Rules.Code("restaurant-certified")!;

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.False(code.IsDefault);
        // The certificate is per location and needs tax compliance, so the owner picks the code rather than a product kind applying it to every restaurant.
        Assert.Null(code.ProductKind);
        Assert.Null(Rules.Part("pr-ivu-state-restaurant")!.PercentOn(new DateTime(2019, 9, 30)));
        Assert.Equal(6m, Rules.Part("pr-ivu-state-restaurant")!.PercentOn(new DateTime(2019, 10, 1)));

        var parts = Parts("restaurant-certified", 100.00m, new DateTime(2027, 2, 15));
        Assert.Equal(("pr-ivu-state-restaurant", "pr-hacienda", 6.00m), parts.Single(p => p.PartId == "pr-ivu-state-restaurant"));
        Assert.Equal(("pr-ivu-municipal", "pr-municipal", 1.00m), parts.Single(p => p.PartId == "pr-ivu-municipal"));
        Assert.Equal(0.46m, Parts("restaurant-certified", 6.50m, new DateTime(2027, 2, 15)).Sum(p => p.Amount));
        Assert.Equal(0.75m, Parts("standard", 6.50m, new DateTime(2027, 2, 15)).Sum(p => p.Amount));
    }

    [Fact(DisplayName = "State rate: 6% the day before 2015-07-01, 10.5% on it (DA 15-10)")]
    public void StateRateChange()
    {
        Assert.Equal(6.00m, Tax("pr-ivu-state", 100.00m, new DateTime(2015, 6, 30)));
        Assert.Equal(10.50m, Tax("pr-ivu-state", 100.00m, new DateTime(2015, 7, 1)));
    }

    [Fact(DisplayName = "Special 4% rate starts 2015-10-01 (CC Politica Contributiva 15-11)")]
    public void SpecialRateStart()
    {
        Assert.Null(Rules.Part("pr-ivu-b2b")!.PercentOn(new DateTime(2015, 9, 30)));
        Assert.Equal(4m, Rules.Part("pr-ivu-b2b")!.PercentOn(new DateTime(2015, 10, 1)));
    }

    [Fact(DisplayName = "Municipal rate is 1% from 2015-07-01 (DA 15-10, BI RI 26-02)")]
    public void MunicipalRate()
    {
        Assert.Equal(1m, Rules.Part("pr-ivu-municipal")!.PercentOn(new DateTime(2015, 7, 1)));
        Assert.Equal(1m, Rules.Part("pr-ivu-municipal")!.PercentOn(new DateTime(2027, 7, 1)));
    }

    [Theory(DisplayName = "Exempt codes (Codigo 2011 sections 4030.03, 4030.11, 4030.12; CC RI 19-05)")]
    [InlineData("exempt")]
    [InlineData("export")]
    [InlineData("groceries")]
    [InlineData("medicine")]
    [InlineData("b2b-exempt")]
    public void ExemptCodes(string codeId)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "Food is exempt (Codigo 4030.11) and prescription medicine is exempt (4030.12)")]
    public void ProductKinds()
    {
        Assert.Equal("groceries", Rules.Code("groceries")!.ProductKind);
        Assert.Equal("medicine", Rules.Code("medicine")!.ProductKind);
    }

    [Fact(DisplayName = "Sale to a customer abroad is the export code; goods are supplied where the buyer receives them (Codigo 4020.03, 4030.03)")]
    public void PlaceOfSupply()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Services);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        Assert.Null(Rules.PlaceOfSupply.ImportedServicesCode);
    }

    [Fact(DisplayName = "IVU paid on a purchase is a cost: the municipal share has no credit (CC RI 26-13) and the state credit is for resale stock (Codigo 4050.04)")]
    public void PurchaseIvu_NotClaimable()
    {
        Assert.All(Rules.Parts, p => Assert.Equal(0m, p.ClaimableShare));
    }

    [Theory(DisplayName = "Due the 20th of the month after the period (CC RI 16-13, CC RI 26-13: July 2026 return due 2026-08-20)")]
    [InlineData("pr-hacienda", 2026, 7, 31, 2026, 8, 20)]
    [InlineData("pr-hacienda", 2027, 1, 31, 2027, 2, 20)]
    [InlineData("pr-hacienda", 2027, 12, 31, 2028, 1, 20)]
    [InlineData("pr-municipal", 2027, 3, 31, 2027, 4, 20)]
    [InlineData("pr-municipal", 2027, 8, 31, 2027, 9, 20)]
    public void DueDates(string agency, int y, int m, int d, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(agency, new DateTime(y, m, d)));
    }

    [Fact(DisplayName = "Returns are monthly only (Hacienda IVU page: planilla mensual)")]
    public void MonthlyOnly()
    {
        Assert.All(Rules.Agencies, a =>
        {
            Assert.Equal([SalesTaxFrequency.Monthly], a.Frequencies);
            Assert.Equal(SalesTaxFrequency.Monthly, a.DefaultFrequency);
        });
    }

    [Fact(DisplayName = "No simplified scheme and no registration threshold are published; the 200,000 USD B2B limit is an exemption, not a threshold (CC RI 19-05)")]
    public void NoSchemesOrThresholds()
    {
        Assert.Equal("regular", Assert.Single(Rules.FilingMethods).Id);
        Assert.Empty(Rules.Thresholds);
    }

    [Fact]
    public void Currency_IsUsDollar()
    {
        Assert.Equal("USD", Rules.Currency);
        Assert.False(Rules.PricesIncludeTax);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
