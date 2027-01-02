using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// REV-415 (01-23), Calculation of Withholding: tax is the period's compensation, supplemental included, times 3.07%. It has no worked examples, so each case is hand arithmetic.
public class PaWithholdingTests
{
    private static readonly UsStateRates Rates = UsTestEditions.Load("2026-07").StateFor("PA", new DateTime(2026, 7, 15))!;

    private static decimal Withhold(decimal wages, decimal supplemental = 0m, int periods = 26, UsStateForm? form = null, UsW4? w4 = null) =>
        new PaWithholding().Withhold(new UsStateWithholdingInput(
            Rates, wages, supplemental, periods, new DateTime(2026, 7, 15), form ?? new UsStateForm(), w4 ?? new UsW4(), 0m, 0m, 0m, 0m, true, "PA"));

    [Fact]
    public void ClassIsImplementedWithNoCertificate()
    {
        var pa = new PaWithholding();
        Assert.True(pa.IsImplemented);
        Assert.Equal("PA", pa.State);
        Assert.Empty(pa.FormFields);
    }

    [Theory]
    [InlineData(2000, 26, 61.40)]    // biweekly: 2,000 x 0.0307 = 61.40
    [InlineData(1000, 52, 30.70)]    // weekly: 1,000 x 0.0307 = 30.70
    [InlineData(2500, 24, 76.75)]    // semi-monthly: 2,500 x 0.0307 = 76.75
    [InlineData(5000, 12, 153.50)]   // monthly: 5,000 x 0.0307 = 153.50
    [InlineData(250000, 12, 7675.00)] // top wage, no bracket or cap: 250,000 x 0.0307 = 7,675.00
    public void RegularWages_AreTaxedAtThreePointZeroSevenPercent(double wages, int periods, double expected) =>
        Assert.Equal(decimal.Parse(expected.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture), Withhold((decimal)wages, periods: periods));

    [Fact]
    public void WageTooLowToWithhold_IsZero()
    {
        // 0.10 x 0.0307 = 0.00307 rounds to 0.00; nothing is withheld on zero wages.
        Assert.Equal(0m, Withhold(0.10m));
        Assert.Equal(0m, Withhold(0m));
    }

    [Fact]
    public void Supplemental_IsAddedToThePeriodWagesBeforeTheRate()
    {
        // REV-415: (2,000 + 1,000) x 0.0307 = 92.10.
        Assert.Equal(92.10m, Withhold(2000m, 1000m));
    }

    [Fact]
    public void HalfCent_RoundsAwayFromZero()
    {
        // 150 x 0.0307 = 4.605 exactly, which rounds up to 4.61; 50 x 0.0307 = 1.535 to 1.54.
        Assert.Equal(4.61m, Withhold(150m));
        Assert.Equal(1.54m, Withhold(50m));
    }

    [Fact]
    public void FederalFilingStatusAndAllowances_DoNotChangeTheTax()
    {
        // PA has no certificate or allowances: a married federal W-4 still gives 2,000 x 0.0307 = 61.40.
        Assert.Equal(61.40m, Withhold(2000m, w4: new UsW4 { FilingStatus = UsFilingStatus.MarriedJointly }));
    }

    [Fact]
    public void TheTwoEditionsCarryTheSameRateAndUnemployment()
    {
        UsStateRates july = UsTestEditions.Load("2026-07").StateFor("PA", new DateTime(2026, 7, 15))!;
        UsStateRates january = UsTestEditions.Load("2027-01").StateFor("PA", new DateTime(2027, 1, 15))!;

        Assert.False(july.CarriedForward);
        Assert.False(january.CarriedForward);
        // UC-748 and the 2027 Yearly Tax Highlights are cited by the January file.
        Assert.Contains(january.Sources, x => x.Title.Contains("UC-748") && x.Edition == "10-26");
        foreach (UsStateRates state in new[] { july, january })
        {
            // UC Yearly Tax Highlights: wage base 10,000, newly liable non-construction 0.038220, employee 0.07% with no cap.
            Assert.Equal(10000m, state.Unemployment.WageBase);
            Assert.Equal(0.03822m, state.Unemployment.NewEmployerRate);
            Assert.Equal(0.0007m, state.Unemployment.EmployeeRate);
            Assert.Equal(0m, state.Unemployment.EmployeeWageBase);
            Assert.Equal(["IN", "MD", "NJ", "OH", "VA", "WV"], state.Reciprocity);
            Assert.Equal(0.0307m, state.Formula<PaFormula>().Rate);
        }
    }

    [Fact]
    public void Engine_PennsylvaniaPay_ShowsTaxUnemploymentAndFederalLines()
    {
        // Wages 2,000 biweekly, 9,000 of the 10,000 unemployment base used earlier.
        // State 2,000 x 0.0307 = 61.40; sui employer (10,000 - 9,000) x 0.03822 = 38.22; sui employee 2,000 x 0.0007 = 1.40;
        // Social Security 2,000 x 6.2% = 124.00; Medicare 2,000 x 1.45% = 29.00; FUTA 2,000 x 0.6% = 12.00.
        Employee employee = Employee("PA");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:PA", TaxableWages = 9000m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(Input(employee, UsTestEditions.Load("2026-07"), 2000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:PA");
        Assert.Equal(61.40m, state.Employee);
        Assert.Equal(2000m, state.TaxableWages);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:PA");
        Assert.Equal(1000m, sui.TaxableWages);
        Assert.Equal(38.22m, sui.Employer);
        Assert.Equal(1.40m, sui.Employee);
        Assert.Equal(124.00m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(29.00m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
        Assert.Equal(12.00m, Assert.Single(result.Taxes, t => t.Code == "futa").Employer);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:PA", StringComparison.Ordinal));
    }

    [Fact]
    public void Engine_Traditional401k_DoesNotLowerPennsylvaniaWages_ButHealthPremiumDoes()
    {
        // REV-415, Taxable Benefits: retirement plan deferrals stay in PA compensation, so 200 of 401(k) leaves 2,000 x 0.0307 = 61.40.
        // A 100 Section 125 health premium is excluded: 1,900 x 0.0307 = 58.33.
        UsStateRates pa = UsTestEditions.Load("2026-07").StateFor("PA", PayDate)!;
        Assert.False(pa.DeductionTaxability["Traditional401k"].State);

        UsTaxLine With(UsDeductionKind kind, decimal amount) => Assert.Single(
            new UsPayrollEngine().Calculate(Input(
                Employee("PA", us: new UsEmployee { Deductions = [new UsDeduction { Kind = kind, Amount = amount }] }),
                UsTestEditions.Load("2026-07"), 2000m)).Taxes,
            t => t.Code == "state:PA");

        Assert.Equal(61.40m, With(UsDeductionKind.Traditional401k, 200m).Employee);
        Assert.Equal(58.33m, With(UsDeductionKind.Section125Health, 100m).Employee);
    }

    [Fact]
    public void Engine_Traditional401k_StaysInTheEmployeeUnemploymentContribution()
    {
        // UC Employee Withholding: 0.07% of total gross wages, so 4,000 with a 200 deferral gives 4,000 x 0.0007 = 2.80 and PA tax 4,000 x 0.0307 = 122.80.
        var result = new UsPayrollEngine().Calculate(Input(
            Employee("PA", us: new UsEmployee { Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 200m }] }),
            UsTestEditions.Load("2026-07"), 4000m));

        Assert.Equal(2.80m, Assert.Single(result.Taxes, t => t.Code == "sui:PA").Employee);
        Assert.Equal(122.80m, Assert.Single(result.Taxes, t => t.Code == "state:PA").Employee);
    }
}
