using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class SgRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("SG");

    private static decimal GstOn(decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part("sg-gst")!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    // The due rule is one month after the period ends, so the day is the last day of the next month.
    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("sg-iras")!.Due.Single(d => d.Frequency == frequency);
        Assert.Equal(DueRule.EndOfMonth, rule.Rule);
        return new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months + 1).AddDays(-1);
    }

    [Fact(DisplayName = "IRAS current GST rates page: 9% standard sale")]
    public void StandardSale()
    {
        Assert.Equal(9.00m, GstOn(100.00m, SaleDate));
        Assert.Equal("sg-iras", Rules.Part("sg-gst")!.AgencyId);
        Assert.Equal("sg-iras", Rules.Agency("sg-iras")!.Id);
    }

    [Theory(DisplayName = "IRAS current GST rates page: historical rates")]
    [InlineData("2022-12-31", "7")]
    [InlineData("2023-01-01", "8")]
    [InlineData("2023-12-31", "8")]
    [InlineData("2024-01-01", "9")]
    public void RateChangeDates(string date, string percent)
    {
        Assert.Equal(decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture), Rules.Part("sg-gst")!.PercentOn(DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact(DisplayName = "IRAS displaying and quoting prices page: bargained price 90 incl GST is 7.43")]
    public void PricesIncludeTaxAndTaxFraction()
    {
        Assert.True(Rules.PricesIncludeTax);
        decimal rate = Rules.Part("sg-gst")!.PercentOn(SaleDate)!.Value;

        Assert.Equal(7.43m, Math.Round(90m * rate / (100m + rate), 2, MidpointRounding.AwayFromZero));
        Assert.Equal(109m, 100m + GstOn(100m, SaleDate));
    }

    [Fact(DisplayName = "IRAS GST filing due dates page: quarterly, 30 Apr 31 Jul 31 Oct 31 Jan")]
    public void QuarterlyDueDates()
    {
        Assert.Equal(new DateTime(2027, 4, 30), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 7, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 10, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 9, 30)));
        Assert.Equal(new DateTime(2028, 1, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "IRAS changing GST accounting periods page: monthly filers file one month after each month")]
    public void MonthlyDueDates()
    {
        Assert.Equal(new DateTime(2027, 2, 28), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 30), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 3, 31)));
    }

    [Fact(DisplayName = "IRAS changing GST accounting periods page: only monthly and quarterly periods")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("sg-iras")!;

        Assert.Equal(new[] { SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly }, agency.Frequencies.OrderBy(f => f));
        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);
        Assert.Equal("SGD", agency.Currency);
    }

    [Fact(DisplayName = "IRAS exempt supplies page: financial services and residential property are exempt")]
    public void ExemptCodes()
    {
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Codes.Single(c => c.ProductKind == "financialServices").Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Codes.Single(c => c.ProductKind == "residentialRent").Treatment);
        Assert.All(Rules.Codes.Where(c => c.Treatment == TaxTreatment.Exempt), c => Assert.Empty(c.Parts));
    }

    [Fact(DisplayName = "IRAS zero-rate pages: exports and international services are zero-rated")]
    public void ZeroRatedCodes()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("international-services")!.Treatment);
        Assert.False(Rules.Code("export")!.ForPurchases);
    }

    [Fact(DisplayName = "IRAS conditions for claiming input tax page: motor car costs and running expenses are not claimable")]
    public void MotorCarPurchasesNotClaimable()
    {
        foreach (string kind in new[] { "vehicles", "fuel" })
        {
            TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == kind);

            Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
            CodePartRule part = Assert.Single(code.Parts);
            Assert.Equal("sg-gst", part.PartId);
            Assert.Equal(0m, part.ClaimableShare);
            Assert.False(code.ForSales);
        }
    }

    [Fact(DisplayName = "IRAS conditions for claiming input tax page: entertainment and meals are claimable")]
    public void EntertainmentAndMealsClaimable()
    {
        TaxCodeRule standard = Rules.Code("gst")!;

        Assert.Equal(1m, Rules.Part("sg-gst")!.ClaimableShare);
        Assert.Null(standard.Parts.Single().ClaimableShare);
        Assert.DoesNotContain(Rules.Codes, c => c.PurchaseKind is "meals" or "entertainment");
    }

    [Fact(DisplayName = "IRAS reverse charge guide: imported services are charged at the standard rate")]
    public void ReverseChargePurchase()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.Equal("sg-gst", Assert.Single(code.Parts).PartId);
        Assert.False(code.ForSales);
        Assert.Equal(9.00m, GstOn(100.00m, SaleDate));
    }

    [Fact(DisplayName = "IRAS overseas businesses page: remote services to consumers owed, businesses reverse charge")]
    public void ForeignSellers()
    {
        ForeignSellerRule foreign = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, foreign.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.Owed, foreign.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, foreign.ServicesToBusinesses);
    }

    [Fact(DisplayName = "IRAS exporting of goods and international services pages: place of supply")]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, place.Services);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.ExportCode)!.Treatment);
        Assert.Equal("international-services", place.BusinessServicesAbroadCode);
        Assert.Equal(TaxTreatment.Standard, Rules.Code("gst")!.Treatment);
        Assert.True(Rules.Code("gst")!.IsDefault);
    }

    [Fact(DisplayName = "IRAS cash accounting scheme page: cash basis allowed, no flat rate scheme")]
    public void CashBasisOnly()
    {
        FilingMethodRule regular = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed);
    }

    [Fact(DisplayName = "IRAS do I need to register for GST page: threshold is 1,000,000 SGD")]
    public void RegistrationThreshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("sg-iras", threshold.AgencyId);
        Assert.Equal(1_000_000m, threshold.Amount);
        Assert.Equal("SGD", threshold.Currency);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
        Assert.Equal(new DateTime(2026, 12, 21), Rules.CheckedOn);
    }
}
