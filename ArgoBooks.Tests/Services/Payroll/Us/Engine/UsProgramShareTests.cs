using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

/// <summary>Programs whose whole cost is a rate on each employee's wages, of which the owner chooses the part employees pay.</summary>
public class UsProgramShareTests
{
    private static UsTaxLine Program(string state, string code, decimal pay, UsStateAccount? account, int employees = 12)
    {
        var setup = new UsPayrollSetup();
        if (account != null)
        {
            setup.States.Add(account);
        }

        UsPayResult result = new UsPayrollEngine().Calculate(
            Input(Employee(state), UsTestEditions.Load("2026-07"), pay, setup: setup, employeeCount: employees));
        return Assert.Single(result.Taxes, t => t.Code == UsTaxCodes.Program(state, code));
    }

    private static UsStateAccount Share(string state, string code, decimal share, decimal? employerRate = null)
    {
        var account = new UsStateAccount { State = state, ProgramEmployeeShares = { [code] = share } };
        if (employerRate is { } rate)
        {
            account.ProgramEmployerRates[code] = rate;
        }

        return account;
    }

    [Fact]
    public void VermontEmployeesPayTheChosenPartOfTheChildCareContribution()
    {
        // GB-1326: 3,000 x 0.44% = 13.20, of which a quarter, 3.30, may come from the employee's wages.
        UsTaxLine line = Program("VT", "child-care", 3000m, Share("VT", "child-care", 0.25m));

        Assert.Equal(3.30m, line.Employee);
        Assert.Equal(9.90m, line.Employer);
    }

    [Fact]
    public void VermontCapsTheEmployeesPartAtAQuarter()
    {
        // A 40% choice is held to GB-1326's quarter: 3.30 of 13.20.
        Assert.Equal(3.30m, Program("VT", "child-care", 3000m, Share("VT", "child-care", 0.40m)).Employee);
    }

    [Fact]
    public void WithNoChoiceTheEmployerPaysTheWholeContribution()
    {
        UsTaxLine line = Program("VT", "child-care", 3000m, null);

        Assert.Equal(0m, line.Employee);
        Assert.Equal(13.20m, line.Employer);
    }

    [Fact]
    public void DelawareSplitsThePaidLeaveCostRatherThanAddingToIt()
    {
        // Employer guide: employees may pay up to 50% of the cost. 25 employees: 2,000 x 0.8% = 16.00, half each.
        UsTaxLine line = Program("DE", "paid-leave", 2000m, Share("DE", "paid-leave", 0.5m), employees: 25);

        Assert.Equal(8.00m, line.Employee);
        Assert.Equal(8.00m, line.Employer);
    }

    [Fact]
    public void DelawareSplitsTheRateTheStateAssignedTheCompany()
    {
        // Employer guide: parental leave alone is 0.32%, so employees pay up to 0.16%: 2,000 x 0.32% = 6.40, 3.20 each.
        UsTaxLine line = Program("DE", "paid-leave", 2000m, Share("DE", "paid-leave", 0.5m, employerRate: 0.0032m));

        Assert.Equal(3.20m, line.Employee);
        Assert.Equal(3.20m, line.Employer);
    }

    [Theory]
    [InlineData("2026-07", 10, 192.00)]
    [InlineData("2026-07", 24, 192.00)]
    [InlineData("2026-07", 25, 480.00)]
    [InlineData("2027-01", 15, 192.00)]
    [InlineData("2027-01", 25, 480.00)]
    public void DelawareEmployersOfTenToTwentyFourPayOnlyTheParentalLeaveRate(string fileId, int employees, double total)
    {
        // Employer guide: 10 to 24 employees provide only parental leave at 0.32%, so 60,000 x 0.32% = 192.00; 25 or more pay 0.8% = 480.00.
        UsPayResult result = new UsPayrollEngine().Calculate(Input(Employee("DE"), UsTestEditions.Load(fileId), 60000m,
            setup: new UsPayrollSetup(), employeeCount: employees) with { PayDate = fileId == "2027-01" ? new DateTime(2027, 1, 15) : PayDate });
        UsTaxLine line = Assert.Single(result.Taxes, t => t.Code == UsTaxCodes.Program("DE", "paid-leave"));

        Assert.Equal((decimal)total, line.Employer + line.Employee);
    }

    [Fact]
    public void ADelawareEmployerUnderTenEmployeesOwesNoPaidLeave()
    {
        UsTaxLine line = Program("DE", "paid-leave", 2000m, Share("DE", "paid-leave", 0.5m), employees: 9);

        Assert.Equal(0m, line.Employee);
        Assert.Equal(0m, line.Employer);
    }

    [Fact]
    public void MinnesotaEmployeesPayHalfThePaidLeavePremiumUntilTheOwnerChoosesLess()
    {
        // Minn. Stat. 268B.14: the premium is 0.88%, and employers may take up to half from wages: 2,000 x 0.88% = 17.60, 8.80 each.
        UsTaxLine line = Program("MN", "PL", 2000m, null);

        Assert.Equal(8.80m, line.Employee);
        Assert.Equal(8.80m, line.Employer);
    }

    [Fact]
    public void AMinnesotaOwnerCanCoverMoreOfThePaidLeavePremium()
    {
        // A quarter of 17.60 is 4.40 from the employee, leaving 13.20 for the employer.
        UsTaxLine line = Program("MN", "PL", 2000m, Share("MN", "PL", 0.25m));

        Assert.Equal(4.40m, line.Employee);
        Assert.Equal(13.20m, line.Employer);
    }

    [Theory]
    [InlineData("2026-07", "VT", "2026-07-15", 0.25)]
    [InlineData("2027-01", "VT", "2027-01-15", 0.25)]
    [InlineData("2026-07", "DE", "2026-07-15", 0.5)]
    [InlineData("2027-01", "DE", "2027-01-15", 0.5)]
    [InlineData("2026-07", "MN", "2026-07-15", 0.5)]
    [InlineData("2027-01", "MN", "2027-01-15", 0.5)]
    public void TheEditionsGiveTheLargestEmployeeShareAndNoTypedAmount(string fileId, string state, string date, double share)
    {
        UsProgramRates program = Assert.Single(UsTestEditions.Load(fileId).StateFor(state, DateTime.Parse(date))!.Programs);

        Assert.Equal((decimal)share, program.EmployeeMaxShare);
        Assert.False(program.OwnerTyped);
    }
}
