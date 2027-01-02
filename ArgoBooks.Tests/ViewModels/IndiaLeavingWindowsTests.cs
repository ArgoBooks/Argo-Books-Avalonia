using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.India;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The final settlement and Bonus and gratuity windows on the sample shop after April to December are paid.</summary>
public class IndiaLeavingWindowsTests : ModalViewModelTestBase
{
    private static readonly DateTime January15 = new(2027, 1, 15);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-leaving-window-" + Guid.NewGuid().ToString("N"));

    private readonly IndiaPayrollRateService _rates;

    public IndiaLeavingWindowsTests()
    {
        var staff = IndiaSampleStaff.Company();
        Company.Settings.Company.Country = "India";
        Company.Settings.Company.ProvinceState = "MH";
        Company.Settings.Localization.Currency = "INR";
        Company.Settings.Localization.DateFormat = "DD/MM/YYYY";
        Company.Settings.Company.IndiaPayroll = new IndiaPayrollSetup { MinimumWage = 13_450m };
        Company.Employees.AddRange(staff.Employees);
        Amit.India!.UnusedLeaveDays = 6m;

        _rates = new IndiaPayrollRateService(new UsCachePlatformService(_cache));
        _rates.GetAll();
        var service = new IndiaPayrollService(new IndiaPayrollEngine(), _rates);
        for (var month = new DateTime(2026, 4, 1); month < new DateTime(2027, 1, 1); month = month.AddMonths(1))
        {
            DateTime end = month.AddMonths(1).AddDays(-1);
            PayRun run = service.CreateDraft(Company, end, month, end)!;
            if (month.Month == 12)
            {
                IndiaSampleStaff.EnterDecember(run);
                service.Recalculate(Company, run);
            }

            run.Status = PayRunStatus.Approved;
            Company.PayRuns.Add(run);
        }

        Amit.EndDate = January15;
    }

    private Employee Amit => Company.Employees.Single(e => e.Name == "Amit Shinde");

    private IndiaFinalSettlementModalViewModel OpenSettlement(Employee employee)
    {
        var window = new IndiaFinalSettlementModalViewModel(_rates, January15);
        window.Open(employee);
        return window;
    }

    [Fact]
    public void TheSettlementWindowShowsSectionThreesFigures()
    {
        IndiaFinalSettlementModalViewModel window = OpenSettlement(Amit);

        Assert.Equal("Final settlement · Amit Shinde", window.Title);
        Assert.Equal(January15, window.LastWorkingDay!.Value.Date);
        Assert.Equal("Pay by Monday 18 January 2027: final pay is due within 2 working days.", window.PayByNote);
        Assert.Equal(
        [
            ("Pay for 1–15 January (15 of 31 days)", "8,710.00"),
            ("Leave not taken (6 days)", "2,862.00"),
            ("Bonus for 2026-27 so far (8.33%)", "9,800.00"),
            ("Gratuity: not due. He has 3 years 10 months; it needs 5.", "0.00"),
            ("Gross", "21,372.00"),
        ], window.Earnings.Select(l => (l.Name, l.Amount)));
        Assert.Equal(
        [
            ("PF", "-720.00"), ("ESI", "-45.00"), ("Professional Tax (January)", "-200.00"), ("Income tax (TDS)", "0.00"),
        ], window.Deductions.Select(l => (l.Name, l.Amount)));
        Assert.Equal("20,407.00", window.NetPay);
        Assert.Equal("Mark his exit on the EPFO portal: date of exit 15/01/2027, reason “Cessation (Short Service)”.", window.AfterPaying[0]);
        Assert.Equal(
            "January's ESI file will show 15 days, and February's will show him with 0 days, reason “Left Service” (code 2) and last working day 15/01/2027.",
            window.AfterPaying[1]);
        Assert.Equal("His salary and tax statement for 2026-27 comes with everyone's in June.", window.AfterPaying[2]);
        Assert.Contains(window.Checks, c => c.Contains("divided by 26 days"));
        Assert.True(window.ApproveCommand.CanExecute(null));
    }

    [Fact]
    public void AdvancesComeOffNetPayAsTheyAreTyped()
    {
        IndiaFinalSettlementModalViewModel window = OpenSettlement(Amit);

        window.Advances = "1,000";

        Assert.Equal("19,407.00", window.NetPay);

        window.Advances = "abc";

        Assert.False(window.ApproveCommand.CanExecute(null));
        Assert.True(window.HasError);
    }

    [Fact]
    public void MisconductIsOnlyAskedOnDismissalAndTakesTheBonus()
    {
        IndiaFinalSettlementModalViewModel window = OpenSettlement(Amit);
        Assert.False(window.IsDismissed);

        window.ReasonIndex = 1;
        window.Misconduct = true;

        Assert.True(window.IsDismissed);
        Assert.Contains(window.Earnings, l => l.Name == "Bonus: none after dismissal for misconduct");
        Assert.Equal("10,607.00", window.NetPay);

        window.ReasonIndex = 0;

        Assert.False(window.Misconduct);
    }

