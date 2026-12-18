using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are worked by hand from the IL-700-T 2026 automated payroll method: 4.95% x (wages - (line 1 x 2,925 + line 2 x 1,000) / pay periods).
public class IlWithholdingTests
{
    private static readonly DateTime Date = new(2026, 7, 15);

    private static UsStateRates Rates(string edition = "2026-07") =>
        UsTestEditions.Load(edition).StateFor("IL", edition == "2026-07" ? Date : new DateTime(2027, 2, 1))!;

    private static decimal Withhold(decimal wages, int periods, int line1, int line2 = 0, decimal supplemental = 0m)
    {
        var form = new UsStateForm();
        form.Fields[UsStateForm.AllowancesKey] = line1.ToString();
        form.Fields["additionalAllowances"] = line2.ToString();
        return new IlWithholding().Withhold(new UsStateWithholdingInput(
            Rates(), wages, supplemental, periods, Date, form, new UsW4(), 0m, 0m, 0m, 0m, true, "IL"));
    }

    [Fact]
    public void IsImplementedForIllinois()
    {
        var il = new IlWithholding();
        Assert.True(il.IsImplemented);
        Assert.Equal("IL", il.State);
    }

    [Fact]
    public void GuideExample_Alice800Weekly_TwoAndTwoAllowances_32_13()
    {
        // IL-700-T page 4 example: (2 x 2,925 + 2 x 1,000) / 52 = 150.96; 800 - 150.96 = 649.04; x .0495 = 32.13.
        Assert.Equal(32.13m, Withhold(800m, 52, 2, 2));
    }

    [Fact]
    public void NoAllowances_Biweekly2000_FlatRateOnAllWages()
    {
        // No exemption, so 2,000 x .0495 = 99.00 (also the table's "2,000 or more" base of $99.00).
        Assert.Equal(99.00m, Withhold(2000m, 26, 0));
    }

    [Fact]
    public void OneAllowance_Monthly3000_Step2dDivideBy12()
    {
        // 2,925 / 12 = 243.75; 3,000 - 243.75 = 2,756.25; x .0495 = 136.434375 -> 136.43.
        Assert.Equal(136.43m, Withhold(3000m, 12, 1));
    }

    [Fact]
    public void SemiMonthly_ThreeBasicAndOneAdditional_Step2abc()
    {
        // (3 x 2,925 + 1 x 1,000) / 24 = 407.2917; 2,500 - 407.2917 = 2,092.7083; x .0495 = 103.59.
        Assert.Equal(103.59m, Withhold(2500m, 24, 3, 1));
    }

    [Fact]
    public void WageBelowTheExemption_Weekly40WithOneAllowance_WithholdsNothing()
    {
        // 2,925 / 52 = 56.25 exempt, more than the 40 paid, so nothing is taxable.
        Assert.Equal(0m, Withhold(40m, 52, 1));
    }

    [Fact]
    public void TopWage_AnnualWith250000_NoAllowances_ThenTenAndOne()
    {
        // No bracket tops out, so 250,000 x .0495 = 12,375.00.
        Assert.Equal(12375.00m, Withhold(250000m, 1, 0));

        // (10 x 2,925 + 1 x 1,000) = 30,250; 250,000 - 30,250 = 219,750; x .0495 = 10,877.625 -> 10,877.63.
        Assert.Equal(10877.63m, Withhold(250000m, 1, 10, 1));
    }

    [Fact]
    public void Biweekly1800_TwoBasicAllowances_Step2d()
    {
        // 5,850 / 26 = 225.00; 1,800 - 225 = 1,575; x .0495 = 77.9625 -> 77.96.
        Assert.Equal(77.96m, Withhold(1800m, 26, 2));
    }

    [Fact]
    public void Quarterly10000_OneAllowance()
    {
        // 2,925 / 4 = 731.25; 10,000 - 731.25 = 9,268.75; x .0495 = 458.803125 -> 458.80.
        Assert.Equal(458.80m, Withhold(10000m, 4, 1));
    }

    [Fact]
    public void SupplementalPay_IsTaxedWithTheRegularWagesUnderOneExemption()
    {
        // The guide has no separate bonus rate: 1,000 + 500 = 1,500; 1,500 - 56.25 = 1,443.75; x .0495 = 71.465625 -> 71.47.
        Assert.Equal(71.47m, Withhold(1000m, 52, 1, supplemental: 500m));
    }

    [Fact]
    public void BlankCertificate_TakesNoAllowances()
    {
        // Without a filed IL-W-4 no exemption is allowed: 1,000 x .0495 = 49.50.
        decimal tax = new IlWithholding().Withhold(new UsStateWithholdingInput(
            Rates(), 1000m, 0m, 52, Date, new UsStateForm(), new UsW4(), 0m, 0m, 0m, 0m, true, "IL"));
        Assert.Equal(49.50m, tax);
    }

    [Fact]
    public void FormFields_AreTheCertificatesLine1AndLine2()
    {
        IReadOnlyList<UsStateFormField> fields = new IlWithholding().FormFields;

        Assert.Equal([UsStateForm.AllowancesKey, "additionalAllowances"], fields.Select(f => f.Key).ToArray());
        Assert.All(fields, f => Assert.Equal(UsStateFormFieldKind.Count, f.Kind));
    }

    [Fact]
    public void Edition2027_CarriesTheRulesForward()
    {
        UsStateRates il = Rates("2027-01");

        Assert.True(il.CarriedForward);
        Assert.Equal(14592m, il.Unemployment.WageBase);
        Assert.Equal(0.0375m, il.Unemployment.NewEmployerRate);
        Assert.Equal(0.0495m, il.Formula<IlFormula>().Rate);
    }

    [Fact]
    public void Engine_PayThroughUsPayrollEngine_ShowsStateUnemploymentAcrossTheBaseAndNoPrograms()
    {
        // 3,000 biweekly, one allowance: (3,000 - 112.50) x .0495 = 142.93125 -> 142.93.
        // Unemployment: 14,250 - 14,000 earlier = 250 taxable x 3.35% = 8.375 -> 8.38. Social Security 3,000 x 6.2% = 186.00; Medicare 3,000 x 1.45% = 43.50; FUTA 3,000 x 0.6% = 18.00.
        var us = new UsEmployee();
        us.StateForm.Fields[UsStateForm.AllowancesKey] = "1";
        Employee employee = Employee("IL", us: us);
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:IL", TaxableWages = 14000m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(Input(employee, UsTestEditions.Load("2026-07"), 3000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:IL");
        Assert.Equal(142.93m, state.Employee);
        Assert.Equal("Illinois Department of Revenue", state.AgencyName);

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:IL");
        Assert.Equal(250m, sui.TaxableWages);
        Assert.Equal(8.38m, sui.Employer);
        Assert.Equal(0m, sui.Employee);

        Assert.Equal(186.00m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(43.50m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
        Assert.Equal(18.00m, Assert.Single(result.Taxes, t => t.Code == "futa").Employer);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:", StringComparison.Ordinal));
    }
}
