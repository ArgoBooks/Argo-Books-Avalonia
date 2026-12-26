using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class TrRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("TR");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"TR has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static string CodeForProduct(string kind) => Rules.Codes.Single(c => c.ProductKind == kind).Id;

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("tr-gib")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        return month.AddDays(rule.Day!.Value - 1);
    }

    [Fact(DisplayName = "Standard sale: 20% (Decision 7346, GIB KDV rates file art. 1/1-a)")]
    public void StandardSale()
    {
        Assert.Equal(20.00m, Tax("standard", 100.00m, SaleDate));
        TaxPartRule part = Rules.Part(Rules.Code("standard")!.Parts.Single().PartId)!;
        Assert.Equal("tr-gib", part.AgencyId);
    }

    [Theory(DisplayName = "Reduced rates by product kind (GIB KDV rates file, lists I and II)")]
    [InlineData("groceries", "1.00")]
    [InlineData("newspapers", "1.00")]
    [InlineData("books", "10.00")]
    [InlineData("restaurantMeals", "10.00")]
    [InlineData("accommodation", "10.00")]
    [InlineData("medicine", "10.00")]
    [InlineData("medicalDevices", "10.00")]
    [InlineData("education", "10.00")]
    [InlineData("healthcare", "10.00")]
    [InlineData("childrensClothing", "10.00")]
    public void ReducedRatesByKind(string kind, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Tax(CodeForProduct(kind), 100.00m, SaleDate));
        Assert.Equal(TaxTreatment.Reduced, Rules.Code(CodeForProduct(kind))!.Treatment);
    }

    [Theory(DisplayName = "Banking and insurance are exempt (VAT Law 3065 art. 17/4-e)")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    public void BankingAndInsuranceExempt(string kind)
    {
        TaxCodeRule code = Rules.Code(CodeForProduct(kind))!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "Zero, exempt and out of scope codes carry no parts")]
    public void UntaxedCodes()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(TaxTreatment.OutOfScope, Rules.Code("none")!.Treatment);
        Assert.Empty(Rules.Code("zero")!.Parts);
    }

    [Fact(DisplayName = "Passenger cars: input VAT not deductible (VAT Law 3065 art. 30/b)")]
    public void PassengerCarPurchase_NotClaimable()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "vehicles");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(20.00m, Tax(code.Id, 100.00m, SaleDate));
    }

    [Fact(DisplayName = "Ordinary purchases are fully claimable (VAT Law art. 29/1)")]
    public void OrdinaryPurchase_FullyClaimable()
    {
        TaxCodeRule code = Rules.Code("standard")!;
        TaxPartRule part = Rules.Part(code.Parts.Single().PartId)!;

        Assert.Equal(1m, code.Parts.Single().ClaimableShare ?? part.ClaimableShare);
    }

    [Fact(DisplayName = "GUT input VAT section: 13,000 sale at the old 18% is 2,340, less 1,800 input, owes 540")]
    public void OldRateDayBeforeChange()
    {
        var dayBefore = new DateTime(2023, 7, 9);

        decimal output = Tax("standard", 13000m, dayBefore);

        Assert.Equal(2340.00m, output);
        Assert.Equal(540.00m, output - 1800.00m);
    }

    [Fact(DisplayName = "Decision 7346: 20% from 10 July 2023, so 13,000 gives 2,600 that day")]
    public void NewRateOnTheDay()
    {
        Assert.Equal(2600.00m, Tax("standard", 13000m, new DateTime(2023, 7, 10)));
    }

    [Theory(DisplayName = "Decision 7346: reduced 8% becomes 10% on 10 July 2023")]
    [InlineData("2023-07-09", "8.00")]
    [InlineData("2023-07-10", "10.00")]
    public void ReducedRateChange(string date, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Tax(CodeForProduct("books"), 100.00m, DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact(DisplayName = "The 1% rate is unchanged by Decision 7346")]
    public void LowRateUnchanged()
    {
        Assert.Equal(1.00m, Tax(CodeForProduct("groceries"), 100.00m, new DateTime(2023, 7, 9)));
        Assert.Equal(1.00m, Tax(CodeForProduct("groceries"), 100.00m, new DateTime(2023, 7, 10)));
    }

    [Fact(DisplayName = "Services bought from abroad: whole KDV declared by the buyer (GUT full withholding I/C-2.1.2.1.1)")]
    public void ImportedServices_ReverseCharge()
    {
        string id = Rules.PlaceOfSupply.ImportedServicesCode!;
        TaxCodeRule code = Rules.Code(id)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(20.00m, Tax(id, 100.00m, SaleDate));
        Assert.Equal(1m, code.Parts.Single().ClaimableShare ?? Rules.Part(code.Parts.Single().PartId)!.ClaimableShare);
    }

    [Fact(DisplayName = "Services to customers abroad are exempt with right to deduct (VAT Law art. 11/1-a)")]
    public void ServicesAbroad_SaleSide()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.BusinessServicesAbroadCode!)!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.False(code.ForPurchases);
    }

    [Fact(DisplayName = "Place of supply: where goods are delivered and services performed or used (VAT Law art. 6)")]
    public void PlaceOfSupply()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Services);
        TaxCodeRule export = Rules.Code(Rules.PlaceOfSupply.ExportCode)!;
        Assert.Equal(TaxTreatment.ZeroRated, export.Treatment);
        Assert.False(export.ForPurchases);
    }

    [Fact(DisplayName = "Foreign sellers (GUT I/C-2.1.2.1.1 and 2.1.2.1.2)")]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.NotOwed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "No simplified scheme and no cash basis (GUT input VAT section: tax is declared whether or not paid)")]
    public void OnlyTheRegularMethod()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
        Assert.Equal(["regular"], Rules.Agency("tr-gib")!.FilingMethods);
    }

    [Fact(DisplayName = "Periods: monthly or quarterly, monthly by default (VAT Law art. 39, GUT VIII-B-1)")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("tr-gib")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
    }

    [Theory(DisplayName = "Returns due the 28th of the month after the period (VUK Sirküleri 149; EY 2026 calendar: March 2026 due 28 April)")]
    [InlineData(SalesTaxFrequency.Monthly, "2026-03-31", "2026-04-28")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-01-31", "2027-02-28")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-03-31", "2027-04-28")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-12-31", "2028-01-28")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-03-31", "2027-04-28")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-06-30", "2027-07-28")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-12-31", "2028-01-28")]
    public void DueDates(SalesTaxFrequency frequency, string periodEnd, string expected)
    {
        var end = DateTime.Parse(periodEnd, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Due(frequency, end));
    }

    [Fact(DisplayName = "No registration threshold: every taxable business supply is taxed (VAT Law art. 1)")]
    public void NoThreshold()
    {
        Assert.Empty(Rules.Thresholds);
    }

    [Fact(DisplayName = "Consumer prices include all taxes (Fiyat Etiketi Yonetmeligi art. 3/h and 5)")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("TRY", Rules.Currency);
    }

    [Fact]
    public void FileIsValid()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 12, 21), Rules.ReviewBy);
        Assert.Null(Rules.MemberOf);
    }
}
