using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Every expected value is worked by hand from Oklahoma Packet OW-2 (2026 and 2027, identical tables): rate tables on pages 8 and 9, allowance table on page 6, example on page 7.
public class OkWithholdingTests
{
    private static readonly DateTime Date2026 = new(2026, 7, 15);

    private static UsStateRates Rates(string edition = "2026-07", DateTime? date = null) =>
        UsTestEditions.Load(edition).StateFor("OK", date ?? Date2026)!;

    private static decimal Withhold(int periods, decimal wages, string status, int allowances, decimal supplemental = 0m,
        string edition = "2026-07", DateTime? date = null)
    {
        var form = new UsStateForm();
        form.Fields[UsStateForm.FilingStatusKey] = status;
        form.Fields[UsStateForm.AllowancesKey] = allowances.ToString();
        return new OkWithholding().Withhold(new UsStateWithholdingInput(
            Rates(edition, date), wages, supplemental, periods, date ?? Date2026, form, new UsW4(), 0m, 0m, 0m, 0m, true, "OK"));
    }

    [Fact]
    public void Guide_SemiMonthlyMarriedTwoAllowances_ExampleOnPage7_Is37()
    {
        // 1,825.00 - 2 x 41.67 = 1,741.66; 9.10 + 4.5% x (1,741.66 - 1,129) = 36.67, rounded to 37.
        Assert.Equal(37m, Withhold(24, 1825m, "married", 2));
    }

    [Fact]
    public void Weekly_Single_OneAllowance_TopBand_Table1()
    {
        // 500 - 19.23 = 480.77; 2.10 + 4.5% x (480.77 - 261) = 11.99, rounded to 12.
        Assert.Equal(12m, Withhold(52, 500m, "single", 1));
    }

    [Fact]
    public void Biweekly_Married_NoAllowances_MiddleBand_Table2()
    {
        // 865 to 1,042 band: 2.21 + 3.5% x (1,000 - 865) = 6.935, rounded to 7.
        Assert.Equal(7m, Withhold(26, 1000m, "married", 0));
    }

    [Fact]
    public void Biweekly_MarriedButWithholdAtSingleRate_UsesTheSingleTable2()
    {
        // Single table, 521 and above: 4.20 + 4.5% x (1,000 - 521) = 25.755, rounded to 26.
        Assert.Equal(26m, Withhold(26, 1000m, "marriedHigherSingle", 0));
    }

    [Fact]
    public void Monthly_Single_TwoAllowances_Table4()
    {
        // 3,000 - 2 x 83.33 = 2,833.34; 9.10 + 4.5% x (2,833.34 - 1,129) = 85.795, rounded to 86.
        Assert.Equal(86m, Withhold(12, 3000m, "single", 2));
    }

    [Fact]
    public void Weekly_Single_WageTooLowToWithhold_Table1_IsZero()
    {
        // 200 - 19.23 = 180.77, under the first band's 194.
        Assert.Equal(0m, Withhold(52, 200m, "single", 1));
    }

    [Fact]
    public void Allowances_LargerThanTheWage_NeverGoBelowZero()
    {
        // 100 - 5 x 19.23 = 3.85, still under 194.
        Assert.Equal(0m, Withhold(52, 100m, "single", 5));
        Assert.Equal(0m, Withhold(52, 50m, "single", 10));
    }

    [Fact]
    public void Annual_Married_FourAllowances_TopBand_Table7()
    {
        // 100,000 - 4 x 1,000 = 96,000; 218.50 + 4.5% x (96,000 - 27,100) = 3,319.00.
        Assert.Equal(3319m, Withhold(1, 100000m, "married", 4));
    }

    [Fact]
    public void Biweekly_Single_WithBonus_TaxesRegularAndBonusTogether_Table2()
    {
        // 2,000 + 1,000 = 3,000; minus 38.46 = 2,961.54; 4.20 + 4.5% x (2,961.54 - 521) = 114.02, rounded to 114.
        Assert.Equal(114m, Withhold(26, 2000m, "single", 1, supplemental: 1000m));
    }

    [Fact]
    public void Quarterly_Single_Table5_MiddleBand()
    {
        // 2,813 to 3,388 band: 7.19 + 3.5% x (3,000 - 2,813) = 13.735, rounded to 14.
        Assert.Equal(14m, Withhold(4, 3000m, "single", 0));
    }

