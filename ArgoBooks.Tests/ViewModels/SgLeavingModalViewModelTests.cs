using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Sg;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;
using Leaving = ArgoBooks.Core.Models.Payroll.Sg.SgLeaving;
using SgLeaving = ArgoBooks.Core.Services.Payroll.Sg.SgLeaving;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The leaving window on the bakery as of Friday 8 January 2027, with Rizal's October to December 2026 paid.</summary>
public class SgLeavingModalViewModelTests : ModalViewModelTestBase
{
    private static readonly DateTime January8 = new(2027, 1, 8);
    private static readonly DateTime January4 = new(2027, 1, 4);
    private static readonly DateTime February26 = new(2027, 2, 26);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-sg-leaving-window-" + Guid.NewGuid().ToString("N"));

    private readonly SgPayrollRateService _rates;

    public SgLeavingModalViewModelTests()
    {
        Company.Settings.Company.Name = "Kampong Glam Bakehouse Pte. Ltd.";
        Company.Settings.Company.Country = "Singapore";
        Company.Settings.Localization.Currency = "SGD";
        Company.Settings.Company.SgPayroll = SgSampleStaff.Setup();
        Company.Employees.AddRange(SgSampleStaff.Staff());

        _rates = new SgPayrollRateService(new UsCachePlatformService(_cache));
        _rates.GetAll();
        var service = new SgPayrollService(rates: _rates);
        foreach ((DateTime month, DateTime payDate) in new[]
                 {
                     (SgSampleStaff.October, SgSampleStaff.OctoberPayDate),
                     (SgSampleStaff.November, SgSampleStaff.NovemberPayDate),
                     (SgSampleStaff.December, SgSampleStaff.DecemberPayDate),
                 })
        {
            PayRun run = service.CreateDraft(Company, month, payDate, [SgSampleStaff.RizalId])!;
            if (month == SgSampleStaff.December)
            {
                SgSampleStaff.EnterDecember(run.Lines[0]);
                service.Recalculate(Company, run);
            }

            run.Status = PayRunStatus.Approved;
            Company.PayRuns.Add(run);
        }
    }

    private Employee Rizal => Company.Employees.Single(e => e.Id == SgSampleStaff.RizalId);

    private Employee Farah => Company.Employees.Single(e => e.Id == SgSampleStaff.FarahId);

    private static PayrollReleaseScope Singapore() => new(ZaPayrollRelease.Ready, singapore: true);

    private SgLeavingModalViewModel Open(Employee employee)
    {
        var window = new SgLeavingModalViewModel(_rates, January8, () => true);
        window.Open(employee);
        return window;
    }

    private SgLeavingModalViewModel OpenWithRizalsLeaving()
    {
        SgLeavingModalViewModel window = Open(Rizal);
        window.NoticeGivenOn = new DateTimeOffset(January4);
        window.LastDay = new DateTimeOffset(February26);
        window.ReasonIndex = (int)SgLeavingReason.Resigned;
        return window;
    }

    [Fact]
    public void RizalsLeavingShowsSectionThreeSevensFigures()
    {
        using PayrollReleaseScope release = Singapore();
        SgLeavingModalViewModel window = OpenWithRizalsLeaving();

        Assert.Equal("Leaving · Rizal bin Hamzah", window.Title);
        Assert.False(window.HasError);
        Assert.Equal("Final pay is due on his last day, Friday 26 February 2027.", window.DueLine);
        Assert.True(window.ShowsIr21);
        Assert.Equal("Rizal isn't a citizen, so file Form IR21 on myTax Portal by Tuesday 26 January 2027, one month before his last day.", window.Ir21DueLine);
        Assert.Equal("Hold everything due to him from 4 January until IRAS replies.", window.HoldLine);
        Assert.Equal("IR21 is needed.", window.Ir21Status);
        Assert.Equal(
            "Put on the form: 2027 so far S$3,732.69 · 2026 S$22,021.66 (not sent to IRAS yet) · held S$3,723.69",
            window.FormFigures);
        Assert.True(window.AsksPreviousYear);
        Assert.Equal("Includes 2026", window.IncludesPreviousYearText);
        Assert.Equal(
            "When IRAS sends a Directive to Pay Tax, pay it within 10 days and enter it here. When IRAS sends a Notification to Release Monies, pay him.",
            window.AfterPayingNote);
        Assert.Equal(
        [
            ("February: 23 of 24 working days", "1,725.00"),
            ("Leave not taken (3 days at 69.23)", "207.69"),
            ("Gross", "1,932.69"),
        ], window.Earnings.Select(l => (l.Name, l.Amount)));
        Assert.Equal([("MBMF", "-4.50")], window.Deductions.Select(l => (l.Name, l.Amount)));
        Assert.Equal("Net pay, held for tax clearance", window.NetLabel);
        Assert.Equal("1,928.19", window.NetPay);
        Assert.True(window.SaveCommand.CanExecute(null));
        Assert.True(window.MakeFinalRunCommand.CanExecute(null));
    }

