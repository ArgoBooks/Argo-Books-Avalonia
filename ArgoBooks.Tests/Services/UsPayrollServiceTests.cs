using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class UsPayrollServiceTests
{
    private static readonly DateTime PayDate = new(2026, 8, 14);

    private static CompanyData DataWithEmployee(Employee? employee = null)
    {
        var data = new CompanyData();
        data.Employees.Add(employee ?? new Employee
        {
            Id = "EMP-001",
            Name = "Casey Jones",
            Province = "CA",
            PayType = PayType.Salary,
            PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly,
            Us = new UsEmployee
            {
                Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 5m, IsPercentOfGross = true }],
                SickLeave = new UsSickLeave { Mode = UsSickAccrual.PerPayPeriod, HoursEarned = 2m },
            },
        });
        return data;
    }

    private static PayRun Draft(CompanyData data) =>
        new UsPayrollService().CreateDraft(data, PayDate, PayDate.AddDays(-13), PayDate)!;

    [Fact]
    public void UsDraftHasTaxLinesPerEmployee()
    {
        var run = Draft(DataWithEmployee());

        var line = Assert.Single(run.Lines);
        Assert.Equal("US-SAMPLE", run.RateEditionId);
        Assert.NotNull(line.Us);
        Assert.Equal(
            ["federal", "social-security", "medicare", "futa", "state:CA", "sui:CA"],
            line.Us!.Taxes.Select(t => t.Code).ToArray());
        Assert.Equal(2000m, line.GrossPay);
        Assert.True(line.NetPay > 0m && line.NetPay < line.GrossPay);
    }

    [Fact]
    public void HourlyOvertimeAndSickHoursFeedGross()
    {
        var data = DataWithEmployee(new Employee
        {
            Id = "EMP-001", Name = "Hal", Province = "TX", PayType = PayType.Hourly, PayRate = 20m,
            PayFrequency = PayFrequency.Biweekly, Us = new UsEmployee(),
        });
        var service = new UsPayrollService();
        var run = service.CreateDraft(data, PayDate, PayDate.AddDays(-13), PayDate)!;
        var line = run.Lines[0];
        line.HoursWorked = 70m;
        line.Us!.OvertimeHours = 10m;
        line.Us.SickHours = 4m;

        service.Recalculate(data, run);

        Assert.Equal(1400m + 300m + 80m, line.GrossPay);
    }

    [Fact]
    public void ApproveRecordsWageExpenseAtNetPay()
    {
        var data = DataWithEmployee();
        var service = new UsPayrollService();
        var run = Draft(data);
        var net = run.Lines[0].NetPay;

        var expenses = service.ApproveAndRecord(data, run);

        Assert.Equal(PayRunStatus.Approved, run.Status);
        var expense = Assert.Single(expenses);
        Assert.Equal(net, expense.Total);
        Assert.Equal(expense.Id, run.Lines[0].ExpenseId);
    }

    [Fact]
    public void SickBalanceIsCappedAndCarriesForward()
    {
        var data = DataWithEmployee();
        data.Employees[0].Us!.SickLeave = new UsSickLeave
        {
            Mode = UsSickAccrual.PerPayPeriod, HoursEarned = 2m, Cap = 3m, OpeningBalance = 2m,
        };
        var service = new UsPayrollService();
        var run = Draft(data);

        Assert.Equal(3m, run.Lines[0].Us!.SickBalanceAfter);
    }

    [Fact]
    public void SickCapAppliesAtEveryRun()
    {
        var data = DataWithEmployee(new Employee
        {
            Id = "EMP-001", Name = "Hal", Province = "TX", PayType = PayType.Hourly, PayRate = 20m,
            PayFrequency = PayFrequency.Biweekly,
            Us = new UsEmployee
            {
                SickLeave = new UsSickLeave { Mode = UsSickAccrual.PerPayPeriod, HoursEarned = 2m, Cap = 3m, OpeningBalance = 2m },
            },
        });
        var service = new UsPayrollService();
        var first = service.CreateDraft(data, PayDate, PayDate.AddDays(-13), PayDate)!;
        data.PayRuns.Add(first);
        Assert.Equal(3m, first.Lines[0].Us!.SickBalanceAfter);
        service.ApproveAndRecord(data, first);

        var second = service.CreateDraft(data, PayDate.AddDays(14), PayDate.AddDays(1), PayDate.AddDays(14))!;
        second.Lines[0].Us!.SickHours = 3m;
        service.Recalculate(data, second);

        Assert.Equal(2m, second.Lines[0].Us!.SickBalanceAfter);
    }

    [Fact]
    public void SalariedSickHoursLowerTheBalanceNotThePay()
    {
        var data = DataWithEmployee();
        data.Employees[0].Us!.SickLeave = new UsSickLeave { Mode = UsSickAccrual.PerPayPeriod, HoursEarned = 2m, OpeningBalance = 10m };
        var service = new UsPayrollService();
        var run = Draft(data);
        var line = run.Lines[0];
        var (gross, net) = (line.GrossPay, line.NetPay);

        line.Us!.SickHours = 8m;
        service.Recalculate(data, run);

        Assert.Equal(8m, line.Us.SickHours);
        Assert.Equal(0m, line.Us.SickPay);
        Assert.Equal(gross, line.GrossPay);
        Assert.Equal(net, line.NetPay);
        Assert.Equal(10m + 2m - 8m, line.Us.SickBalanceAfter);
    }

    [Fact]
    public void SalariedAccruesOnFortyHoursAWeek()
    {
        var data = DataWithEmployee();
        data.Employees[0].Us!.SickLeave = new UsSickLeave { Mode = UsSickAccrual.PerHoursWorked, HoursEarned = 1m, PerHoursWorked = 40m };

        var run = Draft(data);

        // Biweekly is 80 hours at 40 a week, so one hour per 40 worked earns 2.
        Assert.Equal(2m, run.Lines[0].Us!.SickHoursEarned);
    }

    [Fact]
    public void VoidReversesUsLines()
    {
        var data = DataWithEmployee();
        var service = new UsPayrollService();
        var run = Draft(data);
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);

        var reversal = service.Void(data, run)!;

        var original = run.Lines[0].Us!;
        var reversed = reversal.Lines[0].Us!;
        Assert.Equal(PayRunStatus.Void, run.Status);
        Assert.Equal(original.Taxes.Select(t => -t.Employee), reversed.Taxes.Select(t => t.Employee));
        Assert.Equal(original.Taxes.Select(t => -t.Employer), reversed.Taxes.Select(t => t.Employer));
        Assert.Equal(original.Deductions.Select(d => -d.Amount), reversed.Deductions.Select(d => d.Amount));
        Assert.Equal(-original.SickHoursEarned, reversed.SickHoursEarned);
        Assert.Equal(-original.SickHours, reversed.SickHours);
        Assert.Equal(0m, reversed.SickBalanceAfter);
        Assert.Equal(-run.Lines[0].NetPay, reversal.Lines[0].NetPay);
        Assert.Empty(data.Expenses);
    }
}
