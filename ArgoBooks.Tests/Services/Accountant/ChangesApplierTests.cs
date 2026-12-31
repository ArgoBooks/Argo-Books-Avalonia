using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Accountant;
using Xunit;
using static ArgoBooks.Tests.Services.Accountant.AccountantBooksKit;

namespace ArgoBooks.Tests.Services.Accountant;

/// <summary>Applying an accountant's changes to the client's books: fresh numbers, clashes, the rules a copy keeps, and all or nothing.</summary>
public class ChangesApplierTests
{
    private static readonly Dictionary<string, ClashChoice> NoChoices = [];

    private static (ChangesReview Review, OutstandingCopy Out) Review(CompanyData client, CompanyData copy, OutstandingCopy copyOut) =>
        (ChangesApplier.Review(client, Changes(copy, copyOut), copyOut), copyOut);

    [Fact]
    public void Diff_FindsEachChangeAddAndRemoval_WithBeforeAndAfter()
    {
        var client = Client();
        var (copy, _) = MakeCopy(client);
        copy.Expenses[0].Total = 120m;
        copy.Expenses.Add(Expense("PUR-2026-00003", new DateTime(2026, 5, 5), 75m));
        copy.Expenses.RemoveAt(1);

        var steps = ChangeTracker.Diff(copy.AccountantBaseline!, copy);

        var changed = Assert.Single(steps, s => s.Kind == StepKind.Changed);
        Assert.Equal("expenses/PUR-2026-00001", changed.RecordKey);
        var total = Assert.Single(changed.Fields, f => f.Name == "total");
        Assert.Equal(100m, total.Before!.GetValue<decimal>());
        Assert.Equal(120m, total.After!.GetValue<decimal>());
        Assert.Contains(steps, s => s is { Kind: StepKind.Added, Key: "PUR-2026-00003" });
        Assert.Contains(steps, s => s is { Kind: StepKind.Removed, Key: "PUR-2026-00002" });
    }

    [Fact]
    public void Diff_IgnoresWhenARecordWasLastTouched()
    {
        var client = Client();
        var (copy, _) = MakeCopy(client);
        copy.Expenses[0].UpdatedAt = DateTime.UtcNow.AddDays(3);

        Assert.Empty(ChangeTracker.Diff(copy.AccountantBaseline!, copy));
    }

    [Fact]
    public void Apply_RecordsAddedOnBothSides_GiveTheAccountantsFreshNumbersAndRepointWhatUsesThem()
    {
        var client = Client();
        var (copy, copyOut) = MakeCopy(client);

        // Meanwhile the client adds a supplier and an expense of their own, taking the next numbers.
        client.Suppliers.Add(new Supplier { Id = "SUP-002", Name = "Client's own" });
        client.IdCounters.Supplier = 2;
        client.Expenses.Add(Expense("PUR-2026-00003", new DateTime(2026, 9, 1), 10m, "SUP-002"));
        client.IdCounters.Expense = 3;

        // The accountant adds a supplier and an expense from it, with the same numbers in the copy.
        copy.Suppliers.Add(new Supplier { Id = "SUP-002", Name = "Office Depot" });
        copy.Expenses.Add(Expense("PUR-2026-00003", new DateTime(2026, 5, 5), 75m, "SUP-002"));

        var (review, _) = Review(client, copy, copyOut);
        Assert.True(review.CanAccept);
        Assert.Empty(review.Clashes);
        var applied = ChangesApplier.Apply(client, review, NoChoices, "Priya Shah", DateTime.UtcNow);

        Assert.Equal("SUP-003", applied.NewIds["SUP-002"]);
        Assert.Equal("PUR-2026-00004", applied.NewIds["PUR-2026-00003"]);
        Assert.Equal("Client's own", client.Suppliers.Single(s => s.Id == "SUP-002").Name);
        Assert.Equal("Office Depot", client.Suppliers.Single(s => s.Id == "SUP-003").Name);
        Assert.Equal("SUP-002", client.Expenses.Single(e => e.Id == "PUR-2026-00003").SupplierId);
        var added = client.Expenses.Single(e => e.Id == "PUR-2026-00004");
        Assert.Equal("SUP-003", added.SupplierId);
        Assert.Equal(75m, added.Total);
        Assert.Equal(4, client.IdCounters.Expense);
        Assert.All(applied.Events, e => Assert.Equal("Priya Shah", e.By));
    }

