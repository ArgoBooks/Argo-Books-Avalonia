using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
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

    // The saved pages describe no cash basis or small-business flat scheme beyond the exempt dealer status; the detailed report is the regular method filed later.
    [Fact]
    public void NoSimplifiedSchemes()
    {
        Assert.Equal(["regular", "detailed"], Rules.FilingMethods.Select(m => m.Id));
        Assert.All(Rules.FilingMethods, m => Assert.Equal(FilingMethodKind.Regular, m.Kind));
        Assert.All(Rules.FilingMethods, m => Assert.False(m.CashBasisAllowed));
        Assert.Equal("regular", Assert.Single(Rules.FilingMethods, m => m.IsDefault).Id);
    }

    // Reporting dates page (pa151025-2): detailed periodic VAT reports are due on the 23rd; regular reports stay on the 15th.
    [Theory]
    [InlineData(SalesTaxFrequency.Monthly, "2027-01-31", "detailed", "2027-02-23")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-12-31", "detailed", "2028-01-23")]
    [InlineData(SalesTaxFrequency.TwoMonthly, "2027-04-30", "detailed", "2027-05-23")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-01-31", "regular", "2027-02-15")]
    [InlineData(SalesTaxFrequency.TwoMonthly, "2027-04-30", "regular", "2027-05-15")]
    public void DueDates_DetailedReport(SalesTaxFrequency frequency, string periodEnd, string method, string expected)
    {
        DateTime end = DateTime.Parse(periodEnd, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            SalesTaxDueDates.For(Rules, "il-ita", end, frequency, filingMethodId: method));
    }

    // VAT Law s.30(a)(13): unprocessed fruit and vegetables of designated kinds are zero-rated; other food keeps 18%.
    [Fact]
    public void FreshFruitAndVegetables_ZeroRated()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == "freshProduce");

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.DoesNotContain(Rules.Codes, c => c.ProductKind == "groceries");
        Assert.Equal("IL:fresh-produce", SalesTaxTestRules.KindSale("IL", null, ["il-ita"], "Israel", null, "freshProduce", SaleDate).CodeId);
        Assert.Equal("IL:standard", SalesTaxTestRules.KindSale("IL", null, ["il-ita"], "Israel", null, "groceries", SaleDate).CodeId);
    }

    // VAT Regulations 1976, reg. 14: no input tax on a private car, which includes a commercial vehicle up to 3,500 kg; reg. 15A and 16: none on staff benefits or hospitality.
    [Theory]
    [InlineData("vehicles", "Company car", "IL:vehicles")]
    [InlineData("meals", "Meals", "IL:meals")]
    [InlineData("entertainment", "Client entertainment", "IL:entertainment")]
    [InlineData(null, "Office supplies", "IL:standard")]
    public void BlockedInputTax(string? kind, string category, string expected)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Israel";
        data.Settings.Localization.Currency = "ILS";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "home", Country = "IL", AgencyId = "il-ita", IsHome = true });
        data.Suppliers.Add(new Supplier { Id = "sup-1", Address = new Address { Country = "Israel" } });
        data.Categories.Add(new Category { Id = "cat-1", Name = category, Type = CategoryType.Expense, PurchaseKind = kind });
        SalesTaxRulesService rules = SalesTaxTestRules.Service("IL");

        TaxChoice choice = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules).ForPurchase(new PurchaseContext(SaleDate, "sup-1", null, "cat-1", false));

        Assert.Equal(expected, choice.CodeId);
        if (Rules.Code(expected[3..])!.Treatment == TaxTreatment.PartlyClaimable)
        {
            Assert.Equal(0m, Assert.Single(Rules.Code(expected[3..])!.Parts).ClaimableShare);
            Assert.Equal(180.00m, Tax(expected[3..], 1000.00m, SaleDate));
        }
    }

    // The exempt-dealer ceiling is re-indexed every 1 January, so the file asks for a check in mid-January.
    [Fact]
    public void ReviewedAfterTheYearlyIndexation()
    {
        Assert.Equal(new DateTime(2027, 1, 15), Rules.ReviewBy);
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
