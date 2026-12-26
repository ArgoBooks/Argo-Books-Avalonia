using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class ZaRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("ZA");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"ZA has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("za-sars")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        return rule.Rule switch
        {
            DueRule.EndOfMonth => monthEnd.AddDays(rule.Days ?? 0),
            DueRule.DayOfMonth => month.AddDays(Math.Min(rule.Day!.Value, monthEnd.Day) - 1),
            _ => periodEnd.AddDays(rule.Days ?? 0),
        };
    }

    private static decimal Share(TaxCodeRule code) =>
        code.Parts.Single().ClaimableShare ?? Rules.Part(code.Parts.Single().PartId)!.ClaimableShare;

    [Fact(DisplayName = "VAT 404 Example 37 p.115: R9 000 of imported service at 15% is R1 350")]
    public void StandardRate_OnNineThousand()
    {
        Assert.Equal(1350.00m, Tax("standard", 9000m, SaleDate));
    }

    [Fact(DisplayName = "SARS VAT page: standard rate is 15%, so R100 gives R15.00 and R12.34 gives R1.85")]
    public void StandardSale()
    {
        Assert.Equal(15.00m, Tax("standard", 100.00m, SaleDate));
        Assert.Equal(1.85m, Tax("standard", 12.34m, SaleDate));
    }

    [Fact]
    public void StandardCode_IsOwedToSars()
    {
        TaxCodeRule code = Rules.Code("standard")!;

        Assert.True(code.IsDefault);
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal("za-sars", Rules.Part(Assert.Single(code.Parts).PartId)!.AgencyId);
    }

    [Theory(DisplayName = "SARS VAT page and VAT 404 p.1: 15% since 1 April 2018, the 15.5% and 16% increases were reversed")]
    [InlineData("2018-04-01")]
    [InlineData("2026-12-21")]
    [InlineData("2027-05-01")]
    [InlineData("2027-12-31")]
    public void Rate_IsFifteenPercent(string date)
    {
        Assert.Equal(15m, Rules.Part("za-vat")!.PercentOn(DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact(DisplayName = "VAT 404 p.58: zero-rated supplies are taxable at 0%")]
    public void ZeroRated()
    {
        TaxCodeRule zero = Rules.Code("zero")!;

        Assert.Equal(TaxTreatment.ZeroRated, zero.Treatment);
        Assert.Equal(0m, Tax("zero", 100m, SaleDate));
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero-basic-foods")!.Treatment);
    }

    [Theory(DisplayName = "VAT 404 pp.52 to 54: letting of dwellings, road and rail passenger transport, education and financial services are exempt")]
    [InlineData("residentialRent")]
    [InlineData("passengerTransport")]
    [InlineData("education")]
    [InlineData("financialServices")]
    public void ExemptKinds(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact]
    public void ExemptAndNoTax()
    {
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(TaxTreatment.OutOfScope, Rules.Code("none")!.Treatment);
        Assert.Equal(0m, Tax("exempt", 100m, SaleDate));
    }

    [Fact(DisplayName = "VAT 404 p.72: entertainment, including staff and client meals, gives no input tax")]
    public void EntertainmentAndMeals_NotClaimable()
    {
        TaxCodeRule entertainment = Rules.Codes.Single(c => c.PurchaseKind == "entertainment");
        TaxCodeRule meals = Rules.Codes.Single(c => c.PurchaseKind == "meals");

        Assert.Equal(TaxTreatment.PartlyClaimable, entertainment.Treatment);
        Assert.Equal(0m, Share(entertainment));
        Assert.Equal(0m, Share(meals));
        Assert.Equal(15.00m, Tax(entertainment.Id, 100m, SaleDate));
    }

    [Fact(DisplayName = "VAT 404 p.73: input tax on a motor car is not deductible")]
    public void MotorCar_NotClaimable()
    {
        TaxCodeRule car = Rules.Codes.Single(c => c.PurchaseKind == "vehicles");

        Assert.Equal(0m, Share(car));
        Assert.False(car.ForSales);
    }

    [Fact(DisplayName = "VAT 404 p.114: imported services are taxed at 15% on the greater of price and market value")]
    public void ImportedServices_ReverseCharge()
    {
        string id = Rules.PlaceOfSupply.ImportedServicesCode!;
        TaxCodeRule code = Rules.Code(id)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(1350.00m, Tax(id, 9000m, SaleDate));
    }

    [Fact(DisplayName = "VAT 404 p.48 and SARS register page: services to a non-resident abroad are zero-rated, foreign sellers of electronic services register")]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.ExportCode)!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.BusinessServicesAbroadCode!)!.Treatment);
        Assert.Equal(ForeignSellerRule.DigitalOnly, Rules.ForeignSellers!.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers.ServicesToBusinesses);
        Assert.Equal(ForeignSellerRule.NotOwed, Rules.ForeignSellers.GoodsToConsumers);
    }

    [Fact(DisplayName = "VAT 404 p.2: prices charged to consumers include VAT")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
    }

    [Fact(DisplayName = "VAT 404 p.27: the payments basis is the cash basis, and no simplified VAT scheme is published; a return is filed on paper by the 25th or on eFiling")]
    public void FilingMethods_ManualAndEFilingWithCashBasis()
    {
        Assert.Equal(["regular", "efiling"], Rules.FilingMethods.Select(m => m.Id));
        Assert.Equal(["regular", "efiling"], Rules.Agency("za-sars")!.FilingMethods);
        Assert.All(Rules.FilingMethods, m =>
        {
            Assert.Equal(FilingMethodKind.Regular, m.Kind);
            Assert.True(m.CashBasisAllowed);
        });
        Assert.True(Rules.FilingMethods.Single(m => m.Id == "regular").IsDefault);
    }

    // 2027-02-28, 2027-07-31 and 2027-09-25 fall on a weekend; 2027-04-30 is a Friday.
    [Theory(DisplayName = "VAT 404 s.28 note: the 25th, or the last business day of the month on eFiling, moving back to the Friday when it falls on a weekend")]
    [InlineData("regular", SalesTaxFrequency.TwoMonthly, "2027-08-31", "2027-09-24")]
    [InlineData("regular", SalesTaxFrequency.Monthly, "2027-01-31", "2027-02-25")]
    [InlineData("efiling", SalesTaxFrequency.Monthly, "2027-01-31", "2027-02-26")]
    [InlineData("efiling", SalesTaxFrequency.TwoMonthly, "2027-03-31", "2027-04-30")]
    [InlineData("efiling", SalesTaxFrequency.HalfYearly, "2027-06-30", "2027-07-30")]
    [InlineData("efiling", SalesTaxFrequency.Yearly, "2027-02-28", "2027-03-31")]
    public void DueDates_ByFilingMethod(string method, SalesTaxFrequency frequency, string periodEnd, string expected)
    {
        DateTime? due = SalesTaxDueDates.For(Rules, "za-sars", DateTime.Parse(periodEnd, System.Globalization.CultureInfo.InvariantCulture), frequency, filingMethodId: method);

        Assert.Equal(DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), due);
    }

    [Fact(DisplayName = "SARS tax periods page: category D ends in February and August, category E at the end of February, so the year starts in March")]
    public void YearStartsInMarch()
    {
        Assert.Equal(3, Rules.Agency("za-sars")!.DefaultYearStartMonth);
        Assert.Equal(TaxAgencyRule.WeekendBefore, Rules.Agency("za-sars")!.Weekend);
    }

    [Fact(DisplayName = "SARS tax periods page: categories A to E file every 2 months, monthly, every 6 months or yearly")]
    public void Frequencies()
    {
        Assert.Equal(
            new[] { SalesTaxFrequency.Monthly, SalesTaxFrequency.TwoMonthly, SalesTaxFrequency.HalfYearly, SalesTaxFrequency.Yearly }.Order(),
            Rules.Agency("za-sars")!.Frequencies.Order());
    }

    [Fact(DisplayName = "SARS obligations page: the return and payment are due on the 25th of the month after the period")]
    public void DueDates()
    {
        Assert.Equal(new DateTime(2027, 2, 25), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 2, 25), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 3, 25), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2027, 3, 25), Due(SalesTaxFrequency.HalfYearly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2027, 9, 25), Due(SalesTaxFrequency.HalfYearly, new DateTime(2027, 8, 31)));
        Assert.Equal(new DateTime(2027, 3, 25), Due(SalesTaxFrequency.Yearly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2028, 1, 25), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "SARS register page and Budget 2026 FAQ: R2.3 million compulsory and R120 000 voluntary from 1 April 2026")]
    public void Thresholds()
    {
        Assert.Equal(2, Rules.Thresholds.Count(t => t.Amount == 2300000m && t.Currency == "ZAR"));
        Assert.Contains(Rules.Thresholds, t => t.Amount == 120000m && t.Currency == "ZAR");
        Assert.All(Rules.Thresholds, t => Assert.Equal("za-sars", t.AgencyId));
        Assert.Equal(3, Rules.Thresholds.Count);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
