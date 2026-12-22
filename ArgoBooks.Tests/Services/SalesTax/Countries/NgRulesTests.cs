using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

// Expected values come from the Nigeria Tax Act 2025 (NTA) and the Nigeria Tax Administration Act 2025 (NTAA), never from running the code.
public class NgRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("NG");

    private static decimal Vat(decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part("ng-vat")!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("ng-nrs")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        return rule.Rule switch
        {
            DueRule.EndOfMonth => monthEnd.AddDays(rule.Days ?? 0),
            DueRule.DayOfMonth => month.AddDays(Math.Min(rule.Day!.Value, monthEnd.Day) - 1),
            _ => periodEnd.AddDays(rule.Days ?? 0),
        };
    }

    [Fact]
    public void StandardSale_SevenAndAHalfPercent_NtaSection147()
    {
        TaxCodeRule code = Rules.Code("vat")!;

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal("ng-vat", Assert.Single(code.Parts).PartId);
        Assert.Equal(7.5m, Rules.Part("ng-vat")!.PercentOn(SaleDate));
        Assert.Equal(75.00m, Vat(1000.00m, SaleDate));
    }

    [Fact]
    public void StandardSale_RoundsHalfUp_HandWorked()
    {
        // 133.33 x 7.5% = 9.99975, which rounds to 10.00; 0.20 x 7.5% = 0.015, which rounds to 0.02.
        Assert.Equal(10.00m, Vat(133.33m, SaleDate));
        Assert.Equal(0.02m, Vat(0.20m, SaleDate));
    }

    [Fact]
    public void StandardCode_IsTheDefaultSalesCode()
    {
        Assert.True(Rules.Code("vat")!.IsDefault);
        Assert.Null(Rules.Code("vat")!.Region);
    }

    [Fact]
    public void RateStaysAtSevenAndAHalfAcrossTheNewAct()
    {
        TaxPartRule vat = Rules.Part("ng-vat")!;

        Assert.Equal(7.5m, vat.PercentOn(new DateTime(2025, 12, 31)));
        Assert.Equal(7.5m, vat.PercentOn(new DateTime(2026, 1, 1)));
    }

    // Finance Act 2019 s.34 raises VAT from 5% to 7.5%, and the Act commences on 13 January 2020.
    [Fact]
    public void RateStartsOnTheFinanceAct2019Commencement()
    {
        TaxPartRule vat = Rules.Part("ng-vat")!;

        Assert.Null(vat.PercentOn(new DateTime(2020, 1, 12)));
        Assert.Equal(7.5m, vat.PercentOn(new DateTime(2020, 1, 13)));
        Assert.Equal(7.5m, vat.PercentOn(new DateTime(2025, 6, 30)));
    }

    [Theory]
    [InlineData("zero")]
    [InlineData("export")]
    [InlineData("groceries")]
    [InlineData("medicine")]
    [InlineData("medicalDevices")]
    [InlineData("healthcare")]
    [InlineData("education")]
    public void ZeroRatedCodes_NtaSection186(string codeId)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Theory]
    [InlineData("exempt")]
    [InlineData("land")]
    public void ExemptCodes_NtaSection185(string codeId)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Theory]
    [InlineData("groceries", "groceries")]
    [InlineData("medicine", "medicine")]
    [InlineData("medicalDevices", "medicalDevices")]
    [InlineData("healthcare", "healthcare")]
    [InlineData("education", "education")]
    [InlineData("land", "land")]
    public void ProductKinds_MapToTheirCodes(string codeId, string kind)
    {
        Assert.Equal(codeId, Rules.Codes.Single(c => c.ProductKind == kind).Id);
    }

    [Fact]
    public void ExportCode_IsZeroRatedForSalesOnly()
    {
        TaxCodeRule export = Rules.Code("export")!;

        Assert.False(export.ForPurchases);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
    }

    [Fact]
    public void NoPurchaseKindIsPartlyClaimable_NtaSection155_4()
    {
        // Input tax is claimable in full when it is for taxable supplies, and the Act names no kind that is cut.
        Assert.DoesNotContain(Rules.Codes, c => c.Treatment == TaxTreatment.PartlyClaimable);
        Assert.Equal(1m, Rules.Part("ng-vat")!.ClaimableShare);
    }

    [Fact]
    public void ReverseCharge_PurchaseOfServicesFromAbroad_NtaSection150_2()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-purchase")!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal("ng-vat", Assert.Single(code.Parts).PartId);
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
        Assert.Equal(15.00m, Vat(200.00m, SaleDate));
    }

    [Fact]
    public void ForeignSellers_RegisterAndChargeVat_BusinessesWithholdIt()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.Owed, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    [Fact]
    public void PlaceOfSupply_IsWhereTheCustomerIs_NtaSection145()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, place.Services);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.ExportCode)!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.BusinessServicesAbroadCode!)!.Treatment);
    }

    [Fact]
    public void SaleToAnotherRegion_HasNoRegionalCodes()
    {
        Assert.All(Rules.Codes, c => Assert.Null(c.Region));
        Assert.All(Rules.Agencies, a => Assert.Null(a.Region));
    }

    [Fact]
    public void ReturnsAreMonthlyOnly_NtaaSection22()
    {
        TaxAgencyRule nrs = Rules.Agency("ng-nrs")!;

        Assert.Equal([SalesTaxFrequency.Monthly], nrs.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, nrs.DefaultFrequency);
        Assert.Equal("NGN", nrs.Currency);
    }

    [Theory]
    [InlineData(2026, 12, 31, 2027, 1, 21)]
    [InlineData(2027, 1, 31, 2027, 2, 21)]
    [InlineData(2027, 2, 28, 2027, 3, 21)]
    [InlineData(2027, 11, 30, 2027, 12, 21)]
    public void MonthlyReturnDue_21stOfTheFollowingMonth_NtaaSection22(int py, int pm, int pd, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.Monthly, new DateTime(py, pm, pd)));
    }

    [Fact]
    public void OnlyTheRegularMethod_NoSimplifiedSchemeOrCashBasis()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
    }

    [Fact]
    public void SmallBusinessThreshold_HundredMillionNaira_NtaaSection2()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("ng-nrs", threshold.AgencyId);
        Assert.Equal(100_000_000m, threshold.Amount);
        Assert.Equal("NGN", threshold.Currency);
    }

    [Fact]
    public void PricesIncludeTax_NtaSection148()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("NGN", Rules.Currency);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
