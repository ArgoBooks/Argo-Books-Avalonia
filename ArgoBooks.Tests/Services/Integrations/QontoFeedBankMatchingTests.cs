using System.Globalization;
using System.Net;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Services;
using ArgoBooks.Tests.ViewModels;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

/// <summary>Qonto's lines in Bank Matching: recording one as an expense with Qonto's VAT and receipts, and the receipts of a line matched there.</summary>
public class QontoFeedBankMatchingTests : ModalViewModelTestBase, IDisposable
{
    private static readonly DateTime Now = new(2027, 1, 4, 9, 0, 0, DateTimeKind.Local);

    private readonly QontoFeedFake _qonto = new();
    private readonly bool _wasReady = FeedsRelease.Ready;
    private readonly Func<FeedApiClient?> _api = QontoFeedSchedule.ApiFactory;
    private readonly Func<HttpClient?> _files = QontoFeedSchedule.Files;
    private readonly Func<DateTime> _clock = QontoFeedSchedule.Clock;

    public QontoFeedBankMatchingTests()
    {
        QontoFeedFake.Corbel(Company);
        FeedsRelease.Ready = true;
        QontoFeedSchedule.ApiFactory = _qonto.Api;
        QontoFeedSchedule.Files = _qonto.FileClient;
        QontoFeedSchedule.Clock = () => Now;
    }

    public new void Dispose()
    {
        FeedsRelease.Ready = _wasReady;
        QontoFeedSchedule.ApiFactory = _api;
        QontoFeedSchedule.Files = _files;
        QontoFeedSchedule.Clock = _clock;
        base.Dispose();
    }

    // The lines come in with no receipts, as the page brings those in itself.
    private async Task<BankMatchingPageViewModel> SyncedPage()
    {
        _qonto.AddCorbelLines();
        await new QontoFeedSync(_qonto.Api()).SyncAsync(Company, Now);
        return new BankMatchingPageViewModel();
    }

    private static BankLineRow Row(BankMatchingPageViewModel vm, string qontoId) => vm.Lines.Single(r => r.Line.FeedLineId == qontoId);

    private Expense ExpenseOf(BankStatementLine line) => Company.Expenses.Single(e => e.Id == line.MatchedRecordId);

    private static async Task Eventually(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
            await Task.Delay(10);
        Assert.True(done());
    }

    [Fact]
    public async Task RecordingQontosFee_MakesAnExpenseFromQontoWithItsVatAndReceipt()
    {
        var vm = await SyncedPage();
        var row = Row(vm, "t-fees");
        Assert.True(row.CanRecordAsExpense);

        vm.RecordAsExpenseCommand.Execute(row);

        var line = row.Line;
        Assert.Equal((BankLineMatchStatus.Matched, BookRecordType.Expense), (line.MatchStatus, line.MatchedRecordType));
        var expense = ExpenseOf(line);
        Assert.Equal((34.80m, 5.80m, "FR:standard", "EUR"), (expense.Total, expense.TaxAmount, expense.TaxCodeId, expense.OriginalCurrency));
        Assert.Equal(5.80m, expense.TaxParts.Sum(p => p.Amount));
        Assert.Equal("Qonto", Company.GetSupplier(expense.SupplierId!)!.Name);
        var product = Company.GetProduct(expense.LineItems.Single().ProductId!)!;
        Assert.Equal(("Qonto fees", "CAT-bank-fees"), (product.Name, product.CategoryId));
        Assert.Equal(line.Id, expense.BankMatchedLineId);
        Assert.False(row.CanRecordAsExpense);

        await Eventually(() => Company.Receipts.Count == 1);
        var receipt = Company.Receipts.Single();
        Assert.Equal((expense.Id, "facture-qonto-decembre-2026.pdf", "Qonto"), (receipt.TransactionId, receipt.FileName, receipt.Source));
        Assert.Equal(receipt.Id, expense.ReceiptId);
        Assert.Equal(receipt.Id, line.Attachments!.Single().ReceiptId);
    }

