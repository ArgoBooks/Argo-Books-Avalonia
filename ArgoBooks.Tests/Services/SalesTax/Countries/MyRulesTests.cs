using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class MyRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("MY");

    private static decimal TaxOn(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"MY has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static decimal ClaimableShare(string codeId, string partId) =>
        Rules.Code(codeId)!.Parts.Single(p => p.PartId == partId).ClaimableShare ?? Rules.Part(partId)!.ClaimableShare;

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, "my-rmcd", periodEnd, frequency)!.Value;

    [Fact(DisplayName = "Sales tax 10% on goods: Sales Tax (Rates of Tax) Order 2018 para 2(1)")]
    public void SalesTaxTenPercent() => Assert.Equal(10.00m, TaxOn("sales-10", 100.00m, new DateTime(2027, 2, 15)));

    [Fact(DisplayName = "Sales tax 5% on First Schedule goods: Sales Tax (Rates of Tax) Order 2018 para 2(2)(a)")]
    public void SalesTaxFivePercent() => Assert.Equal(5.00m, TaxOn("sales-5", 100.00m, new DateTime(2027, 2, 15)));

    [Fact(DisplayName = "Service tax 8% on rental: FAQ Expansion of Service Tax Scope 2025, rental example RM20,000 gives RM1,600")]
    public void ServiceTaxRentalExample() => Assert.Equal(1600.00m, TaxOn("service-8", 20000.00m, new DateTime(2027, 2, 15)));

    [Fact(DisplayName = "Service tax 6% on construction: FAQ Expansion of Service Tax Scope 2025, RM6,000,000 gives RM360,000")]
    public void ServiceTaxConstructionExample() => Assert.Equal(360000.00m, TaxOn("service-6", 6000000.00m, new DateTime(2027, 2, 15)));

    [Fact(DisplayName = "Service tax 8% on RM250.55 by hand: 250.55 x 0.08 = 20.044, so 20.04")]
    public void ServiceTaxRoundsPerPart() => Assert.Equal(20.04m, TaxOn("service-8", 250.55m, new DateTime(2027, 2, 15)));

    [Fact(DisplayName = "Service tax 6% on RM33.25 by hand: 33.25 x 0.06 = 1.995, so 2.00")]
    public void ServiceTaxRoundsHalfUp() => Assert.Equal(2.00m, TaxOn("service-6", 33.25m, new DateTime(2027, 2, 15)));

    [Fact(DisplayName = "Service Tax (Rate of Tax) (Amendment) Order 2024 para 1(2): the general rate is 6% on 29 Feb 2024 and 8% from 1 Mar 2024")]
    public void ServiceTaxRateChange()
    {
        Assert.Equal(6.00m, TaxOn("service-8", 100.00m, new DateTime(2024, 2, 29)));
        Assert.Equal(8.00m, TaxOn("service-8", 100.00m, new DateTime(2024, 3, 1)));
    }

    [Fact(DisplayName = "Service Tax (Rate of Tax) (Amendment) Order 2024 para 2(a): food and drink, telecoms, parking and logistics stay at 6% across 1 Mar 2024")]
    public void ReducedServiceRateUnchanged()
    {
        Assert.Equal(6.00m, TaxOn("service-6", 100.00m, new DateTime(2024, 2, 29)));
        Assert.Equal(6.00m, TaxOn("service-6", 100.00m, new DateTime(2024, 3, 1)));
    }

    [Fact(DisplayName = "Sales tax rates are 10% and 5% from 1 Sep 2018: Sales Tax (Rates of Tax) Order 2018 para 1(2)")]
    public void SalesTaxRatesStartOn2018Date()
    {
        Assert.Equal(10m, Rules.Part("my-sales-tax-10")!.PercentOn(new DateTime(2018, 9, 1)));
        Assert.Equal(5m, Rules.Part("my-sales-tax-5")!.PercentOn(new DateTime(2018, 9, 1)));
        Assert.Null(Rules.Part("my-sales-tax-10")!.PercentOn(new DateTime(2018, 8, 31)));
    }

    [Fact(DisplayName = "The default sale code is the 8% service tax code")]
    public void DefaultSaleCode()
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.IsDefault);
        Assert.Equal("service-8", code.Id);
        Assert.Null(code.Region);
    }

    [Fact(DisplayName = "Food and drink sales and purchases use the 6% code: Service Tax (Rate of Tax) (Amendment) Order 2024 para 2(a)")]
    public void FoodAndDrinkIs6Percent()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == "restaurantMeals");

        Assert.Equal("my-service-tax-6", Assert.Single(code.Parts).PartId);
        Assert.Equal("service-6", code.Id);
        Assert.Equal("service-6", Rules.Codes.Single(c => c.PurchaseKind == "meals").Id);
    }

    [Theory(DisplayName = "No tax code gives a claim back: Sales Tax FAQ lists only raw material exemptions and the Service Tax FAQ only a contra system for cancelled services")]
    [InlineData("sales-10", "my-sales-tax-10")]
    [InlineData("sales-5", "my-sales-tax-5")]
    [InlineData("service-8", "my-service-tax")]
    [InlineData("service-6", "my-service-tax-6")]
    [InlineData("imported-service", "my-service-tax")]
    public void NothingIsClaimable(string codeId, string partId) => Assert.Equal(0m, ClaimableShare(codeId, partId));

    [Fact(DisplayName = "Imported taxable services: Guide on Return and Payment V3 para 10, a person who acquires them declares the tax on SST-02A")]
    public void ImportedServicesAreReverseCharged()
    {
        TaxCodeRule code = Rules.Code("imported-service")!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.Equal("my-service-tax", Assert.Single(code.Parts).PartId);
        Assert.False(code.ForSales);
        Assert.Equal("imported-service", Rules.PlaceOfSupply.ImportedServicesCode);
    }

    [Fact(DisplayName = "Foreign sellers: low value goods tax Order 2023, digital services to consumers Digital Services guide para 1, imported services to businesses Return and Payment guide para 10")]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "Place of supply: Malaysian sales use the customer's place and an export is exempt")]
    public void PlaceOfSupply()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Services);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code(Rules.PlaceOfSupply.ExportCode)!.Treatment);
        Assert.Null(Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    [Fact(DisplayName = "Every part is owed to the Royal Malaysian Customs Department, with returns every two months")]
    public void OneAgencyTwoMonthly()
    {
        TaxAgencyRule agency = Assert.Single(Rules.Agencies);

        Assert.Equal("my-rmcd", agency.Id);
        Assert.Equal("MYR", agency.Currency);
        Assert.Equal([SalesTaxFrequency.TwoMonthly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.TwoMonthly, agency.DefaultFrequency);
        Assert.All(Rules.Parts, p => Assert.Equal("my-rmcd", p.AgencyId));
    }

    [Fact(DisplayName = "Return and Payment guide para 12: the period 1 Oct to 30 Nov 2018 is due by 31 Dec 2018; para 13: 1 Jan to 28 Feb 2019 is due by 31 Mar 2019")]
    public void DueDates_SourceExamples()
    {
        Assert.Equal(new DateTime(2018, 12, 31), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2018, 11, 30)));
        Assert.Equal(new DateTime(2019, 3, 31), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2019, 2, 28)));
    }

    [Theory(DisplayName = "Return and Payment guide para 15: due the last day of the month after the period ends, on 2027 dates")]
    [InlineData(2027, 2, 28, 2027, 3, 31)]
    [InlineData(2027, 4, 30, 2027, 5, 31)]
    [InlineData(2027, 6, 30, 2027, 7, 31)]
    [InlineData(2027, 10, 31, 2027, 11, 30)]
    [InlineData(2027, 12, 31, 2028, 1, 31)]
    public void DueDates_TwoMonthly(int py, int pm, int pd, int dy, int dm, int dd) =>
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.TwoMonthly, new DateTime(py, pm, pd)));

    [Fact(DisplayName = "Return and Payment guide para 6: service tax is on a payment basis, so the regular method allows cash basis")]
    public void CashBasisAllowed()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);

        Assert.Equal("regular", method.Id);
        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.True(method.CashBasisAllowed);
    }

    [Fact(DisplayName = "Thresholds: Sales Tax FAQ RM500,000; Registering Business page RM500,000, food and drink RM1,500,000; Service Tax FAQ from 1 July 2025: construction and healthcare RM1,500,000, rental, beauty and financial RM500,000")]
    public void Thresholds()
    {
        Assert.Equal(5, Rules.Thresholds.Count);
        Assert.Equal(3, Rules.Thresholds.Count(t => t.Amount == 500000m && t.Currency == "MYR" && t.Basis == ThresholdRule.Previous12Months));
        Assert.Equal(2, Rules.Thresholds.Count(t => t.Amount == 1500000m && t.Currency == "MYR" && t.Basis == ThresholdRule.Previous12Months));
        Assert.Contains(Rules.Thresholds, t => t.Amount == 1500000m && t.Text.Contains("Construction"));
        Assert.All(Rules.Thresholds, t => Assert.Equal("my-rmcd", t.AgencyId));
    }

    [Fact]
    public void ValidatorPasses() => Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
}