    [Fact]
    public void ApprovingArchivesAmitAndUndoBringsHimBack()
    {
        int runs = Company.PayRuns.Count;
        IndiaFinalSettlementModalViewModel window = OpenSettlement(Amit);
        var changed = 0;
        window.SettlementChanged += (_, _) => changed++;

        window.ApproveCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.True(Amit.IsArchived);
        Assert.Equal(runs + 1, Company.PayRuns.Count);
        Assert.NotNull(Company.PayRuns[^1].Lines[0].India!.Settlement);
        Assert.Equal(1, changed);

        Undo();

        Assert.False(Amit.IsArchived);
        Assert.Equal(runs, Company.PayRuns.Count);
        Assert.Equal(6m, Amit.India!.UnusedLeaveDays);

        Redo();

        Assert.True(Amit.IsArchived);
    }

    [Fact]
    public void ASettledEmployeeCantBeSettledAgainUntilTheFirstIsVoided()
    {
        Employee rahul = Company.Employees.Single(e => e.Name == "Rahul Patil");
        OpenSettlement(rahul).ApproveCommand.Execute(null);
        string runId = Company.PayRuns[^1].Id;

        IndiaFinalSettlementModalViewModel again = OpenSettlement(rahul);

        Assert.Equal($"Rahul's final settlement is already paid in pay run {runId}. Void that pay run first to settle again.", again.Error);
        Assert.False(again.ApproveCommand.CanExecute(null));
        Assert.Empty(again.Earnings);
    }

    [Fact]
    public void TheNextPayRunIsStillJanuaryAfterASettlementForPartOfIt()
    {
        OpenSettlement(Amit).ApproveCommand.Execute(null);

        var payRun = new IndiaPayRunModalViewModel(_rates, January15);
        payRun.Open();

        Assert.Equal(new DateTime(2027, 1, 1), payRun.PeriodStart!.Value.Date);
        Assert.DoesNotContain(payRun.SelectableEmployees, e => e.Id == Amit.Id);
    }

    [Fact]
    public void TheBonusTabShowsSectionThreesFigures()
    {
        var window = new IndiaBonusGratuityModalViewModel(_rates, January15);
        window.Open();

        Assert.Equal("Bonus for 2026-27 at", window.BonusTitle);
        Assert.Equal("Pay by 30 November 2027. Worked out on Code wages up to the ₹13,450 minimum wage.", window.BonusPayBy);
        Assert.Equal(
        [
            ("Rahul Patil", "No: wages over ₹21,000", "–", "–"),
            ("Priya Kulkarni", "No: wages over ₹21,000", "–", "–"),
            ("Sneha Joshi", "Yes", "1,21,050.00", "10,088.00"),
            ("Amit Shinde", "Yes (paid in his final settlement)", "1,11,600.00", "9,300.00"),
            ("Vikas More", "Yes", "1,21,050.00", "10,088.00"),
            ("Meena Gaikwad", "Yes", "1,03,500.00", "8,625.00"),
        ], window.BonusRows.Select(r => (r.Employee, r.CanGetIt, r.Wages, r.Bonus)));
        Assert.Equal("38,101.00", window.BonusTotal);
        Assert.False(window.HasBonusError);
        Assert.Equal("Bonus is required once you have 20 employees. You've turned it on by choice.", window.BonusRequired);
        Assert.False(window.BonusRows.Single(r => r.Employee == "Amit Shinde").CanPay);
    }

    [Fact]
    public void TheBonusTabWorksAtTheLegalMinimumBeforePayrollSetupIsSaved()
    {
        Company.Settings.Company.IndiaPayroll = null;
        var window = new IndiaBonusGratuityModalViewModel(_rates, January15);
        window.Open();

        // Without a minimum wage entered, bonus is worked out on 7,000 a month: nine months of it, a twelfth of which is 5,250.
        Assert.Equal("8.33", window.BonusPercent);
        Assert.Equal("5,250.00", window.BonusRows.Single(r => r.Employee == "Sneha Joshi").Bonus);

        window.BonusPercent = "10";
        window.CloseCommand.Execute(null);

        Assert.Equal(10m, Company.Settings.Company.IndiaPayroll!.BonusPercent);
    }