    [Fact]
    public void ARizalWithoutPermanentResidenceIsAskedFiveQuestions()
    {
        using PayrollReleaseScope release = Singapore();
        SgLeavingModalViewModel window = OpenWithRizalsLeaving();

        Assert.Equal(
            [SgLeaving.SixtyDays, SgLeaving.LowIncomeYear, SgLeaving.LowIncomeThreeYears, SgLeaving.GroupTransfer, SgLeaving.ShortAbsence],
            window.Exemptions.Select(e => e.Id));
        Assert.Equal("He worked in Singapore for 60 days or less this year", window.Exemptions[0].Text);
        Assert.Contains("under S$21,000 a year", window.Exemptions[1].Text);
    }

    [Fact]
    public void TickingTheSixtyDaysExemptionSaysNoIr21IsNeeded()
    {
        using PayrollReleaseScope release = Singapore();
        SgLeavingModalViewModel window = OpenWithRizalsLeaving();

        window.Exemptions.Single(e => e.Id == SgLeaving.SixtyDays).IsChecked = true;

        Assert.False(window.NeedsIr21);
        Assert.Equal("No IR21 needed. Report his pay in the IR8A as usual.", window.Ir21Status);
        Assert.Equal(string.Empty, window.HoldLine);
        Assert.Equal("Net pay", window.NetLabel);

        window.SaveCommand.Execute(null);

        Assert.Equal(SgLeaving.SixtyDays, Assert.Single(Rizal.Sg!.Leaving!.Ir21!.Exemptions));
        Assert.False(SgLeaving.NeedsIr21(Rizal.Sg));
    }

    [Fact]
    public void TickingALowIncomeQuestionAfterAYearOverTheLimitSaysSo()
    {
        using PayrollReleaseScope release = Singapore();
        SgLeavingModalViewModel window = OpenWithRizalsLeaving();
        Assert.Equal(string.Empty, window.LowIncomeNote);

        window.Exemptions.Single(e => e.Id == SgLeaving.LowIncomeYear).IsChecked = true;

        Assert.Equal("Rizal earned S$22,021.66 in 2026, which isn't under S$21,000.", window.LowIncomeNote);
    }

    [Fact]
    public void ACitizenShowsTheCitizenLine()
    {
        using PayrollReleaseScope release = Singapore();
        SgLeavingModalViewModel window = Open(Farah);
        window.LastDay = new DateTimeOffset(February26);

        Assert.False(window.ShowsIr21);
        Assert.True(window.IsCitizen);
        Assert.Equal("No tax clearance for citizens. Their pay goes in the IR8A as usual.", window.CitizenLine);
        Assert.Empty(window.Exemptions);
        Assert.Equal("Final pay is due on her last day, Friday 26 February 2027.", window.DueLine);
        Assert.Equal("Net pay", window.NetLabel);
    }

    [Fact]
    public void ADismissalIsDueThreeWorkingDaysLater()
    {
        using PayrollReleaseScope release = Singapore();
        SgLeavingModalViewModel window = OpenWithRizalsLeaving();

        window.ReasonIndex = (int)SgLeavingReason.Dismissed;

        Assert.Equal("Final pay is due within 3 working days of his last day: by Wednesday 3 March 2027.", window.DueLine);
        Assert.DoesNotContain(window.Earnings, l => l.Name.StartsWith("Leave not taken", StringComparison.Ordinal));
    }

