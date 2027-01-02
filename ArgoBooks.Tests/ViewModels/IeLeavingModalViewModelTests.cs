using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;
using Corrib = ArgoBooks.Tests.Services.Payroll.Ie.IeSampleCompany;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Irish leaving window (design IE13) on Corrib Bakehouse as of Friday 29 January 2027, with weeks 1 to 4 paid.</summary>
public class IeLeavingModalViewModelTests : ModalViewModelTestBase, IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-leaving-window-" + Guid.NewGuid().ToString("N"));

    private readonly IePayrollRateService _rates;

    private readonly IePayrollService _service;

    private int _runsOpened;

    public IeLeavingModalViewModelTests()
    {
        CompanyData sample = Corrib.Company();
        Company.Settings.Company.Name = "Corrib Bakehouse Limited";
        Company.Settings.Company.Country = "Ireland";
        Company.Settings.Localization.Currency = "EUR";
        Company.Settings.Company.IePayroll = sample.Settings.Company.IePayroll;
        Company.IePayrollFilings = sample.IePayrollFilings;
        Company.Employees.AddRange(sample.Employees);

        _rates = new IePayrollRateService(new UsCachePlatformService(_cache));
        _rates.GetAll();
        _service = new IePayrollService(rates: _rates);
    }

    public new void Dispose()
    {
        base.Dispose();
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
    }

    private static PayrollReleaseScope IrelandOn() => new(ireland: true);

    private Employee Staff(string id) => Company.Employees.Single(e => e.Id == id);

    private IeLeavingModalViewModel Open(string id)
    {
        var window = new IeLeavingModalViewModel(Corrib.January29, _rates, () => true, () => _runsOpened++);
        window.Open(Staff(id));
        return window;
    }

    [Fact]
    public void TomassLeavingShowsDesignIe13sFinalPay()
    {
        using PayrollReleaseScope release = IrelandOn();
        Corrib.RunWeeks(_service, Company, weeks: 4);
        IeLeavingModalViewModel window = Open(Corrib.TomasId);

        Assert.Equal("Leaving · Tomás Byrne", window.Title);
        Assert.Equal(Corrib.January29, window.LastDay?.Date);
        Assert.Equal("Resigned", window.Reasons[window.ReasonIndex]);
        Assert.Equal("3", window.UntakenLeave);
        Assert.Equal(string.Empty, window.Error);
        Assert.Equal("Tomás's final pay is in the weekly run for Friday 29 January 2027 (week 5).", window.DueLine);
        Assert.True(window.HasPay);
        Assert.Equal(
        [
            ("Week 5 pay", "560.00", false),
            ("Annual leave not taken (3 days at 112.00)", "336.00", false),
            ("Gross", "896.00", true),
        ], window.Earnings.Select(l => (l.Name, l.Amount, l.IsTotal)));
        Assert.Equal(
        [
            ("Income tax", "-97.46"),
            ("USC", "-16.69"),
            ("PRSI", "-24.36"),
            ("MyFutureFund", "-13.44"),
        ], window.Deductions.Select(l => (l.Name, l.Amount)));
        Assert.Equal("744.05", window.NetPay);
        Assert.Equal("PRSI: 2 weeks, AL for Tomás's last week and A0 for the leave.", window.PrsiLine);
        Assert.Equal(
        [
            "Revenue: Tomás's leave date on this payslip. There is no P45: Revenue gives their next employer their pay and tax to date.",
            "MyFutureFund: Tomás's exit date in this pay date's contribution file.",
            "Employment ID 5 closes. A payment after today uses the same ID.",
        ], window.Sends);
        Assert.Equal("Tomás's 2027 Employment Detail Summary is in their myAccount from January 2028.", window.SummaryLine);
        Assert.Equal("Add to the week 5 run", window.FinalRunText);
        Assert.True(window.CanSave);
        Assert.True(window.CanAddToRun);
    }

    [Fact]
    public void TheUntakenLeaveCanBeChanged()
    {
        using PayrollReleaseScope release = IrelandOn();
        Corrib.RunWeeks(_service, Company, weeks: 4);
        IeLeavingModalViewModel window = Open(Corrib.TomasId);

        window.UntakenLeave = "1";

        Assert.Equal("Annual leave not taken (1 day at 112.00)", window.Earnings[1].Name);
        Assert.Equal("112.00", window.Earnings[1].Amount);
        Assert.Equal("672.00", window.Earnings[^1].Amount);

        window.UntakenLeave = "a few";
        Assert.False(window.HasPay);
        Assert.Equal("Enter the days of annual leave not taken, like 3.", window.Error);
        Assert.False(window.CanSave);
    }

    [Fact]
    public void WithoutASavedFigureTheLeaveBalanceFillsTheUntakenLeave()
    {
        using PayrollReleaseScope release = IrelandOn();
        Staff(Corrib.TomasId).Ie!.Leaving!.UntakenLeaveDays = null;
        IeLeavingModalViewModel window = Open(Corrib.TomasId);

        Assert.NotEqual(string.Empty, window.UntakenLeave);
        Assert.StartsWith("The leave balance gives " + window.UntakenLeave + ":", window.LeaveHelp);
    }

    [Fact]
    public void SaveWritesTheLeavingWithAnUndoStep()
    {
        using PayrollReleaseScope release = IrelandOn();
        Corrib.RunWeeks(_service, Company, weeks: 4);
        Employee tomas = Staff(Corrib.TomasId);
        IeLeavingModalViewModel window = Open(Corrib.TomasId);
        var changed = 0;
        window.LeavingChanged += (_, _) => changed++;

        window.UntakenLeave = "2";
        window.ReasonIndex = (int)IeLeavingReason.Redundancy;
        window.SaveCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal(1, changed);
        Assert.Equal((IeLeavingReason.Redundancy, 2m), (tomas.Ie!.Leaving!.Reason, tomas.Ie.Leaving.UntakenLeaveDays));
        Assert.Equal(Corrib.January29, tomas.EndDate);
        Assert.False(tomas.IsArchived);

        Undo();
        Assert.Equal((IeLeavingReason.Resigned, 3m), (tomas.Ie!.Leaving!.Reason, tomas.Ie.Leaving.UntakenLeaveDays));
        Assert.Null(tomas.EndDate);

        Redo();
        Assert.Equal(IeLeavingReason.Redundancy, tomas.Ie!.Leaving!.Reason);
    }

    [Fact]
    public void AddToTheRunSavesTheLeavingAndOpensRunPayroll()
    {
        using PayrollReleaseScope release = IrelandOn();
        Corrib.RunWeeks(_service, Company, weeks: 4);
        IeLeavingModalViewModel window = Open(Corrib.TomasId);
        int runs = Company.PayRuns.Count;

        window.AddToRunCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal(1, _runsOpened);
        Assert.Equal(runs, Company.PayRuns.Count);
        Assert.Equal(Corrib.January29, Staff(Corrib.TomasId).EndDate);
    }

    [Fact]
    public void AFinalPayAlreadyRecordedIsShownAndNotMadeAgain()
    {
        using PayrollReleaseScope release = IrelandOn();
        Corrib.RunWeeks(_service, Company);
        IeLeavingModalViewModel window = Open(Corrib.TomasId);

        Assert.Equal("Tomás's final pay is recorded in the run for Friday 29 January 2027.", window.DueLine);
        Assert.Equal("896.00", window.Earnings[^1].Amount);
        Assert.Equal("744.05", window.NetPay);
        Assert.Equal("Final pay recorded", window.FinalRunText);
        Assert.False(window.CanAddToRun);
        Assert.False(window.CanSave);
        Assert.False(window.CanEditLeaving);
    }

    [Fact]
    public void LeavingAfterTheRunIsRecordedMakesAFinalPayRunOfItsOwn()
    {
        using PayrollReleaseScope release = IrelandOn();
        Employee siobhan = Staff(Corrib.SiobhanId);
        Corrib.RunWeeks(_service, Company);
        IeLeavingModalViewModel window = Open(Corrib.SiobhanId);
        window.UntakenLeave = "2";
        int runs = Company.PayRuns.Count;

        Assert.Equal("Siobhán was already paid in the run for Friday 29 January 2027, so the final pay is a run of its own.", window.DueLine);
        Assert.Equal("Make the final pay run", window.FinalRunText);
        Assert.DoesNotContain(window.Earnings, l => l.Name == "Week 5 pay");

        window.AddToRunCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal(0, _runsOpened);
        PayRun final = Company.PayRuns[^1];
        Assert.Equal(runs + 1, Company.PayRuns.Count);
        Assert.Equal(PayRunStatus.Approved, final.Status);
        PayRunLine line = Assert.Single(final.Lines);
        Assert.True(line.Ie!.IsFinal);
        Assert.Equal(2m, line.Ie.UntakenLeaveDays);
        Assert.True(siobhan.IsArchived);
        Assert.Equal(Corrib.January29, siobhan.EndDate);

        Undo();
        Assert.Equal(runs, Company.PayRuns.Count);
        Assert.False(siobhan.IsArchived);
        Assert.Null(siobhan.EndDate);
        Assert.Null(siobhan.Ie!.Leaving);

        Redo();
        Assert.True(siobhan.IsArchived);
    }

    [Fact]
    public void SomeoneWhoNeverStartedGetsASubmissionWithNoPay()
    {
        using PayrollReleaseScope release = IrelandOn();
        Employee niamh = Staff(Corrib.NiamhId);
        IeLeavingModalViewModel window = Open(Corrib.NiamhId);
        window.LastDay = new DateTimeOffset(new DateTime(2027, 1, 11));
        window.ReasonIndex = (int)IeLeavingReason.NeverStarted;

        Assert.True(window.IsNeverStarted);
        Assert.False(window.AsksLeave);
        Assert.Equal("Niamh never started, so Revenue gets a payslip with no pay and the leave date, in a run for Friday 29 January 2027.", window.DueLine);
        Assert.Equal([("Gross", "0.00")], window.Earnings.Select(l => (l.Name, l.Amount)));
        Assert.Equal("0.00", window.NetPay);
        Assert.Equal("Revenue: a payslip with no pay and Niamh's leave date.", window.Sends[0]);
        Assert.Equal("Make the final pay run", window.FinalRunText);

        window.AddToRunCommand.Execute(null);

        PayRunLine line = Assert.Single(Company.PayRuns[^1].Lines);
        Assert.Equal(niamh.Id, line.EmployeeId);
        Assert.Equal(0m, line.GrossPay);
        Assert.True(line.Ie!.IsFinal);
        Assert.Equal(IeLeavingReason.NeverStarted, niamh.Ie!.Leaving!.Reason);
        Assert.True(niamh.IsArchived);
    }

    [Fact]
    public void OpenForFindsTheEmployeeOfADueDatesRow()
    {
        using PayrollReleaseScope release = IrelandOn();
        var window = new IeLeavingModalViewModel(Corrib.January29, _rates, () => true, () => { });

        window.OpenFor(Corrib.TomasId);
        Assert.True(window.IsOpen);
        Assert.Same(Staff(Corrib.TomasId), window.Employee);

        window.CloseCommand.Execute(null);
        window.OpenFor("EMP-NOBODY");
        Assert.False(window.IsOpen);
    }
}
