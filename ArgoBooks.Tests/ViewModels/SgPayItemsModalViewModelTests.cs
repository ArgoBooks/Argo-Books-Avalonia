using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Tests.Services.Payroll.Sg;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Singapore pay items (design P3): the thirteen built-in items, the IR8A box every item needs, and saving.</summary>
public class SgPayItemsModalViewModelTests : ModalViewModelTestBase
{
    public SgPayItemsModalViewModelTests()
    {
        CompanyData sample = SgSampleStaff.Company();
        Company.Settings.Company.Country = "Singapore";
        Company.Settings.Localization.Currency = "SGD";
        Company.Settings.Company.SgPayroll = new SgPayrollSetup();
        Company.Employees.AddRange(sample.Employees);
    }

    private List<SgPayItem> Saved => Company.Settings.Company.SgPayroll!.PayItems;

    private static SgPayItemsModalViewModel Open()
    {
        var items = new SgPayItemsModalViewModel();
        items.Open();
        return items;
    }

    private static SgPayItemRow Row(SgPayItemsModalViewModel items, string id) => items.Items.Single(r => r.Id == id);

    private static (string Name, string PaidAs, string Cpf, string Box, string InGrossRate) Shown(SgPayItemRow row) =>
        (row.Name, row.PaidAsChoices[row.PaidAsIndex], row.CpfChoices[row.CpfIndex], row.BoxChoices[row.BoxIndex], row.InGrossRateChoices[row.InGrossRateIndex]);

    [Fact]
    public void TheWindowOpensWithTheThirteenBuiltInItems()
    {
        var items = Open();

        Assert.True(items.IsOpen);
        Assert.Equal(
            [
                "Basic salary", "Fixed allowance", "Transport allowance", "Overtime", "Rest day pay", "Public holiday pay", "Commission",
                "Annual wage supplement", "Bonus", "Leave not taken", "Director's fees", "Salary in lieu of notice", "Retrenchment benefit",
            ],
            items.Items.Select(r => r.Name));
        Assert.Equal(("Basic salary", "Monthly amount", "Ordinary", "a) Salary", "Yes"), Shown(Row(items, "basic")));
        Assert.Equal(("Fixed allowance", "Monthly amount", "Ordinary", "d1) Allowances", "Yes"), Shown(Row(items, "fixed-allowance")));
        Assert.Equal(("Overtime", "Hours × 1.5 × hourly basic", "Ordinary", "a) Salary", "No"), Shown(Row(items, "overtime")));
        Assert.Equal(("Annual wage supplement", "One-off", "Additional", "b) Bonus", "No"), Shown(Row(items, "aws")));
        Assert.Equal(("Leave not taken", "Days × daily gross", "Additional", "a) Salary", "No"), Shown(Row(items, "leave-not-taken")));
        Assert.Equal(("Director's fees", "One-off", "None", "c) Director's fees", "No"), Shown(Row(items, "director-fees")));
        Assert.Equal(("Salary in lieu of notice", "One-off", "None", "d3) Lump sum (gratuity, notice pay, ex-gratia)", "No"), Shown(Row(items, "notice-pay")));
        Assert.Equal(("Retrenchment benefit", "One-off", "None", "d3) Compensation for loss of office", "No"), Shown(Row(items, "retrenchment")));
        Assert.All(items.Items, r => Assert.False(r.CanDelete));
        Assert.False(items.HasChanges);
    }

    [Fact]
    public void SavingTheBuiltInItemsWritesAllThirteen()
    {
        var items = Open();

        items.SaveCommand.Execute(null);

        Assert.False(items.IsOpen);
        List<SgPayItem> defaults = SgPayItem.Defaults();
        Assert.Equal(defaults.Select(i => (i.Id, i.Name, i.Role, i.PaidAs, i.Cpf, i.Ir8aBox, i.InGrossRate, i.BuiltIn)),
            Saved.Select(i => (i.Id, i.Name, i.Role, i.PaidAs, i.Cpf, i.Ir8aBox, i.InGrossRate, i.BuiltIn)));
    }

    [Fact]
    public void ANewItemHasNoIr8aBoxAndBlocksSaveUntilOneIsPicked()
    {
        var items = Open();
        items.AddItemCommand.Execute(null);
        SgPayItemRow row = items.Items[^1];
        row.Name = "Uniform allowance";

        Assert.True(row.IsNew);
        Assert.Equal(-1, row.BoxIndex);

        items.SaveCommand.Execute(null);

        Assert.True(items.IsOpen);
        Assert.Equal("Pick an IR8A box for Uniform allowance.", items.Error);
        Assert.Empty(Saved);

        row.BoxIndex = row.BoxChoices.ToList().IndexOf("d1) Allowances");
        items.SaveCommand.Execute(null);

        Assert.False(items.IsOpen);
        Assert.Equal(14, Saved.Count);
        SgPayItem uniform = Saved[^1];
        Assert.Equal(("uniform-allowance", "Uniform allowance", SgItemRole.Custom, SgIr8aBox.Allowances, false),
            (uniform.Id, uniform.Name, uniform.Role, uniform.Ir8aBox, uniform.BuiltIn));
    }

