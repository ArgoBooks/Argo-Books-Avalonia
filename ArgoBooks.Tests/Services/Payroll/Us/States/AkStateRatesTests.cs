using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

public class AkStateRatesTests
{
    private static UsStateRates Ak(string edition) => UsTestEditions.Load(edition).StateFor("AK", edition == "2026-07" ? new DateTime(2026, 7, 15) : new DateTime(2027, 1, 15))!;

    private static UsYearToDate Earlier(decimal sui) => new() { TaxableWages = new Dictionary<string, decimal> { ["sui:AK"] = sui } };

    [Fact]
    public void Figures_2026_WageBase54200_EmployerNew1Percent_Employee0Point5_NoIncomeTax_NoPrograms()
    {
        // Source: 2026 industry rates page (base $54,200, employer 1.00, employee 0.50) and the January 2026 newsletter (QR due April 30).
        UsStateRates ak = Ak("2026-07");
        Assert.False(ak.HasIncomeTax);
        Assert.Equal(54200m, ak.Unemployment.WageBase);
        Assert.Equal(0.01m, ak.Unemployment.NewEmployerRate);
        Assert.Equal(0.005m, ak.Unemployment.EmployeeRate);
        Assert.Equal("lastDayOfMonthAfterQuarter", ak.Unemployment.Due.Rule);
        Assert.Empty(ak.Programs);
        Assert.Empty(ak.Deposits);
        Assert.Equal(20, ak.NewHire.Days);
        Assert.False(ak.CarriedForward);
    }

    [Fact]
    public void Figures_2027_WageBase56900_FromFaqRow()
    {
        // Source: the FAQ's 2027 row ($56,900, employee 0.50%) and the 2027 industry rates page (employer 1.00).
        UsStateRates ak = Ak("2027-01");
        Assert.Equal(56900m, ak.Unemployment.WageBase);
        Assert.Equal(0.01m, ak.Unemployment.NewEmployerRate);
        Assert.Equal(0.005m, ak.Unemployment.EmployeeRate);
        Assert.False(ak.CarriedForward);
    }

    [Fact]
    public void Unemployment_2000Wages_NothingEarlier_Employer20Employee10()
    {
        // 2000 x 1.00% = 20.00; 2000 x 0.50% = 10.00.
        UsTaxLine line = UsUnemployment.Calculate(Ak("2026-07"), 2000m, new UsYearToDate(), null);
        Assert.Equal(20.00m, line.Employer);
        Assert.Equal(10.00m, line.Employee);
        Assert.Equal(2000m, line.TaxableWages);
    }

    [Fact]
    public void Unemployment_CrossingBase_53000Earlier_Only1200Taxable()
    {
        // 54,200 - 53,000 = 1,200 taxable; 1,200 x 1% = 12.00; 1,200 x 0.5% = 6.00.
        UsTaxLine line = UsUnemployment.Calculate(Ak("2026-07"), 2000m, Earlier(53000m), null);
        Assert.Equal(1200m, line.TaxableWages);
        Assert.Equal(12.00m, line.Employer);
        Assert.Equal(6.00m, line.Employee);
    }

    [Fact]
    public void Unemployment_AtBase_NothingCharged()
    {
        UsTaxLine line = UsUnemployment.Calculate(Ak("2026-07"), 2000m, Earlier(54200m), null);
        Assert.Equal(0m, line.TaxableWages);
        Assert.Equal(0m, line.Employer);
        Assert.Equal(0m, line.Employee);
    }

    [Fact]
    public void Unemployment_2027_CrossingBase_56000Earlier_Only900Taxable()
    {
        // 56,900 - 56,000 = 900; 900 x 1% = 9.00; 900 x 0.5% = 4.50.
        UsTaxLine line = UsUnemployment.Calculate(Ak("2027-01"), 2000m, Earlier(56000m), null);
        Assert.Equal(9.00m, line.Employer);
        Assert.Equal(4.50m, line.Employee);
    }

    [Fact]
    public void Unemployment_AssignedRate_2Point5Percent_UsesCompanyRate()
    {
        // 2000 x 2.5% = 50.00; the employee share stays 0.5% = 10.00.
        var account = new UsStateAccount { UnemploymentRate = 0.025m };
        UsTaxLine line = UsUnemployment.Calculate(Ak("2026-07"), 2000m, new UsYearToDate(), account);
        Assert.Equal(50.00m, line.Employer);
        Assert.Equal(10.00m, line.Employee);
    }

    [Fact]
    public void Engine_AlaskaEmployee_StateUnemploymentLine_NoStateIncomeTax_NoProgramLines()
    {
        // Biweekly 2000 pay with 53,000 earlier: sui line is 1,200 taxable, 12.00 employer, 6.00 employee; Alaska has no programs.
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        var employee = Employee("AK");
        UsPayResult result = new UsPayrollEngine().Calculate(Input(employee, rates, 2000m, yearToDate: Earlier(53000m)));
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:AK");
        Assert.Equal(12.00m, sui.Employer);
        Assert.Equal(6.00m, sui.Employee);
        Assert.Equal("sui:AK", sui.AgencyId);
        Assert.DoesNotContain(result.Taxes, t => t.Code == "state:AK" || t.Code.StartsWith("program:AK:"));
    }
}
