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

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Singapore employee window on the bakery as of Thursday 31 December 2026, with October to December run, as design P4 sketches it.</summary>
public class SgEmployeeModalViewModelTests : ModalViewModelTestBase
{
    private static readonly DateTime LastDayOf2026 = new(2026, 12, 31);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-sg-employee-window-" + Guid.NewGuid().ToString("N"));

    private readonly SgPayrollRateService _rates;

    public SgEmployeeModalViewModelTests()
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
            PayRun run = service.CreateDraft(Company, month, payDate)!;
            if (month == SgSampleStaff.December)
            {
                foreach (PayRunLine line in run.Lines)
                    SgSampleStaff.EnterDecember(line);
                service.Recalculate(Company, run);
            }

            run.Status = PayRunStatus.Approved;
            Company.PayRuns.Add(run);
        }
    }

    private static PayrollReleaseScope Singapore() => new(ZaPayrollRelease.Ready, singapore: true);

    private Employee Staff(string id) => Company.Employees.Single(e => e.Id == id);

    private SgEmployeeModalViewModel Edit(string id)
    {
        var window = new SgEmployeeModalViewModel(_rates, LastDayOf2026);
        window.OpenEdit(Staff(id));
        return window;
    }

    [Fact]
    public void ChensDetailsShowHerPrYearAndPart4Cover()
    {
        using PayrollReleaseScope release = Singapore();
        SgEmployeeModalViewModel window = Edit(SgSampleStaff.ChenId);

        Assert.True(window.IsOpen);
        Assert.Equal("Edit employee: Chen Mei Ling", window.Title);
        Assert.Equal("Chen Mei Ling", window.FullName);
        Assert.Equal("T0512345Z", window.IdNumber);
        Assert.Equal("NRIC", window.IdKind);
        Assert.True(window.IsPermanentResident);
        Assert.False(window.IsForeigner);
        Assert.Equal("2nd year as a permanent resident until 31 August 2027. Full CPF rates from 1 September 2027.", window.PrLine);
        Assert.Equal("Part 4 of the Employment Act covers her: overtime, rest day and public holiday pay rules apply.", window.Part4Line);
        Assert.Equal("7 days a year in her 1st year of service", window.LeaveHelp);
        Assert.Equal("OCBC", window.Banks[window.BankIndex].Label);
        Assert.Equal("601234567001", window.BankAccount);
        Assert.Equal("7", window.UnusedLeave);
    }

    [Fact]
    public void ChensPayTabShowsHerRatesOfPayAndCost()
    {
        using PayrollReleaseScope release = Singapore();
        SgEmployeeModalViewModel window = Edit(SgSampleStaff.ChenId);

        Assert.False(window.IsHourly);
        Assert.Equal(["Basic salary"], window.SalaryRows.Select(r => r.Name));
        Assert.Equal(["4,000.00"], window.SalaryRows.Select(r => r.Monthly));
        Assert.Equal(
        [
            ("Gross rate (leave, notice and holidays)", "4,000.00"),
            ("Hourly basic (overtime)", "20.98"),
            ("Daily basic (rest day and holiday work)", "184.62"),
            ("Your CPF", "360.00"),
            ("SDL", "10.00"),
            ("Cost a month", "4,370.00"),
        ], window.PayFigures.Select(f => (f.Name, f.Amount)));
        Assert.Equal("Earlier salaries: none", window.EarlierSalaries);
    }

    [Fact]
    public void ANonWorkmanManagerIsOutsidePart4()
    {
        using PayrollReleaseScope release = Singapore();
        SgEmployeeModalViewModel window = Edit(SgSampleStaff.FarahId);
        Assert.Equal("Part 4 doesn't cover her: she's a manager or executive.", window.Part4Line);

        window = Edit(SgSampleStaff.TanId);
        Assert.Equal("Part 4 doesn't cover him: a non-workman earning over S$2,600.", window.Part4Line);

        window.Workman = true;
        Assert.Equal("Part 4 doesn't cover him: a workman earning over S$4,500.", window.Part4Line);
    }

    [Fact]
    public void ArjunsCpfTabShowsHisNewBandAndBonusRoom()
    {
        using PayrollReleaseScope release = Singapore();
        SgEmployeeModalViewModel window = Edit(SgSampleStaff.ArjunId);

        Assert.True(window.HasCpf);
        Assert.Equal(
            "Table 1 (citizen), above 60 to 65 from 1 December 2026: 12.5% from you, 12.5% from him. His 60th birthday was 20 November 2026.",
            window.CpfLine);
        Assert.Equal("From January 2027 the rates for his age go up to 13% and 13%.", window.CpfNextYearLine);
        Assert.Equal("S$70,611.10", window.BonusRoom);
        Assert.Equal("Worked out as S$102,000 less S$28,988.90 of ordinary wages and S$2,400.00 of bonuses that already had CPF.", window.BonusRoomNote);

        SgEmployeeFundRow sinda = Assert.Single(window.FundRows);
        Assert.Equal(SgFund.Sinda, sinda.Fund);
        Assert.Equal("SINDA (Indian)", sinda.Label);
        Assert.Equal("S$9.00 this month", sinda.ThisMonth);

        sinda.ModeIndex = 1;
        Assert.Equal("S$0.00 this month", sinda.ThisMonth);
        Assert.True(sinda.IsOptedOut);
    }

    [Fact]
    public void FarahsEarlierMonthsAddUpAsTheSketchShows()
    {
        using PayrollReleaseScope release = Singapore();
        SgEmployeeModalViewModel window = Edit(SgSampleStaff.FarahId);

        Assert.Equal(9, window.EarlierMonths.Count);
        Assert.Equal("Jan 2026", window.EarlierMonths[0].MonthLabel);
        Assert.Equal("Sep 2026", window.EarlierMonths[^1].MonthLabel);
        Assert.Equal("CPF, hers", window.CpfEmployeeHeader);
        Assert.Equal("MBMF", window.FundHeader);
        Assert.Equal("81,000.00", window.TotalOw);
        Assert.Equal("0.00", window.TotalAw);
        Assert.Equal("14,400", window.TotalCpfEmployee);
        Assert.Equal("12,240", window.TotalCpfEmployer);
        Assert.Equal("216.00", window.TotalFund);
        Assert.Equal("81,000.00", window.Ir8aAmounts.Single(a => a.Key == "salary").Amount);
    }

    [Fact]
    public void SavingKeepsTheMbmfMendakiSplitOfEachEarlierMonth()
    {
        using PayrollReleaseScope release = Singapore();
        SgEmployeeModalViewModel window = Edit(SgSampleStaff.FarahId);

        window.SaveCommand.Execute(null);

        Assert.False(window.IsOpen);
        SgEmployee farah = Staff(SgSampleStaff.FarahId).Sg!;
        Assert.Equal(9, farah.EarlierMonths.Count);
        Assert.All(farah.EarlierMonths, m => Assert.Equal(8.00m, m.MbmfMendaki));
        Assert.Equal(81_000m, Assert.Single(farah.EarlierIr8a).Salary);
    }

    [Fact]
    public void ChenJoinedThisYearAndHerRunMonthsCantBeAdded()
    {
        using PayrollReleaseScope release = Singapore();
        SgEmployeeModalViewModel window = Edit(SgSampleStaff.ChenId);

        Assert.Equal("Chen Mei Ling joined on 1 July 2026. Add the months you paid before using Argo Books.", window.EarlierNote);
        Assert.Equal("CDAC", window.FundHeader);
        Assert.Equal("1,000", window.TotalCpfEmployee);
        Assert.Equal("680", window.TotalCpfEmployer);

        window.AddMonthCommand.Execute(null);

        Assert.Equal(3, window.EarlierMonths.Count);
        Assert.Equal("Every month up to December 2026 is already here or run in Argo Books.", window.EarlierError);
    }

    [Fact]
    public void AMonthIsAddedAfterTheLastOneWithItsFigures()
    {
        using PayrollReleaseScope release = Singapore();
        Staff(SgSampleStaff.TanId).Sg!.EarlierMonths.RemoveAll(m => m.Month.Month >= 8);
        SgEmployeeModalViewModel window = Edit(SgSampleStaff.TanId);

        window.AddMonthCommand.Execute(null);

        Assert.Equal(8, window.EarlierMonths.Count);
        Assert.Equal("Aug 2026", window.EarlierMonths[^1].MonthLabel);
        Assert.Equal("5,200.00", window.EarlierMonths[^1].Ow);
        Assert.Equal(string.Empty, window.EarlierError);
    }

    [Fact]
    public void AWrongCheckLetterOrAShortNricStopsSave()
    {
        using PayrollReleaseScope release = Singapore();
        SgEmployeeModalViewModel window = Edit(SgSampleStaff.TanId);

        window.SelectedTab = 2;
        window.IdNumber = "S1234567A";
        window.SaveCommand.Execute(null);

        Assert.True(window.IsOpen);
        Assert.Equal(0, window.SelectedTab);
        Assert.Equal("The last letter of this NRIC doesn't match its digits. Check it against the card.", window.IdNumberError);
        Assert.Equal("S8023456B", Staff(SgSampleStaff.TanId).Sg!.IdNumber);

        window.IdNumber = "S123";
        window.SaveCommand.Execute(null);

        Assert.True(window.IsOpen);
        Assert.Equal("An NRIC is S or T, 7 digits and a letter, like S1234567D.", window.IdNumberError);

        window.CitizenshipIndex = (int)SgCitizenship.Foreigner;
        window.IdNumber = "G123";
        window.SaveCommand.Execute(null);

        Assert.Equal("A FIN is F, G or M, 7 digits and a letter.", window.IdNumberError);
    }

    [Fact]
    public void AForeignerHidesThePrBoxesAndShowsThePass()
    {
        using PayrollReleaseScope release = Singapore();
        SgEmployeeModalViewModel window = Edit(SgSampleStaff.ChenId);

        window.CitizenshipIndex = (int)SgCitizenship.Foreigner;

        Assert.False(window.IsPermanentResident);
        Assert.True(window.IsForeigner);
        Assert.False(window.HasCpf);
        Assert.Equal("No CPF for foreigners.", window.NoCpfLine);

        SgEmployeeModalViewModel rizal = Edit(SgSampleStaff.RizalId);
        Assert.True(rizal.IsForeigner);
        Assert.Equal("Work Permit", rizal.Passes[rizal.PassIndex].Label);
        Assert.Equal("FIN", rizal.IdKind);
        Assert.Equal("No CPF for foreigners.", rizal.NoCpfLine);
        SgEmployeeFundRow mbmf = Assert.Single(rizal.FundRows);
        Assert.Equal("MBMF (Muslim)", mbmf.Label);
        Assert.Equal("S$6.50 this month, paid to MUIS", mbmf.ThisMonth);
    }

    [Fact]
    public void AnHourlyEmployeesPayTabShowsHisRateAndHours()
    {
        using PayrollReleaseScope release = Singapore();
        SgEmployeeModalViewModel window = Edit(SgSampleStaff.DanielId);

        Assert.True(window.IsHourly);
        Assert.Equal("12.50", window.HourlyRate);
        Assert.Equal("22", window.UsualHours);
        Assert.Equal(
        [
            ("Hourly basic (overtime)", "12.50"),
            ("Daily basic (rest day and holiday work)", "55.00"),
            ("A usual month", "1,191.67"),
            ("Your CPF", "203.00"),
            ("SDL", "2.98"),
            ("Cost a month", "1,397.65"),
        ], window.PayFigures.Select(f => (f.Name, f.Amount)));
    }

    [Fact]
    public void AnHourlyEmployeeIsCoveredByPart4UnlessHeManages()
    {
        using PayrollReleaseScope release = Singapore();
        SgEmployeeModalViewModel window = Edit(SgSampleStaff.DanielId);
        window.HourlyRate = "15.00";
        window.UsualHours = "44";

        Assert.Equal("Part 4 of the Employment Act covers him: overtime, rest day and public holiday pay rules apply.", window.Part4Line);

        window.ManagerOrExecutive = true;
        Assert.Equal("Part 4 doesn't cover him: he's a manager or executive.", window.Part4Line);
    }

    [Fact]
    public void ANewEmployeesPreviewsSayTheyUntilTheSexIsChosen()
    {
        using PayrollReleaseScope release = Singapore();
        var window = new SgEmployeeModalViewModel(_rates, LastDayOf2026);
        window.OpenAdd();
        window.Workman = true;
        window.StartDate = new DateTimeOffset(new DateTime(2026, 12, 1));

        Assert.Equal("Part 4 of the Employment Act covers them: overtime, rest day and public holiday pay rules apply.", window.Part4Line);
        Assert.EndsWith("days a year in their 1st year of service", window.LeaveHelp);
        Assert.Equal("CPF, theirs", window.CpfEmployeeHeader);

        window.SexIndex = (int)SgSex.Male;

        Assert.Equal("Part 4 of the Employment Act covers him: overtime, rest day and public holiday pay rules apply.", window.Part4Line);
        Assert.Equal("CPF, his", window.CpfEmployeeHeader);
    }

    [Fact]
    public void ANewEmployeeSavesWithTheirSingaporeDetailsAndFullName()
    {
        using PayrollReleaseScope release = Singapore();
        var window = new SgEmployeeModalViewModel(_rates, LastDayOf2026);
        window.OpenAdd();

        Assert.True(window.IsAdding);
        Assert.Equal("Add employee", window.Title);
        Assert.Equal(["Basic salary"], window.SalaryRows.Select(r => r.Name));
        Assert.Equal(-1, window.SexIndex);

        window.FullName = "Siti Aminah binte Yusof";
        window.IdNumber = "s1234567d";
        window.DateOfBirth = new DateTimeOffset(new DateTime(1992, 4, 18));
        window.CitizenshipIndex = (int)SgCitizenship.Citizen;
        window.RaceIndex = (int)SgRace.Malay;
        window.Muslim = true;
        window.JobTitle = "Baker";
        window.Workman = true;
        window.StartDate = new DateTimeOffset(new DateTime(2026, 12, 1));
        window.PostalCode = "199463";
        window.SalaryRows[0].Monthly = "3,000";
        window.SelectedTab = 1;
        window.SaveCommand.Execute(null);

        Assert.True(window.IsOpen);
        Assert.Equal(0, window.SelectedTab);
        Assert.Equal("Choose their sex.", window.SexError);

        window.SexIndex = (int)SgSex.Female;
        window.SaveCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal(8, Company.Employees.Count);
        Employee siti = Company.Employees[^1];
        Assert.Equal("Siti Aminah binte Yusof", siti.Name);
        Assert.Equal(PayType.Salary, siti.PayType);
        Assert.Equal(36_000m, siti.PayRate);
        Assert.Equal(new DateTime(2026, 12, 1), siti.StartDate);
        Assert.Equal("199463", siti.Address.ZipCode);
        SgEmployee sg = Assert.IsType<SgEmployee>(siti.Sg);
        Assert.Equal("S1234567D", sg.IdNumber);
        Assert.Equal(SgIdType.Nric, sg.IdType);
        Assert.Equal(SgSex.Female, sg.Sex);
        Assert.Equal(SgCitizenship.Citizen, sg.Citizenship);
        Assert.True(sg.Muslim);
        Assert.True(sg.Workman);
        Assert.Equal(SgWorkWeek.FiveDays, sg.WorkWeek);
        Assert.Equal(DayOfWeek.Sunday, sg.RestDay);
        SgSalary salary = Assert.Single(sg.Salaries);
        Assert.Equal(new DateTime(2026, 12, 1), salary.From);
        Assert.Equal(("basic", 3_000m), (Assert.Single(salary.Items).ItemId, salary.Items[0].MonthlyAmount));

        Undo();
        Assert.DoesNotContain(Company.Employees, e => e.Name == "Siti Aminah binte Yusof");
        Redo();
        Assert.Contains(Company.Employees, e => e.Name == "Siti Aminah binte Yusof");
    }

    [Fact]
    public void AnEditIsSavedInPlaceAndUndone()
    {
        using PayrollReleaseScope release = Singapore();
        Employee chen = Staff(SgSampleStaff.ChenId);
        SgEmployeeModalViewModel window = Edit(SgSampleStaff.ChenId);

        window.JobTitle = "Head pastry chef";
        window.FundRows.Single().ModeIndex = 2;
        window.FundRows.Single().FixedAmount = "3.00";
        window.CommunityChest = true;
        window.CommunityChestAmount = "5";
        window.SaveCommand.Execute(null);

        Assert.Same(chen, Staff(SgSampleStaff.ChenId));
        Assert.Equal("Head pastry chef", chen.Sg!.JobTitle);
        Assert.Equal(
            [(SgFund.Cdac, SgFundMode.Fixed, 3m), (SgFund.CommunityChest, SgFundMode.Fixed, 5m)],
            chen.Sg.Funds.Select(f => (f.Fund, f.Mode, f.FixedAmount)));
        Assert.Equal(3, chen.Sg.EarlierMonths.Count);

        Undo();
        Assert.Equal("Pastry chef", chen.Sg!.JobTitle);
        Assert.Empty(chen.Sg.Funds);
        Redo();
        Assert.Equal("Head pastry chef", chen.Sg!.JobTitle);
    }

    [Fact]
    public void LeavingClosesTheWindowForASavedEmployeeOnly()
    {
        using PayrollReleaseScope release = Singapore();
        SgEmployeeModalViewModel window = Edit(SgSampleStaff.RizalId);
        Assert.False(window.IsAdding);

        window.LeavingCommand.Execute(null);
        Assert.False(window.IsOpen);

        window.OpenAdd();
        Assert.True(window.IsAdding);
        window.CloseForCompanyChange();
        Assert.False(window.IsOpen);
    }
}
