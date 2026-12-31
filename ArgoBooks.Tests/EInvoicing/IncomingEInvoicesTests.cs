using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.EInvoicing.German;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Receiving;

[Collection(EInvoicingStaticsCollection.Name)]
public sealed class IncomingEInvoicesTests : IDisposable
{
    private static readonly DateTime Received = new(2027, 3, 10, 8, 0, 0, DateTimeKind.Utc);
    private readonly EInvoicingScope _scope = new();
    private readonly GermanTestData _test = new();

    public void Dispose()
    {
        _test.Dispose();
        _scope.Dispose();
    }

    private CompanyData Data => _test.Data;

    private IncomingEInvoice AddZugferd()
    {
        var added = IncomingEInvoices.AddFiles(Data, [("weber-rechnung.pdf", GermanIncomingTests.SupplierZugferd())], Received);
        Assert.Equal(1, added.Added);
        return Data.IncomingEInvoices!.Single();
    }

    private IncomingExpenseResult AddAsExpense(IncomingEInvoice item, IncomingExpenseChoices? choices = null) =>
        IncomingExpenses.Add(Data, item, choices ?? new IncomingExpenseChoices(), EInvoiceTestData.Options.Rules, (_, _) => 1.08m);

    [Fact]
    public void AddFiles_ListsASupplierInvoiceOnceAndCountsWhatIsNotAnInvoice()
    {
        var zugferd = GermanIncomingTests.SupplierZugferd();

        var added = IncomingEInvoices.AddFiles(Data,
            [("weber.pdf", zugferd), ("weber-copy.pdf", zugferd), ("notes.txt", "Not an invoice"u8.ToArray())], Received);

        Assert.Equal(new IncomingFilesAdded(1, 1, 1), added);
        var item = Assert.Single(Data.IncomingEInvoices!);
        Assert.Equal("Holzhandel Weber GmbH", item.SupplierName);
        Assert.Equal(IncomingEInvoiceStatus.New, item.Status);
        Assert.Equal(IncomingEInvoiceSource.File, item.Source);
    }

    [Fact]
    public void AddFiles_ReadsAUblFileForAnyEInvoicingCountry()
    {
        _scope.Use(EInvoiceCountry.Poland);
        var data = EInvoicingKit.Company("Poland", EInvoiceCountry.Poland);

        var added = IncomingEInvoices.AddFiles(data, [("invoice.xml", GermanIncomingTests.SupplierUbl)], Received);

        Assert.Equal(1, added.Added);
        var item = Assert.Single(data.IncomingEInvoices!);
        Assert.Equal(EInvoiceCountry.Poland, item.Country);
        Assert.False(string.IsNullOrEmpty(item.Number));
        Assert.True(item.Total > 0);
    }

