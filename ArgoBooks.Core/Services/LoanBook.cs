using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>How to take back, and put back, one change made by <see cref="LoanBook"/>. Redo is only called after Undo.</summary>
public sealed class LoanBookChange
{
    private readonly Action _undo;
    private readonly Action _redo;

    internal LoanBookChange(Action undo, Action redo)
    {
        _undo = undo;
        _redo = redo;
    }

    public void Undo() => _undo();

    public void Redo() => _redo();
}

/// <summary>Every change to a loan goes through here, and a payment's interest lives only in its own expense, which this keeps in step.</summary>
public static class LoanBook
{
    /// <summary>The name of the expense category and product that hold loan interest.</summary>
    public const string InterestName = "Loan Interest";

    #region Public changes

    /// <summary>Adds a loan with its first entry, assigning ids that are empty.</summary>
    public static LoanBookChange CreateLoan(CompanyData data, Loan loan, LoanEntry first)
    {
        var steps = new Steps();
        if (string.IsNullOrEmpty(loan.Id))
            loan.Id = new IdGenerator(data).NextLoanId();
        steps.Add(data.Loans, loan);

        first.LoanId = loan.Id;
        AddEntryTo(data, loan, first, steps);
        return steps.ToChange();
    }

    /// <summary>Writes <paramref name="edited"/> over the loan and, when the name changes, renames its interest expenses in place.</summary>
    public static LoanBookChange UpdateLoan(CompanyData data, Loan loan, Loan edited)
    {
        var steps = new Steps();
        var before = loan.Clone();
        var after = edited.Clone();
        after.Id = loan.Id;
        loan.CopyFrom(after);
        steps.Add(() => loan.CopyFrom(before), () => loan.CopyFrom(after));

        if (before.Name == after.Name)
            return steps.ToChange();

        foreach (var entry in data.LoanEntries.Where(e => e.LoanId == loan.Id).ToList())
        {
            if (FindExpense(data, entry.InterestExpenseId) is { } expense)
                RenameExpense(expense, loan.Name, steps);
        }
        return steps.ToChange();
    }

    /// <summary>Removes a loan, its entries and the expenses holding their interest.</summary>
    public static LoanBookChange DeleteLoan(CompanyData data, Loan loan)
    {
        var steps = new Steps();
        foreach (var entry in data.LoanEntries.Where(e => e.LoanId == loan.Id).ToList())
            RemoveEntryFrom(data, entry, steps);
        steps.Remove(data.Loans, loan);
        return steps.ToChange();
    }

    /// <summary>Adds an entry to its loan, assigning its id when empty and recording its interest when it is a payment.</summary>
    public static LoanBookChange AddEntry(CompanyData data, LoanEntry entry)
    {
        var steps = new Steps();
        AddEntryTo(data, LoanOf(data, entry), entry, steps);
        return steps.ToChange();
    }

    /// <summary>Writes <paramref name="edited"/> over <paramref name="entry"/> and brings its interest expense in step.</summary>
    public static LoanBookChange UpdateEntry(CompanyData data, LoanEntry entry, LoanEntry edited)
    {
        var steps = new Steps();
        var before = entry.Clone();
        var after = edited.Clone();
        after.Id = entry.Id;
        after.InterestExpenseId = entry.InterestExpenseId;
        entry.CopyFrom(after);

        var loan = LoanOf(data, entry);
        var existing = FindExpense(data, entry.InterestExpenseId);
        if (entry.Kind == LoanEntryKind.Payment && entry.Interest > 0)
        {
            if (existing != null)
                ReplaceExpense(data, loan, entry, existing, steps);
            else
                entry.InterestExpenseId = AddExpense(data, loan, entry, steps).Id;
        }
        else if (existing != null)
        {
            RemoveExpense(data, existing, steps);
            entry.InterestExpenseId = null;
        }
        else
        {
            entry.InterestExpenseId = null;
        }

        var final = entry.Clone();
        steps.Add(() => entry.CopyFrom(before), () => entry.CopyFrom(final));
        return steps.ToChange();
    }