    [Fact]
    public void Daily_Single_Table8_OneAllowance()
    {
        // 60 - 3.85 = 56.15; 0.42 + 4.5% x (56.15 - 52) = 0.60675, rounded to 1.
        Assert.Equal(1m, Withhold(260, 60m, "single", 1));
    }

    [Fact]
    public void SemiAnnual_Married_Table6_HalfDollarRoundsUp()
    {
        // 12,000 - 500 = 11,500; 28.75 + 3.5% x (11,500 - 11,250) = 37.50, rounded away from zero to 38.
        Assert.Equal(38m, Withhold(2, 12000m, "married", 1));
    }

    [Fact]
    public void Weekly_Single_ExactlyAtTheTopBandStart_ChargesTheBase()
    {
        // 261 and above: 2.10 + 0 = 2.10, rounded to 2.
        Assert.Equal(2m, Withhold(52, 261m, "single", 0));
    }

    [Fact]
    public void PeriodsWithoutATable_AnnualizeThroughTheAnnualTable()
    {
        // 13 periods: 1,000 x 13 = 13,000; annual single band 11,250 to 13,550: 28.75 + 3.5% x 1,750 = 90.00; 90 / 13 = 6.92, rounded to 7.
        Assert.Equal(7m, Withhold(13, 1000m, "single", 0));
    }

    [Fact]
    public void Edition2027_UsesTheSameTables()
    {
        // The 2027 packet's tables match 2026's: biweekly married 1,000, no allowances, is 7 again.
        Assert.Equal(7m, Withhold(26, 1000m, "married", 0, edition: "2027-01", date: new DateTime(2027, 2, 1)));
    }

    [Fact]
    public void FormFields_AreTheCertificatesFilingStatusAndAllowances()
    {
        IReadOnlyList<UsStateFormField> fields = new OkWithholding().FormFields;

        Assert.Equal([UsStateForm.FilingStatusKey, UsStateForm.AllowancesKey], fields.Select(f => f.Key));
        Assert.Equal(["single", "married", "marriedHigherSingle"], fields[0].Options!.Select(o => o.Key));
        Assert.Equal(UsStateFormFieldKind.Count, fields[1].Kind);
        Assert.True(new OkWithholding().IsImplemented);
    }

    [Fact]
    public void Engine_OklahomaPay_ShowsStateUnemploymentAcrossTheWageBaseAndEveryProgramLine()
    {
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        var us = new UsEmployee();
        us.StateForm.Fields[UsStateForm.FilingStatusKey] = "single";
        us.StateForm.Fields[UsStateForm.AllowancesKey] = "1";
        Employee employee = Employee("OK", us: us);
        // 24,000 of the 25,000 base is used, so 1,000 of this 2,000 pay is taxable for unemployment.
        var yearToDate = new UsYearToDate { TaxableWages = new Dictionary<string, decimal> { [UsTaxCodes.Unemployment("OK")] = 24000m } };

        UsPayResult result = new UsPayrollEngine().Calculate(Input(employee, rates, 2000m, yearToDate: yearToDate));

        // 2,000 - 38.46 = 1,961.54; 4.20 + 4.5% x (1,961.54 - 521) = 69.02, rounded to 69.
        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:OK");
        Assert.Equal(69m, state.Employee);
        Assert.Equal("Oklahoma Tax Commission", state.AgencyName);

        // 1,000 x 1.5% = 15.00 from the employer; Oklahoma has no employee share.
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:OK");
        Assert.Equal(1000m, sui.TaxableWages);
        Assert.Equal(15m, sui.Employer);
        Assert.Equal(0m, sui.Employee);

        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:", StringComparison.Ordinal));
        Assert.Contains(result.Taxes, t => t.Code == "federal");
        Assert.Contains(result.Taxes, t => t.Code == "social-security");
        Assert.Contains(result.Taxes, t => t.Code == "medicare");
        Assert.Contains(result.Taxes, t => t.Code == "futa");
    }

    [Fact]
    public void StateFile_HoldsOklahomasUnemploymentFiguresPerEdition()
    {
        // OESC Important Numbers: 2026 base 25,000 and 2027 base 24,400, new employer rate 1.5% in both.
        Assert.Equal(25000m, Rates("2026-07").Unemployment.WageBase);
        Assert.Equal(24400m, Rates("2027-01", new DateTime(2027, 2, 1)).Unemployment.WageBase);
        Assert.Equal(0.015m, Rates().Unemployment.NewEmployerRate);
        Assert.False(Rates("2027-01", new DateTime(2027, 2, 1)).CarriedForward);
    }
}