    [Fact]
    public void AddFiles_ListsEachInvoiceOfAnItalianBatchFile_AndEachBecomesItsOwnExpense()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Italy, true);
        var data = EInvoicingKit.Company("Italy", EInvoiceCountry.Italy);
        var batch = File.ReadAllBytes(EInvoiceTestData.Fixture("Italy", "IT01234567890_FPR03.xml"));

        var added = IncomingEInvoices.AddFiles(data, [("IT01234567890_FPR03.xml", batch)], Received);
        var again = IncomingEInvoices.AddFiles(data, [("IT01234567890_FPR03.xml", batch)], Received);

        Assert.Equal(new IncomingFilesAdded(2, 0, 0), added);
        Assert.Equal(new IncomingFilesAdded(0, 2, 0), again);
        var items = data.IncomingEInvoices!;
        Assert.Equal([("123", 32.95m, (int?)0), ("456", 2440m, 1)], items.Select(i => (i.Number, i.Total, i.Part)));

        var rules = EInvoiceTestData.Options.Rules;
        var expenses = items.Select(item => IncomingExpenses.Add(data, item, IncomingExpenses.Suggest(data, item, IncomingEInvoices.Read(item), rules),
            rules, (_, _) => 1.08m).Expense).ToList();

        Assert.Equal([("123", 32.95m), ("456", 2440m)], expenses.Select(e => (e.ReferenceNumber, e.Total)));
        Assert.Single(data.Suppliers);
        Assert.All(items, i => Assert.Equal(IncomingEInvoiceStatus.AddedAsExpense, i.Status));
    }

    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
    public void Shows_OnlyForAnEInvoicingCountry(string country)
    {
        Assert.False(IncomingEInvoices.Shows(EInvoicingKit.Plain(country)));
        Assert.True(IncomingEInvoices.Shows(Data));
    }

    [Fact]
    public void MatchSupplier_FindsTheSupplierByTaxNumberWrittenAnotherWay()
    {
        var item = AddZugferd();
        Data.Suppliers.Add(new Supplier { Id = "SUP-1", Name = "Weber", TaxNumber = "DE987654321" });

        var (supplier, how) = IncomingEInvoices.MatchSupplier(Data, item.SupplierTaxId, item.SupplierName);

        Assert.Equal("SUP-1", supplier!.Id);
        Assert.Equal(IncomingSupplierMatch.TaxNumber, how);
        Assert.Equal("SUP-1", IncomingExpenses.Suggest(Data, item, IncomingEInvoices.Read(item), EInvoiceTestData.Options.Rules).SupplierId);
    }

    [Fact]
    public void Add_MakesAnExpenseWithTheInvoicesVatAndKeepsTheFile()
    {
        var item = AddZugferd();
        var document = IncomingEInvoices.Read(item)!;

        var result = AddAsExpense(item);

        var expense = Assert.Single(Data.Expenses);
        Assert.Same(expense, result.Expense);
        Assert.Equal(document.Totals.TaxTotal, expense.TaxAmount);
        Assert.Equal(document.Totals.TaxTotal, expense.TaxParts.Sum(p => p.Amount));
        Assert.Equal(document.Totals.TaxInclusive + document.Totals.Rounding, expense.Total);
        Assert.Equal(document.Number, expense.ReferenceNumber);
        Assert.Equal(document.Lines.Count, expense.LineItems.Count);
        Assert.Equal("DE:standard", expense.TaxCodeId);
        Assert.Equal(["DE:standard", "DE:reduced"], expense.LineItems.Select(l => l.TaxCodeId));
        Assert.Equal(PaymentMethod.BankTransfer, expense.PaymentMethod);
        Assert.NotEqual(0m, expense.TotalUSD);

        var supplier = Assert.Single(Data.Suppliers);
        Assert.Same(supplier, result.NewSupplier);
        Assert.Equal("Holzhandel Weber GmbH", supplier.Name);
        Assert.Equal(supplier.Id, expense.SupplierId);

        var receipt = Assert.Single(Data.Receipts);
        Assert.Equal(expense.Id, receipt.TransactionId);
        Assert.Equal(receipt.Id, expense.ReceiptId);
        Assert.Equal(IncomingEInvoices.ReceiptSource, receipt.Source);
        Assert.Equal(item.File, Convert.FromBase64String(receipt.FileData!));

        Assert.Equal(IncomingEInvoiceStatus.AddedAsExpense, item.Status);
        Assert.Equal(expense.Id, item.ExpenseId);
    }

    [Fact]
    public void Add_UndoTakesEverythingBackAndRedoPutsItBack()
    {
        var item = AddZugferd();
        Data.Categories.Add(new Category { Id = "CAT-1", Name = "Supplies", Type = CategoryType.Expense });
        var result = AddAsExpense(item, new IncomingExpenseChoices { CategoryId = "CAT-1" });
        Assert.Equal(2, result.NewProducts.Count);
        Assert.All(result.NewProducts, p => Assert.Equal("CAT-1", p.CategoryId));

        result.Undo(Data);

        Assert.Empty(Data.Expenses);
        Assert.Empty(Data.Receipts);
        Assert.Empty(Data.Suppliers);
        Assert.Empty(Data.Products);
        Assert.Equal(IncomingEInvoiceStatus.New, item.Status);
        Assert.Null(item.ExpenseId);

        result.Redo(Data);

        Assert.Single(Data.Expenses);
        Assert.Equal(2, Data.Products.Count);
        Assert.Equal(IncomingEInvoiceStatus.AddedAsExpense, item.Status);
        Assert.Equal("CAT-1", IncomingExpenses.SuggestedCategory(Data, result.Expense.SupplierId));
    }

    [Fact]
    public void Add_WithOneChosenCodeTaxesEveryLineWithIt()
    {
        var item = AddZugferd();

        var expense = AddAsExpense(item, new IncomingExpenseChoices { TaxCodeId = "DE:standard" }).Expense;

        Assert.Equal("DE:standard", expense.TaxCodeId);
        Assert.All(expense.LineItems, l => Assert.Null(l.TaxCodeId));
        Assert.Equal(IncomingEInvoices.Read(item)!.Totals.TaxTotal, expense.TaxParts.Sum(p => p.Amount));
    }

    [Fact]
    public void MatchToExpense_KeepsTheFileOnTheExpenseAndCanBeTakenBack()
    {
        var item = AddZugferd();
        var expense = new Expense { Id = "EXP-1", Date = Received.Date, Total = item.Total, Description = "Holz" };
        Data.Expenses.Add(expense);
        Data.Expenses.Add(new Expense { Id = "EXP-2", Date = Received.Date.AddDays(-40), Total = 5m, Description = "Coffee" });

        Assert.Equal("EXP-1", IncomingEInvoices.MatchCandidates(Data, item).First().Id);
        var receipt = IncomingEInvoices.MatchToExpense(Data, item, expense);

        Assert.Equal(IncomingEInvoiceStatus.MatchedToExpense, item.Status);
        Assert.Equal("EXP-1", item.ExpenseId);
        Assert.Equal(receipt.Id, expense.ReceiptId);
        Assert.Equal(item.Number, expense.ReferenceNumber);

        IncomingEInvoices.Unmatch(Data, item, expense, receipt, string.Empty);

        Assert.Equal(IncomingEInvoiceStatus.New, item.Status);
        Assert.Empty(Data.Receipts);
        Assert.Null(expense.ReceiptId);
        Assert.Equal(string.Empty, expense.ReferenceNumber);
    }

    [Fact]
    public async Task Reject_GoesThroughARouteThatTakesRejections()
    {
        var module = new RejectingModule(EInvoiceCountry.Croatia);
        _scope.Use(EInvoiceCountry.Croatia, module);
        var data = EInvoicingKit.Company("Croatia", EInvoiceCountry.Croatia);
        IncomingEInvoices.AddFiles(data, [("racun.xml", GermanIncomingTests.SupplierUbl)], Received);
        var item = data.IncomingEInvoices!.Single();

        Assert.True(IncomingEInvoices.CanReject(data));
        Assert.False(IncomingEInvoices.CanReject(Data));
        var result = await IncomingEInvoices.RejectAsync(data, item, "Wrong quantity");

        Assert.True(result.Ok);
        Assert.Equal(IncomingEInvoiceStatus.Rejected, item.Status);
        Assert.Equal("Wrong quantity", item.RejectedReason);
        Assert.Equal(("Wrong quantity", item.Id), (module.Rejecting.Reason, module.Rejecting.Item!.Id));
    }

    [Fact]
    public void Summarize_CountsEachStatusAndThisMonthsTotal()
    {
        var item = AddZugferd();
        AddAsExpense(item);
        Data.IncomingEInvoices!.Add(new IncomingEInvoice { Id = "IN-2", Status = IncomingEInvoiceStatus.NeedsALook, ReceivedAt = Received, Currency = "EUR" });
        Data.IncomingEInvoices.Add(new IncomingEInvoice { Id = "IN-3", Status = IncomingEInvoiceStatus.New, ReceivedAt = Received, Total = 50m, Currency = "EUR" });

        var summary = IncomingEInvoices.Summarize(Data, Received.AddHours(1), "EUR");

        Assert.Equal((3, 1, 1, 1), (summary.All, summary.New, summary.Added, summary.NeedALook));
        Assert.Equal(item.Total + 50m, summary.ReceivedThisMonth);
    }
}

/// <summary>A route that takes rejections, standing in for Croatia's and Greece's.</summary>
internal sealed class RejectingRoute : IEInvoiceRoute, IEInvoiceRejectsIncoming
{
    public IncomingEInvoice? Item { get; private set; }
    public string? Reason { get; private set; }

    public Task<EInvoiceConnectionResult> RejectIncomingAsync(IncomingEInvoice item, string reason, CancellationToken cancellationToken)
    {
        (Item, Reason) = (item, reason);
        return Task.FromResult(new EInvoiceConnectionResult { Ok = true, Summary = "Rejected" });
    }

    public Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken) => Task.FromResult(new EInvoiceConnectionResult { Ok = true });
    public Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IncomingEInvoice>>([]);
    public Task<EInvoiceRouteResult> FollowUpAsync(EInvoiceSubmission submission, string followUp, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

internal sealed class RejectingModule(EInvoiceCountry country) : FakeModule(country), IEInvoiceCountryModule
{
    public RejectingRoute Rejecting { get; } = new();

    IEInvoiceRoute? IEInvoiceCountryModule.CreateRoute(EInvoiceRouteContext context) => Rejecting;
}
