using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>Annual leave built each pay, the balance from recorded pays and unused leave paid out on leaving.</summary>
public class ZaLeaveTests
{
    private static ZaBceaRates Rates =>
        (ZaPayrollRateService.Shared.GetForDate(new DateTime(2026, 12, 24)) ?? throw new Xunit.Sdk.XunitException("No edition for 2026-12-24.")).Bcea;

    [Fact]
    public void AFiveDayWeekBuildsOneAndAQuarterDaysAMonth()
    {
        Assert.Equal(1.2500m, ZaLeave.BuiltPerPay(5m, 12, Rates));
    }

    [Fact]
    public void AFiveDayWeekBuildsAboutAQuarterOfADayAWeek()
    {
        Assert.Equal(0.2885m, ZaLeave.BuiltPerPay(5m, 52, Rates));
    }

    [Fact]
    public void AyeshasUnusedLeaveIsPaidAtHerMonthlyDayRate()
    {
        Assert.Equal(1_015.38m, Math.Round(ZaLeave.PayoutDayRate(22_000m, 5m), 2));
        Assert.Equal(6_600.00m, ZaLeave.Payout(6.5m, 22_000m, 5m));
    }

    [Fact]
    public void AyeshasBalanceIsHerStartingLeavePlusWhatTenPaysBuiltLessWhatSheTook()
    {
        Employee ayesha = Ayesha(ZaSampleStaff.Company());
        List<PayRunLine> lines = [.. Enumerable.Range(3, 10).Select(month => Line(ayesha, month == 7 ? 6m : month == 12 ? 2m : 0m))];

        Assert.Equal(5.25m, ZaLeave.Balance(ayesha, lines, new DateTime(2026, 12, 31)));
    }

    [Fact]
    public void AnotherEmployeesLinesDoNotCount()
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee ayesha = Ayesha(data);
        Employee thabo = data.Employees.Single(e => e.Name == "Thabo Nkosi");

        Assert.Equal(0.75m, ZaLeave.Balance(ayesha, [Line(thabo, 3m)], new DateTime(2026, 12, 31)));
    }

    [Fact]
    public void TheCompanysRecordedRunsGiveTheBalanceOnTheDay()
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee ayesha = Ayesha(data);
        for (int month = 3; month <= 12; month++)
            data.PayRuns.Add(Run($"PR-{month}", new DateTime(2026, month, 25), PayRunStatus.Approved, Line(ayesha, month == 7 ? 6m : month == 12 ? 2m : 0m)));

        Assert.Equal(5.25m, ZaLeave.Balance(data, ayesha, new DateTime(2026, 12, 31)));
        Assert.Equal(1.00m, ZaLeave.Balance(data, ayesha, new DateTime(2026, 7, 31)));
    }

    [Fact]
    public void DraftsAndAVoidedRunWithItsReversalLeaveTheBalanceAlone()
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee ayesha = Ayesha(data);
        data.PayRuns.Add(Run("PR-3", new DateTime(2026, 3, 25), PayRunStatus.Approved, Line(ayesha, 0m)));
        data.PayRuns.Add(Run("PR-DRAFT", new DateTime(2026, 4, 24), PayRunStatus.Draft, Line(ayesha, 0m)));
        data.PayRuns.Add(Run("PR-VOID", new DateTime(2026, 3, 25), PayRunStatus.Void, Line(ayesha, 1m)));
        PayRunLine reversal = Line(ayesha, -1m);
        reversal.Za!.LeaveBuilt = -reversal.Za.LeaveBuilt;
        PayRun reversing = Run("PR-REV", new DateTime(2026, 3, 25), PayRunStatus.Approved, reversal);
        reversing.VoidsPayRunId = "PR-VOID";
        data.PayRuns.Add(reversing);

        Assert.Equal(2.00m, ZaLeave.Balance(data, ayesha, new DateTime(2026, 4, 30)));
    }

    [Fact]
    public void PaysBeforeTheStartingBalanceDoNotCount()
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee ayesha = Ayesha(data);
        data.PayRuns.Add(Run("PR-OLD", new DateTime(2026, 2, 25), PayRunStatus.Approved, Line(ayesha, 0m)));
        data.PayRuns.Add(Run("PR-3", new DateTime(2026, 3, 25), PayRunStatus.Approved, Line(ayesha, 0m)));

        Assert.Equal(2.00m, ZaLeave.Balance(data, ayesha, new DateTime(2026, 3, 31)));
    }

    private static Employee Ayesha(CompanyData data) => data.Employees.Single(e => e.Name == "Ayesha Patel");

    private static PayRunLine Line(Employee employee, decimal leaveTaken) => new()
    {
        EmployeeId = employee.Id,
        EmployeeName = employee.Name,
        Za = new ZaPayLine { LeaveBuilt = ZaLeave.BuiltPerPay(5m, 12, Rates), LeaveTaken = leaveTaken },
    };

    private static PayRun Run(string id, DateTime payDate, PayRunStatus status, PayRunLine line) => new()
    {
        Id = id,
        PayDate = payDate,
        PeriodStart = new DateTime(payDate.Year, payDate.Month, 1),
        PeriodEnd = new DateTime(payDate.Year, payDate.Month, 1).AddMonths(1).AddDays(-1),
        Status = status,
        Lines = [line],
    };
}
