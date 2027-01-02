using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.India;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The India Run payroll window and Pay Runs page on the sample shop, paying section 3's December after April to November are recorded.</summary>
public class IndiaPayRunWindowTests : ModalViewModelTestBase
{
    private static readonly DateTime December29 = new(2026, 12, 29);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-pay-run-" + Guid.NewGuid().ToString("N"));

    private readonly IndiaPayrollRateService _rates;

    public IndiaPayRunWindowTests()
    {
        var staff = IndiaSampleStaff.Company();
        Company.Settings.Company.Country = "India";
        Company.Settings.Company.ProvinceState = "MH";
        Company.Settings.Localization.Currency = "INR";
        Company.Settings.Localization.DateFormat = "DD/MM/YYYY";
        Company.Settings.Company.IndiaPayroll = new IndiaPayrollSetup();
        Company.Employees.AddRange(staff.Employees);
        Company.Employees.Single(e => e.Name == "Priya Kulkarni").India!.Pan = "BQKPK7723L";

        _rates = new IndiaPayrollRateService(new UsCachePlatformService(_cache));
        _rates.GetAll();
        var service = new IndiaPayrollService(new IndiaPayrollEngine(), _rates);
        for (var month = new DateTime(2026, 4, 1); month < new DateTime(2026, 12, 1); month = month.AddMonths(1))
        {
            DateTime end = month.AddMonths(1).AddDays(-1);
            PayRun run = service.CreateDraft(Company, end, month, end)!;
            run.Status = PayRunStatus.Approved;
            Company.PayRuns.Add(run);
        }
    }

    private Employee Staff(string name) => Company.Employees.Single(e => e.Name == name);

    private IndiaPayRunModalViewModel OpenDecember()
    {
        var window = new IndiaPayRunModalViewModel(_rates, December29);
        window.Open();
        return window;
    }

    /// <summary>Goes to step 2 and types section 3's attendance: Amit's 6 overtime hours and Vikas's day without pay.</summary>
    private IndiaPayRunModalViewModel AttendanceEntered()
    {
        IndiaPayRunModalViewModel window = OpenDecember();
        window.NextCommand.Execute(null);
        window.Attendance.Single(r => r.Name == "Amit Shinde").OvertimeHours = "6";
        window.Attendance.Single(r => r.Name == "Vikas More").DaysWithoutPay = "1";
        return window;
    }

    private IndiaPayRunModalViewModel Reviewed()
    {
        IndiaPayRunModalViewModel window = AttendanceEntered();
        window.NextCommand.Execute(null);
        return window;
    }

    [Fact]
    public void ARunLeftOnReviewWhenTheCompanyCloses_IsNeverApprovedIntoTheNextCompany()
    {
        IndiaPayRunModalViewModel window = Reviewed();
        Assert.NotNull(window.Draft);

        var shell = new AppShellViewModel();
        typeof(AppShellViewModel).GetField("_indiaPayRunModalViewModel", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shell, window);
        shell.CloseCompanyWindows();
        var next = new CompanyData();
        next.Settings.Company.Country = "India";
        next.Settings.Company.ProvinceState = "MH";
        next.Settings.Localization.Currency = "INR";
        next.Settings.Company.IndiaPayroll = new IndiaPayrollSetup();
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(next));
        window.NextCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Null(window.Draft);
        Assert.Empty(window.ReviewEmployees);
        Assert.Empty(window.Attendance);
        Assert.Empty(next.PayRuns);
        Assert.Empty(next.Expenses);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public void TheWindowOpensOnDecemberAfterNovembersRun()
    {
        IndiaPayRunModalViewModel window = OpenDecember();

        Assert.True(window.IsOpen);
        Assert.Equal(1, window.Step);
        Assert.Equal(new DateTime(2026, 12, 31), window.PayDate!.Value.Date);
        Assert.Equal(new DateTime(2026, 12, 1), window.PeriodStart!.Value.Date);
        Assert.Equal(new DateTime(2026, 12, 31), window.PeriodEnd!.Value.Date);
        Assert.Equal("Worked out on the payroll rates for 2026-27.", window.RateEditionNote);
        Assert.Equal(6, window.SelectableEmployees.Count(e => e.IsSelected));
        Assert.True(window.CanGoNext);
    }