    [Theory]
    [InlineData(true, "2.75", "FR:reduced")]
    [InlineData(false, "8.79", "FR:standard")]
    public async Task RecordingALine_TakesQontosVatOnlyWhenSwitchedOn(bool useBankVat, string tax, string code)
    {
        _qonto.Transactions[QontoFeedFake.Main].Add(
            QontoFeedFake.Transaction("t-biocoop", QontoFeedFake.Main, "2027-01-03", "BIOCOOP LYON", -52.75m, vatAmount: 2.75m, vatRate: 5.5m));
        Company.Settings.Integrations.Qonto.UseBankVat = useBankVat;
        var vm = await SyncedPage();

        vm.RecordAsExpenseCommand.Execute(Row(vm, "t-biocoop"));

        var expense = ExpenseOf(Row(vm, "t-biocoop").Line);
        Assert.Equal((decimal.Parse(tax, CultureInfo.InvariantCulture), code), (expense.TaxAmount, expense.TaxCodeId));
        Assert.Equal("BIOCOOP LYON", Company.GetSupplier(expense.SupplierId!)!.Name);
    }

    [Fact]
    public async Task RecordingALineAtSeveralVatRates_KeepsQontosTotalVat()
    {
        _qonto.Transactions[QontoFeedFake.Main].Add(QontoFeedFake.Transaction("t-metro", QontoFeedFake.Main, "2027-01-03", "METRO LYON", -71.10m,
            vatAmount: 11.10m, vatRate: -1m, vatItems: [(10.00m, 20m), (1.10m, 5.5m)]));
        var vm = await SyncedPage();

        vm.RecordAsExpenseCommand.Execute(Row(vm, "t-metro"));

        var expense = ExpenseOf(Row(vm, "t-metro").Line);
        Assert.Equal((71.10m, 11.10m), (expense.Total, expense.TaxAmount));
        Assert.Equal(11.10m, expense.TaxParts.Sum(p => p.Amount));
    }

    [Fact]
    public async Task UndoingARecordedLine_TakesOutTheExpenseSupplierAndReceipt()
    {
        var vm = await SyncedPage();
        var row = Row(vm, "t-fees");
        var suppliers = Company.Suppliers.Count;
        vm.RecordAsExpenseCommand.Execute(row);
        await Eventually(() => Company.Receipts.Count == 1);
        var expenseId = row.Line.MatchedRecordId;

        Undo();

        Assert.Equal(BankLineMatchStatus.Unmatched, row.Line.MatchStatus);
        Assert.DoesNotContain(Company.Expenses, e => e.Id == expenseId);
        Assert.Equal(suppliers, Company.Suppliers.Count);
        Assert.Empty(Company.Receipts);
        Assert.Null(row.Line.Attachments!.Single().ReceiptId);
        Assert.True(row.CanRecordAsExpense);

        Redo();

        Assert.Equal((BankLineMatchStatus.Matched, expenseId), (row.Line.MatchStatus, row.Line.MatchedRecordId));
        var receipt = Assert.Single(Company.Receipts);
        Assert.Equal(expenseId, receipt.TransactionId);
        Assert.Equal(receipt.Id, row.Line.Attachments!.Single().ReceiptId);
        Assert.Equal(1, _qonto.Downloads);
    }

    [Fact]
    public async Task RecordAsExpense_IsOfferedOnlyForMoneyOutOfAConnectedAccount()
    {
        var statement = new BankStatementLine { Id = "file-1", Date = new DateTime(2027, 1, 3), Description = "CARTE LIDL", Amount = -23.10m };
        Company.BankImportSessions.Add(new BankImportSession { Id = "file", SourceFileName = "releve.csv", Lines = [statement] });
        var vm = await SyncedPage();

        Assert.True(Row(vm, "t-raja").CanRecordAsExpense);
        Assert.False(Row(vm, "t-sumup").CanRecordAsExpense);
        Assert.False(Row(vm, "t-poste").CanRecordAsExpense);
        Assert.False(vm.Lines.Single(r => r.Line.Id == "file-1").CanRecordAsExpense);

        FeedsRelease.Ready = false;
        Assert.False(Row(vm, "t-raja").CanRecordAsExpense);
        vm.RecordAsExpenseCommand.Execute(Row(vm, "t-raja"));
        Assert.Equal(BankLineMatchStatus.Unmatched, Row(vm, "t-raja").Line.MatchStatus);
    }

