using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

[Collection("ExchangeRateSingleton")]
public class LoanBookTests
{
    private static readonly DateTime Start = new(2026, 1, 1);
    private static readonly DateTime End = new(2026, 12, 31);

    private static (CompanyData Data, Loan Loan) Company()
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = "USD";
        var loan = new Loan { Name = "Truck loan", Currency = "USD" };
        LoanBook.CreateLoan(data, loan, new LoanEntry
        {
            Kind = LoanEntryKind.Borrowed, Amount = 10000m, Date = Start, Description = "Loan"
        });
        return (data, loan);
    }

    private static LoanEntry Payment(Loan loan, decimal interest, DateTime? date = null) => new()
    {
        LoanId = loan.Id, Kind = LoanEntryKind.Payment, Amount = 500m, Interest = interest,
        Date = date ?? new DateTime(2026, 2, 1)
    };

    private static Expense InterestExpense(CompanyData data, LoanEntry entry) =>
        data.Expenses.Single(e => e.Id == entry.InterestExpenseId);

    [Fact]
    public void AddPayment_CreatesOneInterestExpense()
    {
        var (data, loan) = Company();
        var entry = Payment(loan, 50m);

        LoanBook.AddEntry(data, entry);

        var expense = Assert.Single(data.Expenses);
        Assert.Equal(50m, expense.Total);
        Assert.Equal(new DateTime(2026, 2, 1), expense.Date);
        Assert.Equal("Interest - Truck loan", expense.Description);
        var product = data.GetProduct(expense.LineItems[0].ProductId!)!;
        Assert.Equal("Loan Interest", data.GetCategory(product.CategoryId!)!.Name);
        Assert.True(ExpenseAggregator.IsPaid(expense));
        Assert.Equal(expense.Id, entry.InterestExpenseId);
    }

    [Fact]
    public void AddPayment_NoInterest_CreatesNoExpense()
    {
        var (data, loan) = Company();
        var entry = Payment(loan, 0m);

        LoanBook.AddEntry(data, entry);

        Assert.Empty(data.Expenses);
        Assert.Null(entry.InterestExpenseId);
    }

    [Fact]
    public void UpdatePayment_ChangesTheExpense_UndoAndRedo()
    {
        var (data, loan) = Company();
        var entry = Payment(loan, 50m);
        LoanBook.AddEntry(data, entry);
        var id = entry.InterestExpenseId;
        var edited = entry.Clone();
        edited.Interest = 80m;

        var change = LoanBook.UpdateEntry(data, entry, edited);

        Assert.Equal(80m, Assert.Single(data.Expenses).Total);
        Assert.Equal(id, data.Expenses[0].Id);
        Assert.Equal(80m, entry.Interest);

        change.Undo();
        Assert.Equal(50m, Assert.Single(data.Expenses).Total);
        Assert.Equal(id, data.Expenses[0].Id);
        Assert.Equal(50m, entry.Interest);

        change.Redo();
        Assert.Equal(80m, Assert.Single(data.Expenses).Total);
        Assert.Equal(id, entry.InterestExpenseId);
    }

    [Fact]
    public void UpdatePayment_InterestToZero_RemovesTheExpense_UndoPutsItBack()
    {
        var (data, loan) = Company();
        var entry = Payment(loan, 50m);
        LoanBook.AddEntry(data, entry);
        var id = entry.InterestExpenseId;
        var edited = entry.Clone();
        edited.Interest = 0m;

        var change = LoanBook.UpdateEntry(data, entry, edited);

        Assert.Empty(data.Expenses);
        Assert.Null(entry.InterestExpenseId);

        change.Undo();
        Assert.Equal(id, Assert.Single(data.Expenses).Id);
        Assert.Equal(id, entry.InterestExpenseId);

        change.Redo();
        Assert.Empty(data.Expenses);
    }

    [Fact]
    public void UpdatePayment_InterestFromZero_CreatesTheExpense()
    {
        var (data, loan) = Company();
        var entry = Payment(loan, 0m);
        LoanBook.AddEntry(data, entry);
        var edited = entry.Clone();
        edited.Interest = 25m;

        var change = LoanBook.UpdateEntry(data, entry, edited);

        Assert.Equal(25m, InterestExpense(data, entry).Total);
        change.Undo();
        Assert.Empty(data.Expenses);
        Assert.Null(entry.InterestExpenseId);
    }

    [Fact]
    public void DeletePayment_RemovesTheExpense_UndoRestores()
    {
        var (data, loan) = Company();
        var entry = Payment(loan, 50m);
        LoanBook.AddEntry(data, entry);

        var change = LoanBook.DeleteEntry(data, entry);

        Assert.Empty(data.Expenses);
        Assert.DoesNotContain(entry, data.LoanEntries);

        change.Undo();
        Assert.Equal(entry.InterestExpenseId, Assert.Single(data.Expenses).Id);
        Assert.Contains(entry, data.LoanEntries);
    }

    [Fact]
    public void DeleteLoan_RemovesEntriesAndExpenses_UndoRestoresAll()
    {
        var (data, loan) = Company();
        LoanBook.AddEntry(data, Payment(loan, 50m));
        LoanBook.AddEntry(data, Payment(loan, 40m, new DateTime(2026, 3, 1)));

        var change = LoanBook.DeleteLoan(data, loan);

        Assert.Empty(data.Loans);
        Assert.Empty(data.LoanEntries);
        Assert.Empty(data.Expenses);

        change.Undo();
        Assert.Single(data.Loans);
        Assert.Equal(3, data.LoanEntries.Count);
        Assert.Equal(2, data.Expenses.Count);
        Assert.Equal(data.LoanEntries.Select(e => e.InterestExpenseId).OfType<string>().Order(),
            data.Expenses.Select(e => e.Id).Order());

        change.Redo();
        Assert.Empty(data.Loans);
        Assert.Empty(data.Expenses);
    }

    [Fact]
    public void FirstInterest_CreatesTheCategoryAndProductOnce_UndoRemovesThem()
    {
        var (data, loan) = Company();

        var first = LoanBook.AddEntry(data, Payment(loan, 50m));
        LoanBook.AddEntry(data, Payment(loan, 40m, new DateTime(2026, 3, 1)));

        Assert.Single(data.Categories, c => c.Name == "Loan Interest" && c.Type == CategoryType.Expense);
        var product = Assert.Single(data.Products);
        Assert.Equal("Service", product.ItemType);
        Assert.Equal(CategoryType.Expense, product.Type);
        Assert.Equal(0m, product.TaxRate);
        Assert.False(product.TrackInventory);

        first.Undo();
        Assert.Empty(data.Categories);
        Assert.Empty(data.Products);

        first.Redo();
        Assert.Single(data.Categories);
        Assert.Single(data.Products);
    }

    [Fact]
    public void ExistingLoanInterestCategory_IsReused()
    {
        var (data, loan) = Company();
        data.Categories.Add(new() { Id = "CAT-EXP-001", Type = CategoryType.Expense, Name = "loan interest" });

        LoanBook.AddEntry(data, Payment(loan, 50m));

        Assert.Single(data.Categories);
        Assert.Equal("CAT-EXP-001", Assert.Single(data.Products).CategoryId);
    }

    [Fact]
    public void RenamingTheLoan_RenamesItsInterestExpenses()
    {
        var (data, loan) = Company();
        var entry = Payment(loan, 50m);
        LoanBook.AddEntry(data, entry);
        var edited = loan.Clone();
        edited.Name = "Van loan";

        var change = LoanBook.UpdateLoan(data, loan, edited);

        Assert.Equal("Interest - Van loan", InterestExpense(data, entry).Description);
        change.Undo();
        Assert.Equal("Interest - Truck loan", InterestExpense(data, entry).Description);
        Assert.Equal("Truck loan", loan.Name);
    }

    [Fact]
    public void RenamingTheLoan_ChangesOnlyTheTextInTheExpense()
    {
        var (data, loan) = Company();
        var entry = Payment(loan, 50m);
        LoanBook.AddEntry(data, entry);
        var expense = InterestExpense(data, entry);
        expense.ReceiptId = "RCT-1";
        expense.PaymentMethod = PaymentMethod.Cash;
        var updatedAt = new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc);
        expense.UpdatedAt = updatedAt;
        var edited = loan.Clone();
        edited.Name = "Van loan";

        var change = LoanBook.UpdateLoan(data, loan, edited);

        Assert.Same(expense, InterestExpense(data, entry));
        Assert.Equal("Interest - Van loan", expense.Description);
        Assert.Equal("Interest - Van loan", expense.LineItems[0].Description);
        Assert.Equal(50m, expense.Total);
        Assert.Equal("RCT-1", expense.ReceiptId);
        Assert.Equal(PaymentMethod.Cash, expense.PaymentMethod);
        Assert.Equal(updatedAt, expense.UpdatedAt);
        change.Undo();
        Assert.Equal("Interest - Truck loan", expense.Description);
        Assert.Equal("Interest - Truck loan", expense.LineItems[0].Description);
    }

    [Fact]
    public void InterestExpense_CountsInProfitOnce()
    {
        var (data, loan) = Company();
        var entry = Payment(loan, 50m);
        LoanBook.AddEntry(data, entry);
        Assert.Equal(-50m, ProfitCalculator.CalculateNetProfitUSD(data, Start, End));
        Assert.Equal(-50m, NetIncome(data));

        var edited = entry.Clone();
        edited.Interest = 80m;
        var change = LoanBook.UpdateEntry(data, entry, edited);
        Assert.Equal(-80m, ProfitCalculator.CalculateNetProfitUSD(data, Start, End));
        Assert.Equal(-80m, NetIncome(data));

        change.Undo();
        Assert.Equal(-50m, ProfitCalculator.CalculateNetProfitUSD(data, Start, End));
        Assert.Equal(-50m, NetIncome(data));
    }

    private static decimal NetIncome(CompanyData data)
    {
        var table = new AccountingReportDataService(data, new ReportFilters { StartDate = Start, EndDate = End })
            .GetReportData(AccountingReportType.IncomeStatement);
        var formatted = table.Rows.Single(r => r.RowType == AccountingRowType.GrandTotalRow).Values[0];
        var value = decimal.Parse(new string(formatted.Where(c => char.IsDigit(c) || c == '.').ToArray()),
            System.Globalization.CultureInfo.InvariantCulture);
        return formatted.StartsWith('(') ? -value : value;
    }

    [Fact]
    public void UpdatePayment_DoesNotUseUpAnExpenseId()
    {
        var (data, loan) = Company();
        var entry = Payment(loan, 50m);
        LoanBook.AddEntry(data, entry);
        var edited = entry.Clone();
        edited.Interest = 80m;
        var counter = data.IdCounters.Expense;

        LoanBook.UpdateEntry(data, entry, edited);

        Assert.Equal(counter, data.IdCounters.Expense);
    }

    [Fact]
    public void EditingLoanNotes_LeavesInterestExpensesAlone()
    {
        var (data, loan) = Company();
        var entry = Payment(loan, 50m);
        LoanBook.AddEntry(data, entry);
        var expense = InterestExpense(data, entry);
        var updatedAt = expense.UpdatedAt;
        var edited = loan.Clone();
        edited.Notes = "Paid monthly";

        LoanBook.UpdateLoan(data, loan, edited);

        Assert.Same(expense, Assert.Single(data.Expenses));
        Assert.Equal(updatedAt, expense.UpdatedAt);
    }

    [Fact]
    public void InterestExpenseIds_ListsLinkedExpenses()
    {
        var (data, loan) = Company();
        var entry = Payment(loan, 50m);
        LoanBook.AddEntry(data, entry);

        Assert.Equal([entry.InterestExpenseId!], LoanBook.InterestExpenseIds(data));
    }
}
