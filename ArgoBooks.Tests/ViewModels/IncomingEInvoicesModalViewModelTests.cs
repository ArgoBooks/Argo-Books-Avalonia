using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.EInvoicing;
using ArgoBooks.Tests.EInvoicing.German;
using ArgoBooks.Tests.EInvoicing.Receiving;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

[Collection(EInvoicingStaticsCollection.Name)]
public sealed class IncomingEInvoicesModalViewModelTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly GermanTestData _test = new();
    private readonly List<(string Description, Action Undo, Action Redo)> _undo = [];
    private bool _premium = true;
    private int _upgrades;
    private int _changed;

    public void Dispose()
    {
        _test.Dispose();
        _scope.Dispose();
    }

    private IncomingEInvoicesModalViewModel Window(CompanyData? data = null)
    {
        var target = data ?? _test.Data;
        var vm = new IncomingEInvoicesModalViewModel(() => target)
        {
            CanTurnIntoExpenses = () => _premium,
            OpenUpgrade = () => _upgrades++,
            Now = () => new DateTime(2027, 3, 10, 12, 0, 0),
            Rules = EInvoiceTestData.Options.Rules,
            RateFor = (_, _) => 1.08m,
            MarkChanged = _ => { },
            RecordUndo = (description, undo, redo) => _undo.Add((description, undo, redo)),
            CheckNow = () => Task.CompletedTask
        };
        vm.Open(() => _changed++);
        return vm;
    }

    private void AddFiles(CompanyData? data = null) =>
        IncomingEInvoices.AddFiles(data ?? _test.Data,
            [("weber.pdf", GermanIncomingTests.SupplierZugferd()), ("scan.pdf", GermanIncomingTests.PlainPdf())], new DateTime(2027, 3, 10, 8, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void Open_ListsTheInvoicesWithTheirTilesAndFilters()
    {
        AddFiles();

        var vm = Window();

        Assert.True(vm.IsOpen);
        Assert.Equal(2, vm.Rows.Count);
        Assert.Equal("1", vm.NewCount);
        Assert.Equal(("1", "Need a look"), (vm.ThirdCount, vm.ThirdLabel));
        Assert.Contains("New, ZUGFeRD", vm.Rows.Select(r => r.Status));
        Assert.Contains("PDF only", vm.Rows.Select(r => r.Status));
        Assert.True(vm.Filters.Single(f => f.Filter == IncomingFilter.NeedALook).IsShown);
        Assert.False(vm.Filters.Single(f => f.Filter == IncomingFilter.Rejected).IsShown);
        Assert.False(vm.CanCheck);
    }

    [Fact]
    public void FiltersAndSearch_NarrowTheList()
    {
        AddFiles();
        var vm = Window();

        vm.ChooseFilterCommand.Execute(vm.Filters.Single(f => f.Filter == IncomingFilter.New));
        Assert.Equal("Holzhandel Weber GmbH", Assert.Single(vm.Rows).Supplier);

        vm.ChooseFilterCommand.Execute(vm.Filters.Single(f => f.Filter == IncomingFilter.All));
        vm.SearchText = "weber";
        Assert.Single(vm.Rows);
    }

    [Fact]
    public void ChoosingARow_ShowsTheInvoiceReadableWithTheExpenseChoices()
    {
        AddFiles();
        var vm = Window();

        vm.ChooseRowCommand.Execute(vm.Rows.Single(r => r.IsNew));

        Assert.True(vm.IsPanelOpen);
        Assert.Equal("Holzhandel Weber GmbH", vm.PanelTitle);
        Assert.True(vm.IsReadable);
        Assert.Equal(2, vm.Lines.Count);
        Assert.True(vm.Totals.Last().IsTotal);
        Assert.True(vm.CanAdd);
        Assert.Null(vm.SelectedSupplier!.Value);
        Assert.False(vm.ShowTaxCode);
        Assert.Equal("Open the PDF", vm.OpenFileText);
        Assert.Contains("XML", vm.FileNote);
    }

    [Fact]
    public void AddAsExpense_OnTheFreePlanOpensTheUpgradeWindow()
    {
        AddFiles();
        _premium = false;
        var vm = Window();
        vm.ChooseRowCommand.Execute(vm.Rows.Single(r => r.IsNew));

        vm.AddAsExpenseCommand.Execute(null);

        Assert.Equal(1, _upgrades);
        Assert.Empty(_test.Data.Expenses);
    }

    [Fact]
    public void AddAsExpense_MakesTheExpenseAndCanBeUndone()
    {
        AddFiles();
        var vm = Window();
        vm.ChooseRowCommand.Execute(vm.Rows.Single(r => r.IsNew));
        vm.SelectedPayFrom = "Cash";

        vm.AddAsExpenseCommand.Execute(null);

        var expense = Assert.Single(_test.Data.Expenses);
        Assert.Equal(Core.Enums.PaymentMethod.Cash, expense.PaymentMethod);
        Assert.Equal("Added as expense", vm.Rows.Single(r => r.Item.ExpenseId == expense.Id).Status);
        Assert.Equal("1", vm.AddedCount);
        Assert.Equal(1, _changed);

        _undo.Single().Undo();

        Assert.Empty(_test.Data.Expenses);
        Assert.Equal("1", vm.NewCount);
    }

    [Fact]
    public void AddFiles_SaysWhatItFound()
    {
        var vm = Window();

        vm.AddFiles([("weber.pdf", GermanIncomingTests.SupplierZugferd()), ("again.pdf", GermanIncomingTests.SupplierZugferd()), ("x.txt", [1, 2])]);

        Assert.Equal("Added 1 invoice. 1 was already listed. 1 file isn't an e-invoice.", vm.Message);
        Assert.Single(vm.Rows);
    }

    [Fact]
    public async Task Reject_GoesToTheTaxSystemWithTheReason()
    {
        var module = new RejectingModule(EInvoiceCountry.Croatia);
        _scope.Use(EInvoiceCountry.Croatia, module);
        var data = EInvoicingKit.Company("Croatia", EInvoiceCountry.Croatia);
        IncomingEInvoices.AddFiles(data, [("racun.xml", GermanIncomingTests.SupplierUbl)], DateTime.UtcNow);
        var vm = Window(data);
        vm.ChooseRowCommand.Execute(vm.Rows.Single());
        Assert.True(vm.CanReject);

        vm.StartRejectCommand.Execute(null);
        vm.RejectReason = "Wrong price";
        await vm.ConfirmRejectCommand.ExecuteAsync(null);

        Assert.Equal("Wrong price", module.Rejecting.Reason);
        Assert.Equal(IncomingEInvoiceStatus.Rejected, data.IncomingEInvoices!.Single().Status);
    }

    [Fact]
    public void NoRejectWhereTheTaxSystemTakesNone()
    {
        AddFiles();
        var vm = Window();

        vm.ChooseRowCommand.Execute(vm.Rows.Single(r => r.IsNew));

        Assert.False(vm.CanReject);
    }
}

/// <summary>The Expenses page offers the incoming invoices only to an e-invoicing company.</summary>
public class IncomingEInvoicesButtonTests : ModalViewModelTestBase
{
    [Theory]
    [InlineData("Canada", false)]
    [InlineData("United States", false)]
    [InlineData("Germany", true)]
    public void IncomingButton_ShowsOnlyForAnEInvoicingCountry(string country, bool shows)
    {
        Company.Settings.Company.Country = country;
        if (EInvoiceCountries.FromName(country) is { } eCountry)
            (Company.Settings.EInvoicing ??= new Core.EInvoicing.Settings.EInvoicingSettings()).Ensure(eCountry).Enabled = true;

        var page = new ExpensesPageViewModel();

        Assert.Equal(shows, page.ShowIncomingInvoices);
    }
}
