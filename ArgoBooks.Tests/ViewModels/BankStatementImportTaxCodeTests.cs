using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Each line of a statement shows the tax code it is imported with, and a code changed there is the one it keeps.</summary>
public class BankStatementImportTaxCodeTests : ModalViewModelTestBase
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA");

    private static readonly MethodInfo PopulateRows =
        typeof(BankStatementImportModalViewModel).GetMethod("PopulateRows", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private void Ontario(bool registered = true)
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = "Ontario";
        if (registered)
            Company.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "CA", AgencyId = "ca-cra", IsHome = true });
        Company.Categories.Add(new Category { Id = "CAT-PUR-001", Name = "Office", Type = CategoryType.Expense });
    }

    private static BankStatementImportModalViewModel Open(decimal amount)
    {
        var vm = new BankStatementImportModalViewModel(Rules);
        var line = new BankStatementLine { Id = Guid.NewGuid().ToString("N"), Date = new DateTime(2026, 5, 1), Description = "STAPLES 1234", Amount = amount };
        PopulateRows.Invoke(vm, [new List<BankStatementLine> { line }]);
        return vm;
    }

    [Fact]
    public async Task ACodeChangedInTheReview_IsTheOneImported_AndTheRuleRemembersIt()
    {
        Ontario();
        var vm = Open(-113m);
        var row = Assert.Single(vm.Rows);
        Assert.True(vm.ShowTaxCodes);
        Assert.Equal("CA:hst-on", row.TaxCodeId);

        row.SelectedTaxCode = row.TaxCodeOptions.First(o => o.Id == "CA:gst");
        row.SetNewProduct("Paper", "CAT-PUR-001", null, "Office");
        row.SetNewCounterparty("Staples");
        await vm.ImportCommand.ExecuteAsync(null);

        var expense = Assert.Single(Company.Expenses);
        Assert.Equal("CA:gst", expense.TaxCodeId);
        Assert.Equal(5.38m, expense.TaxAmount);
        Assert.Equal(113.00m, expense.Total);
        Assert.Equal("CA:gst", Assert.Single(Company.Settings.BankCategoryRules).TaxCodeId);

        var next = Assert.Single(Open(-50m).Rows);
        Assert.Equal("CA:gst", next.TaxCodeId);
        Assert.True(next.TaxCodePicked);
    }

    [Fact]
    public async Task ACodeTheLineWasGiven_FollowsItsProductUntilOneIsPicked_AndIsNotRemembered()
    {
        Ontario();
        Company.Suppliers.Add(new Supplier { Id = "SUP-US", Name = "Seattle Parts", Address = new ArgoBooks.Core.Models.Common.Address { Country = "United States", State = "WA" } });
        var vm = Open(-113m);
        var row = Assert.Single(vm.Rows);

        row.SetNewProduct("Paper", "CAT-PUR-001", null, "Office");
        row.SetExistingSupplier(Company.Suppliers[0]);
        Assert.Equal("CA:none", row.TaxCodeId);
        Assert.False(row.TaxCodePicked);
        await vm.ImportCommand.ExecuteAsync(null);

        Assert.Equal(row.TaxCodeId, Assert.Single(Company.Expenses).TaxCodeId);
        Assert.Null(Assert.Single(Company.Settings.BankCategoryRules).TaxCodeId);
    }

    [Fact]
    public async Task ACompanyNotRegisteredForSalesTax_ShowsNoCodes_AndImportsNoTax()
    {
        Ontario(registered: false);
        var vm = Open(-113m);
        var row = Assert.Single(vm.Rows);
        Assert.False(vm.ShowTaxCodes);
        Assert.Null(row.TaxCodeId);

        row.SetNewProduct("Paper", "CAT-PUR-001", null, "Office");
        row.SetNewCounterparty("Staples");
        await vm.ImportCommand.ExecuteAsync(null);

        var expense = Assert.Single(Company.Expenses);
        Assert.Equal(0m, expense.TaxAmount);
        Assert.Equal(113.00m, expense.Total);
    }
}
