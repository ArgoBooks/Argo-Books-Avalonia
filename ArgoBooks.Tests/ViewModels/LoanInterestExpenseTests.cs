using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class LoanInterestExpenseTests : ModalViewModelTestBase
{
    [Fact]
    public void ExpensesPage_InterestExpense_IsMadeElsewhere()
    {
        Company.Settings.Localization.Currency = "USD";
        var loan = new Loan { Name = "Truck loan", Currency = "USD" };
        LoanBook.CreateLoan(Company, loan, new LoanEntry { Kind = LoanEntryKind.Borrowed, Amount = 1000m, Date = new DateTime(2026, 1, 1) });
        var payment = new LoanEntry { LoanId = loan.Id, Kind = LoanEntryKind.Payment, Amount = 100m, Interest = 10m, Date = new DateTime(2026, 2, 1) };
        LoanBook.AddEntry(Company, payment);
        var expense = Company.Expenses.Single();
        var vm = new ExpenseModalsViewModel();
        var item = new ExpenseDisplayItem { Id = expense.Id };

        vm.OpenEditModal(item);
        Assert.False(vm.IsAddEditModalOpen);

        vm.OpenDeleteConfirm(item);
        vm.DeleteExpense(expense.Id);
        Assert.Contains(expense, Company.Expenses);

        var result = vm.DeleteMany([expense.Id]);
        Assert.Equal(0, result.Changed);
        Assert.Equal(1, result.MadeElsewhere);
        Assert.Contains(expense, Company.Expenses);
    }
}
