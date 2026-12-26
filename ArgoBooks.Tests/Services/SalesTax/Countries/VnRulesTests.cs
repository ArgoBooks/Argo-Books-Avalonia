using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class VnRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("VN");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"VN has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("vn-gdt")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        return rule.Rule switch
        {
            DueRule.EndOfMonth => monthEnd.AddDays(rule.Days ?? 0),
            DueRule.DayOfMonth => month.AddDays(Math.Min(rule.Day!.Value, monthEnd.Day) - 1),
            _ => periodEnd.AddDays(rule.Days ?? 0),
        };
    }

    // Art 9.3 and footnote 5: the default rate is 10%, cut to 8% for sales dated 1 Jul 2025 to 31 Dec 2026.
    [Fact]
    public void StandardSale_TenPercentFromNewYear()
    {
        Assert.Equal(10000m, Tax("standard", 100000m, new DateTime(2027, 2, 15)));
    }

    [Fact]
    public void StandardSale_EightPercentIn2026()
    {
        Assert.Equal(8000m, Tax("standard", 100000m, new DateTime(2026, 12, 22)));
    }

    // Footnote 5 leaves telecoms, finance, real estate, metal, mining and excise goods at 10%.
    [Fact]
    public void ExcludedGroupsCode_TenPercentThroughout()
    {
        Assert.Equal(10000m, Tax("standard-10", 100000m, new DateTime(2026, 12, 22)));
        Assert.Equal(10000m, Tax("standard-10", 100000m, new DateTime(2027, 2, 15)));
    }

    // Art 9.2: 5% list, such as medicines and medical devices (9.2 h).
    [Fact]
    public void ReducedFivePercentSale()
    {
        Assert.Equal(5000m, Tax("reduced-5", 100000m, new DateTime(2027, 2, 15)));
    }

    // Footnote 5 to Art 9.3: Resolution 204/2025/QH15 gives 8% from 1 Jul 2025 to 31 Dec 2026; Decrees 94/2023, 72/2024 and 180/2024 gave 8% from 1 Jan 2024 to 30 Jun 2025.
    [Theory]
    [InlineData(2022, 2, 1, "8")]
    [InlineData(2022, 12, 31, "8")]
    [InlineData(2023, 1, 1, "10")]
    [InlineData(2023, 6, 30, "10")]
    [InlineData(2023, 7, 1, "8")]
    [InlineData(2024, 1, 1, "8")]
    [InlineData(2025, 6, 30, "8")]
    [InlineData(2025, 7, 1, "8")]
    [InlineData(2026, 12, 31, "8")]
    [InlineData(2027, 1, 1, "10")]
    public void StandardRate_ByDate(int y, int m, int d, string percent)
    {
        Assert.Equal(decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture),
            Rules.Part("vn-vat")!.PercentOn(new DateTime(y, m, d)));
    }

    // Art 9.1: exports are 0%; Art 5: land use rights, health, teaching are exempt.
    [Fact]
    public void ZeroExemptAndNoTaxCodesCarryNoParts()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(TaxTreatment.OutOfScope, Rules.Code("none")!.Treatment);
        Assert.Empty(Rules.Code("export")!.Parts);
        Assert.Equal(0m, Tax("exempt", 100000m, new DateTime(2027, 2, 15)));
    }

    [Theory]
    [InlineData("medicine", "medicine")]
    [InlineData("medicalDevices", "medical-devices")]
    [InlineData("books", "books")]
    [InlineData("education", "exempt-education")]
    [InlineData("healthcare", "exempt-healthcare")]
    [InlineData("financialServices", "exempt-financial")]
    [InlineData("land", "exempt-land")]
    public void ProductKinds_MapToCodes(string kind, string codeId)
    {
        Assert.Equal(codeId, Rules.Codes.Single(c => c.ProductKind == kind).Id);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt-education")!.Treatment);
    }

    // Art 14.1(a): input tax on taxable supplies is deducted in full, so no purchase kind is restricted.
    [Fact]
    public void PurchaseCodes_FullyClaimable()
    {
        TaxCodeRule standard = Rules.Code("standard")!;

        Assert.True(standard.ForPurchases);
        Assert.Equal(1m, Rules.Part(standard.Parts.Single().PartId)!.ClaimableShare);
        Assert.DoesNotContain(Rules.Codes, c => c.Treatment == TaxTreatment.PartlyClaimable);
    }

    // Art 4.3: the buyer of services from a foreign organisation without a Vietnamese base is the taxpayer.
    [Fact]
    public void ImportedServices_ReverseCharge()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.Equal(10m, Rules.Part(code.Parts.Single().PartId)!.PercentOn(new DateTime(2027, 2, 15)));
        Assert.False(code.ForSales);
    }

    // Art 4.4 and 9.3: foreign digital suppliers owe 10% on services to Vietnamese buyers.
    [Fact]
    public void ForeignSellers()
    {
        Assert.Equal(ForeignSellerRule.DigitalOnly, Rules.ForeignSellers!.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers.ServicesToBusinesses);
        Assert.Equal(ForeignSellerRule.NotOwed, Rules.ForeignSellers.GoodsToConsumers);
    }

    // Art 9.1(a),(b): goods and services consumed outside Vietnam are 0%.
    [Fact]
    public void PlaceOfSupply_ExportsAreZeroRated()
    {
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Services);
    }

    // Law 38/2019 Art 44.1: monthly by the 20th of the next month; quarterly by the last day of the first month of the next quarter.
    [Fact]
    public void DueDates()
    {
        Assert.Equal(new DateTime(2027, 2, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 1, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 4, 30), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 7, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 1, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2026, 12, 31)));
    }

    // Art 12.2(b): goods 1%, services 5%, production and construction with materials 3%, other 2%.
    [Theory]
    [InlineData("goods", "1")]
    [InlineData("services", "5")]
    [InlineData("production", "3")]
    [InlineData("other", "2")]
    public void DirectMethodRates(string option, string percent)
    {
        FilingMethodRule direct = Rules.FilingMethods.Single(m => m.Id == "direct");

        Assert.Equal(FilingMethodKind.PercentOfSales, direct.Kind);
        Assert.Equal(FilingMethodRule.TaxIncluded, direct.Base);
        Assert.Equal(decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture), direct.Rates.Single(r => r.Option == option).Percent);
    }

    // Hand case from Art 12.2(b1): invoice of VND 20,000,000 for goods, 20,000,000 x 1% = 200,000.
    [Fact]
    public void DirectMethod_GoodsInvoiceByHand()
    {
        decimal percent = Rules.FilingMethods.Single(m => m.Id == "direct").Rates.Single(r => r.Option == "goods").Percent;

        Assert.Equal(200000m, 20000000m * percent / 100m);
    }

    // Hand case from Art 12.2(b2): invoice of VND 12,500,000 for consulting, 12,500,000 x 5% = 625,000.
    [Fact]
    public void DirectMethod_ServicesInvoiceByHand()
    {
        decimal percent = Rules.FilingMethods.Single(m => m.Id == "direct").Rates.Single(r => r.Option == "services").Percent;

        Assert.Equal(625000m, 12500000m * percent / 100m);
    }

    // Art 11.2(a) and 12.2(a1): VND 1 billion a year splits the deduction method from the direct method.
    [Fact]
    public void Threshold_OneBillionDong()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(1000000000m, threshold.Amount);
        Assert.Equal("VND", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    // Art 7.1(k) and 11.1(b): invoices may carry a price that already includes VAT.
    [Fact]
    public void FileBasics()
    {
        Assert.Equal("VND", Rules.Currency);
        Assert.True(Rules.PricesIncludeTax);
        Assert.False(Rules.FilingMethods.Single(m => m.Id == "regular").CashBasisAllowed);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
