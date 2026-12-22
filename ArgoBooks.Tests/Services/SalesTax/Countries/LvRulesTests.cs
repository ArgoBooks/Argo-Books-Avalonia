using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class LvRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("LV");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"LV has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        // Law 118(1): the return is due 20 days after the period ends.
        DueRule rule = Rules.Agency("lv-vid")!.Due.Single(d => d.Frequency == frequency);
        Assert.Equal(DueRule.DaysAfterEnd, rule.Rule);
        return periodEnd.AddDays(rule.Days!.Value);
    }

    [Fact]
    public void CountryIsAnEuMemberUsingEuro()
    {
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("EUR", Rules.Currency);
        Assert.True(Rules.PricesIncludeTax); // MK Regulation 178 points 4 and 19: consumer prices include VAT.
    }

    [Fact]
    public void StandardSale_21Percent_PVN_Law_Art41()
    {
        Assert.Equal(21.00m, Tax("standard", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(TaxTreatment.Standard, Rules.Code("standard")!.Treatment);
        Assert.True(Rules.Code("standard")!.IsDefault);
        Assert.Equal("lv-vid", Rules.Part("lv-pvn")!.AgencyId);
    }

    [Fact]
    public void StandardSale_RoundsHalfUp_19_99_gives_4_20()
    {
        // 19.99 x 21% = 4.1979 by hand.
        Assert.Equal(4.20m, Tax("standard", 19.99m, new DateTime(2027, 2, 15)));
    }

    [Fact]
    public void Reduced12_Art42_Medicines_Transport_Accommodation_Heating_FruitVeg()
    {
        Assert.Equal(12.00m, Tax("reduced-12", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(TaxTreatment.Reduced, Rules.Code("reduced-12")!.Treatment);
        Assert.Equal(0.12m * 250m, Tax("reduced-12", 250.00m, new DateTime(2027, 2, 15)));
    }

    [Fact]
    public void ReducedRates_Apply_In2025_And_FromTheirStartDate()
    {
        Assert.Equal(12.00m, Tax("reduced-12", 100.00m, new DateTime(2025, 3, 10)));
        Assert.Equal(5.00m, Tax("reduced-5-books", 100.00m, new DateTime(2025, 3, 10)));
        Assert.Equal(12.00m, Tax("reduced-12", 100.00m, new DateTime(2023, 1, 1)));
        Assert.Equal(5.00m, Tax("reduced-5-press", 100.00m, new DateTime(2023, 1, 1)));
    }

    [Fact]
    public void Reduced5_Art42_5_and_7_BooksAndPress()
    {
        Assert.Equal(5.00m, Tax("reduced-5-books", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(2.50m, Tax("reduced-5-press", 50.00m, new DateTime(2027, 2, 15)));
    }

    [Theory]
    [InlineData("books", "reduced-5-books")]
    [InlineData("newspapers", "reduced-5-press")]
    [InlineData("medicine", "reduced-12-medicine")]
    [InlineData("medicalDevices", "reduced-12-medical-devices")]
    [InlineData("passengerTransport", "reduced-12-transport")]
    [InlineData("accommodation", "reduced-12-accommodation")]
    [InlineData("financialServices", "exempt-financial")]
    [InlineData("insurance", "exempt-insurance")]
    [InlineData("education", "exempt-education")]
    [InlineData("healthcare", "exempt-healthcare")]
    [InlineData("residentialRent", "exempt-residential-rent")]
    public void ProductKindMapsToCode(string kind, string codeId)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind);
        Assert.Equal(codeId, code.Id);
    }

    [Fact]
    public void ExemptKinds_AreExemptWithNoParts_Art52()
    {
        foreach (string id in new[] { "exempt", "exempt-financial", "exempt-insurance", "exempt-education", "exempt-healthcare", "exempt-residential-rent" })
        {
            TaxCodeRule code = Rules.Code(id)!;
            Assert.Equal(TaxTreatment.Exempt, code.Treatment);
            Assert.Empty(code.Parts);
        }
    }

    [Fact]
    public void ZeroRatedExport_Art43()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("eu-supply")!.Treatment);
        Assert.False(Rules.Code("export")!.ForPurchases);
    }

    [Fact]
    public void BreadMilkPoultryEggs_12PercentOnlyFrom2026_07_01_To2027_06_30_Art42_16_and_Transitional48()
    {
        Assert.Equal(21.00m, Tax("food-12", 100.00m, new DateTime(2026, 6, 30)));
        Assert.Equal(12.00m, Tax("food-12", 100.00m, new DateTime(2026, 7, 1)));
        Assert.Equal(12.00m, Tax("food-12", 100.00m, new DateTime(2027, 6, 30)));
        Assert.Equal(21.00m, Tax("food-12", 100.00m, new DateTime(2027, 7, 1)));
    }

    [Fact]
    public void Meals_And_Entertainment_Only40PercentClaimable_Art100_1()
    {
        foreach (string kind in new[] { "meals", "entertainment" })
        {
            TaxCodeRule code = Assert.Single(Rules.Codes, c => c.PurchaseKind == kind);
            Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
            CodePartRule part = Assert.Single(code.Parts);
            Assert.Equal("lv-pvn", part.PartId);
            Assert.Equal(0.4m, part.ClaimableShare);
        }

        // 60 percent of the VAT is not deductible: 21.00 paid leaves 8.40 claimable.
        Assert.Equal(8.40m, Math.Round(Tax("meals", 100.00m, new DateTime(2027, 2, 15)) * 0.4m, 2, MidpointRounding.AwayFromZero));
    }

    [Fact]
    public void PassengerCarAndFuel_Half_Claimable_Art100_2()
    {
        foreach (string kind in new[] { "vehicles", "fuel" })
        {
            TaxCodeRule code = Assert.Single(Rules.Codes, c => c.PurchaseKind == kind);
            Assert.Equal(0.5m, Assert.Single(code.Parts).ClaimableShare);
            Assert.False(code.ForSales);
        }
    }

    [Fact]
    public void ReverseCharge_ServicesFromAbroad_ChargesOwnVat_Art19_1()
    {
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
        TaxCodeRule purchase = Rules.Code("reverse-charge-purchase")!;
        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.False(purchase.ForSales);
        Assert.Equal(210.00m, Tax("reverse-charge-purchase", 1000.00m, new DateTime(2027, 2, 15)));
    }

    [Fact]
    public void ReverseCharge_SaleNote_Art125_16()
    {
        Assert.Equal("reverse-charge-sale", Rules.PlaceOfSupply.BusinessServicesAbroadCode);
        TaxCodeRule sale = Rules.Code("reverse-charge-sale")!;
        Assert.Equal(TaxTreatment.ZeroRated, sale.Treatment);
        Assert.False(sale.ForPurchases);
        Assert.Equal("nodokļa apgrieztā maksāšana", sale.InvoiceNote);
    }

    [Fact]
    public void PlaceOfSupply_Art19()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers!.ServicesToBusinesses);
    }

    [Fact]
    public void Agency_MonthlyAndQuarterly_QuarterlyDefault_Art115()
    {
        TaxAgencyRule vid = Rules.Agency("lv-vid")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], vid.Frequencies);
        Assert.Equal(SalesTaxFrequency.Quarterly, vid.DefaultFrequency);
        Assert.Single(Rules.Agencies);
    }

    [Fact]
    public void DueDates_2027_TwentyDaysAfterPeriodEnd_Art118_1()
    {
        Assert.Equal(new DateTime(2027, 2, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 3, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2027, 5, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 4, 30)));
        Assert.Equal(new DateTime(2027, 1, 20), Due(SalesTaxFrequency.Quarterly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 4, 20), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 7, 20), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 10, 20), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 9, 30)));
    }

    [Fact]
    public void CashAccounting_Allowed_Art137()
    {
        FilingMethodRule regular = Assert.Single(Rules.FilingMethods);
        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed);
    }

    [Fact]
    public void RegistrationThreshold_50000_Art59_1()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);
        Assert.Equal(50000m, threshold.Amount);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Equal("lv-vid", threshold.AgencyId);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
