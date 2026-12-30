using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Tests.Services.Payroll.Za;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The EMP201 figures for Fynbos Bakery's December 2026, on 5 January 2027, with Sipho paid since March and Lerato since July.</summary>
[Collection("ModalViewModels")]
public class ZaEmp201ModalViewModelTests : ModalViewModelTestBase
{
    private const string Prn = "7230767891L26120043";

    private static readonly DateTime Today = new(2027, 1, 5);

    private readonly CompanyData _bakery = DecemberWithEarlierMonths();
    private readonly List<string> _copied = [];

    private ZaEmp201ModalViewModel Open()
    {
        var window = new ZaEmp201ModalViewModel(() => _bakery, () => Today, ZaOwedTestRuns.EditionFor, text =>
        {
            _copied.Add(text);
            return Task.FromResult(true);
        });
        window.Open(ZaOwedTestRuns.December);
        return window;
    }

    [Fact]
    public void December_ShowsEveryFigureOfTheEmp201()
    {
        var window = Open();

        Assert.True(window.IsOpen);
        Assert.Equal("EMP201 for December 2026", window.Title);
        Assert.Equal("Type these into the EMP201 on eFiling for period 202612.", window.Intro);
        Assert.Equal(
            [("PAYE", "27,429.71", true), ("SDL", "1,592.51", true), ("UIF", "1,455.76", true), ("Payroll liability", "30,477.98", false),
             ("Brought forward", "0.00", true), ("Calculated", "2,085.00", true), ("Utilised", "2,085.00", true), ("Carried forward", "0.00", false),
             ("PAYE payable", "25,344.71", false), ("Total payable", "28,392.98", false)],
            window.Rows.Select(r => (r.Label, r.Amount, r.CanCopy)));
        Assert.Equal("Employment Tax Incentive", window.Rows[4].Heading);
        Assert.True(window.ShowsEtiQuestion);
    }

    [Fact]
    public void TheEtiRows_GiveEachYoungEmployeesMonth()
    {
        var window = Open();

        Assert.Equal(
            [("Sipho Dlamini", "month 10", "R5,400.00", "173.33 hours", "1,500.00"),
             ("Lerato Khumalo", "month 6", "R6,720.00", "200.00 hours", "585.00"),
             ("Thabo Nkosi", "not counted: pay R7,532.31 is R7,500 or more", "", "", "0.00")],
            window.EtiEmployees.Select(r => (r.Name, r.Detail, r.Pay, r.Hours, r.Amount)));
    }

    [Fact]
    public void CopyingARow_PutsTheAmountOnTheClipboardAsEFilingTakesIt()
    {
        var window = Open();

        window.Rows[0].CopyCommand.Execute(null);

        Assert.Equal(["27429.71"], _copied);
        Assert.Equal("Copied PAYE.", window.StatusMessage);
    }

    [Fact]
    public void An18CharacterPrn_KeepsMarkAsSubmittedOff_WithTheMessage()
    {
        var window = Open();
        Assert.False(window.MarkSubmittedCommand.CanExecute(null));
        Assert.False(window.HasPrnError);

        window.Prn = "7230767891L2612004";

        Assert.False(window.MarkSubmittedCommand.CanExecute(null));
        Assert.Equal("A PRN is 19 characters.", window.PrnError);

        window.Prn = Prn;

        Assert.True(window.MarkSubmittedCommand.CanExecute(null));
        Assert.False(window.HasPrnError);
    }

    [Fact]
    public void Submitting_ShowsTheDayAndPrn_AndUndoTakesItBack()
    {
        var window = Open();
        var submitted = 0;
        window.Submitted += (_, _) => submitted++;

        window.Prn = Prn;
        window.MarkSubmittedCommand.Execute(null);

        Assert.Equal(1, submitted);
        Assert.True(window.IsSubmitted);
        Assert.Equal("Submitted 2027-01-05 · PRN " + Prn, window.SubmittedText);
        Assert.False(window.ShowsPrnBox);
        Assert.Equal(Prn, ZaEmp201.Submitted(_bakery, ZaOwedTestRuns.December)!.Reference);
        ZaEtiMonth eti = ZaEmp201.SubmittedEti(_bakery, ZaOwedTestRuns.December)!;
        Assert.Equal((0m, 2_085.00m, 2_085.00m, 0m), (eti.BroughtForward, eti.Calculated, eti.Utilised, eti.CarriedForward));

        Undo();

        Assert.Equal(2, submitted);
        Assert.False(window.IsSubmitted);
        Assert.True(window.ShowsPrnBox);
        Assert.Null(ZaEmp201.Submitted(_bakery, ZaOwedTestRuns.December));

        Redo();

        Assert.True(window.IsSubmitted);
        Assert.Equal(Prn, ZaEmp201.Submitted(_bakery, ZaOwedTestRuns.December)!.Reference);
    }