    [Fact]
    public void NotTaxableNeedsAReason()
    {
        var items = Open();
        items.AddItemCommand.Execute(null);
        SgPayItemRow row = items.Items[^1];
        row.Name = "Phone bill claims";
        row.BoxIndex = row.BoxChoices.ToList().IndexOf("Not taxable");

        Assert.True(row.IsNotTaxable);

        items.SaveCommand.Execute(null);

        Assert.True(items.IsOpen);
        Assert.Equal("Pick why Phone bill claims is not taxable.", items.Error);

        row.ReasonIndex = 0;
        items.SaveCommand.Execute(null);

        Assert.False(items.IsOpen);
        SgPayItem claims = Saved[^1];
        Assert.Equal(SgIr8aBox.NotTaxable, claims.Ir8aBox);
        Assert.Equal("Reimbursement of work expenses", claims.NotTaxableReason);
    }

    [Fact]
    public void ATaxableItemKeepsNoReason()
    {
        var items = Open();
        items.AddItemCommand.Execute(null);
        SgPayItemRow row = items.Items[^1];
        row.Name = "Meal allowance";
        row.BoxIndex = row.BoxChoices.ToList().IndexOf("Not taxable");
        row.ReasonIndex = 2;
        row.BoxIndex = row.BoxChoices.ToList().IndexOf("d1) Allowances");

        items.SaveCommand.Execute(null);

        Assert.False(row.IsNotTaxable);
        Assert.Null(Saved[^1].NotTaxableReason);
    }

    [Fact]
    public void AnItemWithoutANameBlocksSave()
    {
        var items = Open();
        items.AddItemCommand.Execute(null);
        items.Items[^1].BoxIndex = 0;

        items.SaveCommand.Execute(null);

        Assert.Equal("Enter a name for each item.", items.Error);
        Assert.True(items.IsOpen);
    }

    [Fact]
    public void BuiltInItemsCannotBeDeletedButCanBeRenamed()
    {
        var items = Open();
        SgPayItemRow basic = Row(items, "basic");

        Assert.False(basic.CanDelete);
        Assert.False(basic.RemoveCommand.CanExecute(null));
        basic.RemoveCommand.Execute(null);
        Assert.Equal(13, items.Items.Count);

        basic.Name = "Monthly salary";
        items.SaveCommand.Execute(null);

        SgPayItem saved = Saved.Single(i => i.Id == "basic");
        Assert.Equal(("Monthly salary", SgItemRole.Basic, true), (saved.Name, saved.Role, saved.BuiltIn));
    }

    [Fact]
    public void ANewItemCanBeDeleted()
    {
        var items = Open();
        items.AddItemCommand.Execute(null);
        SgPayItemRow row = items.Items[^1];

        Assert.True(row.CanDelete);
        row.RemoveCommand.Execute(null);

        Assert.Equal(13, items.Items.Count);
        Assert.False(items.HasChanges);
    }

    [Fact]
    public void AnItemInSomeonesSalaryCannotBeDeleted()
    {
        List<SgPayItem> saved = SgPayItem.Defaults();
        saved.Add(new SgPayItem { Id = "shift", Name = "Shift allowance", Role = SgItemRole.Custom, Ir8aBox = SgIr8aBox.Allowances });
        saved.Add(new SgPayItem { Id = "uniform", Name = "Uniform", Role = SgItemRole.Custom, Ir8aBox = SgIr8aBox.Allowances });
        Company.Settings.Company.SgPayroll!.PayItems = saved;
        Company.Employees.Single(e => e.Id == SgSampleStaff.NurulId).Sg!.Salaries[0].Items.Add(new SgSalaryItem { ItemId = "shift", MonthlyAmount = 100m });

        var items = Open();

        Assert.False(Row(items, "shift").CanDelete);
        Assert.True(Row(items, "uniform").CanDelete);
    }

    [Fact]
    public void UndoPutsThePayItemsBack()
    {
        var items = Open();
        Row(items, "bonus").Name = "Year-end bonus";
        items.SaveCommand.Execute(null);

        Undo();

        Assert.Empty(Saved);

        Redo();

        Assert.Equal("Year-end bonus", Saved.Single(i => i.Id == "bonus").Name);
    }
}
