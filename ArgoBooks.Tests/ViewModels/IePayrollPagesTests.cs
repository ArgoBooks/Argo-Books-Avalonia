using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Irish Pay Runs and Employees pages (design IE1): the cards in euro, each run's row and status with Revenue, the teaser without the plan, and the staff table.</summary>
public class IePayrollPagesTests : ModalViewModelTestBase
{
    private static PayrollReleaseScope IrelandOn() => new(ireland: true);

    private PayRunsPageViewModel PayRuns(bool hasPayroll = true)
    {
        var page = new PayRunsPageViewModel { HasPayroll = hasPayroll, IeAsOf = IeSampleCompany.AsOf };
        page.Load();
        return page;
    }

    [Fact]
    public void TheCardsShowTheYearsRunsWhatRevenueIsOwedAndTodaysMyFutureFund()
    {
        using var release = IrelandOn();
        IeSampleCompany.Fill(Company);
        PayRunsPageViewModel page = PayRuns();
        try
        {
            Assert.True(page.IsIreland);
            Assert.False(page.ShowTeaser);
            Assert.Equal(6, page.ApprovedCount);
            Assert.Equal("€19,476.36", page.YearToDateGross);
            Assert.Equal("€5,020.13", page.OwedToRevenue);
            Assert.Equal("January, by 23 Feb on ROS", page.OwedToRevenueFor);
            Assert.Equal("€46.38", page.MyFutureFundToday);
            Assert.Equal("Upload and pay by 18:30", page.MyFutureFundFor);
        }
        finally
        {
            page.Cleanup();
        }
    }

    [Fact]
    public void EachRunShowsItsPeriodWhatGoesToRevenueAndWhereItStandsWithRevenue()
    {
        using var release = IrelandOn();
        IeSampleCompany.Fill(Company);
        PayRunsPageViewModel page = PayRuns();
        try
        {
            Assert.Equal(["PR-IE-6", "PR-IE-5", "PR-IE-4", "PR-IE-3", "PR-IE-2", "PR-IE-1"], page.PayRuns.Select(r => r.Id));

            PayRunDisplayItem monthly = page.PayRuns[0];
            Assert.Equal("29/01/2027", monthly.PayDate);
            Assert.Equal("Monthly, January", monthly.Run);
            Assert.Equal("3", monthly.Employees);
            Assert.Equal("11,230.36", monthly.Gross);
            Assert.Equal("8,015.57", monthly.Net);
            Assert.Equal("3,313.36", monthly.ToRevenue);
            Assert.Equal("Approved, not sent yet", monthly.Status);
            Assert.False(monthly.IsAccepted);

            PayRunDisplayItem week5 = page.PayRuns[1];
            Assert.Equal("Weekly, week 5", week5.Run);
            Assert.Equal("1,918.00", week5.Gross);
            Assert.Equal("1,658.06", week5.Net);
            Assert.Equal("426.87", week5.ToRevenue);

            PayRunDisplayItem week4 = page.PayRuns[2];
            Assert.Equal("22/01/2027", week4.PayDate);
            Assert.Equal("1,403.26", week4.Net);
            Assert.Equal("319.97", week4.ToRevenue);
            Assert.Equal("Accepted by Revenue", week4.Status);
            Assert.True(week4.IsAccepted);
            Assert.True(week4.IsApproved);
        }
        finally
        {
            page.Cleanup();
        }
    }

    [Theory]
    [InlineData(IeSubmissionStatus.SentNoResponse, "Sent, response not imported", false)]
    [InlineData(IeSubmissionStatus.CompletedWithWarnings, "Accepted with warnings", true)]
    [InlineData(IeSubmissionStatus.CompletedWithErrors, "Revenue refused some payslips", true)]
    [InlineData(IeSubmissionStatus.Deleted, "Deleted from Revenue", false)]
    public void ARunsStatusFollowsItsLatestSubmission(IeSubmissionStatus status, string text, bool canCorrect)
    {
        using var release = IrelandOn();
        IeSampleCompany.Fill(Company);
        Company.IePayrollFilings!.Submissions.Add(new IeSubmission
        {
            RunId = "PR-IE-4", SubmissionId = "S4b", MadeAt = new DateTime(2027, 1, 25), Status = status,
        });
        Company.IePayrollFilings.Submissions.RemoveAll(s => s.SubmissionId == "S4");
        PayRunsPageViewModel page = PayRuns();
        try
        {
            PayRunDisplayItem week4 = page.PayRuns.Single(r => r.Id == "PR-IE-4");
            Assert.Equal(text, week4.Status);
            Assert.Equal(canCorrect, week4.IsAccepted);
        }
        finally
        {
            page.Cleanup();
        }
    }

    [Theory]
    [InlineData(IePayRevenue.VariableDirectDebit, "January, collected 24 Feb")]
    [InlineData(IePayRevenue.Quarterly, "January, by 23 Apr on ROS")]
    public void TheDueDateFollowsHowRevenueIsPaid(IePayRevenue payRevenue, string expected)
    {
        using var release = IrelandOn();
        IeSampleCompany.Fill(Company);
        Company.Settings.Company.IePayroll!.PayRevenue = payRevenue;
        PayRunsPageViewModel page = PayRuns();
        try
        {
            Assert.Equal(expected, page.OwedToRevenueFor);
        }
        finally
        {
            page.Cleanup();
        }
    }

