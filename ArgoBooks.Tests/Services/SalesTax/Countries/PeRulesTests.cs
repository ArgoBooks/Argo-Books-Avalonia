using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class PeRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("PE");

    private static List<(string PartId, decimal Amount)> Parts(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"PE has no code {codeId}.");
        return code.Parts.Select(p =>
        {
            TaxPartRule part = Rules.Part(p.PartId)!;
            return (part.Id, Math.Round(amount * part.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
        }).ToList();
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("pe-sunat")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        return rule.Rule switch
        {
            DueRule.EndOfMonth => monthEnd.AddDays(rule.Days ?? 0),
            DueRule.DayOfMonth => month.AddDays(Math.Min(rule.Day!.Value, monthEnd.Day) - 1),
            _ => periodEnd.AddDays(rule.Days ?? 0),
        };
    }

    // SUNAT orientation page 05, "Tasa del Impuesto": 18% for 2026 as 15.5% IGV + 2.5% IPM.
    [Fact]
    public void StandardSale_2026_IgvAndIpmMakeEighteenPercent()
    {
        var parts = Parts("standard", 100.00m, new DateTime(2026, 6, 15));

        Assert.Equal(2, parts.Count);
        Assert.Equal(15.50m, parts.Single(p => p.PartId == "pe-igv").Amount);
        Assert.Equal(2.50m, parts.Single(p => p.PartId == "pe-ipm").Amount);
        Assert.Equal(18.00m, parts.Sum(p => p.Amount));
    }

    // SUNAT orientation page 01 table: 2027 is 15.0% IGV + 3.0% IPM.
    [Fact]
    public void StandardSale_2027_IgvFifteenAndIpmThree()
    {
        var parts = Parts("standard", 100.00m, new DateTime(2027, 2, 15));

        Assert.Equal(15.00m, parts.Single(p => p.PartId == "pe-igv").Amount);
        Assert.Equal(3.00m, parts.Single(p => p.PartId == "pe-ipm").Amount);
    }

    // Hand work on 1,234.56: IGV 15% = 185.184 -> 185.18, IPM 3% = 37.0368 -> 37.04, together 222.22 (18% = 222.2208).
    [Fact]
    public void StandardSale_2027_RoundsEachPart()
    {
        var parts = Parts("standard", 1234.56m, new DateTime(2027, 3, 1));

        Assert.Equal(185.18m, parts.Single(p => p.PartId == "pe-igv").Amount);
        Assert.Equal(37.04m, parts.Single(p => p.PartId == "pe-ipm").Amount);
        Assert.Equal(222.22m, parts.Sum(p => p.Amount));
    }

    // SUNAT orientation page 01 table: IGV 14.5% and IPM 3.5% in 2028, 14.0% and 4.0% in 2029.
    [Theory]
    [InlineData(2028, 1, 1, "14.5", "3.5")]
    [InlineData(2029, 1, 1, "14.0", "4.0")]
    public void AnnouncedChanges_2028And2029(int year, int month, int day, string igv, string ipm)
    {
        var date = new DateTime(year, month, day);

        Assert.Equal(decimal.Parse(igv, System.Globalization.CultureInfo.InvariantCulture), Rules.Part("pe-igv")!.PercentOn(date));
        Assert.Equal(decimal.Parse(ipm, System.Globalization.CultureInfo.InvariantCulture), Rules.Part("pe-ipm")!.PercentOn(date));
    }

    // SUNAT orientation page 01: the 2026 split is 15.5 + 2.5 and the 2027 split 15.0 + 3.0, so the change falls on 1 January 2027.
    [Fact]
    public void RateChange_DayBeforeAndDayOf()
    {
        var dayBefore = new DateTime(2026, 12, 31);
        var dayOf = new DateTime(2027, 1, 1);

        Assert.Equal(15.5m, Rules.Part("pe-igv")!.PercentOn(dayBefore));
        Assert.Equal(2.5m, Rules.Part("pe-ipm")!.PercentOn(dayBefore));
        Assert.Equal(15.0m, Rules.Part("pe-igv")!.PercentOn(dayOf));
        Assert.Equal(3.0m, Rules.Part("pe-ipm")!.PercentOn(dayOf));
    }

    // The 2026 IPM rise is 0.5 on a 2% base (page 01), so the day before it IGV was 16% (Ley 29666 text in the TUO art 17) and IPM 2%.
    [Fact]
    public void RateChange_2026_DayBeforeAndDayOf()
    {
        Assert.Equal(16m, Rules.Part("pe-igv")!.PercentOn(new DateTime(2025, 12, 31)));
        Assert.Equal(2m, Rules.Part("pe-ipm")!.PercentOn(new DateTime(2025, 12, 31)));
        Assert.Equal(15.5m, Rules.Part("pe-igv")!.PercentOn(new DateTime(2026, 1, 1)));
        Assert.Equal(2.5m, Rules.Part("pe-ipm")!.PercentOn(new DateTime(2026, 1, 1)));
    }

    // SUNAT orientation page 10: micro and small restaurants, hotels and lodging pay IGV 8% + IPM 2.5% = 10.5% in 2026.
    [Fact]
    public void MypeRestaurantSale_2026_TenPointFivePercent()
    {
        var parts = Parts("mype-hospitality", 100.00m, new DateTime(2026, 6, 15));

        Assert.Equal(8.00m, parts.Single(p => p.PartId == "pe-igv-mype").Amount);
        Assert.Equal(2.50m, parts.Single(p => p.PartId == "pe-ipm").Amount);
        Assert.Equal(10.50m, parts.Sum(p => p.Amount));
    }

    // SUNAT orientation page 10: in 2027 the same businesses pay IGV 12% + IPM 3% = 15%.
    [Fact]
    public void MypeRestaurantSale_2027_FifteenPercent()
    {
        var parts = Parts("mype-hospitality", 100.00m, new DateTime(2027, 2, 15));

        Assert.Equal(12.00m, parts.Single(p => p.PartId == "pe-igv-mype").Amount);
        Assert.Equal(3.00m, parts.Single(p => p.PartId == "pe-ipm").Amount);
        Assert.Equal(15.00m, parts.Sum(p => p.Amount));
    }

    [Fact]
    public void MypeRestaurantRate_ChangesOnFirstOfJanuary2027()
    {
        Assert.Equal(8m, Rules.Part("pe-igv-mype")!.PercentOn(new DateTime(2026, 12, 31)));
        Assert.Equal(12m, Rules.Part("pe-igv-mype")!.PercentOn(new DateTime(2027, 1, 1)));
    }

    // Ley 31556 art. 4 (published 12 August 2022) and Ley 32219: 8% from 1 September 2022 to 2026, 12% in 2027, then the general rate.
    [Theory]
    [InlineData(2022, 8, 31, null)]
    [InlineData(2022, 9, 1, "8")]
    [InlineData(2025, 6, 15, "8")]
    [InlineData(2028, 1, 1, "14.5")]
    [InlineData(2029, 1, 1, "14")]
    public void MypeRestaurantRate_History(int year, int month, int day, string? percent)
    {
        decimal? expected = percent == null ? null : decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(expected, Rules.Part("pe-igv-mype")!.PercentOn(new DateTime(year, month, day)));
        Assert.Equal(Rules.Part("pe-igv")!.PercentOn(new DateTime(2029, 1, 1)), Rules.Part("pe-igv-mype")!.PercentOn(new DateTime(2029, 1, 1)));
    }

    // A buyer from a small restaurant or hotel pays its reduced rate, so the code is offered on purchases too.
    [Fact]
    public void MypeCode_OfferedOnPurchases()
    {
        Assert.True(Rules.Code("mype-hospitality")!.ForPurchases);
    }

    // SUNAT orientation page 02: Appendix I and II operations are exonerated.
    [Fact]
    public void ExemptCode_HasNoParts()
    {
        TaxCodeRule code = Rules.Code("exempt")!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    // SUNAT orientation page 11: exports of goods and services are not subject to IGV.
    [Fact]
    public void ExportCode_NoTaxAndSaleOnly()
    {
        TaxCodeRule code = Rules.Code("export")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.False(code.ForPurchases);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
    }

    // SUNAT orientation page 05: on services used in the country from a non-domiciled provider, the tax to pay is the gross tax.
    [Fact]
    public void ServicesFromAbroad_ReverseChargeAtStandardParts()
    {
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
        TaxCodeRule code = Rules.Code("reverse-charge-purchase")!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(["pe-igv", "pe-ipm"], code.Parts.Select(p => p.PartId).ToArray());
        var parts = Parts("reverse-charge-purchase", 1000.00m, new DateTime(2027, 6, 10));
        Assert.Equal(150.00m, parts.Single(p => p.PartId == "pe-igv").Amount);
        Assert.Equal(30.00m, parts.Single(p => p.PartId == "pe-ipm").Amount);
    }

    // SUNAT orientation page 11: export needs a customer outside the country, so a sale to a customer abroad follows the customer's place, home sales stay in Peru.
    [Fact]
    public void PlaceOfSupply_FollowsTheCustomerForGoodsAndServices()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Services);
        Assert.Null(Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    // RS 000294-2024/SUNAT: sellers abroad collect IGV on digital services to consumers; a business buyer pays it on services used in Peru.
    [Fact]
    public void ForeignSellers_DigitalServicesOnly()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.NotOwed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    // SUNAT orientation page 06 and Reglamento art 6(10): credit for representation costs is capped by income, not a fixed share, so no code claims a share.
    [Fact]
    public void NoPurchaseCodeClaimsAFixedShare()
    {
        Assert.DoesNotContain(Rules.Codes, c => c.Treatment == TaxTreatment.PartlyClaimable);
    }

    // SUNAT orientation page 01: consumers normally pay the tax inside the price.
    [Fact]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
    }

    // SUNAT orientation page 08: the return is monthly. Nuevo RUS and the regular IGV have no registration threshold, and cash basis is not offered (page 03: tax arises on the sale).
    [Fact]
    public void FilingIsMonthlyAndRegularOnly()
    {
        TaxAgencyRule agency = Rules.Agency("pe-sunat")!;

        Assert.Equal([SalesTaxFrequency.Monthly], agency.Frequencies);
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);
        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
        Assert.Empty(Rules.Thresholds);
    }

    // Cronograma 2026 (RS 281-2022/SUNAT annex I): the earliest date, for RUC ending 0, is on or after the rule's day for each month.
    [Theory]
    [InlineData(2026, 1, 2026, 2, 16)]
    [InlineData(2026, 2, 2026, 3, 16)]
    [InlineData(2026, 3, 2026, 4, 17)]
    [InlineData(2026, 4, 2026, 5, 18)]
    [InlineData(2026, 5, 2026, 6, 15)]
    [InlineData(2026, 6, 2026, 7, 15)]
    [InlineData(2026, 7, 2026, 8, 18)]
    [InlineData(2026, 8, 2026, 9, 15)]
    [InlineData(2026, 9, 2026, 10, 16)]
    [InlineData(2026, 10, 2026, 11, 16)]
    [InlineData(2026, 11, 2026, 12, 17)]
    [InlineData(2026, 12, 2027, 1, 18)]
    public void MonthlyDue_IsNeverLaterThanTheEarliestScheduledDay(int periodYear, int periodMonth, int dueYear, int dueMonth, int earliestDay)
    {
        DateTime due = Due(SalesTaxFrequency.Monthly, new DateTime(periodYear, periodMonth, DateTime.DaysInMonth(periodYear, periodMonth)));

        Assert.Equal(dueYear, due.Year);
        Assert.Equal(dueMonth, due.Month);
        Assert.True(due.Day <= earliestDay);
    }

    // The earliest scheduled day across the 2026 schedule is the 15th (May, June and August), so the rule uses it for every month.
    [Fact]
    public void MonthlyDue_2027_FifteenthOfTheNextMonth()
    {
        Assert.Equal(new DateTime(2027, 2, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 1, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2028, 1, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
