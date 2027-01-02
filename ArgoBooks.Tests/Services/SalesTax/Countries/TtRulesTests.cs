using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class TtRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("TT");

    private static decimal TaxOn(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"TT has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    // The IRD says each return is due on or before the 25th day of the month after the period ends.
    private static DateTime Due(DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("tt-bir")!.Due.Single(d => d.Frequency == SalesTaxFrequency.TwoMonthly);
        Assert.Equal(DueRule.DayOfMonth, rule.Rule);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        return month.AddDays(rule.Day!.Value - 1);
    }

    [Fact]
    public void ValidatorFindsNoProblems() => Assert.Empty(SalesTaxRulesValidator.Validate(Rules));

    [Fact(DisplayName = "Standard sale: VAT at 12.5% (VAT Act Chap. 75:06 section 7(1))")]
    public void StandardSale() => Assert.Equal(12.50m, TaxOn("standard", 100.00m, new DateTime(2027, 2, 15)));

    [Fact(DisplayName = "Standard sale of 250.00 at 12.5% is 31.25 (VAT Act section 7(1))")]
    public void StandardSaleSecond() => Assert.Equal(31.25m, TaxOn("standard", 250.00m, new DateTime(2027, 6, 1)));

    [Theory(DisplayName = "Zero-rated and exempt codes owe no tax (VAT Act Schedules 1 and 2)")]
    [InlineData("zero", "ZeroRated")]
    [InlineData("export", "ZeroRated")]
    [InlineData("groceries", "ZeroRated")]
    [InlineData("medicine", "ZeroRated")]
    [InlineData("exempt", "Exempt")]
    public void NoTaxCodes(string id, string treatment)
    {
        TaxCodeRule code = Rules.Code(id)!;
        Assert.Equal(treatment, code.Treatment.ToString());
        Assert.Equal(0m, TaxOn(id, 100m, new DateTime(2027, 3, 1)));
    }

    [Theory(DisplayName = "Exempt kinds follow VAT Act Schedule 1")]
    [InlineData("healthcare")]
    [InlineData("education")]
    [InlineData("residentialRent")]
    [InlineData("financialServices")]
    [InlineData("passengerTransport")]
    public void ExemptKinds(string kind) =>
        Assert.Equal(TaxTreatment.Exempt, Rules.Codes.Single(c => c.ProductKind == kind).Treatment);

    [Fact(DisplayName = "Groceries and prescription medicine are zero-rated (VAT Act Schedule 2)")]
    public void ZeroRatedKinds()
    {
        Assert.Equal("groceries", Rules.Codes.Single(c => c.ProductKind == "groceries").Id);
        Assert.Equal("medicine", Rules.Codes.Single(c => c.ProductKind == "medicine").Id);
    }

    [Fact(DisplayName = "Input tax is fully claimable on purchases for the business (VAT Act section 34)")]
    public void FullyClaimable()
    {
        CodePartRule part = Assert.Single(Rules.Code("standard")!.Parts);
        Assert.Equal(1m, part.ClaimableShare ?? Rules.Part(part.PartId)!.ClaimableShare);
    }

    [Fact(DisplayName = "No reverse charge on services from abroad (VAT Act section 6)")]
    public void NoReverseCharge()
    {
        Assert.Null(Rules.PlaceOfSupply.ImportedServicesCode);
        Assert.Null(Rules.PlaceOfSupply.BusinessServicesAbroadCode);
        Assert.DoesNotContain(Rules.Codes, c => c.Treatment == TaxTreatment.ReverseCharge);
    }

    [Fact(DisplayName = "Exports are zero-rated (VAT Act Schedule 2 item 15)")]
    public void ExportSale()
    {
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        Assert.Equal(0m, TaxOn(Rules.PlaceOfSupply.ExportCode, 500m, new DateTime(2027, 4, 1)));
    }

    [Fact(DisplayName = "Home sale uses the standard code")]
    public void HomeSale() => Assert.True(Rules.Code("standard")!.IsDefault);

    [Fact(DisplayName = "One rate, no region split, so a sale to another region uses the same code")]
    public void NoRegions() => Assert.All(Rules.Codes, c => Assert.Null(c.Region));

    [Fact]
    public void BiMonthlyOnly()
    {
        TaxAgencyRule agency = Rules.Agency("tt-bir")!;
        Assert.Equal([SalesTaxFrequency.TwoMonthly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.TwoMonthly, agency.DefaultFrequency);
    }

    // IRD "Submission of the VAT Return": category A periods end Jan, Mar, May, ...; category B Feb, Apr, ...
    [Theory(DisplayName = "Return due on the 25th of the month after the period (IRD VAT return page)")]
    [InlineData("2027-01-31", "2027-02-25")]
    [InlineData("2027-02-28", "2027-03-25")]
    [InlineData("2027-03-31", "2027-04-25")]
    [InlineData("2027-12-31", "2028-01-25")]
    public void DueDates(string end, string due) =>
        Assert.Equal(DateTime.Parse(due), Due(DateTime.Parse(end)));

    [Fact(DisplayName = "Registration threshold is TT$600,000 in twelve months (IRD VAT page, VAT Act section 21)")]
    public void Threshold()
    {
        ThresholdRule t = Assert.Single(Rules.Thresholds);
        Assert.Equal(600000m, t.Amount);
        Assert.Equal("TTD", t.Currency);
        Assert.Equal("tt-bir", t.AgencyId);
    }

    [Fact(DisplayName = "VAT 12.5% applies the day before and the day of the file's only dated rate")]
    public void RateDates()
    {
        PartRateCheck(new DateTime(2027, 1, 1));
        PartRateCheck(new DateTime(2016, 2, 1));
    }

    private static void PartRateCheck(DateTime date) => Assert.Equal(12.5m, Rules.Part("tt-vat")!.PercentOn(date));

    [Fact]
    public void OnlyRegularMethodAndNoCashBasis()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);
        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
    }

    [Fact]
    public void PricesExcludeTax() => Assert.False(Rules.PricesIncludeTax);
}
