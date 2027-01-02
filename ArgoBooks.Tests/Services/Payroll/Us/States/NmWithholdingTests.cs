using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are worked by hand from the Tax and Revenue Department's FYI-104 tables (2026: Rev. 11/2025; 2027: effective 1/1/2027).
public class NmWithholdingTests
{
    private static readonly NmWithholding Nm = new();

    private static UsStateRates Rates(string edition = "2026-07", DateTime? payDate = null) =>
        UsTestEditions.Load(edition).StateFor("NM", payDate ?? (edition == "2026-07" ? new DateTime(2026, 7, 15) : new DateTime(2027, 1, 15)))!;

    private static decimal Tax(decimal wages, int periods, UsFilingStatus status = UsFilingStatus.SingleOrMarriedSeparately,
        decimal supplemental = 0m, string edition = "2026-07") =>
        Nm.Withhold(new UsStateWithholdingInput(
            Rates(edition), wages, supplemental, periods, new DateTime(edition == "2026-07" ? 2026 : 2027, edition == "2026-07" ? 7 : 1, 15),
            new UsStateForm(), new UsW4 { FilingStatus = status }, 0m, 0m, 0m, 0m, true, "NM"));

    [Fact]
    public void IsImplemented_AndReadsTheFederalW4()
    {
        Assert.True(Nm.IsImplemented);
        Assert.Equal("NM", Nm.State);
        Assert.Empty(Nm.FormFields);
        Assert.True(Rates().UsesFederalW4);
    }

    [Fact]
    public void GuideExample_MarriedWeekly1000_Is21_80()
    {
        // FYI-104 page 2 example: 12.77 + 4.3% x (1,000 - 790) = 12.77 + 9.03 = 21.80 (the extra 20.00 is the form's additional withholding).
        Assert.Equal(21.80m, Tax(1000m, 52, UsFilingStatus.MarriedJointly));
    }

    [Theory]
    [InlineData(150, "0")]       // Table 1(a) single weekly, not over 155 owes nothing
    [InlineData(155, "0")]       // exactly at the first threshold
    [InlineData(200, "0.68")]    // Table 1(a): 1.5% x (200 - 155) = 0.675, rounded to 0.68
    public void SingleWeekly_LowWages(decimal wages, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Tax(wages, 52));

    [Fact]
    public void SingleWeekly500_Table1a_Is9_56()
    {
        // Table 1(a) over 472 but not over 645: 8.36 + 4.3% x (500 - 472) = 8.36 + 1.204 = 9.564.
        Assert.Equal(9.56m, Tax(500m, 52));
    }

    [Fact]
    public void SingleWeekly5000_Table1a_TopBracket_Is235_07()
    {
        // Table 1(a) over 4,193: 187.46 + 5.9% x (5,000 - 4,193) = 187.46 + 47.613 = 235.073.
        Assert.Equal(235.07m, Tax(5000m, 52));
    }

    [Fact]
    public void HeadOfHouseholdWeekly700_Table1c_Is12_35()
    {
        // Table 1(c) over 540 but not over 713: 7.23 + 3.2% x (700 - 540) = 7.23 + 5.12.
        Assert.Equal(12.35m, Tax(700m, 52, UsFilingStatus.HeadOfHousehold));
    }

    [Fact]
    public void SingleBiweekly2000_Table2a_Is63_72()
    {
        // Table 2(a) over 1,598 but not over 2,252: 44.83 + 4.7% x (2,000 - 1,598) = 44.83 + 18.894 = 63.724.
        Assert.Equal(63.72m, Tax(2000m, 26));
    }

    [Fact]
    public void MarriedBiweeklyUnderTheFirstThreshold_Table2b_IsZero() =>
        Assert.Equal(0m, Tax(619m, 26, UsFilingStatus.MarriedJointly));

    [Fact]
    public void MarriedSemiMonthly3000_Table3b_Is84_02()
    {
        // Table 3(b) over 2,754 but not over 4,254: 72.46 + 4.7% x (3,000 - 2,754) = 72.46 + 11.562 = 84.022.
        Assert.Equal(84.02m, Tax(3000m, 24, UsFilingStatus.MarriedJointly));
    }

    [Fact]
    public void HeadOfHouseholdMonthly10000_Table4c_Is373_09()
    {
        // Table 4(c) over 9,340 but not over 27,256: 340.75 + 4.9% x (10,000 - 9,340) = 340.75 + 32.34.
        Assert.Equal(373.09m, Tax(10000m, 12, UsFilingStatus.HeadOfHousehold));
    }

    [Fact]
    public void MarriedQuarterly5000_Table5b_Is14_63()
    {
        // Table 5(b) over 4,025 but not over 6,025: 1.5% x (5,000 - 4,025) = 14.625, rounded away from zero.
        Assert.Equal(14.63m, Tax(5000m, 4, UsFilingStatus.MarriedJointly));
    }

