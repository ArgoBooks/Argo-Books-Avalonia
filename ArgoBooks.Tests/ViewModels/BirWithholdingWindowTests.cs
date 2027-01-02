using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Tests.Services.Philippines;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The supplier window's BIR section and the expense window's withholding card for a Philippine company.</summary>
public class BirWithholdingWindowTests : ModalViewModelTestBase
{
    private void MakePhilippine()
    {
        Company.Settings.Company.Country = "Philippines";
        Company.Settings.Localization.Currency = "USD";
        Company.Suppliers.Add(new Supplier
        {
            Id = "SUP-1", Name = "Legaspi Towers Leasing Corp.", TaxNumber = "00231877400000",
            Address = new Address { Street = "117 Dela Rosa Street", City = "Makati City", Country = "Philippines" },
            Philippines = new SupplierPhilippines { Withholds = true, Atc = "WC100" }
        });
        Company.Products.Add(new Product { Id = "P-RENT", Name = "Office rent", CostPrice = 85_000m });
    }

    private ExpenseModalsViewModel RentForm()
    {
        var vm = new ExpenseModalsViewModel();
        vm.OpenAddModal();
        vm.ModalDate = new DateTimeOffset(new DateTime(2026, 11, 5));
        vm.SelectedSupplier = vm.SupplierOptions.First(s => s.Id == "SUP-1");
        var line = vm.LineItems.First();
        line.SelectedProduct = vm.ProductOptions.First(p => p.Id == "P-RENT");
        line.Quantity = 1;
        line.UnitPrice = 85_000m;
        return vm;
    }

    [Fact(DisplayName = "With the switch off the supplier window has no BIR section and the expense window no withholding card")]
    public void SwitchOff_HidesEntryPoints()
    {
        using var off = new BirReleaseScope(false);
        MakePhilippine();

        var suppliers = new SupplierModalsViewModel();
        suppliers.OpenAddModal();
        Assert.False(suppliers.IsBirCompany);

        var expense = RentForm();
        Assert.False(expense.BirEwtCard.IsShown);
        Assert.Null(((ITransactionModalsViewModel)new RevenueModalsViewModel()).BirEwtCard);
    }

    [Fact(DisplayName = "The expense window shows the tax to withhold and saves it with the bill")]
    public async Task ExpenseWindow_RecordsWithholding()
    {
        using var on = new BirReleaseScope(true);
        MakePhilippine();
        var vm = RentForm();

        Assert.True(vm.BirEwtCard.IsShown);
        Assert.Equal(4_250m, vm.BirEwtCard.Working!.Work.Tax);
        Assert.Contains("0619-E", vm.BirEwtCard.Note, StringComparison.Ordinal);
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var bill = Assert.Single(Company.Expenses);
        Assert.Equal(new BirExpenseWithholding { Atc = "WC100", Rate = 5m, Base = 85_000m, Tax = 4_250m }, bill.BirEwt);
    }

    [Fact(DisplayName = "The supplier window saves the TIN and ATC, asks for what is missing, and undo puts the supplier back")]
    public async Task SupplierWindow_SavesWithholding()
    {
        using var on = new BirReleaseScope(true);
        MakePhilippine();
        Company.Suppliers.Add(new Supplier { Id = "SUP-2", Name = "Bea Lorenzo", Address = new Address { Country = "Philippines" } });
        var vm = new SupplierModalsViewModel();
        vm.OpenEditModal(new SupplierDisplayItem { Id = "SUP-2" });
        Assert.True(vm.IsBirCompany);

        vm.Bir.Withholds = true;
        await vm.SaveEditedSupplierAsync();
        Assert.Equal(PhilippineSupplierFieldsViewModel.MissingTinMessage, vm.ModalError);

        vm.Bir.Tin = "318-220-145";
        vm.Bir.SelectedAtc = vm.Bir.Atcs.First(a => a.Atc.Code == "WI010");
        await vm.SaveEditedSupplierAsync();
        Assert.Equal(PhilippineSupplierFieldsViewModel.NamesMessage, vm.ModalError);

        vm.Bir.LastName = "Lorenzo";
        vm.Bir.FirstName = "Bea";
        Assert.True(vm.HasEditModalChanges);
        await vm.SaveEditedSupplierAsync();

        var bea = Company.Suppliers.Single(s => s.Id == "SUP-2");
        Assert.Equal(("318220145", "WI010", "Lorenzo"), (bea.TaxNumber, bea.Philippines?.Atc, bea.Philippines?.LastName));
        Undo();
        Assert.Null(bea.Philippines);
        Assert.Equal(string.Empty, bea.TaxNumber);
        Redo();
        Assert.Equal("WI010", bea.Philippines?.Atc);
    }
}