    /// <summary>Removes an entry and the expense holding its interest.</summary>
    public static LoanBookChange DeleteEntry(CompanyData data, LoanEntry entry)
    {
        var steps = new Steps();
        RemoveEntryFrom(data, entry, steps);
        return steps.ToChange();
    }

    /// <summary>The ids of every expense that holds a loan payment's interest.</summary>
    public static HashSet<string> InterestExpenseIds(CompanyData data) =>
        data.LoanEntries
            .Select(e => e.InterestExpenseId)
            .OfType<string>()
            .Where(id => id.Length > 0)
            .ToHashSet();

    #endregion

    #region Entries

    private static Loan LoanOf(CompanyData data, LoanEntry entry) =>
        data.Loans.FirstOrDefault(l => l.Id == entry.LoanId)
        ?? throw new InvalidOperationException($"Loan '{entry.LoanId}' does not exist.");

    private static Expense? FindExpense(CompanyData data, string? id) =>
        string.IsNullOrEmpty(id) ? null : data.Expenses.FirstOrDefault(e => e.Id == id);

    private static void AddEntryTo(CompanyData data, Loan loan, LoanEntry entry, Steps steps)
    {
        if (string.IsNullOrEmpty(entry.Id))
            entry.Id = new IdGenerator(data).NextLoanEntryId();
        entry.InterestExpenseId = null;

        if (entry.Kind == LoanEntryKind.Payment && entry.Interest > 0)
            entry.InterestExpenseId = AddExpense(data, loan, entry, steps).Id;
        steps.Add(data.LoanEntries, entry);
    }

    private static void RemoveEntryFrom(CompanyData data, LoanEntry entry, Steps steps)
    {
        if (FindExpense(data, entry.InterestExpenseId) is { } expense)
            RemoveExpense(data, expense, steps);
        steps.Remove(data.LoanEntries, entry);
    }

    #endregion

    #region The interest expense

    private static Expense Build(CompanyData data, Loan loan, LoanEntry entry, string productId, string? keepId = null)
    {
        // The factory takes the next expense id, so a rebuild hands that number back.
        var counter = data.IdCounters.Expense;
        var expense = TransactionFactory.CreateExpense(data, new TransactionDraft(
            Date: entry.Date,
            Description: InterestDescription(loan.Name),
            Total: entry.Interest,
            CounterpartyId: null,
            Notes: null,
            OriginalCurrency: loan.Currency,
            ProductId: productId));
        if (keepId != null)
        {
            data.IdCounters.Expense = counter;
            expense.Id = keepId;
        }
        return expense;
    }

    private static Expense AddExpense(CompanyData data, Loan loan, LoanEntry entry, Steps steps)
    {
        var product = EnsureInterestProduct(data, steps);
        var expense = Build(data, loan, entry, product.Id);
        UsdConversion.Apply(data, expense, UsdConversion.CachedRate(loan.Currency, entry.Date));
        data.Expenses.Add(expense);
        steps.Add(
            () => DropExpense(data, expense),
            () => PutBackExpense(data, expense));
        return expense;
    }

    private static void RemoveExpense(CompanyData data, Expense expense, Steps steps)
    {
        DropExpense(data, expense);
        steps.Add(
            () => PutBackExpense(data, expense),
            () => DropExpense(data, expense));
    }

    // The new expense takes the old one's id and place in the list, so nothing that points at it breaks.
    private static void ReplaceExpense(CompanyData data, Loan loan, LoanEntry entry, Expense old, Steps steps)
    {
        var product = EnsureInterestProduct(data, steps);
        var fresh = Build(data, loan, entry, product.Id, old.Id);
        fresh.CreatedAt = old.CreatedAt;
        UsdConversion.Apply(data, fresh, UsdConversion.CachedRate(loan.Currency, entry.Date));
        Swap(data, old, fresh);
        steps.Add(() => Swap(data, fresh, old), () => Swap(data, old, fresh));
    }

