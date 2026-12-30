using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Sg;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Singapore Run payroll window on the bakery as of Thursday 31 December 2026, paying design 3.3's December after October and November are approved.</summary>
public class SgPayRunModalViewModelTests : ModalViewModelTestBase
{
    private static readonly DateTime December31 = new(2026, 12, 31);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-sg-pay-run-" + Guid.NewGuid().ToString("N"));

    private readonly SgPayrollRateService _rates;

    public SgPayRunModalViewModelTests()
    {
        Company.Settings.Company.Name = "Kampong Glam Bakehouse Pte. Ltd.";
        Company.Settings.Company.Country = "Singapore";
        Company.Settings.Localization.Currency = "SGD";
        Company.Settings.Company.SgPayroll = SgSampleStaff.Setup();
        Company.Employees.AddRange(SgSampleStaff.Staff());

        _rates = new SgPayrollRateService(new UsCachePlatformService(_cache));
        _rates.GetAll();
        var service = new SgPayrollService(rates: _rates);
        foreach ((DateTime month, DateTime payDate) in new[] { (SgSampleStaff.October, SgSampleStaff.OctoberPayDate), (SgSampleStaff.November, SgSampleStaff.NovemberPayDate) })
        {
            PayRun run = service.CreateDraft(Company, month, payDate)!;
            run.Lines.Single(l => l.EmployeeId == SgSampleStaff.DanielId).Sg!.Hours = 96m;
            service.Recalculate(Company, run);
            Company.PayRuns.Add(run);
            service.ApproveAndRecord(Company, run);
        }
    }

    private static PayrollReleaseScope Singapore() => new(ZaPayrollRelease.Ready, singapore: true);

    private SgPayRunModalViewModel OpenDecember()
    {
        var window = new SgPayRunModalViewModel(_rates, December31);
        window.Open();
        return window;
    }

    private SgPayRunModalViewModel HoursStep()
    {
        SgPayRunModalViewModel window = OpenDecember();
        window.NextCommand.Execute(null);
        return window;
    }

    private static SgPayRunHoursRow Row(SgPayRunModalViewModel window, string name) => window.Rows.Single(r => r.Name == name);

    /// <summary>Types design 3.3's December: the AWS, Arjun's 10 and Rizal's 20 overtime hours, Rizal's rest day at the bakery's request and Daniel's 96 hours.</summary>
    private SgPayRunModalViewModel DecemberEntered()
    {
        SgPayRunModalViewModel window = HoursStep();
        Row(window, "Farah Rahman").Bonus = "9,000.00";
        Row(window, "Tan Wei Ming").Bonus = "5,200.00";
        Row(window, "Nurul Huda binte Ismail").Bonus = "3,200.00";
        Row(window, "Arjun s/o Ramasamy").Bonus = "2,400.00";
        Row(window, "Arjun s/o Ramasamy").OvertimeHours = "10";
        Row(window, "Daniel Pereira").Hours = "96";
        Row(window, "Rizal bin Hamzah").OvertimeHours = "20";
        Row(window, "Rizal bin Hamzah").RestEmployerFull = "1";
        return window;
    }

    private SgPayRunModalViewModel Reviewed()
    {
        SgPayRunModalViewModel window = DecemberEntered();
        window.NextCommand.Execute(null);
        return window;
    }

    [Fact]
    public void AnArchivedLeaverWhoseLastMonthIsPaidIsLeftOffStepOne()
    {
        using PayrollReleaseScope release = Singapore();
        var lastDay = new DateTime(2026, 12, 26);
        Employee rizal = Company.Employees.Single(e => e.Id == SgSampleStaff.RizalId);
        rizal.Sg!.Leaving = new ArgoBooks.Core.Models.Payroll.Sg.SgLeaving { LastDay = lastDay };
        var service = new SgPayrollService(rates: _rates);
        PayRun final = service.CreateDraft(Company, SgSampleStaff.December, lastDay, [SgSampleStaff.RizalId])!;
        Company.PayRuns.Add(final);
        service.ApproveAndRecord(Company, final);
        rizal.EndDate = lastDay;
        rizal.IsArchived = true;

        SgPayRunModalViewModel window = OpenDecember();

        Assert.Equal(6, window.SelectableEmployees.Count);
        Assert.DoesNotContain(window.SelectableEmployees, e => e.Id == SgSampleStaff.RizalId);
    }

