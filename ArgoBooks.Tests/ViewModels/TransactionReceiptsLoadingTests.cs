using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Receipts load in the background after a company opens, so an expense can be opened for editing
/// before its receipts are in memory. Saving that edit must not take off receipts the form never showed.
/// </summary>
public class TransactionReceiptsLoadingTests : ModalViewModelTestBase
{
    private async Task<(ExpenseModalsViewModel Form, Expense Expense)> SavedExpense()
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Products.Add(new Product { Id = "P1", Name = "Rent", CostPrice = 500m });
        var vm = new ExpenseModalsViewModel();
        vm.OpenAddModal();
        var line = vm.LineItems.First();
        line.SelectedProduct = vm.ProductOptions.First(p => p.Id == "P1");
        line.Quantity = 1;
        line.UnitPrice = 500m;
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        return (vm, Assert.Single(Company.Expenses));
    }

    private static Receipt ReceiptFor(Expense expense) =>
        new() { Id = "RCP-1", TransactionId = expense.Id, TransactionType = "Expense", FileName = "rent.pdf" };

    [Fact]
    public async Task ReceiptThatLoadsAfterTheFormOpened_IsKeptWhenTheEditIsSaved()
    {
        var (vm, expense) = await SavedExpense();
        expense.ReceiptId = "RCP-1";

        vm.OpenEditModal(new ExpenseDisplayItem { Id = expense.Id });
        Company.Receipts.Add(ReceiptFor(expense));
        vm.ModalNotes = "Edited";
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Single(Company.Receipts);
        Assert.Equal("RCP-1", expense.ReceiptId);
    }

    [Fact]
    public async Task ReceiptStillNotLoadedWhenTheEditIsSaved_StaysOnTheExpense()
    {
        var (vm, expense) = await SavedExpense();
        expense.ReceiptId = "RCP-1";

        vm.OpenEditModal(new ExpenseDisplayItem { Id = expense.Id });
        vm.ModalNotes = "Edited";
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Equal("RCP-1", expense.ReceiptId);
    }

    [Fact]
    public async Task ReceiptTheUserTookOffTheList_IsRemoved()
    {
        var (vm, expense) = await SavedExpense();
        Company.Receipts.Add(ReceiptFor(expense));
        expense.ReceiptId = "RCP-1";

        vm.OpenEditModal(new ExpenseDisplayItem { Id = expense.Id });
        vm.Attachments.Clear();
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Empty(Company.Receipts);
        Assert.Null(expense.ReceiptId);
    }
}
