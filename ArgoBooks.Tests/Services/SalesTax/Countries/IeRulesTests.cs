using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class IeRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("IE");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"IE has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("ie-revenue")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        return rule.Rule switch
        {
            DueRule.EndOfMonth => monthEnd.AddDays(rule.Days ?? 0),
            DueRule.DayOfMonth => month.AddDays(Math.Min(rule.Day!.Value, monthEnd.Day) - 1),
            _ => periodEnd.AddDays(rule.Days ?? 0),
        };
    }

    private static readonly DateTime SaleDate = new(2027, 2, 15);

    // Revenue "Historical VAT rates": 23% standard from 1 March 2021, applied by hand to 100.00.
    [Fact(DisplayName = "Standard rate sale: 100.00 at 23% is 23.00 (Revenue historical VAT rates)")]
    public void StandardSale() => Assert.Equal(23.00m, Tax("standard", 100.00m, SaleDate));

    // Revenue "Historical VAT rates" and "What are VAT rates?": reduced 13.5, second reduced 9, livestock 4.8.
    [Theory(DisplayName = "Reduced rates on 100.00 (Revenue what-are-vat-rates pages)")]
    [InlineData("reduced", 13.50)]
    [InlineData("second-reduced", 9.00)]
    [InlineData("livestock", 4.80)]
    public void ReducedRates(string codeId, double expected) => Assert.Equal(decimal.Parse(expected.ToString(System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture), Tax(codeId, 100.00m, SaleDate));

    [Fact]
    public void DefaultSalesCodeIsStandard()
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.IsDefault);
        Assert.Equal("standard", code.Id);
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
    }

    [Theory(DisplayName = "Zero-rated and exempt codes (Revenue zero rate of VAT page)")]
    [InlineData("zero", TaxTreatment.ZeroRated)]
    [InlineData("export", TaxTreatment.ZeroRated)]
    [InlineData("intra-eu-supply", TaxTreatment.ZeroRated)]
    [InlineData("groceries", TaxTreatment.ZeroRated)]
    [InlineData("books", TaxTreatment.ZeroRated)]
    [InlineData("newspapers", TaxTreatment.ZeroRated)]
    [InlineData("childrens-clothing", TaxTreatment.ZeroRated)]
    [InlineData("medicine", TaxTreatment.ZeroRated)]
    [InlineData("exempt", TaxTreatment.Exempt)]
    public void ZeroAndExemptCodes(string codeId, TaxTreatment treatment)
    {
        TaxCodeRule code = Rules.Code(codeId)!;
        Assert.Equal(treatment, code.Treatment);
        Assert.Equal(0m, Tax(codeId, 100.00m, SaleDate));
    }

    [Theory]
    [InlineData("groceries", "groceries")]
    [InlineData("books", "books")]
    [InlineData("newspapers", "newspapers")]
    [InlineData("childrens-clothing", "childrensClothing")]
    [InlineData("medicine", "medicine")]
    [InlineData("restaurant-meals", "restaurantMeals")]
    public void ProductKinds(string codeId, string kind) => Assert.Equal(kind, Rules.Code(codeId)!.ProductKind);

    // Revenue "Reduced rate" and "Second reduced rate" pages: restaurant, takeaway and hairdressing 9% to 31 Aug 2023,
    // 13.5% from 1 Sept 2023 to 30 June 2026, 9% from 1 July 2026.
    [Theory(DisplayName = "Restaurant meals rate changes (Revenue second reduced rate page)")]
    [InlineData("2023-08-31", 9.00)]
    [InlineData("2023-09-01", 13.50)]
    [InlineData("2026-06-30", 13.50)]
    [InlineData("2026-07-01", 9.00)]
    [InlineData("2027-02-15", 9.00)]
    public void RestaurantRateChange(string date, double expected) =>
        Assert.Equal(decimal.Parse(expected.ToString(System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture), Tax("restaurant-meals", 100.00m, DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));

    // Revenue "Who can reclaim VAT?": no deduction for food, drink and entertainment.
    [Theory]
    [InlineData("meals", "meals")]
    [InlineData("entertainment", "entertainment")]
    public void UnclaimablePurchases(string codeId, string kind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;
        Assert.Equal(kind, code.PurchaseKind);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        Assert.All(code.Parts, p => Assert.Equal(0m, p.ClaimableShare));
    }

    // Revenue "Self-accounting for VAT on received services", example 1: 100,000 at 23% is 23,000.
    [Fact(DisplayName = "Reverse charge on services from abroad: 100,000 at 23% is 23,000 (Revenue received services page)")]
    public void ReverseChargePurchase()
    {
        string id = Rules.PlaceOfSupply.ImportedServicesCode!;
        TaxCodeRule code = Rules.Code(id)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.Equal(23000.00m, Tax(id, 100000m, SaleDate));
    }

    // Revenue "VAT obligations of Irish traders supplying services abroad": the invoice indicates reverse charge applies.
    [Fact]
    public void ReverseChargeSaleNote()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.BusinessServicesAbroadCode!)!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Contains("reverse charge", code.InvoiceNote, StringComparison.OrdinalIgnoreCase);
    }

    // Revenue Tax and Duty Manual "VAT treatment of construction services", Appendix 1 example 1: 600,000 at 13.5% is 81,000.
    [Fact(DisplayName = "Construction reverse charge: 600,000 at 13.5% is 81,000 (Revenue TDM construction services, Appendix 1)")]
    public void ConstructionReverseCharge()
    {
        Assert.Equal(TaxTreatment.ReverseCharge, Rules.Code("construction-reverse-charge-purchase")!.Treatment);
        Assert.Equal(81000.00m, Tax("construction-reverse-charge-purchase", 600000m, new DateTime(2027, 1, 20)));
        TaxCodeRule sale = Rules.Code("construction-reverse-charge-sale")!;
        Assert.Equal("VAT on this supply to be accounted for by the principal contractor", sale.InvoiceNote);
    }

    [Fact]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, place.Services);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.ExportCode)!.Treatment);
        Assert.Equal("export", place.ExportCode);
    }

    // Revenue "Non-established traders doing business in Ireland": register regardless of turnover for distance sales; B2B services are reverse charged.
    [Fact]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    // Revenue "VAT thresholds" (IE/vat-thresholds-principal.txt: 42,500 and 85,000 in a calendar year) and "Registering when acquiring goods or services from abroad".
    [Theory]
    [InlineData(42500, "services", "calendarYear")]
    [InlineData(85000, "goods", "calendarYear")]
    [InlineData(41000, "acquisitions", "previous12Months")]
    public void Thresholds(int amount, string word, string basis)
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds, t => t.Amount == amount);

        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal("ie-revenue", threshold.AgencyId);
        Assert.Equal(basis, threshold.Basis);
        Assert.Contains(word, threshold.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FilingFrequencies()
    {
        TaxAgencyRule agency = Rules.Agency("ie-revenue")!;

        Assert.Equal(SalesTaxFrequency.TwoMonthly, agency.DefaultFrequency);
        Assert.Equal(
            new[] { SalesTaxFrequency.Monthly, SalesTaxFrequency.TwoMonthly, SalesTaxFrequency.FourMonthly, SalesTaxFrequency.HalfYearly }.OrderBy(f => f),
            agency.Frequencies.OrderBy(f => f));
    }

    // Revenue "When VAT becomes payable": file and pay by the 23rd of the month after the period for ROS filers.
    [Fact(DisplayName = "Due dates on real 2027 dates (Revenue when VAT becomes payable)")]
    public void DueDates()
    {
        Assert.Equal(new DateTime(2027, 1, 23), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 3, 23), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2027, 2, 23), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 1, 23), Due(SalesTaxFrequency.FourMonthly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 5, 23), Due(SalesTaxFrequency.FourMonthly, new DateTime(2027, 4, 30)));
        Assert.Equal(new DateTime(2027, 7, 23), Due(SalesTaxFrequency.HalfYearly, new DateTime(2027, 6, 30)));
    }

    // Revenue "Who may opt for the moneys received basis?": allowed for a registered person; no other scheme has a published rate.
    [Fact]
    public void CashBasisAndNoSimplifiedRateScheme()
    {
        FilingMethodRule regular = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed);
        Assert.Equal(["regular"], Rules.Agency("ie-revenue")!.FilingMethods);
    }

    // CCPC "Pricing and price reductions": prices shown to consumers include VAT.
    [Fact]
    public void PricesIncludeTax() => Assert.True(Rules.PricesIncludeTax);

    [Fact]
    public void ValidatorPasses() => Assert.Empty(SalesTaxRulesValidator.Validate(Rules));

    [Theory(DisplayName = "VAT Directive art. 132(1)(b), (c), (i), (j) and 135(1)(a) to (g) and (l): health care, education, financial services, insurance and residential letting are exempt")]
    [InlineData("healthcare")]
    [InlineData("education")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("residentialRent")]
    public void ExemptKinds_HaveAnExemptCode(string kind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind && c.ForSales);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Theory(DisplayName = "Revenue second reduced rate: hotel lettings were 9% from 1 November 2020 and 13.5% from 1 September 2023")]
    [InlineData(2023, 8, 31, "9")]
    [InlineData(2023, 9, 1, "13.5")]
    [InlineData(2026, 7, 1, "13.5")]
    public void Accommodation_TakesTheHotelLettingsRate(int year, int month, int day, string percent)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == "accommodation");

        Assert.Equal(decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture), SalesTaxTestRules.PercentOf(Rules, code.Id, new DateTime(year, month, day)));
    }
}
