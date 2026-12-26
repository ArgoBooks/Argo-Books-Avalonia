using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class IsRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("IS");

    private static decimal Tax(string codeId, decimal amount)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"IS has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(SaleDate)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    // The filing day is the 5th of the second month after the period's last month (Act 50/1988 art. 24, Skatturinn VAT page).
    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("is-rsk")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        return month.AddDays(rule.Day!.Value - 1);
    }

    [Fact(DisplayName = "Standard sale at 24% (Act 50/1988 art. 14, ISK 10,000 gives 2,400)")]
    public void StandardSale() => Assert.Equal(2400.00m, Tax("standard", 10000m));

    [Fact(DisplayName = "Reduced sale at 11% (Act 50/1988 art. 14 para 2, ISK 10,000 gives 1,100)")]
    public void ReducedSale() => Assert.Equal(1100.00m, Tax("reduced", 10000m));

    [Fact(DisplayName = "Zero-rated and exempt codes charge no tax (Skatturinn VAT page)")]
    public void ZeroAndExempt()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Empty(Rules.Code("zero")!.Parts);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Empty(Rules.Code("exempt")!.Parts);
    }

    [Theory(DisplayName = "Reduced-rate product kinds map to the 11% code (Act 50/1988 art. 14 para 2 items 2, 5, 6, 8)")]
    [InlineData("books")]
    [InlineData("newspapers")]
    [InlineData("accommodation")]
    [InlineData("groceries")]
    [InlineData("alcohol")]
    [InlineData("restaurantMeals")]
    public void ReducedKinds(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);
        Assert.Equal("is-vat-reduced", Assert.Single(code.Parts).PartId);
    }

    [Theory(DisplayName = "Exempt product kinds map to the exempt code (Skatturinn VAT page, exempt services)")]
    [InlineData("healthcare")]
    [InlineData("education")]
    [InlineData("insurance")]
    [InlineData("financialServices")]
    [InlineData("land")]
    public void ExemptKinds(string kind) =>
        Assert.Equal(TaxTreatment.Exempt, Rules.Codes.Single(c => c.ProductKind == kind).Treatment);

    [Theory(DisplayName = "Purchase kinds with no input VAT claim (Skatturinn VAT page, not deductible list)")]
    [InlineData("meals", "is-vat-reduced")]
    [InlineData("entertainment", "is-vat")]
    [InlineData("gifts", "is-vat")]
    [InlineData("vehicles", "is-vat")]
    public void NotClaimable(string kind, string partId)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == kind);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        var part = Assert.Single(code.Parts);
        Assert.Equal(partId, part.PartId);
        Assert.Equal(0m, part.ClaimableShare);
    }

    [Fact(DisplayName = "Rates have been 24% and 11% since the Act's current text (art. 14); no dated change is published")]
    public void RatesHaveNoChange()
    {
        Assert.Equal(24m, Rules.Part("is-vat")!.PercentOn(new DateTime(2026, 12, 31)));
        Assert.Equal(24m, Rules.Part("is-vat")!.PercentOn(new DateTime(2027, 1, 1)));
        Assert.Equal(11m, Rules.Part("is-vat-reduced")!.PercentOn(new DateTime(2027, 1, 1)));
    }

    [Fact(DisplayName = "Place of supply: export and services to customers abroad are zero-rated (Skatturinn VAT page, zero-rated list)")]
    public void PlaceOfSupply()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(Rules.PlaceOfSupply.ExportCode)!.Treatment);
        Assert.Equal("customer", Rules.PlaceOfSupply.Goods);
    }

    [Fact(DisplayName = "Two-month periods, due the 5th of the second month after (Act 50/1988 art. 24: Jan-Feb due April 5)")]
    public void TwoMonthlyDue()
    {
        Assert.Equal(new DateTime(2027, 4, 5), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2027, 8, 5), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 2, 5), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "Monthly periods are due one month and five days after the period (Skatturinn VAT page)")]
    public void MonthlyDue()
    {
        Assert.Equal(new DateTime(2027, 3, 5), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 2, 5), Due(SalesTaxFrequency.Monthly, new DateTime(2026, 12, 31)));
    }

    [Fact(DisplayName = "A calendar-year period is due 5 February of the next year (Regulation 667/1995 art. 8: 2025 due 5 February 2026)")]
    public void YearlyDue()
    {
        Assert.Equal(new DateTime(2026, 2, 5), SalesTaxDueDates.For(Rules, "is-rsk", new DateTime(2025, 12, 31), SalesTaxFrequency.Yearly));
        Assert.Equal(new DateTime(2028, 2, 5), SalesTaxDueDates.For(Rules, "is-rsk", new DateTime(2027, 12, 31), SalesTaxFrequency.Yearly));
    }

    [Fact(DisplayName = "Agency offers two-month, monthly and yearly periods, two-month by default (Regulation 667/1995 art. 1, 3 and 4)")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("is-rsk")!;
        Assert.Equal(SalesTaxFrequency.TwoMonthly, agency.DefaultFrequency);
        Assert.Contains(SalesTaxFrequency.Monthly, agency.Frequencies);
        Assert.Contains(SalesTaxFrequency.Yearly, agency.Frequencies);
    }

    [Fact(DisplayName = "Registration thresholds ISK 2,000,000 over 12 months, residents and foreign e-service sellers (Act 50/1988 art. 4 item 3, Skatturinn VAT page)")]
    public void Threshold()
    {
        Assert.Equal(2, Rules.Thresholds.Count);
        foreach (ThresholdRule t in Rules.Thresholds)
        {
            Assert.Equal(2000000m, t.Amount);
            Assert.Equal("ISK", t.Currency);
            Assert.Equal(ThresholdRule.Previous12Months, t.Basis);
        }
        Assert.Contains(Rules.Thresholds, t => t.Text.Contains("Foreign"));
    }

    // Skatturinn VAT page: a registered business buyer accounts for the VAT on electronic services from abroad as input tax. By hand: 10,000 x 24% = 2,400.
    [Fact(DisplayName = "Electronic services bought from abroad: reverse charge at 24% (Skatturinn VAT page, electronic services)")]
    public void ImportedServicesReverseCharge()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-purchase")!;
        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(2400.00m, Tax("reverse-charge-purchase", 10000m));
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
    }

    [Fact]
    public void RulesAreValid() => Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
}