    [Fact]
    public void Apply_AnAddedInvoiceGetsAFreshIdAndPrintedNumber_AndAPaymentAgainstItFollows()
    {
        var client = Client();
        var (copy, copyOut) = MakeCopy(client);
        client.Invoices.Add(new Invoice { Id = "INV-2026-00002", InvoiceNumber = "#INV-2026-00002", CustomerId = "CUS-001", IssueDate = new DateTime(2026, 9, 2), Total = 10m });
        client.IdCounters.Invoice = 2;

        copy.Invoices.Add(new Invoice { Id = "INV-2026-00002", InvoiceNumber = "#INV-2026-00002", CustomerId = "CUS-001", IssueDate = new DateTime(2026, 6, 1), Total = 300m, TotalUSD = 300m, Subtotal = 300m });
        copy.Payments.Add(new Payment { Id = "PAY-001", InvoiceId = "INV-2026-00002", CustomerId = "CUS-001", Date = new DateTime(2026, 6, 2), Amount = 300m, AmountUSD = 300m });

        var (review, _) = Review(client, copy, copyOut);
        var applied = ChangesApplier.Apply(client, review, NoChoices, "Priya Shah", DateTime.UtcNow);

        var newId = applied.NewIds["INV-2026-00002"];
        Assert.NotEqual("INV-2026-00002", newId);
        var invoice = client.Invoices.Single(i => i.Id == newId);
        Assert.NotEqual("#INV-2026-00002", invoice.InvoiceNumber);
        Assert.Equal(300m, invoice.AmountPaid);
        Assert.Equal(newId, client.Payments.Single().InvoiceId);
        Assert.Equal(10m, client.Invoices.Single(i => i.Id == "INV-2026-00002").Total);
    }

    [Fact]
    public void Review_BothChangedTheSameField_IsAClash_AndTheClientsPickIsKept()
    {
        var client = Client();
        var (copy, copyOut) = MakeCopy(client);
        client.Customers[0].Name = "Northwind Ltd";
        copy.Customers[0].Name = "Northwind Traders";
        copy.Customers[0].Email = "billing@northwind.test";

        var (review, _) = Review(client, copy, copyOut);
        var clash = Assert.Single(review.Clashes);
        Assert.Equal(ClashKind.BothChanged, clash.Kind);
        Assert.Equal("customers/CUS-001|name", clash.Id);
        Assert.Equal("Northwind", clash.CopyValue!.GetValue<string>());
        Assert.Equal("Northwind Traders", clash.AccountantValue!.GetValue<string>());
        Assert.Equal("Northwind Ltd", clash.ClientValue!.GetValue<string>());

        ChangesApplier.Apply(client, review, new Dictionary<string, ClashChoice> { [clash.Id] = ClashChoice.Client }, "Priya Shah", DateTime.UtcNow);

        Assert.Equal("Northwind Ltd", client.Customers[0].Name);
        Assert.Equal("billing@northwind.test", client.Customers[0].Email);
    }

    [Fact]
    public void Apply_ClashChosenForTheAccountant_TakesTheirValue()
    {
        var client = Client();
        var (copy, copyOut) = MakeCopy(client);
        client.Customers[0].Name = "Northwind Ltd";
        copy.Customers[0].Name = "Northwind Traders";

        var (review, _) = Review(client, copy, copyOut);
        ChangesApplier.Apply(client, review, new Dictionary<string, ClashChoice> { [review.Clashes[0].Id] = ClashChoice.Accountant }, "Priya Shah", DateTime.UtcNow);

        Assert.Equal("Northwind Traders", client.Customers[0].Name);
    }

    [Fact]
    public void Apply_AClashWithNoChoice_ChangesNothing()
    {
        var client = Client();
        var (copy, copyOut) = MakeCopy(client);
        client.Customers[0].Name = "Northwind Ltd";
        copy.Customers[0].Name = "Northwind Traders";
        copy.Expenses[0].Total = 120m;
        var before = BooksSnapshot.Texts(client, BookCollections.All);

        var (review, _) = Review(client, copy, copyOut);
        var error = Assert.Throws<AccountantFileException>(() => ChangesApplier.Apply(client, review, NoChoices, "Priya Shah", DateTime.UtcNow));

        Assert.Equal(AccountantFileError.ApplyFailed, error.Error);
        Assert.Equal(before, BooksSnapshot.Texts(client, BookCollections.All));
    }

    [Fact]
    public void Review_TheClientRemovedARecordTheAccountantChanged_IsAClash()
    {
        var client = Client();
        var (copy, copyOut) = MakeCopy(client);
        client.Customers.Clear();
        copy.Customers[0].Email = "billing@northwind.test";

        var (review, _) = Review(client, copy, copyOut);
        var clash = Assert.Single(review.Clashes);
        Assert.Equal(ClashKind.ClientRemoved, clash.Kind);

        ChangesApplier.Apply(client, review, new Dictionary<string, ClashChoice> { [clash.Id] = ClashChoice.Accountant }, "Priya Shah", DateTime.UtcNow);
        Assert.Equal("billing@northwind.test", Assert.Single(client.Customers).Email);
    }

