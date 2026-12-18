using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class UsPayrollSampleTests
{
    private static readonly SampleUsLocalAreas Areas = new();

    private static UsPayInput Input(Employee employee, decimal basePay) =>
        new(employee, new UsPayAmounts(basePay, 0m, 0m, 0m, 0m, 0m), new DateTime(2026, 8, 14), 26, null,
            new UsPayrollRateTable(), new UsYearToDate(), 0, 0m);

    [Fact]
    public void ZipWithOneAreaReturnsIt()
    {
        var found = Areas.ForZip("19103");
        Assert.Equal("PA-510101", Assert.Single(found).Id);
    }

    [Fact]
    public void ZipWithSeveralAreasReturnsAll()
    {
        Assert.Equal(3, Areas.ForZip("43017").Count);
    }

    [Fact]
    public void TexasHasNoStateForm()
    {
        Assert.False(UsStateForms.For("TX").HasIncomeTax);
    }

    [Fact]
    public void SampleCalculatorSplitsTaxes()
    {
        var employee = new Employee
        {
            Province = "CA",
            Us = new UsEmployee
            {
                Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 5, IsPercentOfGross = true }],
            },
        };

        var result = new SampleUsPayrollCalculator(Areas).Calculate(Input(employee, 2000m));

        Assert.Equal(2000m, result.GrossPay);
        Assert.Equal(190.00m, result.Taxes.Single(t => t.Code == "federal").Employee);
        var ss = result.Taxes.Single(t => t.Code == "social-security");
        Assert.Equal(124.00m, ss.Employee);
        Assert.Equal(124.00m, ss.Employer);
        Assert.Equal(29.00m, result.Taxes.Single(t => t.Code == "medicare").Employee);
        Assert.Equal(76.00m, result.Taxes.Single(t => t.Code == "state:CA").Employee);
        Assert.Equal(1481.00m, result.NetPay);
    }

    [Fact]
    public void PennsylvaniaTakesHigherLocalRate()
    {
        var employee = new Employee
        {
            Province = "PA",
            Us = new UsEmployee
            {
                HomeLocalAreaIds = ["PA-510101"],
                WorkLocalAreaIds = ["PA-461201"],
            },
        };

        var result = new SampleUsPayrollCalculator(Areas).Calculate(Input(employee, 2000m));

        var local = Assert.Single(result.Taxes, t => t.Code.StartsWith("local:"));
        Assert.Equal(75.00m, local.Employee);
    }
}
