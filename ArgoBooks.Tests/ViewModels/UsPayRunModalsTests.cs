using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class UsPayRunModalsTests : ModalViewModelTestBase
{
    private static PayRunModalsViewModel Opened(UsPayrollRateService? rates = null, IUsPayrollCalculator? calculator = null)
    {
        rates ??= UsTestPayroll.Rates();

        // Loaded up front, as the payroll pages start it when they open, so the window opens straight on the edition.
        rates.GetAll();
        var vm = new PayRunModalsViewModel(rates, calculator ?? UsTestPayroll.Engine());
        vm.OpenRunModal();
        vm.PayDate = new DateTimeOffset(new DateTime(2026, 8, 14));
        vm.PeriodStart = new DateTimeOffset(new DateTime(2026, 8, 1));
        vm.PeriodEnd = new DateTimeOffset(new DateTime(2026, 8, 14));
        return vm;
    }

    private static PayRunModalsViewModel OnStepTwo()
    {
        var vm = Opened();
        vm.NextCommand.Execute(null);
        return vm;
    }

    private void UsCompany()
    {
        Company.Settings.Company.Country = "United States";
        Company.Settings.Localization.Currency = "USD";
        Company.Employees.Add(new Employee
        {
            Id = "EMP-001", Name = "Pat Lee", Province = "PA", PayType = PayType.Salary, PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly,
            Us = new UsEmployee
            {
                HomeLocalAreaIds = ["PA-510101"],
                Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 50m }],
            },
        });
        Company.Employees.Add(new Employee
        {
            Id = "EMP-002", Name = "Hal Ng", Province = "TX", PayType = PayType.Hourly, PayRate = 20m,
            PayFrequency = PayFrequency.Biweekly,
            Us = new UsEmployee { SickLeave = new UsSickLeave { Mode = UsSickAccrual.PerPayPeriod, HoursEarned = 1m } },
        });
    }

    [Fact]
    public void UsReviewRowListsTaxes()
    {
        UsCompany();
        var vm = OnStepTwo();
        Assert.Equal(2, vm.Step);
        Assert.True(vm.IsUnitedStates);

        vm.NextCommand.Execute(null);

        var row = vm.ReviewRows.First(r => r.EmployeeName == "Pat Lee");
        Assert.True(row.IsUnitedStates);
        Assert.Contains(row.UsLines, l => l.Name == "Philadelphia");
        Assert.Contains(row.UsLines, l => l.Name == "401(k)");
        Assert.Equal($"Using US payroll tables effective {new DateTime(2026, 7, 1):d MMMM yyyy}.", vm.RateEditionNote);
    }

    [Fact]
    public void SickAndOvertimeColumnsFollowEmployee()
    {
        UsCompany();
        var vm = OnStepTwo();

        var salaried = vm.AmountRows.Single(r => r.EmployeeId == "EMP-001");
        var hourly = vm.AmountRows.Single(r => r.EmployeeId == "EMP-002");
        Assert.False(salaried.ShowOvertime);
        Assert.False(salaried.ShowSick);
        Assert.True(hourly.ShowOvertime);
        Assert.True(hourly.ShowSick);

        hourly.Hours = "80";
        hourly.OvertimeHours = "5";
        Assert.Equal(ArgoBooks.Services.CurrencyService.Format(1750m), hourly.GrossDisplay);
    }

    [Fact]
    public void SalariedSickHoursShowWhenTrackedAndLeaveGrossAlone()
    {
        UsCompany();
        Company.Employees[0].Us!.SickLeave = new UsSickLeave { Mode = UsSickAccrual.PerPayPeriod, HoursEarned = 2m };
        var vm = OnStepTwo();

        var salaried = vm.AmountRows.Single(r => r.EmployeeId == "EMP-001");
        Assert.True(salaried.ShowSick);
        Assert.False(salaried.ShowOvertime);

        var gross = salaried.GrossDisplay;
        salaried.SickHours = "8";
        Assert.Equal(gross, salaried.GrossDisplay);
    }

    [Fact]
    public void TotalToRemitIsWhatTheAgenciesAreOwed()
    {
        UsCompany();
        var vm = OnStepTwo();
        vm.NextCommand.Execute(null);
        var (toRemit, withheld, share) = (vm.TotalRemittance, vm.TotalWithheld, vm.TotalEmployerShare);

        vm.NextCommand.Execute(null);

        var run = Assert.Single(Company.PayRuns);
        var owed = UsRemittances.Owed(Company, run.PayDate).Sum(o => o.Amount);
        var employerTaxes = run.Lines.SelectMany(l => l.Us!.Taxes).Sum(t => t.Employer);
        Assert.Equal(CurrencyService.Format(owed), toRemit);
        Assert.Equal(CurrencyService.Format(owed - employerTaxes), withheld);
        Assert.Equal(CurrencyService.Format(employerTaxes), share);
    }

    [Fact]
    public void TheReviewShowsNoSampleNote()
    {
        UsCompany();
        var vm = OnStepTwo();
        vm.NextCommand.Execute(null);

        Assert.Equal(3, vm.Step);
        Assert.Empty(vm.Warnings);
        Assert.False(vm.HasWarnings);
    }

    [Fact]
    public void AnEmployeeTheTablesCannotPayStopsTheRunAndIsNamed()
    {
        UsCompany();
        Company.Employees.Add(new Employee
        {
            Id = "EMP-003", Name = "Nia Park", Province = "NJ", PayType = PayType.Salary, PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly, Address = new Address { State = "NJ" }, Us = new UsEmployee(),
        });
        var vm = Opened();

        vm.NextCommand.Execute(null);

        Assert.Equal(1, vm.Step);
        Assert.Equal("US payroll can't be worked out yet for Nia Park, since New Jersey isn't in the US payroll tables for 14 August 2026. "
                     + "Leave them out of this run, or check back after the rates are updated.", vm.BlockingError);

        vm.SelectableEmployees.Single(e => e.Id == "EMP-003").IsSelected = false;
        vm.NextCommand.Execute(null);
        Assert.Equal(2, vm.Step);
    }

    [Fact]
    public void AnEmployeeWhoseAreaChangedIsAskedToPickAgain()
    {
        UsCompany();
        Company.Employees[0].Us!.HomeLocalAreaIds = ["PA-GONE"];
        var vm = Opened();

        vm.NextCommand.Execute(null);

        Assert.Equal(1, vm.Step);
        Assert.Equal("A local tax area for Pat Lee ended or changed. Edit them on the Employees page and pick their local tax again, "
                     + "or leave them out of this run.", vm.BlockingError);
    }

    [Fact]
    public void AnEmployeeWhoseNamedAreaEndedIsAskedToEditThemAndPickAgain()
    {
        UsCompany();
        UsPayrollRateTable edition = UsTestPayroll.Edition("2026-07");
        edition.Area("PA-510101")!.Retired = true;
        var vm = Opened(UsTestPayroll.Rates(edition));

        vm.NextCommand.Execute(null);

        Assert.Equal(1, vm.Step);
        Assert.Equal("The local tax area Philadelphia for Pat Lee ended or changed. Edit them on the Employees page and pick their local tax "
                     + "again, or leave them out of this run.", vm.BlockingError);
    }

    [Fact]
    public void AnEmployeeWithNoWorkStateIsSentToTheEmployeesPage()
    {
        UsCompany();
        Company.Employees[1].Province = string.Empty;
        var vm = Opened();

        vm.NextCommand.Execute(null);

        Assert.Equal(1, vm.Step);
        Assert.Equal("Hal Ng has no work state. Add one on the Employees page, or leave them out of this run.", vm.BlockingError);
    }

    [Fact]
    public void AnEmployeeWorkingOutsideTheUsIsSentToTheEmployeesPage()
    {
        UsCompany();
        Company.Employees[1].Province = "ON";
        var vm = Opened();

        vm.NextCommand.Execute(null);

        Assert.Equal(1, vm.Step);
        Assert.Equal("Hal Ng works in ON, which isn't a US state. Correct their work state on the Employees page, "
                     + "or leave them out of this run.", vm.BlockingError);
    }

    [Fact]
    public void APayDateNoEditionCoversSaysSoAndChecksForAnUpdate()
    {
        UsCompany();
        var vm = Opened(UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07")));

        vm.PayDate = new DateTimeOffset(new DateTime(2026, 6, 30));

        Assert.Equal(string.Empty, vm.RateEditionNote);
        Assert.Equal($"No US payroll tables are loaded for {new DateTime(2026, 6, 30):d MMMM yyyy}. Checking for an update.", vm.BlockingError);
    }

    [Fact]
    public void AnAmountTheEngineRefusesStopsTheRunUntilItWorksOut()
    {
        UsCompany();
        var vm = Opened(calculator: new BonusRefusingCalculator());
        vm.NextCommand.Execute(null);
        PayRunAmountRow pat = vm.AmountRows.Single(r => r.EmployeeId == "EMP-001");

        pat.Bonus = "500";

        Assert.Equal("US payroll can't be worked out yet for Pat Lee (Pennsylvania can't work out bonuses yet). "
                     + "Leave them out of this run, or check back after an update.", vm.AmountsError);
        Assert.False(vm.CanGoNext);
        Assert.All(vm.AmountRows, r => Assert.Equal(string.Empty, r.GrossDisplay));
        Assert.Equal(string.Empty, vm.TotalGross);
        vm.NextCommand.Execute(null);
        Assert.Equal(2, vm.Step);

        pat.Bonus = string.Empty;

        Assert.Equal(string.Empty, vm.AmountsError);
        Assert.True(vm.CanGoNext);

        // 52,000 a year paid every two weeks: 52,000 / 26 = 2,000.
        Assert.Equal(CurrencyService.Format(2000m), pat.GrossDisplay);
        vm.NextCommand.Execute(null);
        Assert.Equal(3, vm.Step);
    }

    [Fact]
    public void GoingBackFromRefusedAmountsLeavesTheFirstStepFree()
    {
        UsCompany();
        var vm = Opened(calculator: new BonusRefusingCalculator());
        vm.NextCommand.Execute(null);
        vm.AmountRows.Single(r => r.EmployeeId == "EMP-001").Bonus = "500";
        Assert.False(vm.CanGoNext);

        vm.BackCommand.Execute(null);

        Assert.Equal(1, vm.Step);
        Assert.True(vm.CanGoNext);

        // The typed bonus comes back with the amounts, so the refusal does too.
        vm.NextCommand.Execute(null);
        Assert.Equal(2, vm.Step);
        Assert.StartsWith("US payroll can't be worked out yet for Pat Lee", vm.AmountsError);
        Assert.False(vm.CanGoNext);
    }

    [Fact]
    public void ADeductionOrExtraWithholdingCutToKeepTakeHomePayAtZeroIsNotedOnTheEmployeesRow()
    {
        UsCompany();
        var vm = Opened(calculator: new ReducingCalculator());
        vm.NextCommand.Execute(null);
        vm.NextCommand.Execute(null);

        var pat = vm.ReviewRows.Single(r => r.EmployeeName == "Pat Lee");
        Assert.Equal(
        [
            $"401(k) reduced by {CurrencyService.Format(12.34m)} so take-home pay isn't below zero.",
            $"Federal income tax: extra withholding reduced by {CurrencyService.Format(5m)} so take-home pay isn't below zero.",
        ], pat.Notes);
        Assert.True(pat.HasNotes);
        Assert.False(vm.ReviewRows.Single(r => r.EmployeeName == "Hal Ng").HasNotes);
    }

    [Fact]
    public void AFaultWorkingOutTheAmountsIsShownAndTheWindowCarriesOn()
    {
        UsCompany();
        var vm = Opened(calculator: new BonusFaultCalculator());
        vm.NextCommand.Execute(null);
        PayRunAmountRow pat = vm.AmountRows.Single(r => r.EmployeeId == "EMP-001");

        pat.Bonus = "500";

        Assert.Equal("US payroll couldn't work out this pay run because of a problem in the payroll tables. "
                     + "Check back after the rates are updated.", vm.AmountsError);
        Assert.False(vm.CanGoNext);
        Assert.All(vm.AmountRows, r => Assert.Equal(string.Empty, r.GrossDisplay));

        pat.Bonus = string.Empty;

        Assert.Equal(string.Empty, vm.AmountsError);
        Assert.True(vm.CanGoNext);
    }

    [Fact]
    public void TheEarlierPayReminderAsksForThePayTheW2sNeed()
    {
        UsCompany();
        Company.Employees[0].StartDate = new DateTime(2025, 3, 1);
        var vm = OnStepTwo();

        vm.NextCommand.Execute(null);

        Assert.Equal(["If Pat Lee was paid earlier this year, enter that pay under Earlier this year so limits and W-2s are right."],
            vm.Warnings);
    }

    [Fact]
    public async Task TheRunWaitsForTheRatesToLoadWithoutHoldingUpTheWindow()
    {
        UsCompany();
        string cache = Path.Combine(Path.GetTempPath(), "argo-us-run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(cache, "PayrollUs"));
        File.WriteAllBytes(Path.Combine(cache, "PayrollUs", "2026-07.json.gz"), UsRateTestData.Bytes(UsTestPayroll.Edition("2026-07")));
        using var check = new ManualResetEventSlim();
        try
        {
            // An edition with no built-in copy is checked on its first read, which here waits until the test lets it finish.
            var rates = new UsPayrollRateService(new UsCachePlatformService(cache), UsRateTestData.Embedded(), _ =>
            {
                check.Wait(TimeSpan.FromSeconds(10));
                return [];
            });
            var vm = new PayRunModalsViewModel(rates, UsTestPayroll.Engine());

            vm.OpenRunModal();
            vm.PayDate = new DateTimeOffset(new DateTime(2026, 8, 14));

            Assert.Equal("Loading the US payroll tables...", vm.RateEditionNote);
            Assert.False(vm.CanGoNext);

            check.Set();
            await vm.UsRatesLoaded;

            Assert.Equal($"Using US payroll tables effective {new DateTime(2026, 7, 1):d MMMM yyyy}.", vm.RateEditionNote);
            Assert.True(vm.CanGoNext);
        }
        finally
        {
            Directory.Delete(cache, recursive: true);
        }
    }

    /// <summary>The test engine, with Pat Lee's 401(k) cut by $12.34 and federal extra withholding by $5, as when take-home pay would go below zero.</summary>
    private sealed class ReducingCalculator : IUsPayrollCalculator
    {
        private readonly UsPayrollEngine _engine = UsTestPayroll.Engine();

        public UsPayResult Calculate(UsPayInput input)
        {
            UsPayResult result = _engine.Calculate(input);
            if (input.Employee.Id == "EMP-001")
            {
                result.Deductions.Single(d => d.Kind == UsDeductionKind.Traditional401k).ReducedBy = 12.34m;
                result.Taxes.Single(t => t.Code == "federal").ReducedBy = 5m;
            }

            return result;
        }
    }

    [Fact]
    public void TheReviewNamesEachTaxFromItsCodeAndKeepsAreaNames()
    {
        UsCompany();
        var vm = Opened(calculator: new RenamingCalculator());
        vm.NextCommand.Execute(null);
        vm.NextCommand.Execute(null);

        var names = vm.ReviewRows.Single(r => r.EmployeeName == "Pat Lee").UsLines.Select(l => l.Name).ToList();
        Assert.Contains("Federal income tax", names);
        Assert.Contains("Social Security", names);
        Assert.Contains("Medicare", names);
        Assert.Contains("Pennsylvania income tax", names);
        Assert.Contains("Pennsylvania unemployment tax", names);
        Assert.Contains("Stored local:PA-510101", names);
    }

    /// <summary>The test engine, with every tax line's stored name replaced, so the review shows whether it reads the name or the code, and an employee share of unemployment tax as some states take.</summary>
    private sealed class RenamingCalculator : IUsPayrollCalculator
    {
        private readonly UsPayrollEngine _engine = UsTestPayroll.Engine();

        public UsPayResult Calculate(UsPayInput input)
        {
            UsPayResult result = _engine.Calculate(input);
            foreach (UsTaxLine t in result.Taxes)
            {
                t.Name = $"Stored {t.Code}";
                if (t.Code.StartsWith("sui:", StringComparison.Ordinal))
                {
                    t.Employee = 1m;
                }
            }

            return result;
        }
    }

    [Fact]
    public void AFaultCheckingWhoCanBePaidIsShownInPlainWords()
    {
        UsCompany();
        var vm = Opened(calculator: new FaultCalculator());

        vm.NextCommand.Execute(null);

        Assert.Equal(1, vm.Step);
        Assert.Equal("US payroll couldn't work out this pay run because of a problem in the payroll tables. Check back after the rates are updated.",
            vm.BlockingError);
    }

    private sealed class FaultCalculator : IUsPayrollCalculator
    {
        public UsPayResult Calculate(UsPayInput input) => throw new KeyNotFoundException("The given key 'rate' was not present in the dictionary.");
    }

    /// <summary>The test engine, except that a bonus trips it the way a fault in a rate file can.</summary>
    private sealed class BonusFaultCalculator : IUsPayrollCalculator
    {
        private readonly UsPayrollEngine _engine = UsTestPayroll.Engine();

        public UsPayResult Calculate(UsPayInput input) =>
            input.Amounts.Bonus > 0m ? throw new InvalidOperationException("Sequence contains no elements") : _engine.Calculate(input);
    }

    [Fact]
    public void TipColumnsShowOnlyWhenSomeoneGetsTips()
    {
        UsCompany();
        Assert.False(OnStepTwo().ShowTipColumns);

        Company.Employees[1].Us!.GetsTips = true;
        var vm = OnStepTwo();

        Assert.True(vm.ShowTipColumns);
        Assert.Equal("EMP-002", Assert.Single(vm.AmountRows, r => r.GetsTips).EmployeeId);
    }

    [Fact]
    public void TipsReachThePayLine()
    {
        UsCompany();
        Company.Employees[1].Us!.GetsTips = true;
        var vm = OnStepTwo();
        var hal = vm.AmountRows.Single(r => r.EmployeeId == "EMP-002");

        hal.Hours = "80";
        hal.CardTips = 100m;
        hal.CashTips = 50m;

        // 80 hours at 20 is 1,600, and both kinds of tips are part of gross.
        Assert.Equal(CurrencyService.Format(1750m), hal.GrossDisplay);
        vm.NextCommand.Execute(null);
        Assert.Contains(vm.ReviewRows.Single(r => r.EmployeeName == "Hal Ng").UsLines,
            l => l.Name == "Cash tips (already received)" && l.Amount == CurrencyService.Format(50m));

        vm.NextCommand.Execute(null);
        var line = Assert.Single(Company.PayRuns).Lines.Single(l => l.EmployeeId == "EMP-002");
        Assert.Equal(100m, line.Us!.CardTips);
        Assert.Equal(50m, line.Us.CashTips);
    }

    // One hour at 20 leaves too little cash to take the tax on 1,000 of cash tips.
    private PayRunModalsViewModel ReviewOfAShortCheck()
    {
        UsCompany();
        Company.Employees[1].Us!.GetsTips = true;
        var vm = Opened();
        vm.PayDate = new DateTimeOffset(new DateTime(2026, 7, 15));
        vm.PeriodStart = new DateTimeOffset(new DateTime(2026, 7, 1));
        vm.PeriodEnd = new DateTimeOffset(new DateTime(2026, 7, 14));
        vm.NextCommand.Execute(null);
        var hal = vm.AmountRows.Single(r => r.EmployeeId == "EMP-002");
        hal.Hours = "1";
        hal.CashTips = 1000m;
        vm.NextCommand.Execute(null);
        return vm;
    }

    [Fact]
    public void ShortCheckNamesTheShortfall()
    {
        var vm = ReviewOfAShortCheck();

        var warning = Assert.Single(vm.Warnings, w => w.Contains(CurrencyService.Format(43.53m)));
        Assert.StartsWith("Hal Ng", warning);
        Assert.Contains(CurrencyService.Format(14.50m), warning);
        Assert.Contains($"{UsTips.CollectBy(new DateTime(2026, 7, 15)):d MMMM yyyy}", warning);
        Assert.Contains("W-2", warning);
        Assert.True(vm.HasWarnings);
    }

    [Fact]
    public void UncollectedIncomeTaxIsNamed()
    {
        var vm = ReviewOfAShortCheck();

        var warning = Assert.Single(vm.Warnings, w => w.Contains(CurrencyService.Format(40.08m)));
        Assert.Contains("Federal income tax", warning);
    }

    [Fact]
    public void EarlierTipTaxCollectedOrGivenUpIsNamed()
    {
        var vm = ReviewOfAShortCheck();
        vm.NextCommand.Execute(null);

        var next = Opened();
        next.NextCommand.Execute(null);
        next.AmountRows.Single(r => r.EmployeeId == "EMP-002").Hours = "80";
        next.NextCommand.Execute(null);

        // 14 August is past the 10th of the month after July, so the 58.03 left short is given up.
        Assert.Single(next.Warnings, w => w.StartsWith("Hal Ng") && w.Contains(CurrencyService.Format(43.53m)) && w.Contains("W-2"));

        var soon = Opened();
        soon.PayDate = new DateTimeOffset(new DateTime(2026, 7, 31));
        soon.NextCommand.Execute(null);
        soon.AmountRows.Single(r => r.EmployeeId == "EMP-002").Hours = "80";
        soon.NextCommand.Execute(null);

        Assert.Contains(soon.ReviewRows.Single(r => r.EmployeeName == "Hal Ng").Notes, n => n.Contains(CurrencyService.Format(58.03m)));
    }

    [Fact]
    public void TotalCostCaptionMentionsCashTips()
    {
        Assert.Equal("Gross less cash tips, plus your share of taxes", ReviewOfAShortCheck().TotalCostCaption);

        var vm = OnStepTwo();
        vm.NextCommand.Execute(null);
        Assert.Equal("Gross plus your share of taxes", vm.TotalCostCaption);
    }

    [Fact]
    public void RunWithoutTipsHasNoTipLines()
    {
        UsCompany();
        var vm = OnStepTwo();
        vm.NextCommand.Execute(null);

        Assert.False(vm.ShowTipColumns);
        Assert.DoesNotContain(vm.ReviewRows.SelectMany(r => r.UsLines), l => l.Name.Contains("tips", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(vm.ReviewRows.SelectMany(r => r.Notes), n => n.Contains("tips", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(vm.Warnings);
    }

    [Fact]
    public void CanadianCompanyIsNotUs()
    {
        Company.Settings.Company.Country = "Canada";
        Assert.False(new PayRunModalsViewModel().IsUnitedStates);
    }
}