    [Fact]
    public void AttendanceWorksOutSectionThreesGross()
    {
        IndiaPayRunModalViewModel window = AttendanceEntered();

        Assert.Equal(2, window.Step);
        IndiaPayRunAttendanceRow amit = window.Attendance.Single(r => r.Name == "Amit Shinde");
        IndiaPayRunAttendanceRow vikas = window.Attendance.Single(r => r.Name == "Vikas More");
        Assert.Equal("18,715.00", amit.Gross);
        Assert.Equal("22,000.00", vikas.MonthlyPay);
        Assert.Equal("30", vikas.DaysPaid);
        Assert.Equal("21,290.00", vikas.Gross);
        Assert.Equal("2,50,505.00", window.TotalGross);
        Assert.Equal("December 2026 has 31 days. Days without pay come off at 1/31 of monthly pay.", window.MonthNote);
        Assert.Equal("Overtime is paid at twice the normal rate: Code wages ÷ 26 days ÷ 8 hours × 2.", window.OvertimeNote);
    }

    [Fact]
    public void TypingSomethingThatIsNotANumberHoldsTheStep()
    {
        IndiaPayRunModalViewModel window = AttendanceEntered();

        window.Attendance.Single(r => r.Name == "Vikas More").DaysWithoutPay = "one";

        Assert.Equal("Vikas More: enter numbers only.", window.AttendanceError);
        Assert.False(window.CanGoNext);
    }

    [Fact]
    public void TheReviewMatchesSectionThree()
    {
        IndiaPayRunModalViewModel window = Reviewed();

        Assert.Equal(3, window.Step);
        Assert.Equal("₹2,28,258.00", window.TotalNet);
        Assert.Equal("Paid to your employees on 31 December 2026", window.NetNote);
        Assert.Equal("₹38,293.00", window.Owed);
        Assert.Equal("PF and ESI by 15/01/2027, TDS by 07/01/2027, LWF by 14/01/2027, Professional Tax by 15/03/2027", window.OwedNote);
        Assert.Equal("22,247.00", window.TakenFromPay);
        Assert.Equal("16,046.00", window.EmployerShare);
        Assert.Equal("₹2,66,551.00", window.TotalCost);
        Assert.Empty(window.Blocks);
        Assert.True(window.CanGoNext);

        IndiaPayRunReviewEmployee vikas = window.ReviewEmployees.Single(e => e.Name == "Vikas More");
        Assert.Equal(
        [
            new("Basic", "10,645.00"), new("House rent allowance", "4,258.00"), new("Special allowance", "6,387.00"),
            new("Gross", "21,290.00", IsTotal: true),
            new("PF", "-2,044.00"), new("ESI", "-128.00"), new("Professional Tax", "-200.00"), new("Labour Welfare Fund", "-25.00"),
            new("Net pay", "18,893.00", IsNet: true),
        ], vikas.Lines);
        Assert.Equal("Your cost on top: PF pension 1,419.00 · PF 625.00 · EDLI 85.00 · ESI 554.00 · LWF 75.00", vikas.EmployerCost);
        Assert.Equal("Code wages 17,032.00 (left-out items 20% of pay)", vikas.CodeWages);
    }

    [Fact]
    public void WorthKnowingExplainsDecember()
    {
        IndiaPayRunModalViewModel window = Reviewed();

        Assert.Contains("Vikas More: 1 day without pay, ₹710 less.", window.WorthKnowing);
        Assert.Contains(window.WorthKnowing, w => w.StartsWith("Amit Shinde: 6 overtime hours at twice", StringComparison.Ordinal));
        Assert.Contains("Labour Welfare Fund comes from June and December pay: ₹25 from 5 employees.", window.WorthKnowing);
        Assert.Contains(window.WorthKnowing, w => w.StartsWith("Rahul Patil is a manager", StringComparison.Ordinal));
    }

    [Fact]
    public void PayUnderTheMinimumWageIsNamed()
    {
        Company.Settings.Company.IndiaPayroll!.MinimumWage = 15_000m;

        IndiaPayRunModalViewModel window = Reviewed();

        Assert.Contains("Meena Gaikwad is paid ₹14,000, under the ₹15,000 minimum wage you entered.", window.WorthKnowing);
    }