    [Fact]
    public void SingleSemiAnnual10000_Table6a_Is144_45()
    {
        // Table 6(a) over 6,775 but not over 10,275: 41.25 + 3.2% x (10,000 - 6,775) = 41.25 + 103.20 = 144.45.
        Assert.Equal(144.45m, Tax(10000m, 2));
    }

    [Fact]
    public void SingleAnnual100000_Table7a_Is3963_55()
    {
        // Table 7(a) over 74,550 but not over 218,050: 2,716.50 + 4.9% x (100,000 - 74,550) = 2,716.50 + 1,247.05.
        Assert.Equal(3963.55m, Tax(100000m, 1));
    }

    [Fact]
    public void AnOddPayFrequency_AnnualisesThroughTheAnnualTable()
    {
        // 36 pays of 1,000: Table 7(a) on 36,000 = 821.50 + 4.3% x (36,000 - 33,550) = 926.85; 926.85 / 36 = 25.7458.
        Assert.Equal(25.75m, Tax(1000m, 36));
    }

    [Fact]
    public void Supplemental_IsAFlat5_9Percent()
    {
        // Page 4: a flat 5.9% of the supplemental wage when federal uses a flat percent: 2,000 x 5.9% = 118.00.
        Assert.Equal(118.00m, Tax(0m, 52, supplemental: 2000m));
    }

    [Fact]
    public void RegularAndSupplementalTogether_AddUp()
    {
        // Married weekly 1,000 = 21.80 (guide example) plus 118.00.
        Assert.Equal(139.80m, Tax(1000m, 52, UsFilingStatus.MarriedJointly, supplemental: 2000m));
    }

    [Fact]
    public void SingleWeekly500In2027_Table1a_Is9_35()
    {
        // 2027 Table 1(a) over 477 but not over 650: 8.36 + 4.3% x (500 - 477) = 8.36 + 0.989 = 9.349.
        Assert.Equal(9.35m, Tax(500m, 52, edition: "2027-01"));
    }

    [Fact]
    public void HeadOfHouseholdSemiAnnual2027_Table6c_Uses6231AsTheFirstThreshold()
    {
        // 2027 Table 6(c): not over 6,231 owes nothing; over 6,231 but not over 10,231 is 1.5% x (8,000 - 6,231) = 26.535.
        Assert.Equal(0m, Tax(6231m, 2, UsFilingStatus.HeadOfHousehold, edition: "2027-01"));
        Assert.Equal(26.54m, Tax(8000m, 2, UsFilingStatus.HeadOfHousehold, edition: "2027-01"));
    }

    [Fact]
    public void SingleAnnual2027_Table7a_Is821_50AtTheFourthThreshold()
    {
        // 2027 Table 7(a) at 33,800 the tax is 821.50; 1.5% x (13,800 - 8,300) = 82.50 at the second.
        Assert.Equal(821.50m, Tax(33800m, 1, edition: "2027-01"));
        Assert.Equal(82.50m, Tax(13800m, 1, edition: "2027-01"));
    }

    [Fact]
    public void ThroughTheEngine_ShowsTheStateTaxUnemploymentAcrossTheWageBaseAndEveryLine()
    {
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee employee = Employee("NM");
        UsYearToDate earlier = new() { TaxableWages = new Dictionary<string, decimal> { ["sui:NM"] = 33500m } };
        UsPayInput input = Input(employee, rates, 2000m, yearToDate: earlier);

        UsPayResult result = new UsPayrollEngine().Calculate(input);

        // State: single biweekly 2,000 = 44.83 + 4.7% x 402 = 63.724 -> 63.72 (Table 2(a)).
        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:NM");
        Assert.Equal(63.72m, state.Employee);
        Assert.Equal(2000m, state.TaxableWages);
        Assert.Equal("state:NM", state.AgencyId);

        // Unemployment: 34,800 base - 33,500 earlier = 1,300 taxable x 1% = 13.00.
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:NM");
        Assert.Equal(1300m, sui.TaxableWages);
        Assert.Equal(13.00m, sui.Employer);
        Assert.Equal(0m, sui.Employee);

        // FICA and FUTA: 2,000 x 6.2% = 124.00; x 1.45% = 29.00; x 0.6% = 12.00.
        Assert.Equal(124.00m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(29.00m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
        Assert.Equal(12.00m, Assert.Single(result.Taxes, t => t.Code == "futa").Employer);

        // New Mexico has no payroll programs, so there is no program line.
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:NM", StringComparison.Ordinal));
    }

    [Fact]
    public void ThroughTheEngine_ExemptFederalW4WithholdsNoNewMexicoTax()
    {
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee exempt = Employee("NM", us: new UsEmployee { W4 = new UsW4 { Exempt = true } });
        UsPayResult result = new UsPayrollEngine().Calculate(Input(exempt, rates, 2000m, bonus: 500m));
        Assert.Equal(0m, Assert.Single(result.Taxes, t => t.Code == "state:NM").Employee);
    }
}
