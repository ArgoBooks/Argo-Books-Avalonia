using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>The Irish service drafts a run for one frequency's staff, and its void reverses each line's Irish figures in order.</summary>
public class IePayrollServiceContractTests
{
    private static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Ireland";
        data.Employees.Add(new Employee { Id = "EMP-001", Name = "Siobhán Walsh", PayFrequency = PayFrequency.Weekly, Ie = new IeEmployee { Ppsn = "0000003F", EmploymentId = "4" } });
        data.Employees.Add(new Employee { Id = "EMP-002", Name = "Cian Murphy", PayFrequency = PayFrequency.Monthly, Ie = new IeEmployee { Ppsn = "0000002D", EmploymentId = "2" } });
        data.Employees.Add(new Employee { Id = "EMP-003", Name = "Tomás Byrne", PayFrequency = PayFrequency.Weekly, IsArchived = true, Ie = new IeEmployee { Ppsn = "1234567T", EmploymentId = "5" } });
        return data;
    }

    [Fact]
    public void ADraft_HoldsTheFrequencysStaffWithAnIrishLine()
    {
        var service = new IePayrollService();

        PayRun draft = service.CreateDraft(Company(), PayFrequency.Weekly, new DateTime(2027, 1, 29))!;

        PayRunLine line = Assert.Single(draft.Lines);
        Assert.Equal("EMP-001", line.EmployeeId);
        Assert.Equal(52, line.PayPeriodsPerYear);
        Assert.Equal(PayFrequency.Weekly, line.Ie!.Frequency);
        Assert.Equal(PayRunStatus.Draft, draft.Status);
        Assert.All(service.Notes, n => Assert.Contains(n.EmployeeId, new[] { "EMP-001", string.Empty }));
    }

    [Fact]
    public void ANewLine_TakesTheEmployeesFrequency()
    {
        PayRunLine line = IePayrollService.NewLine(new Employee { Id = "EMP-009", Name = "Niamh Kelly", PayFrequency = PayFrequency.FourWeekly });

        Assert.Equal(13, line.PayPeriodsPerYear);
        Assert.Equal(PayFrequency.FourWeekly, line.Ie!.Frequency);
    }

    [Fact]
    public void AVoid_NegatesEachLinesIrishFiguresInOrder()
    {
        CompanyData data = Company();
        var run = new PayRun
        {
            Id = "PR-0001",
            PayDate = new DateTime(2027, 1, 29),
            Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine { EmployeeId = "EMP-001", GrossPay = 650m, NetPay = 553.50m, Ie = new IePayLine { GrossPay = 650m, NetPay = 553.50m, PeriodNumber = 5 } },
                new PayRunLine { EmployeeId = "EMP-003", GrossPay = 896m, NetPay = 744.05m, Ie = new IePayLine { GrossPay = 896m, NetPay = 744.05m, PeriodNumber = 5, IsFinal = true } },
            ],
        };
        data.PayRuns.Add(run);

        PayRun reversal = new IePayrollService().Void(data, run)!;

        Assert.Equal(run.Id, reversal.VoidsPayRunId);
        Assert.Equal((-650m, -553.50m, 5), (reversal.Lines[0].Ie!.GrossPay, reversal.Lines[0].Ie!.NetPay, reversal.Lines[0].Ie!.PeriodNumber));
        Assert.Equal((-896m, true), (reversal.Lines[1].Ie!.GrossPay, reversal.Lines[1].Ie!.IsFinal));
        Assert.False(IePayrollService.Stands(reversal));
    }

    [Fact]
    public void AVoid_OfADraft_IsRefused()
    {
        CompanyData data = Company();
        var draft = new PayRun { Id = "PR-0001", Status = PayRunStatus.Draft };

        Assert.Null(new IePayrollService().Void(data, draft));
    }

    [Fact]
    public void AFinalRun_NeedsALeaving()
    {
        CompanyData data = Company();
        Employee tomas = data.Employees.Single(e => e.Id == "EMP-003");
        var service = new IePayrollService();

        Assert.Null(service.CreateFinalRun(data, tomas, new DateTime(2027, 1, 29)));

        tomas.Ie!.Leaving = new IeLeaving { LastDay = new DateTime(2027, 1, 29), Reason = IeLeavingReason.Resigned, UntakenLeaveDays = 3m };
        PayRun final = service.CreateFinalRun(data, tomas, new DateTime(2027, 1, 29))!;

        Assert.True(Assert.Single(final.Lines).Ie!.IsFinal);
    }
}