    [Fact]
    public void DecemberStepTwoShowsTheSevenEmployees()
    {
        using PayrollReleaseScope release = Singapore();
        SgPayRunModalViewModel window = OpenDecember();

        Assert.Equal("December 2026", window.MonthOptions[0].Label);
        Assert.Same(window.MonthOptions[0], window.SelectedMonth);
        Assert.Equal(December31, window.PayDate?.Date);
        Assert.Equal(7, window.SelectableEmployees.Count);
        Assert.True(window.CanGoNext);

        window.NextCommand.Execute(null);

        Assert.Equal(2, window.Step);
        Assert.Equal(
            ["Farah Rahman", "Tan Wei Ming", "Nurul Huda binte Ismail", "Arjun s/o Ramasamy", "Chen Mei Ling", "Daniel Pereira", "Rizal bin Hamzah"],
            window.Rows.Select(r => r.Name));
        Assert.Equal("December 2026: 23 working days (27 on a 6-day week). Pay date 31-12-2026.", window.MonthNote);

        SgPayRunHoursRow farah = Row(window, "Farah Rahman");
        Assert.Equal(("9,000.00", "23", "of 23"), (farah.MonthlyPay, farah.DaysWorked, farah.DaysOf));
        Assert.Equal((string.Empty, "–"), (farah.OvertimeHours, farah.RestDaySummary));
        SgPayRunHoursRow nurul = Row(window, "Nurul Huda binte Ismail");
        Assert.Equal(("3,350.00", "0", "0"), (nurul.MonthlyPay, nurul.OvertimeHours, nurul.RestDaySummary));
        SgPayRunHoursRow daniel = Row(window, "Daniel Pereira");
        Assert.True(daniel.IsHourly);
        Assert.Equal(("12.50 an hour", "0"), (daniel.MonthlyPay, daniel.Hours));
        Assert.Equal("of 27", Row(window, "Rizal bin Hamzah").DaysOf);
        Assert.Equal("25,750.00", window.TotalGross);
    }

    [Fact]
    public void TypingDecembersHoursAndBonusesGivesTheDesignsGross()
    {
        using PayrollReleaseScope release = Singapore();
        SgPayRunModalViewModel window = DecemberEntered();

        Assert.Equal(string.Empty, window.HoursError);
        Assert.Equal(
            ["18,000.00", "10,400.00", "6,550.00", "4,988.90", "4,000.00", "1,200.00", "2,221.66"],
            window.Rows.Select(r => r.Gross));
        Assert.Equal("47,360.56", window.TotalGross);
        Assert.Equal("1 rest day, you asked", Row(window, "Rizal bin Hamzah").RestDaySummary);
        Assert.Equal(
            "Overtime is 1.5 × the hourly basic rate (12 × monthly basic ÷ 52 ÷ 44): Arjun 12.59 → 18.89 an hour, Rizal 9.44 → 14.16 an hour.",
            window.OvertimeNote);
        Assert.Equal("A rest day worked at your request for over half a day is 2 days' basic pay: Rizal 2 × 69.23.", window.RestDayNote);
    }

    [Fact]
    public void TheReviewShowsTheWorthKnowingLinesAndTotals()
    {
        using PayrollReleaseScope release = Singapore();
        SgPayRunModalViewModel window = Reviewed();

        Assert.Equal(3, window.Step);
        Assert.Empty(window.Blocks);
        Assert.Equal(
        [
            "Arjun s/o Ramasamy turned 60 in November, so his CPF is 12.5% and 12.5% from December.",
            "Farah Rahman: S$6,000 of her S$9,000 AWS gets CPF. That reaches this year's limit.",
            "Chen Mei Ling is in her 2nd year as a permanent resident: 9% and 15% until August 2027.",
            "Rizal bin Hamzah has no CPF. His MBMF of S$6.50 is paid to MUIS directly.",
            "SDL is S$63.55, so S$63 to pay: CPF Board rounds the total down to the dollar.",
            "Overtime is under 72 hours for everyone.",
        ], window.WorthKnowing);

        Assert.Equal(
            [("18,000.00", "net 15,174.00"), ("10,400.00", "net 8,317.00"), ("6,550.00", "net 5,218.00"), ("4,988.90", "net 4,356.90"),
             ("4,000.00", "net 3,398.50"), ("1,200.00", "net 956.00"), ("2,221.66", "net 2,215.16")],
            window.ReviewEmployees.Select(e => (e.Gross, e.Net)));

        SgPayRunReviewEmployee nurul = window.ReviewEmployees.Single(e => e.Name == "Nurul Huda binte Ismail");
        Assert.Equal(
        [
            ("Basic salary", "3,200.00"), ("Transport allowance", "150.00"), ("Annual wage supplement", "3,200.00"), ("Gross", "6,550.00"),
            ("CPF", "-1,310.00"), ("MBMF", "-22.00"), ("Net pay", "5,218.00"),
        ], nurul.Lines.Select(l => (l.Name, l.Amount)));
        Assert.Equal("Your cost on top: CPF 1,114.00 · SDL 11.25", nurul.EmployerCost);
        Assert.Equal("CPF Table 1, 55 and below: ordinary wages 3,350.00, additional wages 3,200.00", nurul.CpfWages);
        Assert.Equal(string.Empty, window.ReviewEmployees.Single(e => e.Name == "Rizal bin Hamzah").CpfWages);

        Assert.Equal("S$39,635.56", window.TotalNet);
        Assert.Equal("Paid to your employees on 31 December 2026", window.NetNote);
        Assert.Equal(
        [
            ("Owed to CPF Board", "S$14,231.50", "CPF 14,103.00 · funds 65.50 · SDL 63.00, by 14 Jan"),
            ("Owed to MUIS", "S$6.50", "MBMF for Rizal bin Hamzah, by 14 Jan"),
        ], window.Owed.Select(o => (o.Name, o.Amount, o.Note)));
        Assert.Equal("S$53,873.56", window.TotalCost);
        Assert.True(window.CanGoNext);
    }