    [Fact]
    public void AChangeAfterSubmitting_ShowsTheOldAndNewFigures_AndOffersThePrnAgain()
    {
        ZaEmp201.MarkSubmitted(_bakery, ZaEmp201.For(_bakery, ZaOwedTestRuns.December, ZaOwedTestRuns.EditionFor), Prn, new DateTime(2027, 1, 4));
        ZaOwedTestRuns.Void(_bakery, _bakery.PayRuns.Single(r => r.PayDate == ZaOwedTestRuns.NewYearWeek && r.VoidsPayRunId == null));

        var window = Open();

        Assert.True(window.IsSubmitted);
        Assert.True(window.IsChanged);
        Assert.Equal("Submitted 2027-01-04 · PRN " + Prn, window.SubmittedText);
        Assert.Contains("Utilised: 2,085.00 when submitted, 3,000.00 now", window.ChangedLines);
        Assert.True(window.ShowsPrnBox);
        Assert.Equal(Prn, window.Prn);
    }

    [Fact]
    public void MarkingNotSubmitted_ShowsThePrnBoxAgain()
    {
        ZaEmp201.MarkSubmitted(_bakery, ZaEmp201.For(_bakery, ZaOwedTestRuns.December, ZaOwedTestRuns.EditionFor), Prn, new DateTime(2027, 1, 4));
        var window = Open();

        window.UnmarkCommand.Execute(null);

        Assert.False(window.IsSubmitted);
        Assert.Null(ZaEmp201.Submitted(_bakery, ZaOwedTestRuns.December));

        Undo();

        Assert.True(window.IsSubmitted);
    }

    [Fact]
    public void ClosingForACompanyChange_DropsTheTypedPrn()
    {
        var window = Open();
        window.Prn = Prn;

        window.CloseForCompanyChange();

        Assert.False(window.IsOpen);
        Assert.Equal(string.Empty, window.Prn);
        Assert.Empty(window.Rows);
        Assert.Empty(window.EtiEmployees);
    }

    /// <summary>December's runs plus a run each month from March for Sipho and from July for Lerato, each taking the month's ETI off so nothing is carried into December.</summary>
    private static CompanyData DecemberWithEarlierMonths()
    {
        CompanyData data = ZaOwedTestRuns.DecemberCompany();
        Employee sipho = ZaOwedTestRuns.Find(data, "Sipho"), lerato = ZaOwedTestRuns.Find(data, "Lerato");
        for (DateTime month = new(2026, 3, 1); month < ZaOwedTestRuns.December; month = month.AddMonths(1))
        {
            List<PayRunLine> lines = [Line(sipho, 5_400.00m, 173.33m)];
            if (month.Month >= 7)
            {
                lines.Add(Line(lerato, 5_120.00m, 160m));
            }

            PayRun run = ZaOwedTestRuns.Approve(data, new PayRun
            {
                Id = $"PR-{month:yyyyMM}-E",
                PayDate = new DateTime(month.Year, month.Month, 20),
                PeriodStart = month,
                PeriodEnd = month.AddMonths(1).AddDays(-1),
                RateEditionId = "ZA-2027",
                Lines = lines,
            });
            decimal eti = ZaEti.ForCompanyMonth(data, month, ZaOwedTestRuns.EditionFor).Sum(l => l.Result.Amount);
            run.Lines[0].Za!.Statutory.Add(ZaOwedTestRuns.Sars(ZaStatutoryCodes.Eti, 0m, -eti, 0m));
        }

        return data;
    }

    private static PayRunLine Line(Employee employee, decimal pay, decimal hours) => new()
    {
        EmployeeId = employee.Id,
        EmployeeName = employee.Name,
        PayPeriodsPerYear = 12,
        GrossPay = pay,
        NetPay = pay,
        Za = new ZaPayLine
        {
            Frequency = PayFrequency.Monthly,
            PeriodsInYear = 12,
            TaxYear = 2027,
            Tax = new ZaTaxWorking { Remuneration = pay },
            OrdinaryHours = hours,
        },
    };
}
