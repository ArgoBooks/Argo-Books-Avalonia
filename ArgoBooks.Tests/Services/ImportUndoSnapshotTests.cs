using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Undo of a spreadsheet import restores the company from a snapshot taken before it, and redo
/// from one taken after. Anything the snapshot leaves out survives an undo: employees the import
/// added stayed on the payroll, and the conversions it queued stayed behind for rows that were
/// gone, so the conversion service dropped them and a redo brought those rows back pending with
/// nothing left to convert them.
/// </summary>
public class ImportUndoSnapshotTests
{
    [Fact]
    public void UndoingAnImport_TakesItsEmployeesAndQueuedConversions_AndRedoBringsThemBack()
    {
        var data = new CompanyData();
        data.Employees.Add(new Employee { Id = "EMP-001", Name = "Already here" });
        var before = App.CreateCompanyDataSnapshot(data);

        var revenueId = $"REV-{Guid.NewGuid():N}";
        data.Employees.Add(new Employee { Id = "EMP-002", Name = "Imported" });
        data.Revenues.Add(new Revenue { Id = revenueId, Total = 100m, OriginalCurrency = "CAD", IsPendingConversion = true });
        data.PendingConversions.Add(new PendingConversion
        {
            TransactionId = revenueId, TransactionType = "Revenue", OriginalCurrency = "CAD",
            TransactionDate = new DateTime(2026, 3, 1), Total = 100m
        });
        var after = App.CreateCompanyDataSnapshot(data);

        App.RestoreCompanyDataFromSnapshot(data, before);

        Assert.Equal("EMP-001", Assert.Single(data.Employees).Id);
        Assert.Empty(data.Revenues);
        Assert.Empty(data.PendingConversions);

        App.RestoreCompanyDataFromSnapshot(data, after);

        Assert.Equal(2, data.Employees.Count);
        Assert.True(Assert.Single(data.Revenues).IsPendingConversion);
        Assert.Equal(revenueId, Assert.Single(data.PendingConversions).TransactionId);
    }

    [Fact]
    public void UndoingAnImportThatNumberedInvoices_GivesTheSeriesItsNumbersBack()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        var date = new DateTime(2026, 12, 1);
        var numbering = new Core.Services.India.DocumentNumbering(data);
        var before = App.CreateCompanyDataSnapshot(data);
        var claimed = numbering.Claim(Core.Models.Invoices.IndiaDocumentKind.TaxInvoice, date);
        data.Invoices.Add(new Invoice { Id = claimed.Number, InvoiceNumber = claimed.Number, Series = claimed.Series, IssueDate = date });
        var after = App.CreateCompanyDataSnapshot(data);

        App.RestoreCompanyDataFromSnapshot(data, before);

