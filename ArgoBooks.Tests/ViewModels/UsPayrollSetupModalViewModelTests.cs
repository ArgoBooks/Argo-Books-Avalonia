using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Payroll setup window's state rows, drawn from the edition: a test state with made-up figures, and Texas with no income tax.</summary>
public class UsPayrollSetupModalViewModelTests : ModalViewModelTestBase
{
    private static UsStateRates NewJersey()
    {
        var state = UsEngineTestData.State("NJ");
        state.Unemployment.NewEmployerRate = 0.028m;
        state.Deposits =
        [
            new UsDepositOption { Frequency = UsDepositFrequency.Semiweekly, Due = new UsDueRule { Rule = "semiweeklyFederal" } },
            new UsDepositOption { Frequency = UsDepositFrequency.Monthly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 15 } },
            new UsDepositOption { Frequency = UsDepositFrequency.Quarterly, Due = new UsDueRule { Rule = "lastDayOfMonthAfterQuarter" } },
        ];
        state.Programs =
        [
            new UsProgramRates { Code = "FLI", Name = "Family leave insurance", OwnerTyped = true },
            new UsProgramRates { Code = "TDI", Name = "Disability insurance", EmployerRate = 0.005m, EmployerRateByCompany = true },
            new UsProgramRates { Code = "WF", Name = "Workforce fund", EmployeeRate = 0.000425m },
        ];
        return state;
    }

    private static UsPayrollRateService Rates() =>
        UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", NewJersey(), UsEngineTestData.State("TX", hasIncomeTax: false)));

    private UsPayrollSetupModalViewModel Opened()
    {
        Company.Settings.Company.Country = "United States";
        if (Company.Employees.Count == 0)
        {
            Company.Employees.Add(new Employee { Id = "EMP-001", Name = "Dana Smith", Province = "NJ" });
            Company.Employees.Add(new Employee { Id = "EMP-002", Name = "Hal Ng", Province = "TX" });
        }

        var vm = new UsPayrollSetupModalViewModel(UsTestPayroll.Areas(), Rates());
        vm.Open();
        return vm;
    }

    private static UsStateAccountRow Row(UsPayrollSetupModalViewModel vm, string state) => vm.StateRows.Single(r => r.State == state);

    private UsStateAccount Saved(string state) => Company.Settings.Company.UsPayroll!.States.Single(s => s.State == state);

    [Fact]
    public void IncomeTaxComesFromTheEdition()
    {
        var vm = Opened();

        Assert.True(Row(vm, "NJ").HasIncomeTax);
        Assert.False(Row(vm, "TX").HasIncomeTax);
    }

    [Fact]
    public void DepositChoicesComeFromTheStatesDeposits()
    {
        var vm = Opened();
        var row = Row(vm, "NJ");

        Assert.Equal(new[] { "Semiweekly", "Monthly", "Quarterly" }, row.Frequencies);
        Assert.Equal(UsDepositFrequency.Monthly, row.DepositFrequency);

        row.FrequencyIndex = 2;
        vm.SaveCommand.Execute(null);

        Assert.Equal(UsDepositFrequency.Quarterly, Saved("NJ").DepositFrequency);
        Assert.Equal(2, Row(Opened(), "NJ").FrequencyIndex);
    }

    [Fact]
    public void ANewStateRowStartsAtTheNewEmployerRate()
    {
        var vm = Opened();

        Assert.Equal("2.8", Row(vm, "NJ").UnemploymentRate);
        Assert.DoesNotContain(vm.MissingForPayRun, m => m.StartsWith("New Jersey", StringComparison.Ordinal));

        vm.SaveCommand.Execute(null);
        Assert.Equal(0.028m, Saved("NJ").UnemploymentRate);
    }

    [Fact]
    public void ASavedUnemploymentRateIsKept()
    {
        Company.Settings.Company.UsPayroll = new UsPayrollSetup { States = [new UsStateAccount { State = "NJ", UnemploymentRate = 0.031m }] };

        Assert.Equal("3.1", Row(Opened(), "NJ").UnemploymentRate);
    }

    [Fact]
    public void OwnerTypedProgramsGetAnEmployeeAmountBox()
    {
        var vm = Opened();
        var row = Row(vm, "NJ");

        // The workforce fund has a set rate, so only the two programs the owner fills in get a box.
        Assert.Equal(new[] { "FLI", "TDI" }, row.Programs.Select(p => p.Code));
        var leave = row.Programs.Single(p => p.Code == "FLI");
        Assert.True(leave.ShowAmount);
        Assert.False(leave.ShowRate);

        leave.Amount = "12.50";
        vm.SaveCommand.Execute(null);

        Assert.Equal(12.50m, Saved("NJ").ProgramAmounts["FLI"]);
        Assert.Equal("12.50", Row(Opened(), "NJ").Programs.Single(p => p.Code == "FLI").Amount);
    }

    [Fact]
    public void ARateTheStateAssignsGetsAnEmployerRateBox()
    {
        var vm = Opened();
        var disability = Row(vm, "NJ").Programs.Single(p => p.Code == "TDI");
        Assert.True(disability.ShowRate);
        Assert.False(disability.ShowAmount);

        disability.Rate = "0.5";
        vm.SaveCommand.Execute(null);

        Assert.Equal(0.005m, Saved("NJ").ProgramEmployerRates["TDI"]);
        Assert.False(Saved("NJ").ProgramAmounts.ContainsKey("TDI"));
        Assert.Equal("0.5", Row(Opened(), "NJ").Programs.Single(p => p.Code == "TDI").Rate);
    }

    [Fact]
    public void ABlankProgramBoxLeavesNothingSaved()
    {
        var vm = Opened();
        vm.SaveCommand.Execute(null);

        Assert.Empty(Saved("NJ").ProgramAmounts);
        Assert.Empty(Saved("NJ").ProgramEmployerRates);
    }

    [Fact]
    public void AnAmountThatIsNotANumberStopsTheSave()
    {
        var vm = Opened();
        Row(vm, "NJ").Programs.Single(p => p.Code == "FLI").Amount = "twelve";

        vm.SaveCommand.Execute(null);

        Assert.True(vm.IsOpen);
        Assert.StartsWith("New Jersey, Family leave insurance:", Row(vm, "NJ").Programs.Single(p => p.Code == "FLI").AmountError);
        Assert.Null(Company.Settings.Company.UsPayroll);
    }

    [Fact]
    public void ACommaDecimalPointIsReadAsADecimalPoint()
    {
        // A computer set to a comma-decimal region types 2,7 for 2.7%, which must not become 27%.
        var vm = Opened();
        var row = Row(vm, "NJ");
        row.UnemploymentRate = "2,7";
        row.Programs.Single(p => p.Code == "FLI").Amount = "0,60";
        row.Programs.Single(p => p.Code == "TDI").Rate = "0,5";

        vm.SaveCommand.Execute(null);

        Assert.Equal(0.027m, Saved("NJ").UnemploymentRate);
        Assert.Equal(0.60m, Saved("NJ").ProgramAmounts["FLI"]);
        Assert.Equal(0.005m, Saved("NJ").ProgramEmployerRates["TDI"]);
    }

    [Fact]
    public void ACommaDecimalEmployeesPartIsReadAsADecimalPoint()
    {
        var vm = OpenedWith(UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", Vermont())),
            new Employee { Id = "EMP-001", Name = "Dana Smith", Province = "VT" });
        Row(vm, "VT").Programs.Single().Share = "0,8";

        vm.SaveCommand.Execute(null);

        Assert.Equal(0.008m, Saved("VT").ProgramEmployeeShares["CCC"]);
    }

    private UsPayrollSetupModalViewModel OpenedWith(UsPayrollRateService rates, params Employee[] employees)
    {
        Company.Settings.Company.Country = "United States";
        Company.Employees.AddRange(employees);
        var vm = new UsPayrollSetupModalViewModel(UsTestPayroll.Areas(), rates);
        vm.Open();
        return vm;
    }

    private static UsStateRates Indiana()
    {
        var state = UsEngineTestData.State("IN");
        state.Deposits =
        [
            new UsDepositOption { Frequency = UsDepositFrequency.Monthly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 30 } },
            new UsDepositOption { Frequency = UsDepositFrequency.MonthlyEarly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 20 } },
            new UsDepositOption { Frequency = UsDepositFrequency.Annually, Due = new UsDueRule { Rule = "annual", Month = 1, Day = 31 } },
        ];
        return state;
    }

    [Fact]
    public void IndianasEarlierMonthlyChoiceHasItsOwnName()
    {
        var vm = OpenedWith(UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", Indiana())),
            new Employee { Id = "EMP-001", Name = "Dana Smith", Province = "IN" });

        Assert.Equal(new[] { "Monthly", "Monthly, due by day 20", "Annually" }, Row(vm, "IN").Frequencies);
    }

    private static UsStateRates Vermont()
    {
        var state = UsEngineTestData.State("VT");
        state.Programs =
        [
            new UsProgramRates { Code = "CCC", Name = "Child care contribution", EmployerRate = 0.0044m, EmployeeMaxShare = 0.25m },
        ];
        return state;
    }

    [Fact]
    public void AProgramWhoseSplitTheOwnerChoosesTakesTheEmployeesPartAsAPercent()
    {
        var rates = UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", Vermont()));
        var vm = OpenedWith(rates, new Employee { Id = "EMP-001", Name = "Dana Smith", Province = "VT" });
        var care = Assert.Single(Row(vm, "VT").Programs);
        Assert.True(care.ShowShare);
        Assert.False(care.ShowAmount);
        Assert.False(care.ShowRate);

        care.Share = "20";
        vm.SaveCommand.Execute(null);

        Assert.Equal(0.2m, Saved("VT").ProgramEmployeeShares["CCC"]);
        vm.Open();
        Assert.Equal("20", Row(vm, "VT").Programs.Single().Share);
    }

    [Fact]
    public void AnEmployeesPartAboveTheStatesLimitStopsTheSave()
    {
        var vm = OpenedWith(UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", Vermont())),
            new Employee { Id = "EMP-001", Name = "Dana Smith", Province = "VT" });
        Row(vm, "VT").Programs.Single().Share = "30";

        vm.SaveCommand.Execute(null);

        Assert.True(vm.IsOpen);
        Assert.Equal("Vermont, Child care contribution: enter the part employees pay as a percent from 0 to 25.", Row(vm, "VT").Programs.Single().ShareError);
        Assert.Null(Company.Settings.Company.UsPayroll);
    }

    private static UsPayrollRateService HomeAndWork()
    {
        var pennsylvania = UsEngineTestData.State("PA");
        pennsylvania.Unemployment.NewEmployerRate = 0m;
        pennsylvania.Reciprocity = ["NJ"];
        return UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", NewJersey(), pennsylvania, UsEngineTestData.State("DE")));
    }

    [Fact]
    public void AStateAnEmployeeLivesInAndWithholdsForGetsAWithholdingRowTheRunDoesNotWaitOn()
    {
        var vm = OpenedWith(HomeAndWork(), new Employee
        {
            Id = "EMP-001", Name = "Dana Smith", Province = "NJ", Address = new Address { State = "PA" },
            Us = new UsEmployee { HomeStateCertificateFiled = true },
        });

        var home = Row(vm, "PA");
        Assert.True(home.HasIncomeTax);
        Assert.False(home.ShowUnemployment);
        Assert.Empty(home.Programs);
        Assert.True(Row(vm, "NJ").ShowUnemployment);
        Assert.DoesNotContain(vm.MissingForPayRun, m => m.StartsWith("Pennsylvania", StringComparison.Ordinal));
        Assert.DoesNotContain(UsPayrollSetupCheck.Missing(Company, HomeAndWork()), m => m.StartsWith("Pennsylvania", StringComparison.Ordinal));
    }

    [Fact]
    public void AHomeStateThatWithholdsNothingGetsNoRow()
    {
        var vm = OpenedWith(HomeAndWork(), new Employee
        {
            Id = "EMP-001", Name = "Dana Smith", Province = "NJ", Address = new Address { State = "DE" },
        });

        Assert.Equal(new[] { "NJ" }, vm.StateRows.Select(r => r.State));
    }

    [Fact]
    public void SavingAHomeStateRowKeepsItsUnemploymentFigures()
    {
        Company.Settings.Company.UsPayroll = new UsPayrollSetup
        {
            States = [new UsStateAccount { State = "PA", UnemploymentAccountNumber = "1234567", UnemploymentRate = 0.031m }],
        };
        var vm = OpenedWith(HomeAndWork(), new Employee
        {
            Id = "EMP-001", Name = "Dana Smith", Province = "NJ", Address = new Address { State = "PA" },
            Us = new UsEmployee { HomeStateCertificateFiled = true },
        });
        Row(vm, "PA").WithholdingAccountNumber = "PA-WH-1";

        vm.SaveCommand.Execute(null);

        Assert.Equal("PA-WH-1", Saved("PA").WithholdingAccountNumber);
        Assert.Equal("1234567", Saved("PA").UnemploymentAccountNumber);
        Assert.Equal(0.031m, Saved("PA").UnemploymentRate);
    }

    private static UsPayrollRateService Massachusetts() =>
        UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", UsTestEditions.Load().StateFor("MA", new DateTime(2026, 7, 1))!));

    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void MassachusettsEmacIsNeededBeforeARunOnlyFromSixEmployees(int employees, bool needed)
    {
        Company.Settings.Company.Ein = "12-3456789";
        var vm = OpenedWith(Massachusetts(), Enumerable.Range(1, employees)
            .Select(i => new Employee { Id = $"EMP-{i:000}", Name = $"Worker {i}", Province = "MA" })
            .ToArray());
        const string emac = "Massachusetts Employer Medical Assistance Contribution rate";

        Assert.Equal(needed, vm.MissingForPayRun.Contains(emac));
        Assert.Equal(needed, UsPayrollSetupCheck.Missing(Company, Massachusetts()).Contains(emac));
    }

    private static UsPayrollRateService Texas()
    {
        var texas = UsEngineTestData.State("TX", hasIncomeTax: false);
        texas.Programs =
        [
            new UsProgramRates { Code = "UOA", Name = "Texas unemployment obligation assessment", EmployerRate = 0m, EmployerRateByCompany = true },
        ];
        return UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", texas));
    }

    [Fact]
    public void AProgramRateTheStateSetsForEachCompanyIsNeededBeforeARun()
    {
        Company.Settings.Company.Ein = "12-3456789";
        var vm = OpenedWith(Texas(), new Employee { Id = "EMP-001", Name = "Hal Ng", Province = "TX" });

        Assert.Equal(new[] { "Texas unemployment obligation assessment rate" }, vm.MissingForPayRun);
        Assert.Equal(new[] { "Texas unemployment obligation assessment rate" }, UsPayrollSetupCheck.Missing(Company, Texas()));

        Row(vm, "TX").Programs.Single().Rate = "0";
        Assert.Empty(vm.MissingForPayRun);
        vm.SaveCommand.Execute(null);

        Assert.Empty(UsPayrollSetupCheck.Missing(Company, Texas()));
    }

    [Fact]
    public void TheKindOfEmployerStartsAsAnOrdinaryBusinessAndIsSaved()
    {
        var vm = Opened();
        Assert.Equal(UsKindOfEmployer.None, vm.KindsOfEmployer[vm.KindOfEmployerIndex].Kind);
        Assert.Equal(5, vm.KindsOfEmployer.Count);

        vm.KindOfEmployerIndex = vm.KindsOfEmployer.ToList().FindIndex(k => k.Kind == UsKindOfEmployer.TaxExempt);
        vm.SaveCommand.Execute(null);

        Assert.Equal(UsKindOfEmployer.TaxExempt, Company.Settings.Company.UsPayroll!.KindOfEmployer);
        var reopened = Opened();
        Assert.Equal(UsKindOfEmployer.TaxExempt, reopened.KindsOfEmployer[reopened.KindOfEmployerIndex].Kind);
    }

    [Fact]
    public void AnEinWithAPrefixTheIrsNeverIssuesStopsTheSave()
    {
        var vm = Opened();
        vm.Ein = "07-1234567";

        vm.SaveCommand.Execute(null);

        Assert.True(vm.IsOpen);
        Assert.Contains("07", vm.EinError);
        Assert.Null(Company.Settings.Company.Ein);
    }
}
