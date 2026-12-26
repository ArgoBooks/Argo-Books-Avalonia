using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class LuRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("LU");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"LU has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("lu-aed")!.Due.Single(d => d.Frequency == frequency);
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
    public void StandardSale_17Percent_LawArt39()
    {
        Assert.Equal(17.00m, Tax("standard", 100.00m, Sale));
    }

    [Fact]
    public void IntermediateRate_14Percent_LawArt39()
    {
        Assert.Equal(14.00m, Tax("intermediate", 100.00m, Sale));
    }

    [Fact]
    public void ReducedRate_8Percent_LawArt39()
    {
        Assert.Equal(8.00m, Tax("reduced", 100.00m, Sale));
    }

    [Fact]
    public void SuperReducedRate_3Percent_LawArt39()
    {
        Assert.Equal(3.00m, Tax("super-reduced", 100.00m, Sale));
    }

    [Fact]
    public void SuperReduced_RoundsHalfUp_ByHand()
    {
        // 250.50 x 3% = 7.515 rounds away from zero to 7.52.
        Assert.Equal(7.52m, Tax("super-reduced", 250.50m, Sale));
    }

    [Fact]
    public void Intermediate_RoundsByHand()
    {
        // 19.99 x 14% = 2.7986 rounds to 2.80.
        Assert.Equal(2.80m, Tax("intermediate", 19.99m, Sale));
    }

    [Theory]
    [InlineData("standard", "2023-12-31", "16")]
    [InlineData("standard", "2024-01-01", "17")]
    [InlineData("intermediate", "2023-12-31", "13")]
    [InlineData("intermediate", "2024-01-01", "14")]
    [InlineData("reduced", "2023-12-31", "7")]
    [InlineData("reduced", "2024-01-01", "8")]
    [InlineData("super-reduced", "2023-12-31", "3")]
    [InlineData("super-reduced", "2024-01-01", "3")]
    public void RateChange_Circular812_1(string codeId, string date, string percent)
    {
        decimal tax = Tax(codeId, 100m, DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture), tax);
    }

    [Theory]
    [InlineData("groceries")]
    [InlineData("books")]
    [InlineData("newspapers")]
    [InlineData("childrensClothing")]
    [InlineData("medicine")]
    [InlineData("medicalDevices")]
    [InlineData("restaurantMeals")]
    [InlineData("accommodation")]
    [InlineData("passengerTransport")]
    public void AnnexB_ProductKinds_PaySuperReducedRate(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(3.00m, Tax(code.Id, 100m, Sale));
    }

    [Theory]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("education")]
    [InlineData("healthcare")]
    [InlineData("residentialRent")]
    [InlineData("land")]
    public void Art44_ProductKinds_AreExempt(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(0m, Tax(code.Id, 100m, Sale));
    }

    [Fact]
    public void Entertainment_NotClaimable_Art54()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "entertainment");

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(17.00m, Tax(code.Id, 100m, Sale));
    }

    [Fact]
    public void ImportedServices_ReverseCharge_Art61_5()
    {
        TaxCodeRule purchase = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;
        TaxCodeRule sale = Rules.Code(Rules.PlaceOfSupply.BusinessServicesAbroadCode!)!;

        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.Equal(17.00m, Tax(purchase.Id, 100m, Sale));
        Assert.Equal(TaxTreatment.ZeroRated, sale.Treatment);
        Assert.False(string.IsNullOrWhiteSpace(sale.InvoiceNote));
    }

    [Fact]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, place.Services);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.ExportCode)!.Treatment);
    }

    [Fact]
    public void ForeignSellers_DistanceSalesFromFirstEuro_NoGeneralReverseCharge()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    [Fact]
    public void CashBasis_AllowedOnRegularMethod_Art25()
    {
        FilingMethodRule regular = Rules.FilingMethods.Single(m => m.IsDefault);

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.CashBasisAllowed);
    }

    [Fact]
    public void FranchiseThreshold_50000_Guichet()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(50000m, threshold.Amount);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    [Fact]
    public void ConsumerPricesIncludeVat()
    {
        Assert.True(Rules.PricesIncludeTax);
    }

    [Fact]
    public void Frequencies_GuichetTurnoverBands()
    {
        Assert.Equal(
            new[] { SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly },
            Rules.Agency("lu-aed")!.Frequencies.OrderBy(f => f).ToArray());
    }

    [Fact]
    public void DueDates_2027()
    {
        Assert.Equal(new DateTime(2027, 2, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 12, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 11, 30)));
        Assert.Equal(new DateTime(2027, 1, 15), Due(SalesTaxFrequency.Quarterly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 4, 15), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 7, 15), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 3, 1), Due(SalesTaxFrequency.Yearly, new DateTime(2026, 12, 31)));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Fact(DisplayName = "Article 58(2): farmers on the flat rate charge 12% and keep it")]
    public void FarmFlatRate()
    {
        Assert.Equal(12.00m, Tax("farm", 100.00m, Sale));
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Id == "farm");
        SchemeRateRule rate = Assert.Single(method.Rates);
        Assert.Equal("lu-vat-farm", rate.PartId);
        Assert.Equal(12m, rate.Percent);
    }

    [Fact(DisplayName = "Small business franchise: turnover up to EUR 50,000 (article 57)")]
    public void Franchise()
    {
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Id == "small-business");
        Assert.Equal("franchise", method.DefaultSalesCode);
        Assert.Contains("50,000", Assert.Single(method.Rates).Name);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("franchise")!.Treatment);
    }
}
