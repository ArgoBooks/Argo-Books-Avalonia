using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class IlRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("IL");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"IL has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("il-ita")!.Due.Single(d => d.Frequency == frequency);
        Assert.Equal(DueRule.DayOfMonth, rule.Rule);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        return month.AddDays(rule.Day!.Value - 1);
    }

    // Knesset press release 12 March 2024: the rate is 18% from 1 January 2025. Hand sum: 1,000.00 x 18% = 180.00.
    [Fact]
    public void StandardSale_EighteenPercent()
    {
        Assert.Equal(180.00m, Tax("standard", 1000.00m, SaleDate));
        Assert.Equal("il-ita", Rules.Part("il-vat")!.AgencyId);
    }

    // Hand sum: 210.55 x 18% = 37.899, rounded to 37.90.
    [Fact]
    public void StandardSale_RoundsToTheAgora()
    {
        Assert.Equal(37.90m, Tax("standard", 210.55m, SaleDate));
    }

    // Knesset press release 12 March 2024: 18% instead of 17% effective 1 January 2025.
    [Fact]
    public void RateStartsOn1January2025()
    {
        TaxPartRule vat = Rules.Part("il-vat")!;

        Assert.Equal(18m, vat.PercentOn(new DateTime(2025, 1, 1)));
        Assert.Equal(18m, vat.PercentOn(new DateTime(2027, 12, 31)));
    }

    // NII circular 2032 and the consolidated VAT rate order: 17% from 1 October 2015 until 31 December 2024.
    [Fact]
    public void Rate17PercentFrom1October2015()
    {
        TaxPartRule vat = Rules.Part("il-vat")!;

        Assert.Null(vat.PercentOn(new DateTime(2015, 9, 30)));
        Assert.Equal(17m, vat.PercentOn(new DateTime(2015, 10, 1)));
        Assert.Equal(17m, vat.PercentOn(new DateTime(2024, 12, 31)));
    }

    // VAT Law 1975 s.30(a)(1): exported goods are taxed at zero, so an export is zero-rated and never "No tax".
    [Fact]
    public void ExportOfGoods_ZeroRated()
    {
        TaxCodeRule export = Rules.Code(Rules.PlaceOfSupply.ExportCode)!;

        Assert.Equal("il-export", export.Id);
        Assert.Equal(TaxTreatment.ZeroRated, export.Treatment);
        Assert.False(export.ForPurchases);
        Assert.Equal("IL:il-export", SalesTaxTestRules.SaleTo("IL", "United States", SaleDate).CodeId);
    }

    [Fact]
    public void NoTaxCode_OutOfScope()
    {
        TaxCodeRule none = Rules.Code("none")!;

        Assert.Equal(TaxTreatment.OutOfScope, none.Treatment);
        Assert.Empty(none.Parts);
    }

    // VAT amounts and rates page: the Minister's order sets a single rate on every transaction, so one standard code is the default.
    [Fact]
    public void StandardIsTheOnlyDefaultSalesCode()
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.IsDefault && c.ForSales);

        Assert.Equal("standard", code.Id);
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
    }

    // VAT amounts and rates page, section 67(a2) and regulation 20(b): two months up to NIS 1,775,000, one month above.
    [Fact]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("il-ita")!;

        Assert.Equal(SalesTaxFrequency.TwoMonthly, agency.DefaultFrequency);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.TwoMonthly], agency.Frequencies);
    }

    // Reporting dates page (pa151025-2): periodic VAT reports and payment are due on the 15th of the following month.
    [Fact]
    public void DueDates_Monthly()
    {
        Assert.Equal(new DateTime(2027, 2, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 3, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2028, 1, 15), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 12, 31)));
    }

    // Reporting dates page: the two-month period ends and the 15th of the next month follows it.
    [Fact]
    public void DueDates_TwoMonthly()
    {
        Assert.Equal(new DateTime(2027, 3, 15), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2027, 5, 15), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 4, 30)));
        Assert.Equal(new DateTime(2028, 1, 15), Due(SalesTaxFrequency.TwoMonthly, new DateTime(2027, 12, 31)));
    }

    // VAT amounts and rates page: an exempt dealer's turnover does not exceed NIS 122,833 (from 1 January 2026).
    [Fact]
    public void Threshold_ExemptDealer()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(122833m, threshold.Amount);
        Assert.Equal("ILS", threshold.Currency);
        Assert.Equal("il-ita", threshold.AgencyId);
    }

    // The saved pages describe no cash basis or small-business flat scheme beyond the exempt dealer status.
    [Fact]
    public void NoSimplifiedSchemes()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
    }

    [Fact]
    public void Currency_IsShekel()
    {
        Assert.Equal("ILS", Rules.Currency);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