    [Fact]
    public void Apply_AStepThatCannotBeRead_PutsEveryEarlierStepBack()
    {
        var client = Client();
        var (copy, copyOut) = MakeCopy(client);
        copy.Suppliers.Add(new Supplier { Id = "SUP-002", Name = "Office Depot" });
        copy.Expenses[0].Total = 120m;
        copy.Customers[0].Name = "Northwind Traders";
        var changes = Changes(copy, copyOut);
        var broken = Expense("PUR-2026-00009", new DateTime(2026, 5, 5), 1m);
        var record = (JsonObject)JsonSerializer.SerializeToNode(broken, BooksSnapshot.Options)!;
        record["total"] = "not a number";
        changes.Steps.Add(new ChangeStep { Kind = StepKind.Added, Collection = "expenses", Key = broken.Id, Record = record });

        var before = BooksSnapshot.Texts(client, BookCollections.All);
        var counters = client.IdCounters.Clone();
        var review = ChangesApplier.Review(client, changes, copyOut);
        Assert.True(review.CanAccept);

        var error = Assert.Throws<AccountantFileException>(() => ChangesApplier.Apply(client, review, NoChoices, "Priya Shah", DateTime.UtcNow));

        Assert.Equal(AccountantFileError.ApplyFailed, error.Error);
        Assert.Equal(before, BooksSnapshot.Texts(client, BookCollections.All));
        Assert.Equal(counters.Supplier, client.IdCounters.Supplier);
        Assert.Equal(counters.Expense, client.IdCounters.Expense);
        Assert.Equal(100m, client.Expenses[0].Total);
    }

    [Fact]
    public void Review_ARecordAfterTheDividingDate_IsNotAllowed()
    {
        var client = Client();
        var (copy, copyOut) = MakeCopy(client);
        copy.Expenses[1].Total = 45m;

        var (review, _) = Review(client, copy, copyOut);

        Assert.False(review.CanAccept);
        Assert.Equal(CopyViolation.AfterDividingDate, Assert.Single(review.NotAllowed).Violation);
    }

    [Fact]
    public void Review_MovingARecordPastTheDividingDate_IsNotAllowed()
    {
        var client = Client();
        var (copy, copyOut) = MakeCopy(client);
        copy.Expenses[0].Date = new DateTime(2026, 7, 2);

        Assert.Equal(CopyViolation.AfterDividingDate, Assert.Single(Review(client, copy, copyOut).Review.NotAllowed).Violation);
    }

    [Fact]
    public void Review_RemovingASupplierOrChangingASentInvoicesLines_IsNotAllowed()
    {
        var client = Client();
        var (copy, copyOut) = MakeCopy(client);
        copy.Suppliers.Clear();
        copy.Invoices[0].Total = 450m;

        var notAllowed = Review(client, copy, copyOut).Review.NotAllowed;

        Assert.Contains(notAllowed, n => n is { Violation: CopyViolation.CannotRemove, Step.Collection: "suppliers" });
        Assert.Contains(notAllowed, n => n is { Violation: CopyViolation.LeftAsClientHasIt, Step.Collection: "invoices" });
    }

    [Fact]
    public void Review_AChangeToARecordTheCopyDidNotLock_IsNotAllowed()
    {
        var client = Client();
        var (copy, copyOut) = MakeCopy(client);
        copyOut.LockedRecords.Remove("expenses/PUR-2026-00001");
        copy.Expenses[0].Total = 120m;

        Assert.Single(Review(client, copy, copyOut).Review.NotAllowed);
    }

    [Fact]
    public void Apply_TheFinancialYearChangesOnTheCompany()
    {
        var client = Client();
        var (copy, copyOut) = MakeCopy(client);
        copy.Settings.Company.FinancialYearStartMonth = 4;
        copy.Settings.Company.FinancialYearStartDay = 1;

        var (review, _) = Review(client, copy, copyOut);
        var applied = ChangesApplier.Apply(client, review, NoChoices, "Priya Shah", DateTime.UtcNow);

        Assert.Equal(4, client.Settings.Company.FinancialYearStartMonth);
        Assert.Equal(1, client.Settings.Company.FinancialYearStartDay);
        Assert.Equal(AuditAction.Modified, Assert.Single(applied.Events).Action);
    }

    [Fact]
    public void Apply_HistoryEntriesNameTheAccountantAndCarryTheirNote()
    {
        var client = Client();
        var (copy, copyOut) = MakeCopy(client);
        copy.Expenses[0].Total = 120m;
        var changes = Changes(copy, copyOut);
        changes.Steps[0].Note = "Matched to the bank statement";

        var applied = ChangesApplier.Apply(client, ChangesApplier.Review(client, changes, copyOut), NoChoices, "Priya Shah", DateTime.UtcNow);

        var entry = Assert.Single(applied.Events);
        Assert.Equal("Priya Shah", entry.By);
        Assert.Equal("Matched to the bank statement", entry.Note);
        Assert.Equal("100", entry.Changes!["total"].OldValue);
        Assert.Equal("120", entry.Changes!["total"].NewValue);
    }
}
