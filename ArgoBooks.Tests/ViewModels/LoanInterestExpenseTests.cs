using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using System.Reflection;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class LoanInterestExpenseTests : ModalViewModelTestBase
{
    private static readonly PropertyInfo ConfirmationDialogProperty =
        typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;

    private Expense InterestExpense()
    {
        Company.Settings.Localization.Currency = "USD";
        var loan = new Loan { Name = "Truck loan", Currency = "USD" };
        LoanBook.CreateLoan(Company, loan, new LoanEntry { Kind = LoanEntryKind.Borrowed, Amount = 1000m, Date = new DateTime(2026, 1, 1) });
        LoanBook.AddEntry(Company, new LoanEntry { LoanId = loan.Id, Kind = LoanEntryKind.Payment, Amount = 100m, Interest = 10m, Date = new DateTime(2026, 2, 1) });
        return Company.Expenses.Single();
    }

    // Runs the action with a real dialog installed and returns it, so a notice it raised can be read.
    private static ConfirmationDialogViewModel WithDialog(Action action)
    {
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            action();
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }
        return dialog;
    }

    [Fact]
    public void EditingInterestExpense_ShowsWhereItIsChanged_AndChangesNothing()
    {
        var expense = InterestExpense();
        var vm = new ExpenseModalsViewModel();

        var dialog = WithDialog(() => vm.OpenEditModal(new ExpenseDisplayItem { Id = expense.Id }));

        Assert.False(vm.IsAddEditModalOpen);
        Assert.True(dialog.IsOpen);
        Assert.Equal("Loan interest is changed on the Loans page.", dialog.Message);
        Assert.Equal(10m, expense.Total);
    }

    [Fact]
    public void DeletingInterestExpense_ShowsWhereItIsChanged_AndKeepsIt()
    {
        var expense = InterestExpense();
        var vm = new ExpenseModalsViewModel();

        var dialog = WithDialog(() => vm.OpenDeleteConfirm(new ExpenseDisplayItem { Id = expense.Id }));

        Assert.True(dialog.IsOpen);
        Assert.Equal("Loan interest is changed on the Loans page.", dialog.Message);
        Assert.Contains(expense, Company.Expenses);
    }

    [Fact]
    public void DuplicatingInterestExpense_OpensAnOrdinaryForm()
    {
        var expense = InterestExpense();
        var vm = new ExpenseModalsViewModel();

        vm.OpenDuplicateModal(new ExpenseDisplayItem { Id = expense.Id });

        Assert.True(vm.IsAddEditModalOpen);
        Assert.False(vm.IsEditMode);
    }

    [Fact]
    public void ExpensesPage_InterestExpense_IsMadeElsewhere()
    {
        var expense = InterestExpense();
        var vm = new ExpenseModalsViewModel();

        vm.DeleteExpense(expense.Id);
        Assert.Contains(expense, Company.Expenses);

        var result = vm.DeleteMany([expense.Id]);
        Assert.Equal(0, result.Changed);
        Assert.Equal(1, result.MadeElsewhere);
        Assert.Contains(expense, Company.Expenses);
    }
}