    [Fact]
    public void WithoutAPanTaxAtTwentyPercentHasToBeChosenBeforeApproving()
    {
        Staff("Priya Kulkarni").India!.Pan = string.Empty;

        IndiaPayRunModalViewModel window = Reviewed();

        IndiaPayRunBlock block = Assert.Single(window.Blocks);
        Assert.Equal("Add Priya's PAN, or tax will be taken at 20%.", block.Text);
        Assert.Equal("Take 20%", block.OverrideText);
        Assert.False(window.CanGoNext);

        block.OverrideCommand.Execute(null);

        Assert.True(window.CanGoNext);
    }

    [Fact]
    public void APfMemberWithoutAUanCannotBeApproved()
    {
        Staff("Vikas More").India!.Uan = string.Empty;

        IndiaPayRunModalViewModel window = Reviewed();

        IndiaPayRunBlock block = Assert.Single(window.Blocks);
        Assert.Equal("Add Vikas's UAN before approving: the PF return needs one for everyone in PF.", block.Text);
        Assert.False(block.CanOverride);
        Assert.False(window.CanGoNext);
    }

    [Fact]
    public void ApprovingRecordsTheRunAndUndoTakesItBack()
    {
        IndiaPayRunModalViewModel window = Reviewed();
        var changes = 0;
        window.PayRunChanged += (_, _) => changes++;

        window.NextCommand.Execute(null);

        PayRun december = Company.PayRuns.Single(r => r.PeriodEnd == new DateTime(2026, 12, 31));
        Assert.Equal(PayRunStatus.Approved, december.Status);
        Assert.Equal(2_50_505m, december.TotalGross);
        Assert.Equal(6, december.Lines.Count(l => !string.IsNullOrEmpty(l.ExpenseId)));
        Assert.False(window.IsOpen);
        Assert.Equal(1, changes);

        Undo();
        Assert.DoesNotContain(december, Company.PayRuns);
        Assert.DoesNotContain(Company.Expenses, e => december.Lines.Any(l => l.ExpenseId == e.Id));

        Redo();
        Assert.Contains(december, Company.PayRuns);
        Assert.Equal(3, changes);
    }

    [Fact]
    public void ThePayRunsPageShowsWhatIsOwedOnFifteenthJanuary()
    {
        Reviewed().NextCommand.Execute(null);
        PayRun december = Company.PayRuns.Single(r => r.PeriodEnd == new DateTime(2026, 12, 31));
        foreach (PayRun run in Company.PayRuns.Where(r => r != december))
        {
            Pay(run, run.PayDate.AddDays(10), IndiaStatutoryCodes.Epfo, IndiaStatutoryCodes.Esic, IndiaStatutoryCodes.IncomeTax, "pt:MH", "lwf:MH");
        }
        Pay(december, new DateTime(2027, 1, 6), IndiaStatutoryCodes.IncomeTax);
        Pay(december, new DateTime(2027, 1, 12), "lwf:MH");

        var page = new PayRunsPageViewModel { IndiaRates = _rates, IndiaAsOf = new DateTime(2027, 1, 15) };
        try
        {
            page.Load();

            Assert.Equal(9, page.ApprovedCount);
            Assert.Equal("₹29,668", page.YearToDateRemittance);
            Assert.Equal("PF, ESI, PT", page.OwedToGovernmentFor);
            Assert.Equal("₹28,868", page.RemittanceDue);
            Assert.Equal("PF and ESI by 15/01/2027", page.DueNextFor);

            PayRunDisplayItem row = page.PayRuns.First();
            Assert.Equal("31/12/2026", row.PayDate);
            Assert.Equal("1–31 Dec 2026", row.Period);
            Assert.Equal("2,50,505.00", row.Gross);
            Assert.Equal("2,28,258.00", row.Net);
            Assert.Equal("Paid", row.Status);
        }
        finally
        {
            page.Cleanup();
        }
    }

    private void Pay(PayRun run, DateTime date, params string[] agencies)
    {
        foreach (string agency in agencies.Where(a => run.Lines.Any(l => l.India!.Statutory.Any(s => s.AgencyId == a))))
        {
            var expense = new Expense { Id = $"EXP-{run.Id}-{agency}", Date = date };
            Company.Expenses.Add(expense);
            (run.IndiaRemittanceExpenseIds ??= [])[agency] = expense.Id;
        }
    }
}
