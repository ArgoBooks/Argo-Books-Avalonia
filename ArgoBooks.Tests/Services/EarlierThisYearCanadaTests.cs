using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Canadian payroll counting pay from before the business used Argo Books. Expected values are
/// hand arithmetic: earlier amounts add to the year's totals, and a maximum leaves only the gap.
/// </summary>
public class EarlierThisYearCanadaTests
{
    private static readonly DateTime PayDate = new(2026, 8, 14);

    private static readonly PayrollRateTable Rates = new PayrollRateService().GetForDate(PayDate)!;

    private static Employee Person(string province = "AB") => new()
    {
        Id = "EMP-001",
        Name = "Test Person",
        Sin = "046454286",
        Province = province,
        PayType = PayType.Salary,
        PayRate = 52000m,
        PayFrequency = PayFrequency.Biweekly,
        StartDate = new DateTime(2025, 3, 1),
    };

    private static CompanyData Data(Employee employee)
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Test Company";
        data.Employees.Add(employee);
        return data;
    }

    private static EarlierThisYear Earlier(decimal gross = 10000m, decimal cpp = 0m, decimal ei = 0m) => new()
    {
        Year = 2026,
        PaidThrough = new DateTime(2026, 6, 30),
        GrossPay = gross,
        PensionableEarnings = gross,
        InsurableEarnings = gross,
        Cpp = cpp,
        Ei = ei,
        FederalTax = 1000m,
        ProvincialTax = 500m,
    };

    private static PayRun Draft(CompanyData data)
    {
        PayRun run = new PayrollService().CreateDraft(data, PayDate, PayDate.AddDays(-13), PayDate)!;
        new PayrollService().Recalculate(data, run);
        return run;
    }

    // CPP is capped at the year's maximum, so earlier CPP of max - 10 leaves exactly 10.00.
    [Fact]
    public void Cpp_StopsAtTheMaximum_CountingEarlierCpp()
    {
        CompanyData data = Data(Person());
        data.Employees[0].EarlierThisYear = Earlier(cpp: Rates.Cpp.MaxContributionEmployee - 10m);

        Assert.Equal(10m, Draft(data).Lines[0].CppEmployee);
    }

    // EI is capped at the year's maximum, so earlier EI of max - 5 leaves exactly 5.00.
    [Fact]
    public void Ei_StopsAtTheMaximum_CountingEarlierEi()
    {
        CompanyData data = Data(Person());
        data.Employees[0].EarlierThisYear = Earlier(ei: Rates.Ei.MaxPremiumEmployee - 5m);

        Assert.Equal(5m, Draft(data).Lines[0].EiEmployee);
    }

    // Earlier CPP at the maximum leaves nothing to withhold.
    [Fact]
    public void Cpp_IsNil_WhenEarlierCppIsTheMaximum()
    {
        CompanyData data = Data(Person());
        data.Employees[0].EarlierThisYear = Earlier(cpp: Rates.Cpp.MaxContributionEmployee);

        Assert.Equal(0m, Draft(data).Lines[0].CppEmployee);
    }

    // 10,000 earlier plus 2,000 paid is 12,000; the earlier figures are counted once.
    [Fact]
    public void YearToDate_AddsEarlierAmounts()
    {
        CompanyData data = Data(Person());
        data.Employees[0].EarlierThisYear = Earlier(cpp: 400m, ei: 150m);
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001", PayDate = new DateTime(2026, 7, 31), Status = PayRunStatus.Approved,
            Lines = { new PayRunLine { EmployeeId = "EMP-001", GrossPay = 2000m, CppEmployee = 100m, EiEmployee = 30m } },
        });

        PayrollYearToDate ytd = new PayrollService().YearToDateFor(data, "EMP-001", new PayRun { Id = "NEW", PayDate = PayDate });

        Assert.Equal(12000m, ytd.GrossPay);
        Assert.Equal(12000m, ytd.PensionableEarnings);
        Assert.Equal(12000m, ytd.InsurableEarnings);
        Assert.Equal(500m, ytd.CppEmployee);
        Assert.Equal(180m, ytd.EiEmployee);
    }

    // Amounts entered for another year say nothing about this one.
    [Fact]
    public void YearToDate_IgnoresEarlierAmountsFromAnotherYear()
    {
        CompanyData data = Data(Person());
        data.Employees[0].EarlierThisYear = Earlier(cpp: 400m);
        data.Employees[0].EarlierThisYear!.Year = 2025;

        PayrollYearToDate ytd = new PayrollService().YearToDateFor(data, "EMP-001", new PayRun { Id = "NEW", PayDate = PayDate });

        Assert.Equal(0m, ytd.GrossPay);
        Assert.Equal(0m, ytd.CppEmployee);
    }

    // Box 14 is 10,000 earlier plus 4,000 in two runs; box 22 is 1,000 + 500 earlier plus 300 + 200 in runs.
    [Fact]
    public void T4_IncludesEarlierAmounts()
    {
        CompanyData data = Data(Person());
        data.Employees[0].EarlierThisYear = Earlier(cpp: 400m, ei: 150m);
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001", PayDate = new DateTime(2026, 7, 31), Status = PayRunStatus.Approved,
            Lines = { new PayRunLine { EmployeeId = "EMP-001", Province = "AB", GrossPay = 4000m, CppEmployee = 200m, EiEmployee = 60m, FederalTax = 300m, ProvincialTax = 200m } },
        });

        T4Slip slip = new T4Service().Build(data, 2026).Slips.Single();

        Assert.Equal(14000m, slip.EmploymentIncome);
        Assert.Equal(600m, slip.CppContributions);
        Assert.Equal(210m, slip.EiPremiums);
        Assert.Equal(2000m, slip.IncomeTaxDeducted);
        Assert.Equal(14000m, slip.PensionableEarnings);
        Assert.Equal(14000m, slip.InsurableEarnings);
    }

    // An employee who was only paid before Argo Books still gets a slip from the earlier amounts.
    [Fact]
    public void T4_HasASlip_ForAnEmployeeWithOnlyEarlierAmounts()
    {
        CompanyData data = Data(Person());
        data.Employees[0].EarlierThisYear = Earlier();

        T4Slip slip = new T4Service().Build(data, 2026).Slips.Single();

        Assert.Equal(10000m, slip.EmploymentIncome);
        Assert.Equal("AB", slip.ProvinceOfEmployment);
    }

    // Quebec slip: 10,000 earlier + 3,000 paid = 13,000; Quebec tax in box E is the 500 earlier plus 150 paid.
    [Fact]
    public void Rl1_IncludesEarlierAmounts()
    {
        CompanyData data = Data(Person("QC"));
        data.Employees[0].EarlierThisYear = Earlier(cpp: 400m, ei: 100m);
        data.Employees[0].EarlierThisYear!.Qpip = 50m;
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001", PayDate = new DateTime(2026, 7, 31), Status = PayRunStatus.Approved,
            Lines = { new PayRunLine { EmployeeId = "EMP-001", Province = "QC", GrossPay = 3000m, CppEmployee = 150m, EiEmployee = 40m, QpipEmployee = 15m, ProvincialTax = 150m } },
        });

        Rl1Slip slip = new Rl1Service().Build(data, 2026).Slips.Single();

        Assert.Equal(13000m, slip.EmploymentIncome);
        Assert.Equal(550m, slip.QppContribution);
        Assert.Equal(140m, slip.EiPremium);
        Assert.Equal(65m, slip.QpipPremium);
        Assert.Equal(650m, slip.QuebecIncomeTax);
        Assert.Equal(13000m, slip.QppPensionableSalary);
    }

    private static readonly DateTime PeriodStart = new(2026, 8, 1);

    private static PayRun Paid(string id, DateTime payDate, PayRunStatus status = PayRunStatus.Approved, string? voids = null) => new()
    {
        Id = id, PayDate = payDate, PeriodStart = payDate.AddDays(-13), PeriodEnd = payDate, Status = status, VoidsPayRunId = voids,
        Lines = { new PayRunLine { EmployeeId = "EMP-001", GrossPay = voids == null ? 2000m : -2000m } },
    };

    // The reminder shows for an employee with time this year before the period, no pay this year and no earlier amounts, and goes once either exists.
    [Fact]
    public void Reminder_AppearsThenDisappears()
    {
        CompanyData data = Data(Person());
        Employee employee = data.Employees[0];
        var payroll = new PayrollService();

        Assert.True(payroll.NeedsEarlierPayReminder(data, employee, PeriodStart, PayDate));

        employee.EarlierThisYear = Earlier();
        Assert.False(payroll.NeedsEarlierPayReminder(data, employee, PeriodStart, PayDate));

        employee.EarlierThisYear = null;
        data.PayRuns.Add(Paid("PR-0001", new DateTime(2026, 2, 6)));
        Assert.False(payroll.NeedsEarlierPayReminder(data, employee, PeriodStart, PayDate));
    }

    [Fact]
    public void Reminder_Appears_ForSomeoneHiredThisYearBeforeThePeriod()
    {
        CompanyData data = Data(Person());
        data.Employees[0].StartDate = new DateTime(2026, 1, 5);

        Assert.True(new PayrollService().NeedsEarlierPayReminder(data, data.Employees[0], PeriodStart, PayDate));
    }

    [Fact]
    public void Reminder_IsSkipped_WhenThePeriodStartsOnTheirFirstDay()
    {
        CompanyData data = Data(Person());
        data.Employees[0].StartDate = PeriodStart;

        Assert.False(new PayrollService().NeedsEarlierPayReminder(data, data.Employees[0], PeriodStart, PayDate));
    }

    [Theory]
    [InlineData("2026-01-01", "2026-01-16")]
    [InlineData("2025-12-20", "2026-01-09")]
    public void Reminder_IsSkipped_OnTheYearsFirstPayPeriod(string periodStart, string payDate)
    {
        CompanyData data = Data(Person());

        Assert.False(new PayrollService().NeedsEarlierPayReminder(data, data.Employees[0], DateTime.Parse(periodStart), DateTime.Parse(payDate)));
    }

    [Fact]
    public void Reminder_Appears_WhenTheirOnlyPayThisYearWasVoided()
    {
        CompanyData data = Data(Person());
        data.PayRuns.Add(Paid("PR-0001", new DateTime(2026, 2, 6), PayRunStatus.Void));
        data.PayRuns.Add(Paid("PR-0002", new DateTime(2026, 2, 6), voids: "PR-0001"));

        Assert.True(new PayrollService().NeedsEarlierPayReminder(data, data.Employees[0], PeriodStart, PayDate));
    }

    [Fact]
    public void Reminder_IsSkipped_WithNoStartDate()
    {
        CompanyData data = Data(Person());
        data.Employees[0].StartDate = null;

        Assert.False(new PayrollService().NeedsEarlierPayReminder(data, data.Employees[0], PeriodStart, PayDate));
    }

    // Earlier amounts for last year do not stand in for this year's.
    [Fact]
    public void Reminder_Appears_WhenEarlierAmountsAreForAnotherYear()
    {
        CompanyData data = Data(Person());
        data.Employees[0].EarlierThisYear = Earlier();
        data.Employees[0].EarlierThisYear!.Year = 2025;

        Assert.True(new PayrollService().NeedsEarlierPayReminder(data, data.Employees[0], PeriodStart, PayDate));
    }
}
