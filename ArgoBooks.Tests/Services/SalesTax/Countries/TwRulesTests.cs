using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class TwRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("TW");

    private static decimal PartTax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part(partId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("tw-nta")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        Assert.Equal(DueRule.DayOfMonth, rule.Rule);
        return month.AddDays(rule.Day!.Value - 1);
    }

    [Fact]
    public void StandardSale_FivePercent()
    {
        // Act Art. 10 and the NTBT 2026-12-01 notice's example (NT$36.75 million sold, NT$1.75 million tax) give 5% on a tax-exclusive amount.
        TaxCodeRule code = Rules.Code("standard")!;

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal("tw-vat", Assert.Single(code.Parts).PartId);
        Assert.Equal(5m, Rules.Part("tw-vat")!.PercentOn(SaleDate));
        Assert.Equal(5.00m, PartTax("tw-vat", 100.00m, SaleDate));
    }

    [Fact]
    public void NtbtExample_TaxIncludedSalesGiveOnePointSevenFiveMillion()
    {
        // NTBT notice 2026-12-01: 36,750,000 collected, 1,750,000 tax; 36,750,000 x 5 / 105 = 1,750,000.
        decimal rate = Rules.Part("tw-vat")!.PercentOn(SaleDate)!.Value;

        Assert.Equal(1_750_000m, 36_750_000m * rate / (100m + rate));
    }

    [Fact]
    public void PricesIncludeTax_ActArticle32()
    {
        Assert.True(Rules.PricesIncludeTax);
    }

    [Fact]
    public void StandardIsTheDefaultSaleCode()
    {
        Assert.Equal(["standard"], Rules.Codes.Where(c => c.IsDefault && c.ForSales).Select(c => c.Id));
    }

    [Theory]
    [InlineData("small-business", "tw-vat-small", "1")]
    [InlineData("special-food-15", "tw-vat-special-15", "15")]
    [InlineData("special-food-25", "tw-vat-special-25", "25")]
    [InlineData("core-financial-2", "tw-vat-core-2", "2")]
    [InlineData("reinsurance-1", "tw-vat-reinsurance-1", "1")]
    public void OtherRatesInTheAct(string codeId, string partId, string percent)
    {
        // Act Art. 11 (2% core, 1% reinsurance), Art. 12 (15%, 25%), Art. 13 (1% small business).
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(partId, Assert.Single(code.Parts).PartId);
        Assert.Equal(decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture), Rules.Part(partId)!.PercentOn(SaleDate));
    }

    [Fact]
    public void SpecialFoodRate_On200()
    {
        // Hand arithmetic: 200.00 x 15% = 30.00 and 200.00 x 25% = 50.00.
        Assert.Equal(30.00m, PartTax("tw-vat-special-15", 200.00m, SaleDate));
        Assert.Equal(50.00m, PartTax("tw-vat-special-25", 200.00m, SaleDate));
    }

    [Theory]
    [InlineData("zero", TaxTreatment.ZeroRated)]
    [InlineData("export", TaxTreatment.ZeroRated)]
    [InlineData("exempt", TaxTreatment.Exempt)]
    [InlineData("land", TaxTreatment.Exempt)]
    [InlineData("healthcare", TaxTreatment.Exempt)]
    [InlineData("education", TaxTreatment.Exempt)]
    [InlineData("newspapers", TaxTreatment.Exempt)]
    public void ZeroRatedAndExemptCodes(string codeId, TaxTreatment treatment)
    {
        // Act Art. 7 (zero rate for exports) and Art. 8 (land, medical services, education, newspapers exempt).
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(treatment, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Theory]
    [InlineData("land", "land")]
    [InlineData("healthcare", "healthcare")]
    [InlineData("education", "education")]
    [InlineData("newspapers", "newspapers")]
    public void ExemptKinds(string codeId, string productKind)
    {
        Assert.Equal(productKind, Rules.Code(codeId)!.ProductKind);
    }

    [Theory]
    [InlineData("gifts")]
    [InlineData("entertainment")]
    public void SocialRelationsPurchases_InputTaxNotClaimable(string kind)
    {
        // Act Art. 19(3): input tax on goods or services for social relations cannot be deducted.
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == kind);

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal("tw-vat", part.PartId);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.False(code.ForSales);
    }

    [Fact]
    public void GeneralPurchase_FullyClaimable()
    {
        Assert.Equal(1m, Rules.Part("tw-vat")!.ClaimableShare);
    }

    [Fact]
    public void ServicesBoughtFromAbroad_ReverseCharge()
    {
        // Act Art. 36: the buyer works out tax at the Art. 10 rate on the payment and pays it.
        string id = Rules.PlaceOfSupply.ImportedServicesCode!;
        TaxCodeRule code = Rules.Code(id)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.Equal("tw-vat", Assert.Single(code.Parts).PartId);
        Assert.False(code.ForSales);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers!.ServicesToBusinesses);
        Assert.Equal(1_000m * 5 / 100m, PartTax("tw-vat", 1_000m, SaleDate));
    }

    [Fact]
    public void ForeignSellers_DigitalServicesToConsumersOwed()
    {
        // Act Art. 2-1 and 6(4): offshore sellers of electronic services to individuals are taxpayers.
        Assert.Equal(ForeignSellerRule.DigitalOnly, Rules.ForeignSellers!.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.NotOwed, Rules.ForeignSellers.GoodsToConsumers);
    }

    [Fact]
    public void PlaceOfSupply_HomeExportAndAbroad()
    {
        // Act Art. 4 (goods shipped from, services used in, Taiwan are taxed) and Art. 7 (exports zero-rated).
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal("customer", place.Goods);
        Assert.Equal("customer", place.Services);
        Assert.Equal("export", place.ExportCode);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.ExportCode)!.Treatment);
        Assert.Equal("export", place.BusinessServicesAbroadCode);
        Assert.Equal("standard", Rules.Codes.Single(c => c.IsDefault && c.ForSales).Id);
    }

    [Fact]
    public void ThereAreNoRegionsSoNoSaleToAnotherRegionRule()
    {
        Assert.All(Rules.Codes, c => Assert.Null(c.Region));
        Assert.All(Rules.Agencies, a => Assert.Null(a.Region));
    }

    [Fact]
    public void FilingFrequencies_TwoMonthlyAndMonthlyForZeroRated()
    {
        // Act Art. 35: bimonthly returns, or monthly for a business with zero-rated sales.
        TaxAgencyRule agency = Rules.Agency("tw-nta")!;

        Assert.Equal(SalesTaxFrequency.TwoMonthly, agency.DefaultFrequency);
        Assert.Contains(SalesTaxFrequency.Monthly, agency.Frequencies);
        Assert.Contains(SalesTaxFrequency.TwoMonthly, agency.Frequencies);
        Assert.Equal("TWD", agency.Currency);
    }

    [Fact]
    public void DueDates_FifteenthOfTheNextMonth_2027()
    {
        // Act Art. 35: before the fifteenth day of the following period.
        Assert.Equal(new DateTime(2027, 1, 15), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 3, 15), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2027, 7, 15), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 2, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 10, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 9, 30)));
    }

    [Fact]
    public void OnlyTheRegularMethodAndNoCashBasis()
    {
        // Act Art. 35 has no cash-basis or simplified scheme.
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
    }

    [Fact]
    public void RateIsStableSoNoRateChangeIsDated()
    {
        Assert.All(Rules.Parts, p => Assert.Single(p.Rates));
    }

    [Fact]
    public void ForeignElectronicServicesThreshold_600000()
    {
        // NTBT notice 2026-12-01: register above NT$600,000 a year of electronic services to individuals.
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(600_000m, threshold.Amount);
        Assert.Equal("TWD", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Equal("tw-nta", threshold.AgencyId);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
