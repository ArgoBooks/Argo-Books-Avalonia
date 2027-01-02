using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The employee window with the real state classes, so what it saves is what the engine reads.</summary>
public class UsEmployeeBlankCertificateFieldsTests : ModalViewModelTestBase
{
    private static UsEmployeeModalViewModel Opened(string state)
    {
        UsPayrollRateService rates = UsTestPayroll.Rates(UsTestEditions.Load("2026-07"));
        rates.GetAll();
        var vm = new UsEmployeeModalViewModel(new EditionLocalAreas(rates, UsEngineTestData.PayDate), rates, UsEngineTestData.PayDate,
            new UsStateWithholdingRegistry(), new UsLocalTaxRegistry(), new UsCensusGeocoder(new CensusHandler(null)));
        vm.OpenAdd();
        vm.Name = "Dana Smith";
        vm.PayRate = "52000";
        vm.WorkState = state;
        vm.HomeState = state;
        return vm;
    }

    private static UsFormFieldRow Field(UsEmployeeModalViewModel vm, string key) =>
        Assert.Single(Assert.IsType<UsStateFormSection>(vm.WorkStateForm).Fields, f => f.Key == key);

    private decimal StateTax(string state)
    {
        Employee saved = Company.Employees.Single();
        UsPayResult pay = new UsPayrollEngine().Calculate(UsEngineTestData.Input(saved, UsTestEditions.Load("2026-07"), 2000m));
        return pay.Taxes.Single(t => t.Code == UsTaxCodes.State(state)).Employee;
    }

    [Fact]
    public void ColoradoLeftBlankGetsTheDefaultAllowanceForTheW4FilingStatus()
    {
        var vm = Opened("CO");
        Assert.Equal(string.Empty, Field(vm, "allowance").Text);
        vm.SaveCommand.Execute(null);

        Assert.DoesNotContain("allowance", Company.Employees.Single().Us!.StateForm.Fields.Keys);

        // DR 1098 (2026): 2,000 x 26 = 52,000 - 5,500 single allowance = 46,500 x 4.4% = 2,046.00; / 26 = 78.69.
        Assert.Equal(78.69m, StateTax("CO"));
    }

    [Fact]
    public void ColoradoW4ExemptWithTheAllowanceBlankWithholdsNothing()
    {
        var vm = Opened("CO");
        vm.W4Exempt = true;
        vm.SaveCommand.Execute(null);

        // DR 1098: an employee exempt on the W-4 who filed no DR 0004 has no Colorado tax withheld.
        Assert.Equal(0m, StateTax("CO"));
    }

    [Fact]
    public void AZeroTypedOrSavedStaysZero()
    {
        var vm = Opened("CO");
        Field(vm, "allowance").Text = "0";
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();
        Assert.Equal("0", saved.Us!.StateForm.Fields["allowance"]);

        // DR 1098 (2026): 52,000 with no allowance x 4.4% = 2,288.00; / 26 = 88.00.
        Assert.Equal(88.00m, StateTax("CO"));

        vm.OpenEdit(saved);
        Assert.Equal("0", Field(vm, "allowance").Text);
        Assert.False(vm.HasChanges);
    }

    [Fact]
    public void ClearingABoxRemovesWhatWasSavedThere()
    {
        var vm = Opened("CO");
        Field(vm, "allowance").Text = "3000";
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();
        Assert.Equal("3000", saved.Us!.StateForm.Fields["allowance"]);

        vm.OpenEdit(saved);
        Field(vm, "allowance").Text = string.Empty;
        vm.SaveCommand.Execute(null);

        Assert.DoesNotContain("allowance", saved.Us.StateForm.Fields.Keys);
    }

    [Fact]
    public void MarylandLeftBlankSavesNoExemptionCount()
    {
        var vm = Opened("MD");
        vm.SaveCommand.Execute(null);

        // MD employer guide: with no MW507 on file, withhold as if one exemption were claimed, which the class does for a missing count.
        UsStateForm form = Company.Employees.Single().Us!.StateForm;
        Assert.DoesNotContain(UsStateForm.AllowancesKey, form.Fields.Keys);

        var input = new UsStateWithholdingInput(UsTestEditions.Load("2026-07").StateFor("MD", UsEngineTestData.PayDate)!, 2000m, 0m, 26,
            UsEngineTestData.PayDate, form, new UsW4(), 0m, 0m, 0m, 0m, true, "MD");
        UsStateForm oneExemption = new() { Fields = { [UsStateForm.AllowancesKey] = "1" } };
        Assert.Equal(new MdWithholding().Withhold(input with { Form = oneExemption }), new MdWithholding().Withhold(input));
    }

    [Fact]
    public void LouisianaLine7SavesANegativeDecrease()
    {
        var vm = Opened("LA");
        Field(vm, "decrease").Text = "-10";
        vm.SaveCommand.Execute(null);

        Employee saved = Company.Employees.Single();
        Assert.Equal("-10", saved.Us!.StateForm.Fields["decrease"]);
        Assert.Equal(-10m, saved.Us.StateForm.Number("decrease"));

        // R-1210 with no standard deduction claimed: 2,000 x 3.09% = 61.80; L-4 line 7's decrease of 10.00 leaves 51.80.
        Assert.Equal(51.80m, StateTax("LA"));

        vm.OpenEdit(saved);
        Assert.Equal("-10", Field(vm, "decrease").Text);
        Assert.False(vm.HasChanges);
    }

    [Fact]
    public void ArizonaPreselectsNoPercentageSoTheDefaultTwoPercentApplies()
    {
        var vm = Opened("AZ");
        UsFormFieldRow percentage = Field(vm, "percentage");
        Assert.Equal(0, percentage.SelectedIndex);
        Assert.Equal("No Form A-4 (2.0%)", percentage.Options[0]);
        vm.SaveCommand.Execute(null);

        Assert.DoesNotContain("percentage", Company.Employees.Single().Us!.StateForm.Fields.Keys);

        // Form A-4 instructions: with no A-4 the employer withholds 2.0%; 2,000 x 2.0% = 40.00.
        Assert.Equal(40.00m, StateTax("AZ"));
    }

    [Fact]
    public void ArizonaKeepsAPercentageTheEmployeeChose()
    {
        var vm = Opened("AZ");
        Field(vm, "percentage").SelectedIndex = 1;
        vm.SaveCommand.Execute(null);

        Assert.Equal("0.5", Company.Employees.Single().Us!.StateForm.Fields["percentage"]);

        // Form A-4 box 1: 2,000 x 0.5% = 10.00.
        Assert.Equal(10.00m, StateTax("AZ"));
    }
}
