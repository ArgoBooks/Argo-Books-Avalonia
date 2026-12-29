using ArgoBooks.Core.Models.Entities;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Opening a record to edit it and saving without changing anything adds nothing to the undo
/// history, since a step there that undoes nothing looks like a change that was made.
/// </summary>
public class UnchangedEditUndoTests : ModalViewModelTestBase
{
    private void AddProduct()
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Products.Add(new Product { Id = "P1", Name = "Widget", UnitPrice = 100m, CostPrice = 100m });
    }

    private static void FillLine<TDisplayItem, TLineItem>(TransactionModalsViewModelBase<TDisplayItem, TLineItem> vm)
        where TDisplayItem : class
        where TLineItem : TransactionLineItemBase, new()
    {
        var line = vm.LineItems[0];
        line.SelectedProduct = vm.ProductOptions.Single(p => p.Id == "P1");
        line.ItemText = line.SelectedProduct.Name;
        line.Quantity = 1;
        line.UnitPrice = 100m;
    }

    [Fact]
    public async Task SavingAnUntouchedExpenseAddsNoUndoStep()
    {
        AddProduct();
        var vm = new ExpenseModalsViewModel();
        vm.OpenAddModal();
        FillLine(vm);
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        Assert.Equal(1, App.UndoRedoManager.UndoCount);

        vm.OpenEditModal(new ExpenseDisplayItem { Id = Company.Expenses.Single().Id });
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.False(vm.IsAddEditModalOpen);
        Assert.Equal(1, App.UndoRedoManager.UndoCount);

        vm.OpenEditModal(new ExpenseDisplayItem { Id = Company.Expenses.Single().Id });
        vm.ModalNotes = "changed";
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Equal(2, App.UndoRedoManager.UndoCount);
    }

    [Fact]
    public async Task SavingAnUntouchedRevenueAddsNoUndoStep()
    {
        AddProduct();
        var vm = new RevenueModalsViewModel();
        vm.OpenAddModal();
        FillLine(vm);
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        Assert.Equal(1, App.UndoRedoManager.UndoCount);

        vm.OpenEditModal(new RevenueDisplayItem { Id = Company.Revenues.Single().Id });
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.False(vm.IsAddEditModalOpen);
        Assert.Equal(1, App.UndoRedoManager.UndoCount);

        vm.OpenEditModal(new RevenueDisplayItem { Id = Company.Revenues.Single().Id });
        vm.ModalNotes = "changed";
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Equal(2, App.UndoRedoManager.UndoCount);
    }
}