    // Only the text that names the loan changes, so every other field of the expense stays as it was.
    private static void RenameExpense(Expense expense, string loanName, Steps steps)
    {
        var text = InterestDescription(loanName);
        var oldText = expense.Description;
        var oldLines = expense.LineItems.Select(l => l.Description).ToList();
        void Apply(string description, IReadOnlyList<string>? lines)
        {
            expense.Description = description;
            for (var i = 0; i < expense.LineItems.Count; i++)
                expense.LineItems[i].Description = lines?[i] ?? description;
        }
        Apply(text, null);
        steps.Add(() => Apply(oldText, oldLines), () => Apply(text, null));
    }

    private static string InterestDescription(string loanName) => $"Interest - {loanName}";

    private static void Swap(CompanyData data, Expense from, Expense to)
    {
        var index = data.Expenses.IndexOf(from);
        if (index < 0)
            data.Expenses.Add(to);
        else
            data.Expenses[index] = to;
        UsdConversion.Requeue(data, to);
    }

    private static void DropExpense(CompanyData data, Expense expense)
    {
        data.Expenses.RemoveRecord(expense);
        UsdConversion.Set(data, UsdConversion.KeyOf(expense), null);
    }

    private static void PutBackExpense(CompanyData data, Expense expense)
    {
        data.Expenses.RestoreRecord(expense);
        UsdConversion.Requeue(data, expense);
    }

    private static Product EnsureInterestProduct(CompanyData data, Steps steps)
    {
        var existing = data.Products.FirstOrDefault(p =>
            p.Type == CategoryType.Expense && string.Equals(p.Name, InterestName, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
            return existing;

        var category = data.Categories.FirstOrDefault(c =>
            c.Type == CategoryType.Expense && string.Equals(c.Name, InterestName, StringComparison.OrdinalIgnoreCase));
        if (category == null)
        {
            category = new Category
            {
                Id = new IdGenerator(data).NextCategoryId(CategoryType.Expense),
                Type = CategoryType.Expense,
                Name = InterestName
            };
            data.Categories.Add(category);
            steps.Created(data.Categories, category);
        }

        var product = new Product
        {
            Id = new IdGenerator(data).NextProductId(),
            Name = InterestName,
            ItemType = "Service",
            Type = CategoryType.Expense,
            CategoryId = category.Id,
            TaxRate = 0m,
            TrackInventory = false
        };
        data.Products.Add(product);
        steps.Created(data.Products, product);
        return product;
    }

    #endregion

    #region Steps

    /// <summary>The undo and redo of each part of a change, which undo runs backwards.</summary>
    private sealed class Steps
    {
        private readonly List<(Action Undo, Action Redo)> _steps = [];

        public void Add(Action undo, Action redo) => _steps.Add((undo, redo));

        // Used after the record is already in the list.
        public void Created<T>(List<T> list, T record) where T : class, IRecord =>
            Add(() => list.RemoveRecord(record), () => list.RestoreRecord(record));

        public void Add<T>(List<T> list, T record) where T : class, IRecord
        {
            list.Add(record);
            Created(list, record);
        }

        public void Remove<T>(List<T> list, T record) where T : class, IRecord
        {
            list.RemoveRecord(record);
            Add(() => list.RestoreRecord(record), () => list.RemoveRecord(record));
        }

        public LoanBookChange ToChange()
        {
            var steps = _steps.ToList();
            return new LoanBookChange(
                () =>
                {
                    for (var i = steps.Count - 1; i >= 0; i--)
                        steps[i].Undo();
                },
                () =>
                {
                    foreach (var step in steps)
                        step.Redo();
                });
        }
    }

    #endregion
}