    [Fact]
    public void ApprovingRecordsTheRunAndUndoTakesItBack()
    {
        using PayrollReleaseScope release = Singapore();
        int expenses = Company.Expenses.Count;
        SgPayRunModalViewModel window = Reviewed();

        window.NextCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Null(window.Draft);
        PayRun december = Company.PayRuns.Single(r => r.PeriodStart == SgSampleStaff.December);
        Assert.Equal(PayRunStatus.Approved, december.Status);
        Assert.Equal(47_360.56m, december.TotalGross);
        Assert.Equal(39_635.56m, december.Lines.Sum(l => l.NetPay));
        Assert.Equal(expenses + 7, Company.Expenses.Count);

        Undo();
        Assert.DoesNotContain(Company.PayRuns, r => r.PeriodStart == SgSampleStaff.December);
        Assert.Equal(expenses, Company.Expenses.Count);

        Redo();
        Assert.Contains(Company.PayRuns, r => r.PeriodStart == SgSampleStaff.December);
        Assert.Equal(expenses + 7, Company.Expenses.Count);
    }

    [Fact]
    public void ACitizenWithNoDateOfBirthBlocksApprove()
    {
        using PayrollReleaseScope release = Singapore();
        Company.Employees.Single(e => e.Id == SgSampleStaff.TanId).Sg!.DateOfBirth = null;
        SgPayRunModalViewModel window = Reviewed();

        SgPayRunBlock block = Assert.Single(window.Blocks);
        Assert.Equal("Add Tan Wei Ming's date of birth: CPF needs it for the age band.", block.Text);
        Assert.False(window.CanGoNext);

        window.NextCommand.Execute(null);
        Assert.True(window.IsOpen);
        Assert.DoesNotContain(Company.PayRuns, r => r.PeriodStart == SgSampleStaff.December);
    }

    [Fact]
    public void OnceDecemberIsApprovedStepOneOffersAnotherRunForIt()
    {
        using PayrollReleaseScope release = Singapore();
        Reviewed().NextCommand.Execute(null);

        SgPayRunModalViewModel window = OpenDecember();
        Assert.Equal("January 2027", window.MonthOptions[0].Label);
        SgPayRunMonthOption another = window.MonthOptions.Single(o => o.Label == "Another run for December 2026");
        Assert.True(another.IsSecondRun);

        window.SelectedMonth = another;
        Assert.Equal(December31, window.PayDate?.Date);
        window.NextCommand.Execute(null);
        Assert.Equal(7, window.Rows.Count);
        Assert.Equal("0.00", window.TotalGross);

        Row(window, "Tan Wei Ming").Bonus = "1,000.00";
        Assert.Equal("1,000.00", Row(window, "Tan Wei Ming").Gross);
        window.NextCommand.Execute(null);

        Assert.Equal([("Owed to CPF Board", "S$370.00", "CPF 370.00, by 14 Jan")], window.Owed.Select(o => (o.Name, o.Amount, o.Note)));
        Assert.Equal("net 800.00", window.ReviewEmployees.Single(e => e.Name == "Tan Wei Ming").Net);
    }

    [Fact]
    public void APayDateAfterTheMonthWarnsAboutTheBonusAndTheDate()
    {
        using PayrollReleaseScope release = Singapore();
        SgPayRunModalViewModel window = OpenDecember();
        window.PayDate = new DateTimeOffset(new DateTime(2027, 1, 8));
        window.NextCommand.Execute(null);
        Row(window, "Tan Wei Ming").Bonus = "5,200.00";
        window.NextCommand.Execute(null);

        Assert.Contains("CPF counts a bonus in the month it's paid. Pay it by 31 December 2026 or put it in next month's run.", window.WorthKnowing);
        Assert.Contains("The pay date is more than 7 days after the month ends. The Employment Act asks for pay by 7 January 2027.", window.WorthKnowing);
    }

    [Fact]
    public void ChangingCompanyDropsTheDraft()
    {
        using PayrollReleaseScope release = Singapore();
        SgPayRunModalViewModel window = Reviewed();
        Assert.NotNull(window.Draft);

        window.CloseForCompanyChange();

        Assert.False(window.IsOpen);
        Assert.Null(window.Draft);
        Assert.Empty(window.Rows);
        Assert.Empty(window.ReviewEmployees);
    }
}
