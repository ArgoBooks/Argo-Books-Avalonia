using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class BankStatementImportUndoTests : ModalViewModelTestBase
{
    // Two lines from one merchant both update the same learned rule, so the second capture's prior state is what the first line left.
    [Fact]
    public async Task UndoingAnImport_PutsARuleTwoLinesUpdatedBackToItsStateBeforeTheImport()
    {
        Company.Categories.Add(new Category { Id = "CAT-PUR-001", Name = "Office", Type = CategoryType.Expense });
        Company.Products.Add(new Product { Id = "PRD-OLD", Name = "Paper", Type = CategoryType.Expense, CategoryId = "CAT-PUR-001" });
        var supplier = new Supplier { Id = "SUP-001", Name = "Acme" };
        Company.Suppliers.Add(supplier);
        var rule = new BankCategoryRule
        {
            Id = "R1",
            Pattern = "acme",
            CategoryId = "CAT-PUR-001",
            ProductId = "PRD-OLD",
            TransactionType = BookRecordType.Expense,
            CounterpartyId = supplier.Id
        };
        Company.Settings.BankCategoryRules.Add(rule);

        var vm = new BankStatementImportModalViewModel();
        vm.Rows.Add(RowFor("ACME", -10m, supplier));
        vm.Rows.Add(RowFor("ACME", -20m, supplier));

        await vm.ImportCommand.ExecuteAsync(null);
        Assert.NotEqual("PRD-OLD", rule.ProductId);

        Undo();

        Assert.Equal("PRD-OLD", rule.ProductId);
        Assert.DoesNotContain(Company.Products, p => p.Name == "Widgets");
    }

    [Fact]
    public async Task BankImport_SkipFiled_LeavesThoseLinesOut()
    {
        Company.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Monthly,
            PeriodStart = new DateTime(2026, 1, 1), PeriodEnd = new DateTime(2026, 1, 31), DueDate = new DateTime(2026, 2, 28),
            Currency = "USD"
        });
        Company.Categories.Add(new Category { Id = "CAT-PUR-001", Name = "Office", Type = CategoryType.Expense });
        var supplier = new Supplier { Id = "SUP-001", Name = "Acme" };
        Company.Suppliers.Add(supplier);

        var vm = new BankStatementImportModalViewModel();
        vm.Rows.Add(RowFor("ACME", -10m, supplier, new DateTime(2026, 1, 15)));
        vm.Rows.Add(RowFor("ACME", -20m, supplier, new DateTime(2026, 2, 15)));

        var dialog = new ConfirmationDialogViewModel();
        var property = typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;
        var priorDialog = property.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        property.SetValue(null, dialog);
        try
        {
            var import = vm.ImportCommand.ExecuteAsync(null);
            Assert.True(dialog.IsOpen);
            dialog.PrimaryActionCommand.Execute(null);
            await import;
        }
        finally
        {
            property.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }

        var kept = Assert.Single(Company.Expenses);
        Assert.Equal(new DateTime(2026, 2, 15), kept.Date);
    }

    [Fact]
    public async Task BankImport_SkipFiled_WhenNothingIsLeft_SaysSo()
    {
        Company.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Monthly,
            PeriodStart = new DateTime(2026, 1, 1), PeriodEnd = new DateTime(2026, 1, 31), DueDate = new DateTime(2026, 2, 28),
            Currency = "USD"
        });
        Company.Categories.Add(new Category { Id = "CAT-PUR-001", Name = "Office", Type = CategoryType.Expense });
        var supplier = new Supplier { Id = "SUP-001", Name = "Acme" };
        Company.Suppliers.Add(supplier);

        var vm = new BankStatementImportModalViewModel();
        vm.Rows.Add(RowFor("ACME", -10m, supplier, new DateTime(2026, 1, 15)));

        var dialog = new ConfirmationDialogViewModel();
        var property = typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;
        var priorDialog = property.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        property.SetValue(null, dialog);
        try
        {
            var import = vm.ImportCommand.ExecuteAsync(null);
            dialog.PrimaryActionCommand.Execute(null);
            Assert.True(dialog.IsOpen);
            Assert.Equal("Every line is dated in a filed sales tax return, so nothing was imported.", dialog.Message);
            dialog.PrimaryActionCommand.Execute(null);
            await import;
        }
        finally
        {
            property.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }

        Assert.Empty(Company.Expenses);
    }

    private static ImportLineRow RowFor(string description, decimal amount, Supplier supplier, DateTime? date = null)
    {
        var row = new ImportLineRow(new BankStatementLine
        {
            Id = Guid.NewGuid().ToString("N"),
            Date = date ?? new DateTime(2026, 5, 1),
            Description = description,
            Amount = amount
        });
        row.SetNewProduct("Widgets", "CAT-PUR-001", null, "Office");
        row.SetExistingSupplier(supplier);
        return row;
    }
}
