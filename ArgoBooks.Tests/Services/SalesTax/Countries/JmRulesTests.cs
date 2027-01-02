using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class JmRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("JM");

    private static decimal Tax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part(partId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("jm-taj")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        Assert.Equal(DueRule.EndOfMonth, rule.Rule);
        return month.AddMonths(1).AddDays(-1);
    }

    [Fact(DisplayName = "TAJ Advanced GCT guide p1: GCT at 15% on J$6,000,000 of shoes is J$900,000")]
    public void StandardSale_AdvancedGctGuideExample()
    {
        Assert.Equal(900000.00m, Tax("jm-gct", 6000000m, new DateTime(2027, 2, 15)));
        Assert.Equal(450000.00m, Tax("jm-gct", 3000000m, new DateTime(2027, 2, 15)));
    }

    [Fact(DisplayName = "TAJ GCT guide, rates of GCT: standard sale of 100.00 at 15% is 15.00 and the default code")]
    public void StandardSale_DefaultCode()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.IsDefault && c.ForSales);

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal("jm-gct", Assert.Single(code.Parts).PartId);
        Assert.Equal(15.00m, Tax("jm-gct", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal("jm-taj", Rules.Part("jm-gct")!.AgencyId);
    }

    [Fact(DisplayName = "TAJ GCT guide, history of the standard rate: 16.5% until April 2020, 15% from April 1, 2020")]
    public void StandardRateChange()
    {
        TaxPartRule gct = Rules.Part("jm-gct")!;

        Assert.Equal(16.5m, gct.PercentOn(new DateTime(2020, 3, 31)));
        Assert.Equal(15m, gct.PercentOn(new DateTime(2020, 4, 1)));
    }

    [Fact(DisplayName = "TAJ Quick Guide to GCT: telephone 25%, tourism 10%, books 2%")]
    public void OtherPositiveRates()
    {
        var date = new DateTime(2027, 2, 15);

        Assert.Equal(25m, Rules.Part("jm-gct-telephone")!.PercentOn(date));
        Assert.Equal(10m, Rules.Part("jm-gct-tourism")!.PercentOn(date));
        Assert.Equal(2m, Rules.Part("jm-gct-books")!.PercentOn(date));
        Assert.Equal(250.00m, Tax("jm-gct-telephone", 1000.00m, date));
        Assert.Equal(100.00m, Tax("jm-gct-tourism", 1000.00m, date));
        Assert.Equal(20.00m, Tax("jm-gct-books", 1000.00m, date));
        Assert.Equal("jm-gct-tourism", Rules.Codes.Single(c => c.ProductKind == "accommodation").Parts.Single().PartId);
        Assert.Equal("jm-gct-books", Rules.Codes.Single(c => c.ProductKind == "books").Parts.Single().PartId);
    }

    [Fact(DisplayName = "JIS 2026/27 revenue measures: tourism GCT rises from 10% to the standard 15%, effective April 1, 2027")]
    public void TourismRateChange()
    {
        TaxPartRule tourism = Rules.Part("jm-gct-tourism")!;

        Assert.Equal(10m, tourism.PercentOn(new DateTime(2027, 3, 31)));
        Assert.Equal(15m, tourism.PercentOn(new DateTime(2027, 4, 1)));
        Assert.Equal(100.00m, Tax("jm-gct-tourism", 1000.00m, new DateTime(2027, 3, 31)));
        Assert.Equal(150.00m, Tax("jm-gct-tourism", 1000.00m, new DateTime(2027, 4, 1)));
        Assert.Equal(new DateTime(2027, 4, 1), Rules.ReviewBy);
    }

    [Fact(DisplayName = "TAJ zero rated and exempt list, First Schedule: zero-rated and exports pay no tax")]
    public void ZeroRatedAndExport()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.False(Rules.Code("export")!.ForPurchases);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
    }

    [Theory(DisplayName = "TAJ zero rated and exempt list, Third Schedule: exempt services by product kind")]
    [InlineData("education")]
    [InlineData("healthcare")]
    [InlineData("residentialRent")]
    [InlineData("financialServices")]
    [InlineData("passengerTransport")]
    public void ExemptKinds(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Theory(DisplayName = "TAJ GCT guide, input tax credit: 50% claimable on restaurants, entertainment and motor vehicle expenses")]
    [InlineData("meals", "15.00", "7.50")]
    [InlineData("entertainment", "15.00", "7.50")]
    [InlineData("fuel", "15.00", "7.50")]
    public void PartlyClaimablePurchases(string kind, string tax, string claimable)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == kind);

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal("jm-gct", part.PartId);
        Assert.Equal(0.5m, part.ClaimableShare);
        Assert.Equal(decimal.Parse(tax, System.Globalization.CultureInfo.InvariantCulture), Tax("jm-gct", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(decimal.Parse(claimable, System.Globalization.CultureInfo.InvariantCulture),
            Math.Round(Tax("jm-gct", 100.00m, new DateTime(2027, 2, 15)) * part.ClaimableShare!.Value, 2, MidpointRounding.AwayFromZero));
    }

    [Fact(DisplayName = "TAJ GCT guide, imported services: a registered taxpayer self-assesses GCT (reverse charge)")]
    public void ReverseChargeOnImportedServices()
    {
        TaxCodeRule purchase = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;

        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.Equal("jm-gct", Assert.Single(purchase.Parts).PartId);
        Assert.False(purchase.ForSales);
        Assert.Equal(150.00m, Tax("jm-gct", 1000.00m, new DateTime(2027, 2, 15)));
    }

    [Fact(DisplayName = "TAJ GCT guide, place of supply: exports and services to non-residents are zero-rated")]
    public void PlaceOfSupply()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Services);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        Assert.Equal("export", Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    [Fact(DisplayName = "TAJ GCT guide, accounting bases: cash basis is allowed with approval")]
    public void CashBasis()
    {
        FilingMethodRule regular = Rules.FilingMethods.Single(m => m.Id == "regular");

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.CashBasisAllowed);
        Assert.Single(Rules.FilingMethods);
    }

    [Fact(DisplayName = "TAJ GCT forms page, Form 4A: due the last day of the month after the monthly period")]
    public void DueDates()
    {
        Assert.Equal([SalesTaxFrequency.Monthly], Rules.Agency("jm-taj")!.Frequencies);
        Assert.Equal(new DateTime(2027, 2, 28), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 3, 31), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2028, 1, 31), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "TAJ GCT guide, The Threshold: J$15,000,000 over 12 months from April 1, 2025")]
    public void Threshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("jm-taj", threshold.AgencyId);
        Assert.Equal(15000000m, threshold.Amount);
        Assert.Equal("JMD", threshold.Currency);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
    }

    [Fact(DisplayName = "TAJ GCT guide: GCT is included in the price the consumer pays")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("JMD", Rules.Currency);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