    [Fact]
    public void ABonusPercentageOutsideTheLawIsRefusedAndAGoodOneIsKeptOnClose()
    {
        var window = new IndiaBonusGratuityModalViewModel(_rates, January15);
        window.Open();

        window.BonusPercent = "25";

        Assert.Equal("Enter a percentage from 8.33 to 20.", window.BonusError);
        Assert.False(window.AddToPayRunCommand.CanExecute(null));

        window.BonusPercent = "10";

        Assert.False(window.HasBonusError);
        Assert.Equal("12,105.00", window.BonusRows.Single(r => r.Employee == "Sneha Joshi").Bonus);
        window.CloseCommand.Execute(null);
        Assert.Equal(10m, Company.Settings.Company.IndiaPayroll!.BonusPercent);

        Undo();

        Assert.Equal(IndiaLeaving.OneTwelfthPercent, Company.Settings.Company.IndiaPayroll.BonusPercent);

        window.Open();
        window.BonusPercent = "9";
        window.BonusPercent = "8.33";

        Assert.False(window.HasBonusError);
        Assert.Equal("10,088.00", window.BonusRows.Single(r => r.Employee == "Sneha Joshi").Bonus);
    }

    [Fact]
    public void UndoingTheBonusPercentage_AfterAPayrollSetupSaveIsUndone_PutsItBack()
    {
        var window = new IndiaBonusGratuityModalViewModel(_rates, January15);
        window.Open();
        window.BonusPercent = "12";
        window.CloseCommand.Execute(null);
        var setup = new IndiaPayrollSetupModalViewModel(_rates, January15);
        setup.Open();
        setup.MinimumWage = "14,000";
        setup.SaveCommand.Execute(null);
        Assert.Equal(14_000m, Company.Settings.Company.IndiaPayroll!.MinimumWage);

        Undo();
        Undo();

        Assert.Equal(13_450m, Company.Settings.Company.IndiaPayroll!.MinimumWage);
        Assert.Equal(IndiaLeaving.OneTwelfthPercent, Company.Settings.Company.IndiaPayroll.BonusPercent);

        Redo();

        Assert.Equal(12m, Company.Settings.Company.IndiaPayroll!.BonusPercent);
    }

    [Fact]
    public void ADeathIsDeathInServiceForTheEpfoAndExpiredForEsic()
    {
        IndiaFinalSettlementModalViewModel window = OpenSettlement(Amit);

        window.ReasonIndex = window.LeavingReasons.Select(r => r.Value).ToList().IndexOf(IndiaLeavingReason.Death);

        Assert.Equal("Mark his exit on the EPFO portal: date of exit 15/01/2027, reason “Death in Service”.", window.AfterPaying[0]);
        Assert.Equal(
            "January's ESI file will show 15 days, and February's will show him with 0 days, reason “Expired” (code 5) and last working day 15/01/2027.",
            window.AfterPaying[1]);

        window.ReasonIndex = window.LeavingReasons.Select(r => r.Value).ToList().IndexOf(IndiaLeavingReason.Disablement);

        Assert.Equal("Mark his exit on the EPFO portal: date of exit 15/01/2027, reason “Permanent Disablement”.", window.AfterPaying[0]);
        Assert.Contains("reason “Left Service” (code 2)", window.AfterPaying[1]);
    }

    [Fact]
    public void RetrenchingRahulPaysCompensationAndNamesTheReskillingFund()
    {
        IndiaFinalSettlementModalViewModel window = OpenSettlement(Company.Employees.Single(e => e.Name == "Rahul Patil"));

        window.ReasonIndex = window.LeavingReasons.Select(r => r.Value).ToList().IndexOf(IndiaLeavingReason.Retrenched);

        Assert.Contains(("Retrenchment compensation for 8 years of service", "1,56,000.00"), window.Earnings.Select(l => (l.Name, l.Amount)));
        Assert.Contains("The business also owes the worker re-skilling fund 15 days' wages last drawn, under section 83 of the Industrial Relations Code.",
            window.AfterPaying);
        Assert.Contains(window.Checks, c => c.Contains("half a month's average Code wages"));
    }

    [Fact]
    public void ADeathSettlementSaysAPaymentToTheHeirsMayNotBeTaxableAsSalary()
    {
        IndiaFinalSettlementModalViewModel window = OpenSettlement(Amit);
        Assert.Equal(string.Empty, window.TaxNote);

        window.ReasonIndex = window.LeavingReasons.Select(r => r.Value).ToList().IndexOf(IndiaLeavingReason.Death);

        Assert.Equal("A payment to the heirs after a death may not be taxable as salary. Check the income tax with a CA before you pay.", window.TaxNote);
    }