        Assert.Equal("INV/26-27/0001", numbering.Peek(Core.Models.Invoices.IndiaDocumentKind.TaxInvoice, date));
        App.RestoreCompanyDataFromSnapshot(data, after);
        Assert.Equal("INV/26-27/0002", numbering.Peek(Core.Models.Invoices.IndiaDocumentKind.TaxInvoice, date));
    }

    // Restoring a snapshot swaps every record for a copy.
    [Fact]
    public void BankImportUndoAndRedo_AfterASnapshotRestore_MatchTheRowsById()
    {
        var data = new CompanyData();
        var expense = new Expense { Id = "PUR-2026-00001", Total = 10m, OriginalCurrency = "USD" };
        var creation = new BankImportCreation();
        creation.CreatedTransactions.Add(expense);
        data.Expenses.Add(expense);
        App.RestoreCompanyDataFromSnapshot(data, App.CreateCompanyDataSnapshot(data));

        creation.Undo(data);

        Assert.Empty(data.Expenses);

        creation.Redo(data);
        App.RestoreCompanyDataFromSnapshot(data, App.CreateCompanyDataSnapshot(data));
        creation.Redo(data);

        Assert.Equal(expense.Id, Assert.Single(data.Expenses).Id);
    }

    // An edit's undo writes the old values back onto the record it holds. After an import's undo had
    // swapped every record for a copy, that write landed on an object no longer in the books.
    [Fact]
    public void UndoingAnEdit_AfterUndoingAnImport_ChangesTheRecordInTheBooks()
    {
        var data = new CompanyData();
        var expense = new Expense { Id = "PUR-2026-00001", Total = 10m, OriginalCurrency = "USD" };
        data.Expenses.Add(expense);

        expense.Total = 25m;
        var beforeImport = App.CreateCompanyDataSnapshot(data);
        data.Expenses.Add(new Expense { Id = "PUR-2026-00002", Total = 99m, OriginalCurrency = "USD" });
        var afterImport = App.CreateCompanyDataSnapshot(data);

        App.RestoreCompanyDataFromSnapshot(data, beforeImport);
        expense.Total = 10m;

        Assert.Same(expense, Assert.Single(data.Expenses));
        Assert.Equal(10m, expense.Total);

        expense.Total = 25m;
        App.RestoreCompanyDataFromSnapshot(data, afterImport);

        Assert.Same(expense, data.Expenses[0]);
        Assert.Equal(["PUR-2026-00001", "PUR-2026-00002"], data.Expenses.Select(e => e.Id));
    }

    // Undoing a bank match writes back onto the statement line it held, which sits inside an import
    // session, so the lines keep their identity through a restore as well.
    [Fact]
    public void ARestore_KeepsTheStatementLinesABankMatchUndoHolds()
    {
        var data = new CompanyData();
        var line = new BankStatementLine { Id = "L1", MatchStatus = BankLineMatchStatus.Unmatched };
        data.BankImportSessions.Add(new BankImportSession { Id = "S1", Lines = [line, new BankStatementLine { Id = "L2" }] });
        var snapshot = App.CreateCompanyDataSnapshot(data);

        data.BankImportSessions[0].Lines.RemoveAt(1);
        App.RestoreCompanyDataFromSnapshot(data, snapshot);
        line.MatchStatus = BankLineMatchStatus.Ignored;

        var lines = Assert.Single(data.BankImportSessions).Lines;
        Assert.Same(line, lines[0]);
        Assert.Equal(BankLineMatchStatus.Ignored, lines[0].MatchStatus);
        Assert.Equal("L2", lines[1].Id);
    }

    // Undo restores the whole company, so it must not run once something without its own undo step has been added, such as an invoice sent after the import.
    [Fact]
    public void ARecordAddedAfterTheImport_IsSeenAsNewAgainstTheImportsSnapshot()
    {
        var data = new CompanyData();
        data.Customers.Add(new ArgoBooks.Core.Models.Entities.Customer { Id = "CUS-001", Name = "Imported" });
        var afterImport = App.CreateCompanyDataSnapshot(data);

        Assert.False(App.HasRecordsAddedSince(data, afterImport));

        data.Invoices.Add(new Invoice { Id = "INV-2026-00042", InvoiceNumber = "INV-2026-00042" });

        Assert.True(App.HasRecordsAddedSince(data, afterImport));
    }

    /// <summary>The import undo steps recorded while <paramref name="import"/> runs, told apart from other tests' actions by the import's description.</summary>
    private static int ImportStepsRecordedBy(Action import)
    {
        var description = "AI import spreadsheet data".Translate();
        var recorded = 0;
        void OnRecorded(object? sender, ActionRecordedEventArgs e)
        {
            if (e.Action.Description == description) Interlocked.Increment(ref recorded);
        }

        App.UndoRedoManager.ActionRecorded += OnRecorded;
        try { import(); }
        finally { App.UndoRedoManager.ActionRecorded -= OnRecorded; }
        return recorded;
    }

    [Fact]
    public void AnImportThatSkippedEveryRow_LeavesNoUndoStep()
    {
        var data = new CompanyData();
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Already here" });
        var before = App.CreateCompanyDataSnapshot(data);

        Assert.Equal(0, ImportStepsRecordedBy(() => App.FinishImport(data, before)));
    }
}
