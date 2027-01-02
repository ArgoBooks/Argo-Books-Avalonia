using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// South Dakota has no wage income tax; figures are from the DLR Reemployment Assistance pages (2026), and every expected value is hand arithmetic.
public class SdStateRatesTests
{
    [Fact]
    public void StateFile_HoldsPublishedFigures()
    {
        UsStateRates state = UsTestEditions.Load("2026-07").StateFor("SD", PayDate)!;
        Assert.False(state.HasIncomeTax);
        Assert.Equal("sui:SD", state.UnemploymentAgency.Id);
        // DLR: 2026 wage base 15,000; new non-construction employer 1.20% tax + 0.55% investment fee = 1.75%.
        Assert.Equal(15000m, state.Unemployment.WageBase);
        Assert.Equal(0.0175m, state.Unemployment.NewEmployerRate);
        Assert.Equal(0m, state.Unemployment.EmployeeRate);
        // DLR: reports and contributions are due the last day of the month after the quarter.
        Assert.Equal("lastDayOfMonthAfterQuarter", state.Unemployment.Due.Rule);
        Assert.Equal(20, state.NewHire.Days);
        Assert.Empty(state.Programs);
        Assert.Empty(state.Reciprocity);
        Assert.NotEmpty(state.Sources);
    }

    [Fact]
    public void NewEmployerRate_IsFirstYearNonConstructionTaxPlusInvestmentFee()
    {
        // DLR FAQ New Employer Tax Rates, year 1 non-construction: 1.20% RA tax + 0.55% investment fee, administrative fee column "Not Applicable".
        // The 0.08% administrative fee applies only to employers eligible for experience rating, so a new employer pays 0.0120 + 0.0055 = 0.0175.
        const decimal raTax = 0.0120m;
        const decimal investmentFee = 0.0055m;
        Assert.Equal(0.0175m, raTax + investmentFee);
        foreach (string edition in new[] { "2026-07", "2027-01" })
            Assert.Equal(raTax + investmentFee, UsTestEditions.Load(edition).StateFor("SD", new DateTime(edition == "2026-07" ? 2026 : 2027, 8, 1))!.Unemployment.NewEmployerRate);
    }

    [Fact]
    public void Edition2027_IsCarriedForward()
    {
        UsStateRates state = UsTestEditions.Load("2027-01").StateFor("SD", new DateTime(2027, 1, 15))!;
        Assert.True(state.CarriedForward);
        Assert.Equal(15000m, state.Unemployment.WageBase);
    }

    [Fact]
    public void Engine_SouthDakotaPay_ShowsUnemploymentCrossingTheWageBase_AndNoStateOrProgramLines()
    {
        // Wages 2,000 biweekly, 14,000 of the 15,000 base used earlier: sui employer (15,000 - 14,000) x 0.0175 = 17.50.
        // Social Security 2,000 x 6.2% = 124.00; Medicare 2,000 x 1.45% = 29.00; FUTA 2,000 x 0.6% = 12.00.
        Employee employee = Employee("SD");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:SD", TaxableWages = 14000m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(Input(employee, UsTestEditions.Load("2026-07"), 2000m, yearToDate: ytd));

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:SD");
        Assert.Equal(1000m, sui.TaxableWages);
        Assert.Equal(17.50m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.Equal(124.00m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(29.00m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
        Assert.Equal(12.00m, Assert.Single(result.Taxes, t => t.Code == "futa").Employer);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("state:", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:", StringComparison.Ordinal));
    }
}
