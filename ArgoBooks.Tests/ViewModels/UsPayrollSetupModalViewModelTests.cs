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
        Assert.StartsWith("New Jersey, Family leave insurance:", vm.Error);
        Assert.Null(Company.Settings.Company.UsPayroll);
    }
}