    [Fact]
    public void PayingRevenueAndNaersaClearsTheCards()
    {
        using var release = IrelandOn();
        IeSampleCompany.Fill(Company);
        var revenue = new Expense { Id = "EXP-REV", Date = IeSampleCompany.AsOf };
        var naersa = new Expense { Id = "EXP-MFF", Date = IeSampleCompany.AsOf };
        Company.Expenses.Add(revenue);
        Company.Expenses.Add(naersa);
        foreach (PayRun run in Company.PayRuns)
        {
            run.IeRemittanceExpenseIds = new Dictionary<string, string> { [IeAgencies.Revenue] = revenue.Id, [IeAgencies.Naersa] = naersa.Id };
        }

        PayRunsPageViewModel page = PayRuns();
        try
        {
            Assert.Equal("€0.00", page.OwedToRevenue);
            Assert.Equal("Nothing owed", page.OwedToRevenueFor);
            Assert.Equal("€0.00", page.MyFutureFundToday);
            Assert.Equal("Nothing due today", page.MyFutureFundFor);
        }
        finally
        {
            page.Cleanup();
        }
    }

    [Fact]
    public void WithoutThePlanAndNoRunsTheTeaserShowsTheSampleBakery()
    {
        using var release = IrelandOn();
        IeSampleCompany.Fill(Company, withRuns: false);
        PayRunsPageViewModel page = PayRuns(hasPayroll: false);
        try
        {
            Assert.True(page.ShowTeaser);
            Assert.Equal(6, page.ApprovedCount);
            Assert.Equal("€19,476.36", page.YearToDateGross);
            Assert.Equal("€5,020.13", page.OwedToRevenue);
            Assert.Equal("January, by 23 Feb on ROS", page.OwedToRevenueFor);
            Assert.Equal("€46.38", page.MyFutureFundToday);
            Assert.Equal(6, page.PayRuns.Count);
            Assert.All(page.PayRuns, r => Assert.Equal("Sample", r.Status));
            Assert.Equal("Monthly, January", page.PayRuns[0].Run);
            Assert.Equal("Weekly, week 5", page.PayRuns[1].Run);
            Assert.Equal("22/01/2027", page.PayRuns[2].PayDate);
            Assert.Equal("Weekly, week 1", page.PayRuns[5].Run);
            Assert.Equal("1,403.25", page.PayRuns[5].Net);
        }
        finally
        {
            page.Cleanup();
        }
    }

    [Fact]
    public void WithoutThePlanPastRunsStayListedUnderTheBanner()
    {
        using var release = IrelandOn();
        IeSampleCompany.Fill(Company);
        PayRunsPageViewModel page = PayRuns(hasPayroll: false);
        try
        {
            Assert.False(page.ShowTeaser);
            Assert.True(page.ShowPayrollUpgradePrompt);
            Assert.Equal(6, page.PayRuns.Count);
            Assert.Equal("Approved, not sent yet", page.PayRuns[0].Status);
        }
        finally
        {
            page.Cleanup();
        }
    }

    [Fact]
    public void TheEmployeesPageMasksThePpsnAndShowsEachPersonsPayForTheirFrequency()
    {
        using var release = IrelandOn();
        IeSampleCompany.Fill(Company, withRuns: false);
        DateTime lastDay = DateTime.Today.AddDays(30);
        Employee tomas = Company.Employees.Single(e => e.Id == "EMP-TOMAS");
        tomas.Ie!.Leaving!.LastDay = lastDay;
        var page = new EmployeesPageViewModel { HasPayroll = true };
        try
        {
            page.Load();
            EmployeeDisplayItem Row(string id) => page.Employees.Single(e => e.Id == id);

            Assert.True(page.IsIreland);
            Assert.Equal(6, page.ActiveCount);
            Assert.Equal("€18,605.34", page.MonthlyPayroll);

            EmployeeDisplayItem siobhan = Row("EMP-SIOBHAN");
            Assert.Equal("Baker", siobhan.Job);
            Assert.Equal("*****03F", siobhan.Ppsn);
            Assert.Equal("Weekly", siobhan.Frequency);
            Assert.Equal("€650.00 a week", siobhan.PayRate);
            Assert.Equal("Active", siobhan.Status);

            Assert.Equal("€5,000.00 a month", Row("EMP-AOIFE").PayRate);
            Assert.Equal("Monthly", Row("EMP-AOIFE").Frequency);
            Assert.Equal("€15.50 an hour", Row("EMP-DARRAGH").PayRate);
            Assert.Equal("€3,000.00 a month", Row("EMP-NIAMH").PayRate);
            Assert.Equal("None", Row("EMP-NIAMH").Ppsn);
            Assert.Equal("Leaving " + lastDay.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture), Row("EMP-TOMAS").Status);
        }
        finally
        {
            page.Cleanup();
        }
    }

    [Fact]
    public void AFortnightlyOrFourWeeklyEmployeeIsShownByIrelandsNames()
    {
        using var release = IrelandOn();
        IeSampleCompany.Fill(Company, withRuns: false);
        Employee siobhan = Company.Employees.Single(e => e.Id == "EMP-SIOBHAN");
        siobhan.PayFrequency = PayFrequency.Biweekly;
        Employee tomas = Company.Employees.Single(e => e.Id == "EMP-TOMAS");
        tomas.PayFrequency = PayFrequency.FourWeekly;
        var page = new EmployeesPageViewModel { HasPayroll = true };
        try
        {
            page.Load();

            EmployeeDisplayItem row = page.Employees.Single(e => e.Id == "EMP-SIOBHAN");
            Assert.Equal("Fortnightly", row.Frequency);
            Assert.Equal("€1,300.00 a fortnight", row.PayRate);
            Assert.Equal("€2,240.00 every four weeks", page.Employees.Single(e => e.Id == "EMP-TOMAS").PayRate);
        }
        finally
        {
            page.Cleanup();
        }
    }
}