    [Fact]
    public void MakeFinalPayRunCreatesTheOnePersonRun()
    {
        using PayrollReleaseScope release = Singapore();
        int runs = Company.PayRuns.Count;
        SgLeavingModalViewModel window = OpenWithRizalsLeaving();

        window.MakeFinalRunCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal(runs + 1, Company.PayRuns.Count);
        PayRun run = Company.PayRuns[^1];
        Assert.Equal(PayRunStatus.Approved, run.Status);
        Assert.Equal(February26, run.PayDate);
        Assert.Equal(new DateTime(2027, 2, 1), run.PeriodStart);
        PayRunLine line = Assert.Single(run.Lines);
        Assert.Equal(SgSampleStaff.RizalId, line.EmployeeId);
        Assert.Equal(1_932.69m, line.GrossPay);
        Assert.Equal(1_928.19m, line.NetPay);
        Assert.True(line.Sg!.HeldForTaxClearance);
        Assert.True(Rizal.IsArchived);
        Assert.Equal(February26, Rizal.EndDate);
        Assert.Equal(January4, Rizal.Sg!.Leaving!.NoticeGivenOn);
        Assert.Contains(Company.Expenses, e => e.Description == "Wages - Rizal bin Hamzah" && e.Total == 1_928.19m);

        Undo();

        Assert.Equal(runs, Company.PayRuns.Count);
        Assert.False(Rizal.IsArchived);
        Assert.Null(Rizal.EndDate);
        Assert.Null(Rizal.Sg.Leaving);
        Assert.DoesNotContain(Company.Expenses, e => e.Description == "Wages - Rizal bin Hamzah");

        Redo();

        Assert.Equal(runs + 1, Company.PayRuns.Count);
        Assert.True(Rizal.IsArchived);
        Assert.NotNull(Rizal.Sg.Leaving);
    }

    [Fact]
    public void AFinalRunThatStandsIsShownAndNotMadeAgain()
    {
        using PayrollReleaseScope release = Singapore();
        OpenWithRizalsLeaving().MakeFinalRunCommand.Execute(null);
        PayRun run = Company.PayRuns[^1];

        SgLeavingModalViewModel window = Open(Rizal);

        Assert.False(window.CanEditLeaving);
        Assert.False(window.MakeFinalRunCommand.CanExecute(null));
        Assert.Equal($"The final pay is recorded in pay run {run.Id}.", window.RecordedNote);
        Assert.Equal("1,928.19", window.NetPay);
        Assert.Equal(
            "Put on the form: 2027 so far S$3,732.69 · 2026 S$22,021.66 (not sent to IRAS yet) · held S$3,723.69",
            window.FormFigures);
        Assert.True(window.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void ADirectiveDateAddsThePayByDate()
    {
        using PayrollReleaseScope release = Singapore();
        SgLeavingModalViewModel window = OpenWithRizalsLeaving();
        Assert.Equal(string.Empty, window.DirectivePayByLine);

        window.HasDirective = true;
        window.DirectiveOn = new DateTimeOffset(new DateTime(2027, 2, 1));
        window.TaxToPay = "350.00";

        Assert.Equal("Pay the tax by Thursday 11 February 2027.", window.DirectivePayByLine);

        window.SaveCommand.Execute(null);

        SgIr21 ir21 = Rizal.Sg!.Leaving!.Ir21!;
        Assert.Equal(new DateTime(2027, 2, 1), ir21.DirectiveOn);
        Assert.Equal(350m, ir21.TaxToPay);
    }

    [Fact]
    public void SaveWritesTheLeavingWithAnUndoStep()
    {
        using PayrollReleaseScope release = Singapore();
        SgLeavingModalViewModel window = OpenWithRizalsLeaving();
        window.FiledOn = new DateTimeOffset(new DateTime(2027, 1, 20));
        window.Reference = " IR21-0042 ";
        window.IncludesPreviousYear = true;

        window.SaveCommand.Execute(null);

        Assert.False(window.IsOpen);
        Leaving leaving = Rizal.Sg!.Leaving!;
        Assert.Equal(January4, leaving.NoticeGivenOn);
        Assert.Equal(February26, leaving.LastDay);
        Assert.Equal(SgLeavingReason.Resigned, leaving.Reason);
        Assert.Equal(new DateTime(2027, 1, 20), leaving.Ir21!.FiledOn);
        Assert.Equal("IR21-0042", leaving.Ir21.Reference);
        Assert.Equal(new[] { 2027, 2026 }, leaving.Ir21.IncludesYears);
        Assert.Equal(February26, Rizal.EndDate);
        Assert.False(Rizal.IsArchived);

        Undo();

        Assert.Null(Rizal.Sg.Leaving);
        Assert.Null(Rizal.EndDate);

        Redo();

        Assert.Same(leaving, Rizal.Sg.Leaving);
    }

    [Fact]
    public void OpenForFindsTheEmployeeOfADueDatesRow()
    {
        using PayrollReleaseScope release = Singapore();
        SgSampleStaff.SetRizalLeaving(Rizal);
        var window = new SgLeavingModalViewModel(_rates, January8);

        window.OpenFor(SgSampleStaff.RizalId);

        Assert.True(window.IsOpen);
        Assert.Equal(January4, window.NoticeGivenOn!.Value.Date);
        Assert.Equal(February26, window.LastDay!.Value.Date);
        Assert.Equal("1,928.19", window.NetPay);

        window.CloseForCompanyChange();

        Assert.False(window.IsOpen);
    }
}
