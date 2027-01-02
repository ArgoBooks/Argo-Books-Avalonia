using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class MtRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("MT");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"MT has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("mt-cfr")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        return rule.Rule switch
        {
            DueRule.EndOfMonth => monthEnd.AddDays(rule.Days ?? 0),
            DueRule.DayOfMonth => month.AddDays(Math.Min(rule.Day!.Value, monthEnd.Day) - 1),
            _ => periodEnd.AddDays(rule.Days ?? 0),
        };
    }

    private static readonly DateTime Sale = new(2027, 2, 15);

    [Fact]
    public void StandardSale_18Percent_Art19_1()
    {
        Assert.Equal(18.00m, Tax("standard", 100.00m, Sale));
    }

    [Fact]
    public void Standard_RoundsHalfUp_ByHand()
    {
        // 0.25 x 18% = 0.045 rounds away from zero to 0.05.
        Assert.Equal(0.05m, Tax("standard", 0.25m, Sale));
        // 19.99 x 18% = 3.5982 rounds to 3.60.
        Assert.Equal(3.60m, Tax("standard", 19.99m, Sale));
    }

    [Fact]
    public void ReducedRate5_EighthSchedule_Item2()
    {
        // Eighth Schedule item 2: electricity at 5%. 250.25 x 5% = 12.5125 rounds to 12.51.
        Assert.Equal(5.00m, Tax("reduced-5", 100.00m, Sale));
        Assert.Equal(12.51m, Tax("reduced-5", 250.25m, Sale));
    }

    [Fact]
    public void ReducedRate7_EighthSchedule_Items1And11()
    {
        // 33.33 x 7% = 2.3331 rounds to 2.33.
        Assert.Equal(7.00m, Tax("reduced-7", 100.00m, Sale));
        Assert.Equal(2.33m, Tax("reduced-7", 33.33m, Sale));
    }

    [Fact]
    public void ReducedRate12_EighthSchedule_Items12To15()
    {
        // 10.50 x 12% = 1.26.
        Assert.Equal(12.00m, Tax("reduced-12", 100.00m, Sale));
        Assert.Equal(1.26m, Tax("reduced-12", 10.50m, Sale));
    }

    [Theory]
    [InlineData("books", 5)]
    [InlineData("newspapers", 5)]
    [InlineData("accommodation", 7)]
    public void ProductKinds_ReducedRates_EighthSchedule(string kind, int percent)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(percent, Tax(code.Id, 100m, Sale));
    }

    [Theory]
    [InlineData("groceries")]
    [InlineData("medicine")]
    public void FifthSchedulePartOne_Items9And10_ZeroRated(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Equal(0m, Tax(code.Id, 100m, Sale));
    }

    [Theory]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("education")]
    [InlineData("healthcare")]
    [InlineData("residentialRent")]
    [InlineData("land")]
    public void FifthSchedulePartTwo_ProductKinds_AreExempt(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(0m, Tax(code.Id, 100m, Sale));
    }

    [Theory]
    [InlineData("entertainment")]
    [InlineData("meals")]
    [InlineData("vehicles")]
    [InlineData("fuel")]
    public void TenthSchedule_Item3_BlocksInputTax(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == kind);

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(18.00m, Tax(code.Id, 100m, Sale));
    }

    [Fact]
    public void ImportedServices_ReverseCharge_Art20_2()
    {
        TaxCodeRule purchase = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;
        TaxCodeRule sale = Rules.Code(Rules.PlaceOfSupply.BusinessServicesAbroadCode!)!;

        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.Equal(18.00m, Tax(purchase.Id, 100m, Sale));
        Assert.Equal(TaxTreatment.ZeroRated, sale.Treatment);
        Assert.False(string.IsNullOrWhiteSpace(sale.InvoiceNote));
    }

    [Fact]
    public void PlaceOfSupply_Goods_CustomerServices_Business()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, place.Services);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.ExportCode)!.Treatment);
    }

    [Fact]
    public void ForeignSellers_Art10_4_And_Art20_2()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    [Fact]
    public void CashBasis_AllowedOnRegularMethod_FourteenthSchedule()
    {
        FilingMethodRule regular = Rules.FilingMethods.Single(m => m.IsDefault);

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.CashBasisAllowed);
    }

    [Fact]
    public void SmallEnterpriseThreshold_35000_SixthSchedule_Item5()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(35000m, threshold.Amount);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    [Fact]
    public void PricesAreDeemedToIncludeVat_Art49_1()
    {
        Assert.True(Rules.PricesIncludeTax);
    }

    [Fact]
    public void Frequencies_Art17_ThreeMonthPeriods()
    {
        Assert.Equal(new[] { SalesTaxFrequency.Quarterly }, Rules.Agency("mt-cfr")!.Frequencies.ToArray());
        Assert.Equal(SalesTaxFrequency.Quarterly, Rules.Agency("mt-cfr")!.DefaultFrequency);
    }

    [Fact]
    public void DueDates_2027_Art27_15thOfSecondMonthAfterPeriod()
    {
        // Quarter ended 31 Dec 2026 is due 15 Feb 2027, then 15 May, 15 Aug, 15 Nov.
        Assert.Equal(new DateTime(2027, 2, 15), Due(SalesTaxFrequency.Quarterly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 5, 15), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 8, 15), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 11, 15), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 9, 30)));
        Assert.Equal(new DateTime(2028, 2, 15), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
