using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

public class IndiaPayslipsTests
{
    private static (CompanyData Data, PayRun December) WithNovemberAndDecember()
    {
        CompanyData data = IndiaSampleRun.Company();
        data.Settings.Company.Name = "Sahyadri Traders";
        data.Employees.Single(e => e.Id == "EMP-003").India!.Pan = "ABCPP1234F";
        PayRun november = IndiaSampleRun.RecordedRun("PR-NOV");
        november.PayDate = new DateTime(2026, 11, 30);
        november.PeriodStart = new DateTime(2026, 11, 1);
        november.PeriodEnd = new DateTime(2026, 11, 30);
        PayRun december = IndiaSampleRun.RecordedRun("PR-DEC");
        data.PayRuns.Add(november);
        data.PayRuns.Add(december);
        return (data, december);
    }

    [Fact]
    public void ThePayslipShowsTheMonthAndTheYearSoFarFromTheStoredFigures()
    {
        (CompanyData data, PayRun december) = WithNovemberAndDecember();

        IndiaPayslip slip = IndiaPayslips.For(data, december, december.Lines.Single(l => l.EmployeeId == "EMP-003"));

        Assert.Equal("Sahyadri Traders", slip.CompanyName);
        Assert.Equal("Sneha Patil", slip.EmployeeName);
        Assert.Equal("ABCPP1234F", slip.Pan);
        Assert.Equal("2026-27", slip.TaxYear);
        Assert.Equal("IN-2026-27", slip.RateEdition);
        Assert.True(slip.NewTaxRegime);
        Assert.Equal(31, slip.DaysInMonth);
        Assert.Equal(new IndiaPayslipLine("Salary", 19_500m, 39_000m), slip.Earnings[0]);
        Assert.Equal(
            new IndiaPayslipLine[] { new("Provident Fund", 1_860m, 3_720m), new("ESI", 117m, 234m), new("Labour Welfare Fund", 25m, 50m) },
            slip.Deductions);
        Assert.Equal(
            new IndiaEmployerCost[] { new("Provident Fund", 569m), new("Pension (EPS)", 1_291m), new("EDLI", 77m), new("PF admin charge", 77m), new("ESI", 506m), new("Labour Welfare Fund", 75m) },
            slip.EmployerCosts);
    }

    [Fact]
    public void TheOldRegimeIsShownWhenTheEmployeeChoseIt()
    {
        (CompanyData data, PayRun december) = WithNovemberAndDecember();
        data.Employees.Single(e => e.Id == "EMP-002").India!.TaxRegime = IndiaTaxRegime.Old;

        IndiaPayslip slip = IndiaPayslips.For(data, december, december.Lines.Single(l => l.EmployeeId == "EMP-002"));

        Assert.False(slip.NewTaxRegime);
        Assert.Contains(new IndiaPayslipLine("Income tax (TDS)", 8_125m, 16_250m), slip.Deductions);
    }

    [Fact]
    public void ThePayslipPrintsTheYearsTaxAsItStoodOnThePayDate()
    {
        (CompanyData data, PayRun december) = WithNovemberAndDecember();
        PayRunLine priya = december.Lines.Single(l => l.EmployeeId == "EMP-002");
        priya.India!.IncomeTax = new IndiaTaxWorking { Regime = IndiaTaxRegime.New, TaxForYear = 97_500m, TakenBefore = 65_000m, ThisMonth = 8_125m };
        data.Employees.Single(e => e.Id == "EMP-002").India!.TaxRegime = IndiaTaxRegime.Old;

        IndiaPayslip slip = IndiaPayslips.For(data, december, priya);

        Assert.True(slip.NewTaxRegime);
        Assert.Equal(97_500m, slip.TaxForYear);
        Assert.Equal(73_125m, slip.TaxTakenSoFar);
        Assert.Null(IndiaPayslips.For(data, december, december.Lines.Single(l => l.EmployeeId == "EMP-003")).TaxForYear);
    }
}
