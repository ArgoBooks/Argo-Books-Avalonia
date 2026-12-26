using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class KeRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("KE");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"KE has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static decimal Claimable(string codeId, string partId)
    {
        CodePartRule part = Rules.Code(codeId)!.Parts.Single(p => p.PartId == partId);
        return part.ClaimableShare ?? Rules.Part(partId)!.ClaimableShare;
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("ke-kra")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        return rule.Rule switch
        {
            DueRule.EndOfMonth => monthEnd.AddDays(rule.Days ?? 0),
            DueRule.DayOfMonth => month.AddDays(Math.Min(rule.Day!.Value, monthEnd.Day) - 1),
            _ => periodEnd.AddDays(rule.Days ?? 0),
        };
    }

    [Fact(DisplayName = "Standard sale: 16% of 100.00 is 16.00 (VAT Act s.5(2)(b))")]
    public void StandardSale()
    {
        Assert.Equal(16.00m, Tax("standard", 100.00m, SaleDate));
        Assert.Equal(TaxTreatment.Standard, Rules.Code("standard")!.Treatment);
        Assert.Equal("ke-kra", Rules.Part("ke-vat")!.AgencyId);
    }

    [Fact(DisplayName = "KRA VAT brochure p.2 example: sale 12,000 gives 1,920 output tax")]
    public void BrochureSaleExample()
    {
        Assert.Equal(1920.00m, Tax("standard", 12000.00m, SaleDate));
    }

    [Fact(DisplayName = "KRA VAT brochure p.2 example: purchase 10,000 gives 1,600 input tax, 320 payable")]
    public void BrochurePurchaseExample()
    {
        Assert.Equal(1600.00m, Tax("standard", 10000.00m, SaleDate));
        Assert.Equal(1.0m, Claimable("standard", "ke-vat"));
        Assert.Equal(320.00m, Tax("standard", 12000.00m, SaleDate) - Tax("standard", 10000.00m, SaleDate));
    }

    [Fact(DisplayName = "Hand arithmetic at 16%: 19.99 gives 3.20 (3.1984 rounded)")]
    public void RoundsToTheCent()
    {
        Assert.Equal(3.20m, Tax("standard", 19.99m, SaleDate));
    }

    [Fact(DisplayName = "The 16% rate is dated from 2013-09-02, the day the VAT Act commenced: day before has none, the day has 16")]
    public void RateStartDate()
    {
        TaxPartRule part = Rules.Part("ke-vat")!;

        Assert.Null(part.PercentOn(new DateTime(2013, 9, 1)));
        Assert.Equal(16m, part.PercentOn(new DateTime(2013, 9, 2)));
        Assert.Equal(16m, part.PercentOn(new DateTime(2027, 12, 31)));
    }

    [Theory(DisplayName = "Zero-rated and exempt codes carry no parts (VAT Act First and Second Schedules)")]
    [InlineData("zero", TaxTreatment.ZeroRated)]
    [InlineData("export", TaxTreatment.ZeroRated)]
    [InlineData("exempt", TaxTreatment.Exempt)]
    [InlineData("none", TaxTreatment.OutOfScope)]
    public void UntaxedCodes(string id, TaxTreatment treatment)
    {
        TaxCodeRule code = Rules.Code(id)!;

        Assert.Equal(treatment, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Equal(0m, Tax(id, 100.00m, SaleDate));
    }

    [Theory(DisplayName = "Exempt kinds from the First Schedule Part II (financial, insurance, education, medical, rent, land, passenger transport)")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("education")]
    [InlineData("healthcare")]
    [InlineData("residentialRent")]
    [InlineData("land")]
    [InlineData("passengerTransport")]
    public void ExemptKinds(string kind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Theory(DisplayName = "VAT Act s.17(4): input tax on passenger cars, entertainment and restaurant services is not deductible")]
    [InlineData("vehicles")]
    [InlineData("entertainment")]
    [InlineData("meals")]
    public void RestrictedPurchases_NothingClaimable(string kind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.PurchaseKind == kind);

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(16.00m, Tax(code.Id, 100.00m, SaleDate));
        Assert.Equal(0m, Claimable(code.Id, "ke-vat"));
    }

    [Fact(DisplayName = "VAT Act s.10: imported services are a deemed supply to oneself, a reverse-charge purchase at 16%")]
    public void ReverseChargeOnImportedServices()
    {
        string codeId = Rules.PlaceOfSupply.ImportedServicesCode!;
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(160.00m, Tax(codeId, 1000.00m, SaleDate));
        Assert.Equal(1m, Claimable(codeId, "ke-vat"));
    }

    [Fact(DisplayName = "VAT Act s.11 goods and s.8 / Second Schedule item 23 services: taxed where the customer is, exports zero-rated")]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, place.Services);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.ExportCode)!.Treatment);
        Assert.Null(place.BusinessServicesAbroadCode);
        Assert.Empty(place.Exceptions);
    }

    [Fact(DisplayName = "VAT Act s.34(1) proviso and s.10: a foreign seller owes VAT on digital services to consumers, and a business customer accounts by reverse charge")]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.NotOwed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "VAT Act s.34(1): the registration threshold is KES 5,000,000 in any 12 months")]
    public void RegistrationThreshold()
    {
        ThresholdRule threshold = Rules.Thresholds[0];

        Assert.Equal("ke-kra", threshold.AgencyId);
        Assert.Equal(5_000_000m, threshold.Amount);
        Assert.Equal("KES", threshold.Currency);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
    }

    [Fact(DisplayName = "Tax period is one calendar month (VAT Act s.2); no cash accounting")]
    public void MonthlyOnlyAndNoCashBasis()
    {
        TaxAgencyRule agency = Rules.Agency("ke-kra")!;

        Assert.Equal([SalesTaxFrequency.Monthly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.IsDefault);
        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
        Assert.False(Rules.PricesIncludeTax);
        Assert.Equal("KES", Rules.Currency);
    }

    [Fact(DisplayName = "KRA VAT brochure p.4: return and payment are due by the 20th of the following month")]
    public void DueDates()
    {
        Assert.Equal(new DateTime(2027, 2, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 3, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2027, 7, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 1, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 12, 31)));
    }

    [Theory(DisplayName = "VAT Act s.5(2A)-(2B), LN 141/2026: petrol, kerosene and diesel are 8% from 15 April 2026 for 90 days, extended 90 days from 15 July, then 16% again")]
    [InlineData(2026, 4, 14, 16)]
    [InlineData(2026, 4, 15, 8)]
    [InlineData(2026, 7, 14, 8)]
    [InlineData(2026, 7, 15, 8)]
    [InlineData(2026, 10, 12, 8)]
    [InlineData(2026, 10, 13, 16)]
    [InlineData(2027, 2, 15, 16)]
    public void FuelRateWindow(int year, int month, int day, int percent)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.PurchaseKind == "fuel");
        var date = new DateTime(year, month, day);

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal(percent, Rules.Part(code.Parts.Single().PartId)!.PercentOn(date));
        Assert.Equal(percent, Tax(code.Id, 100.00m, date));
        Assert.Equal(1m, Claimable(code.Id, code.Parts.Single().PartId));
    }

    [Fact(DisplayName = "Income Tax Act s.12C and Third Schedule para 9, KRA Unpacking TOT: 1.5% of gross sales from 19 March 2024 for turnover of KES 1m to 25m, due by the 20th")]
    public void TurnoverTax()
    {
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Id == "turnover-tax");
        TaxAgencyRule agency = Rules.Agency("ke-kra")!;

        Assert.Contains("turnover-tax", agency.FilingMethods);
        Assert.Equal(FilingMethodKind.PercentOfSales, method.Kind);
        Assert.Equal(FilingMethodRule.TaxExcluded, method.Base);
        Assert.Equal("turnover-tax", method.DefaultSalesCode);
        SchemeRateRule rate = Assert.Single(method.Rates);
        Assert.Equal(1.5m, rate.Percent);
        Assert.Equal(new DateTime(2024, 3, 19), rate.From);
        Assert.Equal("ke-tot", rate.PartId);
        Assert.Equal(0m, Tax("turnover-tax", 100.00m, new DateTime(2027, 2, 15)));
        Assert.False(Rules.Code("turnover-tax")!.ForPurchases);
        Assert.Contains(Rules.Thresholds, t => t.Amount == 25_000_000m && t.Currency == "KES");
        Assert.Equal(new DateTime(2027, 2, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
    }

    [Theory(DisplayName = "Fuel VAT history: deferred to September 2018 (KRA notice 396), 16% from 1 September 2018, 8% from assent of the Finance Act 2018 on 21 September 2018, 16% from 1 July 2023 (Finance Act 2023 s.30)")]
    [InlineData(2017, 6, 1, 0)]
    [InlineData(2018, 8, 31, 0)]
    [InlineData(2018, 9, 1, 16)]
    [InlineData(2018, 9, 20, 16)]
    [InlineData(2018, 9, 21, 8)]
    [InlineData(2023, 6, 30, 8)]
    [InlineData(2023, 7, 1, 16)]
    public void FuelRateHistory(int year, int month, int day, int percent)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.PurchaseKind == "fuel");

        Assert.Equal(percent, Rules.Part(code.Parts.Single().PartId)!.PercentOn(new DateTime(year, month, day)));
    }

    [Fact(DisplayName = "VAT Act s.5(2A): the standard code stays 16% while the fuel rate is 8% (100.00 of fuel gives 8.00, 100.00 of anything else 16.00)")]
    public void StandardCodeKeepsSixteenDuringFuelWindow()
    {
        var inWindow = new DateTime(2026, 8, 1);

        Assert.Equal(16.00m, Tax("standard", 100.00m, inWindow));
        Assert.Equal(8.00m, Tax(Assert.Single(Rules.Codes, c => c.PurchaseKind == "fuel").Id, 100.00m, inWindow));
    }

    [Fact(DisplayName = "No other VAT rate change is announced, so the file is reviewed a year after the check")]
    public void ReviewDate()
    {
        Assert.Equal(new DateTime(2027, 12, 21), Rules.ReviewBy);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