    [Fact]
    public void AWiseFee_IsRecordedFromWiseWithoutQontosVat()
    {
        var fee = new BankStatementLine
        {
            Id = "wise-1", FeedLineId = "FEE-1", Date = new DateTime(2027, 1, 3), Description = "Wise fee", Amount = -1.45m,
            Currency = "GBP", IsFeeLine = true, VatAmount = 0.10m, VatRate = 5.5m
        };
        Company.BankImportSessions.Add(new BankImportSession { Id = "wise", SourceFileName = "Wise GBP", FeedAccountId = "wise:gbp-balance", Lines = [fee] });
        Company.Settings.Integrations.Wise.FeesCategoryId = "CAT-bank-fees";
        var vm = new BankMatchingPageViewModel();

        vm.RecordAsExpenseCommand.Execute(vm.Lines.Single(r => r.Line.Id == "wise-1"));

        var expense = ExpenseOf(fee);
        Assert.Equal("Wise", Company.GetSupplier(expense.SupplierId!)!.Name);
        Assert.Equal(("GBP", 1.45m), (expense.OriginalCurrency, expense.Total));
        Assert.Equal("Wise fees", Company.GetProduct(expense.LineItems.Single().ProductId!)!.Name);
        Assert.NotEqual(0.10m, expense.TaxAmount);
        Assert.NotEqual("FR:reduced", expense.TaxCodeId);
    }

    [Fact]
    public async Task AcceptingASuggestedExpense_BringsInTheLinesReceipt()
    {
        Company.Expenses.Add(new Expense
        {
            Id = "PUR-2026-00310", Date = new DateTime(2026, 12, 30), Description = "Packaging boxes", Quantity = 1, UnitPrice = 118.32m,
            Amount = 118.32m, Total = 118.32m, OriginalCurrency = "EUR"
        });
        var vm = await SyncedPage();
        var row = Row(vm, "t-raja");
        Assert.Equal(BankLineMatchStatus.Suggested, row.Line.MatchStatus);

        vm.AcceptSuggestionCommand.Execute(row);

        await Eventually(() => Company.Receipts.Count == 1);
        var receipt = Company.Receipts.Single();
        Assert.Equal(("PUR-2026-00310", "facture-raja-FA2027-0012.pdf"), (receipt.TransactionId, receipt.FileName));
    }

    [Fact]
    public async Task TheScheduledSync_BringsLinesInAndLeavesTheFileToSave()
    {
        _qonto.AddCorbelLines();

        await QontoFeedSchedule.RunAsync(Company, _qonto.Api());

        Assert.Equal(7, Company.BankImportSessions.Sum(s => s.Lines.Count));
        Assert.Single(Company.Receipts);
        Assert.Equal("imported", Company.Settings.Integrations.Qonto.SyncHistory.Single().Outcome);
        Assert.True(App.CompanyManager!.HasUnsavedChanges);
    }

    [Fact]
    public async Task TheScheduledSync_DoesNothingBeforeRelease()
    {
        _qonto.AddCorbelLines();
        FeedsRelease.Ready = false;

        await QontoFeedSchedule.RunAsync(Company, _qonto.Api());

        Assert.Empty(_qonto.Reads);
        Assert.Empty(Company.BankImportSessions);
    }

    [Fact]
    public async Task AnExpiredConnection_ShowsAsEndedAfterTheScheduledSync()
    {
        _qonto.Failures["organization"] = (HttpStatusCode.Gone, "CONNECTION_ENDED", "expired");

        await QontoFeedSchedule.RunAsync(Company, _qonto.Api());

        var feed = Company.Settings.Integrations.Qonto;
        Assert.Equal((false, "expired", Now), (feed.Connected, feed.EndedReason, feed.EndedAt));
        Assert.Equal("ended", feed.SyncHistory.Single().Outcome);
    }
}
