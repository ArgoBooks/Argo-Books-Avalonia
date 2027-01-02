using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;
using Sample = ArgoBooks.Tests.Services.Payroll.Ie.IeSampleCompany;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Irish Run payroll window on Corrib Bakehouse as of Friday 29 January 2027, paying design 3's January month and week 5.</summary>
public class IePayRunModalViewModelTests : ModalViewModelTestBase, IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-pay-run-" + Guid.NewGuid().ToString("N"));
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly IePayrollRateService _rates;

    public IePayRunModalViewModelTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-IE");
        CompanyData sample = Sample.Company();
        Company.Settings.Company.Name = "Corrib Bakehouse Limited";
        Company.Settings.Company.Country = sample.Settings.Company.Country;
        Company.Settings.Localization.Currency = "EUR";
        Company.Settings.Company.IePayroll = sample.Settings.Company.IePayroll;
        Company.IePayrollFilings = sample.IePayrollFilings;
        Company.Employees.AddRange(sample.Employees);

        _rates = new IePayrollRateService(new UsCachePlatformService(_cache));
        _rates.GetAll();
    }

    public new void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
        base.Dispose();
    }

    private IePayrollService Service() => new(rates: _rates);

    private IePayRunModalViewModel Window(DateTime? asOf = null, bool hasPayroll = true) => new(asOf ?? Sample.January29, _rates, () => hasPayroll);

    private IePayRunModalViewModel Opened(PayFrequency frequency, DateTime? asOf = null)
    {
        IePayRunModalViewModel window = Window(asOf);
        window.Open();
        window.SelectedFrequency = window.FrequencyOptions.Single(o => o.Frequency == frequency);
        return window;
    }

    private IePayRunModalViewModel JanuaryHours()
    {
        IePayRunModalViewModel window = Opened(PayFrequency.Monthly);
        window.NextCommand.Execute(null);
        Assert.Equal(2, window.Step);
        return window;
    }

    private IePayRunModalViewModel JanuaryReview()
    {
        IePayRunModalViewModel window = JanuaryHours();
        window.NextCommand.Execute(null);
        Assert.Equal(3, window.Step);
        return window;
    }

    private static IePayRunHoursRow Row(IePayRunModalViewModel window, string name) => window.HoursRows.Single(r => r.Name == name);

    private static IePayRunReviewEmployee Reviewed(IePayRunModalViewModel window, string name) => window.ReviewEmployees.Single(r => r.Name == name);

    [Fact]
    public void StepOneOffersTheFrequenciesSwitchedOnAndJanuarysPayDay()
    {
        IePayRunModalViewModel window = Window();
        window.Open();

        Assert.True(window.IsOpen);
        Assert.Equal([PayFrequency.Weekly, PayFrequency.Monthly], window.FrequencyOptions.Select(o => o.Frequency));
        Assert.Equal(new DateTime(2027, 1, 29), window.PayDate?.Date);

        window.SelectedFrequency = window.FrequencyOptions.Single(o => o.Frequency == PayFrequency.Monthly);
        Assert.Equal(new DateTime(2027, 1, 29), window.PayDate?.Date);
        Assert.Equal(["Aoife Brennan", "Cian Murphy", "Niamh Kelly"], window.SelectableEmployees.Select(e => e.Name));
        Assert.All(window.SelectableEmployees, e => Assert.True(e.IsSelected));
        Assert.Equal("Worked out on the IE-2027 payroll rates.", window.RateEditionNote);
        Assert.False(window.HasRpnWarning);
        Assert.False(window.HasAepnWarning);
        Assert.False(window.IsSecondRun);
        Assert.True(window.CanGoNext);
    }

    [Fact]
    public void StepOneWarnsWhenTheRpnsAndAepnAreOlderThanToday()
    {
        IePayRunModalViewModel window = Opened(PayFrequency.Monthly, new DateTime(2027, 2, 1));

        Assert.Equal(new DateTime(2027, 2, 26), window.PayDate?.Date);
        Assert.Equal("Your last RPN import was 29 January 2027. Get the latest RPNs before you run payroll.", window.RpnWarning);
        Assert.StartsWith("Import the AEPN again before paying: the last one is from", window.AepnWarning);
        Assert.True(window.CanGoNext);
    }

    [Fact]
    public void JanuaryHoursAndPayShowTheDesignsRows()
    {
        IePayRunModalViewModel window = JanuaryHours();

        Assert.Equal("Monthly, January 2027 (month 1). Pay date Friday 29/01/2027. RPNs imported today at 08:40.", window.PeriodNote);
        Assert.Equal("Monthly pay", window.PayColumn);

        IePayRunHoursRow aoife = Row(window, "Aoife Brennan"), cian = Row(window, "Cian Murphy"), niamh = Row(window, "Niamh Kelly");
        Assert.Equal(("5,000.00", "21", "of 21", "337.50 car", "5,337.50"), (aoife.MonthlyPay, aoife.DaysPaid, aoife.DaysOf, aoife.Benefits, aoife.Gross));
        Assert.Equal(("3,750.00", "21", "of 21", "–", "3,750.00"), (cian.MonthlyPay, cian.DaysPaid, cian.DaysOf, cian.Benefits, cian.Gross));
        Assert.Equal(("3,000.00", "15", "of 21", "–", "2,142.86"), (niamh.MonthlyPay, niamh.DaysPaid, niamh.DaysOf, niamh.Benefits, niamh.Gross));
        Assert.False(aoife.HasOvertime);
        Assert.True(cian.HasOvertime);
        Assert.True(niamh.HasOvertime);
        Assert.Equal("11,230.36", window.TotalGross);
        Assert.Equal(
            ["Benefits are notional pay: taxed with the pay, never paid out.", "Niamh started on Monday 11 January: 15 of January's 21 working days."],
            window.HoursNotes);
    }

    [Fact]
    public void EveryEditWorksTheDraftOutAgain()
    {
        IePayRunModalViewModel window = JanuaryHours();
        IePayRunHoursRow cian = Row(window, "Cian Murphy");

        cian.Bonus = "500";
        Assert.Equal("4,250.00", cian.Gross);
        Assert.Equal("11,730.36", window.TotalGross);

        cian.EnterDeduction(4, "10.00");
        Assert.Equal("-10.00", cian.OtherPay);
        cian.EnterOtherPay(1, "250.00");
        Assert.Equal("240.00", cian.OtherPay);
        Assert.Equal("4,500.00", cian.Gross);

        cian.DaysPaid = "abc";
        Assert.Equal("Cian Murphy: enter numbers only.", window.HoursError);
        Assert.False(window.CanGoNext);
        cian.DaysPaid = "22";
        Assert.Equal("Cian Murphy has more days paid than the period's 21 working days.", window.HoursError);
        cian.DaysPaid = "21";
        Assert.Empty(window.HoursError);
        Assert.Null(window.Draft!.Lines.Single(l => l.EmployeeId == Sample.CianId).Ie!.DaysPaid);
    }

    [Fact]
    public void JanuaryReviewShowsTheDesignsFigures()
    {
        IePayRunModalViewModel window = JanuaryReview();

        Assert.Empty(window.Blocks);
        Assert.True(window.CanGoNext);
        Assert.Equal(5, window.WorthKnowing.Count);
        Assert.StartsWith("Niamh Kelly has no RPN, so this pay is on emergency tax: 20% on the first €3,875.00 and 40% after", window.WorthKnowing[0]);
        Assert.StartsWith("Aoife Brennan is a proprietary director on PRSI Class S", window.WorthKnowing[1]);
        Assert.Equal("Aoife's company car adds €337.50 of notional pay. Its tax, USC and PRSI come out of the cash pay.", window.WorthKnowing[2]);
        Assert.StartsWith("Cian Murphy's new RPN", window.WorthKnowing[3]);
        Assert.Equal("Send this pay run to Revenue on or before Friday 29 January.", window.WorthKnowing[4]);

        IePayRunReviewEmployee cian = Reviewed(window, "Cian Murphy");
        Assert.Equal(("3,750.00", "net 2,923.80"), (cian.Gross, cian.Net));
        Assert.Equal(
        [
            ("Salary", "3,750.00"), ("Gross", "3,750.00"), ("PRSA (5%)", "-187.50"), ("Income tax", "-358.33"), ("USC", "-72.24"),
            ("PRSI", "-163.13"), ("Local Property Tax", "-45.00"), ("Net pay", "2,923.80"),
        ], cian.Lines.Select(l => (l.Name, l.Amount)));
        Assert.Equal("Your cost on top: PRSI 427.50 · PRSA 112.50", cian.EmployerCost);
        Assert.Equal("Cumulative, month 1: credits 354.17, cut-off 3,875.00 · PRSI A1, 5 weeks", cian.Basis);

        IePayRunReviewEmployee aoife = Reviewed(window, "Aoife Brennan");
        Assert.Equal("net 3,642.12", aoife.Net);
        Assert.Contains(aoife.Lines, l => l.Name == "Company car (notional)" && l.Amount == "337.50");
        Assert.Contains(aoife.Lines, l => l.Name == "Benefits, not paid out" && l.Amount == "-337.50");

        IePayRunReviewEmployee niamh = Reviewed(window, "Niamh Kelly");
        Assert.Equal("Salary, 15 of 21 days", niamh.Lines[0].Name);
        Assert.Contains(niamh.Lines, l => l.Name == "Income tax (emergency)" && l.Amount == "-428.57");
        Assert.Contains(niamh.Lines, l => l.Name == "USC (8%)" && l.Amount == "-171.43");
        Assert.Equal("net 1,449.65", niamh.Net);

        Assert.Equal("€8,015.57", window.TotalNet);
        Assert.Equal("Paid to your employees on 29 January 2027", window.NetNote);
        Assert.Equal(
        [
            ("Owed to Revenue", "€3,313.36", "PAYE 1,792.73 · USC 363.54 · PRSI 1,112.09 · LPT 45.00, with January's statement, by 23 Feb on ROS"),
            ("Owed to Cian's PRSA", "€300.00", "Cian's 187.50 and your 112.50, by 21 Feb"),
        ], window.Owed.Select(o => (o.Name, o.Amount, o.Note)));
        Assert.Equal("€11,628.93", window.TotalCost);
    }

    [Fact]
    public void WeekFiveStartsDarraghOnHisContractedHoursAndOwesMyFutureFund()
    {
        Sample.RunWeeks(Service(), Company, 4);
        IePayRunModalViewModel window = Window();
        window.Open();

        Assert.Equal(PayFrequency.Weekly, window.SelectedFrequency?.Frequency);
        Assert.Equal(Sample.January29, window.PayDate?.Date);
        window.NextCommand.Execute(null);

        IePayRunHoursRow darragh = Row(window, "Darragh O'Connor");
        Assert.True(darragh.IsHourly);
        Assert.Equal(("15.50 an hour", "24", "372.00"), (darragh.MonthlyPay, darragh.Hours, darragh.Gross));
        Assert.Equal("Weekly pay", window.PayColumn);
        Assert.Equal("1,918.00", window.TotalGross);

        window.NextCommand.Execute(null);
        Assert.Empty(window.Blocks);
        Assert.Equal("€1,658.06", window.TotalNet);
        Assert.Contains(window.Owed, o => o.Name == "Owed to NAERSA" && o.Amount == "€46.38");
        Assert.Contains("Upload the MyFutureFund file and pay €46.38 by 18:30 today.", window.WorthKnowing);
        Assert.Equal("Send this pay run to Revenue on or before Friday 29 January.", window.WorthKnowing[^1]);
    }

    [Fact]
    public void NoEmployerNumberBlocksApprovingUntilSetupHasOne()
    {
        Company.Settings.Company.IePayroll!.EmployerRegistrationNumber = string.Empty;
        IePayRunModalViewModel window = JanuaryReview();

        IePayRunBlock block = Assert.Single(window.Blocks);
        Assert.Equal("Enter your employer registration number in Payroll setup before approving.", block.Text);
        Assert.Equal("Payroll setup", block.FixText);
        Assert.True(block.HasFix);
        Assert.False(window.CanGoNext);

        Company.Settings.Company.IePayroll.EmployerRegistrationNumber = "1234567FA";
        window.EmployeeChanged();
        Assert.Empty(window.Blocks);
        Assert.True(window.CanGoNext);
    }

    [Fact]
    public void AnOldRpnBlocksUntilTheUserSaysNoImportIsPossibleToday()
    {
        Sample.Employee(Company, Sample.CianId).Ie!.Rpn!.ImportedAt = new DateTime(2027, 1, 15, 9, 0, 0);
        IePayRunModalViewModel window = JanuaryReview();

        const string stale = "Import RPNs again: Cian Murphy's RPN is from Friday 15 January.";
        IePayRunBlock block = Assert.Single(window.Blocks);
        Assert.Equal((stale, "Import RPNs"), (block.Text, block.FixText));
        Assert.True(window.HasStaleRpn);
        Assert.False(window.CanGoNext);

        window.NoImportToday = true;
        Assert.Empty(window.Blocks);
        Assert.Contains("Import RPNs again: Cian's RPN is from Friday 15 January.", window.WorthKnowing);
        Assert.True(window.CanGoNext);
    }

    [Fact]
    public void ApprovingRecordsTheRunAsOneUndoStep()
    {
        int expenses = Company.Expenses.Count;
        int changed = 0;
        IePayRunModalViewModel window = JanuaryReview();
        window.PayRunChanged += (_, _) => changed++;

        window.NextCommand.Execute(null);

        PayRun run = Assert.Single(Company.PayRuns);
        Assert.Equal(PayRunStatus.Approved, run.Status);
        Assert.Equal("MONTHLY-2027-M01", run.Lines[0].Ie!.PayrollRunReference);
        Assert.Equal(expenses + 3, Company.Expenses.Count);
        Assert.False(window.IsOpen);
        Assert.Null(window.Draft);
        Assert.Equal(1, changed);

        Undo();
        Assert.Empty(Company.PayRuns);
        Assert.Equal(expenses, Company.Expenses.Count);
        Assert.Equal(2, changed);

        Redo();
        Assert.Same(run, Assert.Single(Company.PayRuns));
        Assert.Equal(expenses + 3, Company.Expenses.Count);
        Assert.Equal(3, changed);
    }

    [Fact]
    public void APaidPeriodIsOfferedAsASecondRun()
    {
        Sample.January(Service(), Company);
        IePayRunModalViewModel window = Opened(PayFrequency.Monthly);
        Assert.Equal(new DateTime(2027, 2, 26), window.PayDate?.Date);
        Assert.False(window.IsSecondRun);

        window.PayDate = new DateTimeOffset(Sample.January29);
        Assert.True(window.IsSecondRun);
        Assert.StartsWith("There is already a pay run for January 2027 (month 1), so this is a second run for it.", window.SecondRunNote);

        window.SelectableEmployees.Single(e => e.Name == "Aoife Brennan").IsSelected = false;
        window.SelectableEmployees.Single(e => e.Name == "Niamh Kelly").IsSelected = false;
        window.NextCommand.Execute(null);
        IePayRunHoursRow cian = Assert.Single(window.HoursRows);
        Assert.Equal(("0", "0.00"), (cian.DaysPaid, cian.Gross));
        Assert.EndsWith("This is a second run for the period.", window.PeriodNote);

        cian.Bonus = "1000";
        Assert.Equal("1,000.00", cian.Gross);
        window.NextCommand.Execute(null);
        window.NextCommand.Execute(null);
        Assert.Equal("MONTHLY-2027-M01-R2", Company.PayRuns[^1].Lines[0].Ie!.PayrollRunReference);
    }

    [Fact]
    public void WithoutThePayrollPlanTheWindowStaysShut()
    {
        IePayRunModalViewModel window = Window(hasPayroll: false);
        window.Open();
        Assert.False(window.IsOpen);
    }

    [Fact]
    public void NoPayDaySwitchedOnPointsToSetup()
    {
        Company.Settings.Company.IePayroll!.PayDays.ForEach(p => p.On = false);
        IePayRunModalViewModel window = Window();
        window.Open();

        Assert.True(window.IsMissingPayDays);
        Assert.Equal("Turn on a pay day in Payroll setup, then come back and run payroll.", window.NoEmployeesMessage);
        Assert.False(window.CanGoNext);
    }

    [Fact]
    public void ClosingForAnotherCompanyDropsTheDraft()
    {
        IePayRunModalViewModel window = JanuaryHours();
        window.CloseForCompanyChange();

        Assert.False(window.IsOpen);
        Assert.Null(window.Draft);
        Assert.Empty(window.HoursRows);
    }
}
