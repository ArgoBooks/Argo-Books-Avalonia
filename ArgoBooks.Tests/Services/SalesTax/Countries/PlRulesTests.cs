using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class PlRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("PL");

    private static decimal TaxOn(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"PL has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static decimal ClaimableShare(string codeId, string partId)
    {
        CodePartRule part = Rules.Code(codeId)!.Parts.Single(p => p.PartId == partId);
        return part.ClaimableShare ?? Rules.Part(partId)!.ClaimableShare;
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("pl-ksa")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        return rule.Rule switch
        {
            DueRule.EndOfMonth => monthEnd.AddDays(rule.Days ?? 0),
            DueRule.DayOfMonth => month.AddDays(Math.Min(rule.Day!.Value, monthEnd.Day) - 1),
            _ => periodEnd.AddDays(rule.Days ?? 0),
        };
    }

    [Fact]
    public void FileIdentity()
    {
        Assert.Equal("PL", Rules.Country);
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("PLN", Rules.Currency);
        Assert.True(Rules.PricesIncludeTax); // Ustawa o informowaniu o cenach, art. 3 pkt 1: the price is what the buyer must pay
    }

    [Fact]
    public void StandardSale_23Percent_podatki_gov_pl_StawkiILimity()
    {
        Assert.Equal(23.00m, TaxOn("standard", 100.00m, SaleDate));
        Assert.True(Rules.Code("standard")!.IsDefault);
    }

    [Fact]
    public void ReducedSale_8Percent_podatki_gov_pl_StawkiILimity()
    {
        Assert.Equal(8.00m, TaxOn("reduced-8", 100.00m, SaleDate));
        Assert.Equal(TaxTreatment.Reduced, Rules.Code("reduced-8")!.Treatment);
    }

    [Fact]
    public void ReducedSale_5Percent_podatki_gov_pl_StawkiILimity()
    {
        Assert.Equal(5.00m, TaxOn("reduced-5", 100.00m, SaleDate));
        Assert.Equal(TaxTreatment.Reduced, Rules.Code("reduced-5")!.Treatment);
    }

    [Fact]
    public void ZeroRatedAndExemptCodes_OweNoTax()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(TaxTreatment.OutOfScope, Rules.Code("none")!.Treatment);
        Assert.Empty(Rules.Code("zero")!.Parts);
        Assert.Empty(Rules.Code("exempt")!.Parts);
    }

    [Fact]
    public void BooksAreFivePercent_Art41Ust2a_Annex10()
    {
        Assert.Equal("reduced-5", Rules.Codes.Single(c => c.ProductKind == "books").Id);
    }

    [Fact]
    public void RestaurantMealsAreEightPercent_PKWiU56()
    {
        Assert.Equal("reduced-8", Rules.Codes.Single(c => c.ProductKind == "restaurantMeals").Id);
    }

    [Fact]
    public void Meals_NoInputTaxClaim_Art88Ust1Pkt4()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "meals");

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal("pl-vat-8", part.PartId);
        Assert.Equal(0m, ClaimableShare(code.Id, part.PartId));
        Assert.False(code.ForSales);
    }

    [Theory]
    [InlineData("vehicles")]
    [InlineData("fuel")]
    public void CarCosts_HalfClaimable_Art86aUst1(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == kind);

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal("pl-vat-23", part.PartId);
        Assert.Equal(0.5m, ClaimableShare(code.Id, part.PartId));
        Assert.False(code.ForSales);
    }

    [Fact]
    public void ImportedServices_ReverseCharge_Art17Ust1Pkt4()
    {
        string codeId = Rules.PlaceOfSupply.ImportedServicesCode!;
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.Equal("pl-vat-23", Assert.Single(code.Parts).PartId);
        Assert.False(code.ForSales);
        Assert.Equal(23.00m, TaxOn(codeId, 100.00m, SaleDate));
    }

    [Fact]
    public void ServicesToBusinessAbroad_InvoiceSaysReverseCharge_Art106eUst1Pkt18()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.BusinessServicesAbroadCode!)!;

        Assert.Equal("odwrotne obciążenie", code.InvoiceNote);
        Assert.False(code.ForPurchases);
        Assert.Empty(code.Parts);
    }

    [Fact]
    public void PlaceOfSupply_Art28bAnd28c()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services);
        TaxCodeRule export = Rules.Code(Rules.PlaceOfSupply.ExportCode)!;
        Assert.Equal(TaxTreatment.ZeroRated, export.Treatment); // art. 41 ust. 4: export is 0%
        Assert.False(export.ForPurchases);
    }

    [Fact]
    public void ForeignSellers_BusinessBuyerSettlesTax_Art17Ust1Pkt4And5()
    {
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers!.ServicesToBusinesses);
    }

    [Fact]
    public void RateChange_StandardRateWas22Until2010_Art41Ust1_Art146a()
    {
        TaxPartRule part = Rules.Part("pl-vat-23")!;

        Assert.Equal(22m, part.PercentOn(new DateTime(2010, 12, 31)));
        Assert.Equal(23m, part.PercentOn(new DateTime(2011, 1, 1)));
    }

    [Fact]
    public void RateChange_ReducedRateWas7Until2010_Art41Ust2_Art146a()
    {
        TaxPartRule part = Rules.Part("pl-vat-8")!;

        Assert.Equal(7m, part.PercentOn(new DateTime(2010, 12, 31)));
        Assert.Equal(8m, part.PercentOn(new DateTime(2011, 1, 1)));
    }

    [Fact]
    public void OnlyRegularMethod_CashMethodForSmallTaxpayers_Art21()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.True(method.CashBasisAllowed);
    }

    [Fact]
    public void Agency_MonthlyAndQuarterly()
    {
        TaxAgencyRule agency = Rules.Agency("pl-ksa")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal("PLN", agency.Currency);
    }

    [Theory]
    [InlineData(SalesTaxFrequency.Monthly, "2027-01-31", "2027-02-25")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-12-31", "2028-01-25")]
    [InlineData(SalesTaxFrequency.Quarterly, "2026-12-31", "2027-01-25")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-03-31", "2027-04-25")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-06-30", "2027-07-25")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-09-30", "2027-10-25")]
    public void DueDates_25thOfNextMonth_Art99Ust1And2(SalesTaxFrequency frequency, string periodEnd, string due)
    {
        Assert.Equal(DateTime.Parse(due), Due(frequency, DateTime.Parse(periodEnd)));
    }

    [Fact]
    public void Threshold_ExemptionLimit240000_Art113Ust1()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(240000m, threshold.Amount);
        Assert.Equal("PLN", threshold.Currency);
        Assert.Equal("pl-ksa", threshold.AgencyId);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Theory(DisplayName = "Ustawa o VAT, annex 10 (5%) and annex 3 (8%, formerly 7%): food at 5%; medicines, medical devices, passenger transport and accommodation at 8%")]
    [InlineData("groceries", "5")]
    [InlineData("medicine", "8")]
    [InlineData("medicalDevices", "8")]
    [InlineData("passengerTransport", "8")]
    [InlineData("accommodation", "8")]
    public void ReducedKinds(string kind, string percent)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind);

        Assert.Equal(decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture), SalesTaxTestRules.PercentOf(Rules, code.Id, new DateTime(2027, 3, 15)));
    }

    [Theory(DisplayName = "Ustawa o VAT art. 43 ust. 1: health care (pkt 18-19), education (pkt 26), residential letting (pkt 36), insurance (pkt 37) and financial services (pkt 38-41) are exempt, and the invoice cites the provision")]
    [InlineData("healthcare")]
    [InlineData("education")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("residentialRent")]
    public void ExemptKinds_HaveAnExemptCodeThatCitesTheLaw(string kind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Contains("art. 43 ust. 1", code.InvoiceNote);
    }

    [Fact]
    public void Groceries_ArePickedForAPolishGrocer()
    {
        Assert.Equal("PL:groceries", SalesTaxTestRules.KindSale("PL", null, ["pl-ksa"], "Poland", null, "groceries", new DateTime(2027, 3, 15)).CodeId);
    }
}
