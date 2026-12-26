using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class SaRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("SA");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"SA has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("sa-zatca")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        return month.AddMonths(1).AddDays(-1);
    }

    [Fact(DisplayName = "Standard sale: SAR 90 gives SAR 13.50 VAT (ZATCA invoicing guideline v3 May 2026, p. 24, Example 7)")]
    public void StandardSale_GuidelineExample7()
    {
        Assert.Equal(13.50m, Tax("standard", 90m, new DateTime(2027, 2, 15)));
    }

    [Fact(DisplayName = "Standard sale: SAR 50 visa fee service at 15% is SAR 7.50 (invoicing guideline p. 32)")]
    public void StandardSale_FiftyRiyals()
    {
        Assert.Equal(7.50m, Tax("standard", 50m, new DateTime(2027, 2, 15)));
    }

    [Fact(DisplayName = "Standard sale: SAR 1,000 gives SAR 150 at 15% (guideline p. 8)")]
    public void StandardSale_ByHand()
    {
        Assert.Equal(150m, Tax("standard", 1000m, new DateTime(2027, 6, 30)));
    }

    [Fact(DisplayName = "Rate change: 5% the day before 1 July 2020, 15% on it (real estate guideline v3.0, p. 6)")]
    public void RateChange_July2020()
    {
        Assert.Equal(5.00m, Tax("standard", 100m, new DateTime(2020, 6, 30)));
        Assert.Equal(15.00m, Tax("standard", 100m, new DateTime(2020, 7, 1)));
        Assert.Equal(5.00m, Tax("standard", 100m, new DateTime(2018, 1, 1)));
    }

    [Fact]
    public void PricesIncludeTax_ByExample7()
    {
        Assert.True(Rules.PricesIncludeTax);
    }

    [Fact(DisplayName = "Zero-rated and exempt codes carry no tax parts (guideline p. 13)")]
    public void ZeroRatedExportAndExempt()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.False(Rules.Code("export")!.ForPurchases);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(0m, Tax("export", 875m, new DateTime(2027, 2, 15)));
    }

    [Theory(DisplayName = "Exempt by product kind: residential lease, land and financial services (real estate guideline pp. 12 and 14, invoicing guideline p. 10)")]
    [InlineData("residentialRent")]
    [InlineData("land")]
    [InlineData("financialServices")]
    public void ExemptProductKinds(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
    }

    [Theory(DisplayName = "Restricted expenses carry no claimable input tax: entertainment, food and catering, restricted vehicles (amendments guideline Apr 2025, pp. 40-41)")]
    [InlineData("entertainment")]
    [InlineData("meals")]
    [InlineData("vehicles")]
    public void RestrictedPurchasesNotClaimable(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == kind);

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal("sa-vat", part.PartId);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.False(code.ForSales);
    }

    [Fact(DisplayName = "Purchase of services from a non-resident supplier is self-accounted at 15% (invoicing guideline p. 32, section 5.3)")]
    public void ReverseChargePurchase()
    {
        string id = Rules.PlaceOfSupply.ImportedServicesCode!;
        TaxCodeRule code = Rules.Code(id)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(1500m, Tax(id, 10000m, new DateTime(2027, 3, 1)));
    }

    [Fact(DisplayName = "Place of supply: home sale taxed, export of goods and services to non-residents zero-rated (guideline p. 13)")]
    public void PlaceOfSupply()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Services);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(Rules.PlaceOfSupply.ExportCode)!.Treatment);
        Assert.Null(Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    [Fact(DisplayName = "Regular method allows cash basis (invoicing guideline p. 43) and there is no simplified scheme")]
    public void FilingMethods()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);
        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.True(method.CashBasisAllowed);
    }

    [Fact(DisplayName = "Frequencies: quarterly standard, monthly above SAR 40 million (invoicing guideline p. 48)")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("sa-zatca")!;

        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], agency.Frequencies.OrderBy(f => f).ToArray());
        Assert.Equal("SAR", agency.Currency);
    }

    [Fact(DisplayName = "Due dates: last day of the month after the period (invoicing guideline p. 49), 2027 dates")]
    public void DueDates()
    {
        Assert.Equal(new DateTime(2027, 4, 30), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 7, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 1, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31)));
        Assert.Equal(new DateTime(2027, 2, 28), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 30), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 3, 31)));
    }

    [Fact(DisplayName = "Mandatory registration threshold is SAR 375,000 over twelve months (invoicing guideline p. 10)")]
    public void Threshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("sa-zatca", threshold.AgencyId);
        Assert.Equal(375000m, threshold.Amount);
        Assert.Equal("SAR", threshold.Currency);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
    }

    // ZATCA SMEs Guidelines: the tax number is fifteen digits.
    [Theory]
    [InlineData("310123456700003", false)]
    [InlineData("310 1234 5670 0003", false)]
    [InlineData("31012345670000", true)]
    [InlineData("3101234567000031", true)]
    public void NumberFormatCheck(string number, bool looksWrong)
    {
        Assert.Equal(looksWrong, SalesTaxRegistrations.NumberLooksWrong(Rules.Agency("sa-zatca"), number));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