    [Fact]
    public void TheGratuityTabShowsSectionThreesFigures()
    {
        var window = new IndiaBonusGratuityModalViewModel(_rates, January15);
        window.Open(1);

        Assert.Equal("What each employee would get if they left on 31 December 2026.", window.GratuityAsOf);
        Assert.Equal("15 days' wages for each year of service: Code wages × 15 ÷ 26 × years.", window.GratuityFormula);
        Assert.Equal("Over 6 months counts as a full year. The most is ₹20,00,000.", window.GratuityCeiling);
        Assert.Equal(
        [
            ("Rahul Patil", "7 years 7 months", "(counts as 8)", "39,000.00", "1,80,000.00", ""),
            ("Vikas More", "5 years 4 months", "(counts as 5)", "17,600.00", "50,769.00", ""),
            ("Amit Shinde", "3 years 9 months", "", "", "", "Not yet: needs 5 years"),
            ("Priya Kulkarni", "2 years 5 months", "", "", "", "Not yet"),
            ("Sneha Joshi", "1 year 11 months", "", "", "", "Not yet"),
            ("Meena Gaikwad", "9 months", "", "", "", "Not yet"),
        ], window.GratuityRows.Select(r => (r.Employee, r.Service, r.CountsAs, r.CodeWages, r.Gratuity, r.NotYet)));
        Assert.Equal("2,30,769.00", window.GratuityTotal);
        Assert.False(window.HasGratuityOwed);
    }

    [Fact]
    public void AGratuityLeftForLaterIsPaidFromTheGratuityTab()
    {
        Employee rahul = Company.Employees.Single(e => e.Name == "Rahul Patil");
        IndiaFinalSettlementModalViewModel settlement = OpenSettlement(rahul);
        Assert.True(settlement.IsGratuityDue);
        Assert.Equal("Gratuity of ₹1,80,000 is due within 30 days: by 14 February 2027.", settlement.GratuityNote);
        Assert.Equal("The ₹20,00,000 tax-free limit on gratuity covers a whole working life, less any tax-free gratuity from earlier employers.", settlement.GratuityTaxNote);
        settlement.GratuityLater = true;
        Assert.Contains(settlement.Earnings, l => l.Name == "Gratuity of ₹1,80,000 paid separately, by 14 February 2027");
        settlement.ApproveCommand.Execute(null);

        var window = new IndiaBonusGratuityModalViewModel(_rates, new DateTime(2027, 2, 1), () => true);
        window.Open(1);
        Assert.True(window.HasGratuityOwed);
        int runs = Company.PayRuns.Count;

        window.GratuityOwed[0].PayCommand.Execute(null);

        Assert.Equal(runs + 1, Company.PayRuns.Count);
        Assert.Equal(1_80_000m, Company.PayRuns[^1].Lines[0].GrossPay);
        Assert.False(window.HasGratuityOwed);

        Undo();

        Assert.Equal(runs, Company.PayRuns.Count);
    }

    [Fact]
    public void ASettlementCantBeVoidedBeforeTheGratuityItLeftForLater()
    {
        Employee rahul = Company.Employees.Single(e => e.Name == "Rahul Patil");
        IndiaFinalSettlementModalViewModel settlement = OpenSettlement(rahul);
        settlement.GratuityLater = true;
        settlement.ApproveCommand.Execute(null);
        PayRun settled = Company.PayRuns[^1];
        var window = new IndiaBonusGratuityModalViewModel(_rates, new DateTime(2027, 2, 1), () => true);
        window.Open(1);
        window.GratuityOwed[0].PayCommand.Execute(null);
        PayRun gratuity = Company.PayRuns[^1];

        PayRunDisplayItem item = PayRunDisplayItem.From(settled, Company);

        Assert.False(item.CanVoid);
        Assert.Equal($"Void pay run {gratuity.Id} first: it pays the gratuity this settlement left for later.", item.VoidTip);
        Assert.True(PayRunDisplayItem.From(gratuity, Company).CanVoid);
    }

    [Fact]
    public void AddingBonusesOpensRunPayrollWithThemFilledIn()
    {
        var window = new IndiaBonusGratuityModalViewModel(_rates, January15);
        window.Open();
        window.BonusRows.Single(r => r.Employee == "Meena Gaikwad").IsSelected = false;
        var payRun = new IndiaPayRunModalViewModel(_rates, January15);

        payRun.OpenWithBonuses(window.BonusRows.Where(r => r.CanPay && r.IsSelected).ToDictionary(r => r.EmployeeId, r => r.Owed), "2026-27");
        payRun.NextCommand.Execute(null);

        Assert.Equal("10,088.00", payRun.Attendance.Single(r => r.Name == "Sneha Joshi").Bonus);
        Assert.Equal(string.Empty, payRun.Attendance.Single(r => r.Name == "Meena Gaikwad").Bonus);
        PayRunLine sneha = payRun.Draft!.Lines.Single(l => l.EmployeeName == "Sneha Joshi");
        Assert.Equal(10_088m, sneha.Bonus);
        Assert.Equal("2026-27", sneha.India!.BonusYear);
    }
}
