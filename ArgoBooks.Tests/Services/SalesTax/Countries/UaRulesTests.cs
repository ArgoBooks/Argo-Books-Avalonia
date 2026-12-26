using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class UaRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("UA");

    private static decimal Tax(string codeId, decimal amount)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"UA has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(SaleDate)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("ua-sts")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        return rule.Rule switch
        {
            DueRule.DayOfMonth => month.AddDays(rule.Day!.Value - 1),
            DueRule.DaysAfterEnd => periodEnd.AddDays(rule.Days!.Value),
            _ => month.AddMonths(1).AddDays(-1),
        };
    }

    [Fact(DisplayName = "Standard sale is 20% (Tax Code art. 193.1 a)")]
    public void StandardSale()
    {
        Assert.Equal(20.00m, Tax("standard", 100.00m));
        Assert.Equal(TaxTreatment.Standard, Rules.Code("standard")!.Treatment);
        Assert.True(Rules.Code("standard")!.IsDefault);
    }

    [Theory(DisplayName = "Reduced 7% operations (Tax Code art. 193.1 c)")]
    [InlineData("reduced-7-medicine", "medicine")]
    [InlineData("reduced-7-medical-devices", "medicalDevices")]
    [InlineData("reduced-7-accommodation", "accommodation")]
    public void SevenPercentKinds(string codeId, string kind)
    {
        Assert.Equal(7.00m, Tax(codeId, 100.00m));
        Assert.Equal(TaxTreatment.Reduced, Rules.Code(codeId)!.Treatment);
        Assert.Equal(kind, Rules.Code(codeId)!.ProductKind);
    }

    [Fact(DisplayName = "Reduced 7% on shows, museums and sports tickets (Tax Code art. 193.1 c)")]
    public void SevenPercentCulture()
    {
        Assert.Equal(7.00m, Tax("reduced-7-culture", 100.00m));
    }

    [Fact(DisplayName = "Reduced 14% on grain and oilseeds (Tax Code art. 193.1 d)")]
    public void FourteenPercentAgriculture()
    {
        Assert.Equal(14.00m, Tax("reduced-14-agriculture", 100.00m));
        Assert.Equal(TaxTreatment.Reduced, Rules.Code("reduced-14-agriculture")!.Treatment);
    }

    [Fact(DisplayName = "Export of goods is zero-rated (Tax Code art. 195.1.1)")]
    public void ExportIsZeroRated()
    {
        TaxCodeRule export = Rules.Code("export")!;

        Assert.Equal(TaxTreatment.ZeroRated, export.Treatment);
        Assert.False(export.ForPurchases);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
    }

    [Theory(DisplayName = "Exempt operations (Tax Code art. 197.1.2, 197.1.5, 197.1.25)")]
    [InlineData("exempt-education", "education")]
    [InlineData("exempt-healthcare", "healthcare")]
    [InlineData("exempt-newspapers", "newspapers")]
    public void ExemptKinds(string codeId, string kind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(kind, code.ProductKind);
        Assert.Empty(code.Parts);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
    }

    [Fact(DisplayName = "Services from a non-resident: recipient accrues 20% (Tax Code art. 208.2)")]
    public void ReverseChargeOnImportedServices()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(200.00m, Tax(code.Id, 1000.00m));
    }

    [Fact(DisplayName = "Services to a business abroad: place of supply is the customer's, no Ukrainian VAT (Tax Code art. 186.3)")]
    public void ServicesToBusinessAbroad()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.BusinessServicesAbroadCode!)!;

        Assert.Equal(TaxTreatment.OutOfScope, code.Treatment);
        Assert.False(code.ForPurchases);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Services);
    }

    [Fact(DisplayName = "Foreign sellers: e-services to individuals owed, services to businesses reverse-charged (Tax Code art. 208, 208-1)")]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "Goods are taxed where they start their journey, so goods sent abroad are exported (Tax Code art. 186.1 b)")]
    public void PlaceOfSupplyForGoods()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
    }

    [Fact(DisplayName = "No purchase kind is partly claimable: credit follows business use (Tax Code art. 198.1, 198.5)")]
    public void NoPartlyClaimablePurchases()
    {
        Assert.DoesNotContain(Rules.Codes, c => c.Treatment == TaxTreatment.PartlyClaimable);
        Assert.DoesNotContain(Rules.Parts, p => p.ClaimableShare != 1m);
    }

    [Fact(DisplayName = "No cash basis: tax arises on the earlier of payment or shipment (Tax Code art. 187.1)")]
    public void NoCashBasis()
    {
        Assert.All(Rules.FilingMethods, m => Assert.False(m.CashBasisAllowed));
    }

    [Fact(DisplayName = "Consumer prices include tax (Law 1023-XII art. 15)")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
    }

    private static decimal SingleTaxPercentOn(DateTime date) =>
        Rules.FilingMethods.Single(m => m.Id == "single-tax").Rates.Where(r => r.From <= date).MaxBy(r => r.From)!.Percent;

    [Fact(DisplayName = "Single tax group 3 without VAT is 5% of income (Tax Code art. 293.3 2), plus the 1% military levy from 2025 (section XX, 10, 16-1, 1.3 3)")]
    public void SingleTaxRate()
    {
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Id == "single-tax");

        Assert.Equal(FilingMethodKind.PercentOfSales, method.Kind);
        Assert.Equal(FilingMethodRule.TaxIncluded, method.Base);
        Assert.Single(method.Rates.Select(r => r.Option).Distinct());
        Assert.Equal(5m, SingleTaxPercentOn(new DateTime(2024, 12, 31)));
        Assert.Equal(6m, SingleTaxPercentOn(new DateTime(2025, 1, 1)));
    }

    [Theory(DisplayName = "Single tax group 3 worked by hand: 5% of income including VAT, and 1% military levy on top from 2025")]
    [InlineData("2024-06-30", "100000", "5000.00")]
    [InlineData("2024-12-31", "250000", "12500.00")]
    [InlineData("2025-01-01", "100000", "6000.00")]
    [InlineData("2027-03-31", "250000", "15000.00")]
    public void SingleTaxByHand(string date, string income, string owed)
    {
        decimal rate = SingleTaxPercentOn(DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(decimal.Parse(owed, System.Globalization.CultureInfo.InvariantCulture),
            Math.Round(decimal.Parse(income, System.Globalization.CultureInfo.InvariantCulture) * rate / 100m, 2));
    }

    [Fact(DisplayName = "Regular method is the default (Tax Code art. 200)")]
    public void RegularIsDefault()
    {
        Assert.Equal("regular", Rules.FilingMethods.Single(m => m.IsDefault).Id);
    }

    [Theory(DisplayName = "VAT return due the 20th of the next month (Tax Code art. 203.1)")]
    [InlineData("2027-01-31", "2027-02-20")]
    [InlineData("2027-02-28", "2027-03-20")]
    [InlineData("2026-12-31", "2027-01-20")]
    public void MonthlyDue(string periodEnd, string due)
    {
        Assert.Equal(DateTime.Parse(due), Due(SalesTaxFrequency.Monthly, DateTime.Parse(periodEnd)));
    }

    [Theory(DisplayName = "Single tax return due 40 days after the quarter (Tax Code art. 49.18.2, 296.3)")]
    [InlineData("2026-12-31", "2027-02-09")]
    [InlineData("2027-03-31", "2027-05-10")]
    [InlineData("2027-06-30", "2027-08-09")]
    public void QuarterlyDue(string periodEnd, string due)
    {
        Assert.Equal(DateTime.Parse(due), Due(SalesTaxFrequency.Quarterly, DateTime.Parse(periodEnd)));
    }

    [Fact(DisplayName = "Rates have no dated change in the last two years or announced (Tax Code art. 193.1)")]
    public void RatesHaveNoChange()
    {
        Assert.All(Rules.Parts, p => Assert.Single(p.Rates));
        Assert.Equal(20m, Rules.Part("ua-vat")!.PercentOn(new DateTime(2026, 12, 31)));
        Assert.Equal(20m, Rules.Part("ua-vat")!.PercentOn(new DateTime(2027, 1, 1)));
    }

    [Fact(DisplayName = "Registration thresholds are UAH 1,000,000 (Tax Code art. 181.1, 208-1.2)")]
    public void Thresholds()
    {
        Assert.Equal(2, Rules.Thresholds.Count);
        ThresholdRule resident = Rules.Thresholds.Single(t => t.Basis == ThresholdRule.Previous12Months);
        ThresholdRule foreign = Rules.Thresholds.Single(t => t.Basis == ThresholdRule.CalendarYear);
        Assert.Equal(1000000m, resident.Amount);
        Assert.Equal(1000000m, foreign.Amount);
        Assert.All(Rules.Thresholds, t => Assert.Equal("UAH", t.Currency));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
        Assert.Equal("UAH", Rules.Currency);
    }
}
