using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Integrations;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

public class QontoFeedSyncTests
{
    private static readonly DateTime Now = new(2027, 1, 4, 9, 0, 0, DateTimeKind.Local);

    private readonly QontoFeedFake _qonto = new();
    private readonly CompanyData _data = QontoFeedFake.Corbel();

    private BankFeedSettings Feed => _data.Settings.Integrations.Qonto;

    private QontoFeedSync Sync(bool files = true) => new(_qonto.Api(), files ? _qonto.FileClient() : null);

    private BankImportSession? Session(string accountId) =>
        _data.BankImportSessions.SingleOrDefault(s => s.FeedAccountId == QontoFeedSync.FeedAccountId(accountId));

    private BankStatementLine Line(string qontoId) =>
        _data.BankImportSessions.SelectMany(s => s.Lines).Single(l => l.FeedLineId == qontoId);

    private static string Utc(DateTime time) =>
        time.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Connecting_ListsEachAccountUnderItsBankMatchingName()
    {
        await Sync().ReadOrganizationAsync(_data);

        Assert.Equal("Maison Corbel", Feed.HolderName);
        Assert.Equal("c5d1a0e3-2f8b-4d6a-9e47-maison-corbel", Feed.HolderId);
        Assert.Collection(Feed.Accounts,
            main =>
            {
                Assert.Equal((QontoFeedFake.Main, "Compte principal", "Qonto principal"), (main.Id, main.BankName, main.Name));
                Assert.Equal(("EUR", "FR76 •••• 4821", 24318.72m, true), (main.Currency, main.MaskedNumber, main.Balance, main.Included));
            },
            reserve =>
            {
                Assert.Equal(("Réserve TVA", "Qonto Réserve TVA", "FR76 •••• 9037"), (reserve.BankName, reserve.Name, reserve.MaskedNumber));
                Assert.Equal(6450.00m, reserve.Balance);
            });
    }

    [Fact]
    public async Task ReadingTheOrganizationAgain_KeepsTheChoicesMade()
    {
        Feed.Accounts.Add(new BankFeedAccount { Id = QontoFeedFake.Main, BankName = "Compte principal", Name = "Main account", Currency = "EUR", Included = false });
        Feed.Accounts.Add(new BankFeedAccount { Id = "closed-since", BankName = "Compte projets", Name = "Qonto projets", Currency = "EUR" });
        _qonto.BankAccounts.Add(QontoFeedFake.Account("new-but-closed", "Compte travaux", "FR7616958000010000000001111", 0m, main: false));
        _qonto.BankAccounts[^1]!["status"] = "closed";
        _qonto.BankAccounts.Add(QontoFeedFake.Account("at-another-bank", "BNP", "FR7630004000031234567890143", 900m, main: false));
        _qonto.BankAccounts[^1]!["is_external_account"] = true;

        await Sync().ReadOrganizationAsync(_data);

        var main = Feed.Accounts.Single(a => a.Id == QontoFeedFake.Main);
        Assert.Equal(("Main account", false, 24318.72m), (main.Name, main.Included, main.Balance));
        Assert.False(Feed.Accounts.Single(a => a.Id == "closed-since").Included);
        Assert.Contains(Feed.Accounts, a => a.Id == QontoFeedFake.Reserve && a.Included);
        Assert.DoesNotContain(Feed.Accounts, a => a.Id is "new-but-closed" or "at-another-bank");
    }

    [Theory]
    [InlineData("Compte principal", new string[0], "Qonto principal")]
    [InlineData("Qonto", new string[0], "Qonto")]
    [InlineData("Account", new string[0], "Qonto Account")]
    [InlineData("Compte principal", new[] { "Qonto principal" }, "Qonto principal 4821")]
    [InlineData("Compte principal", new[] { "Qonto principal", "Qonto principal 4821" }, "Qonto principal 2")]
    public void BankMatchingName_PutsQontoFirstAndKeepsNamesApart(string bankName, string[] taken, string expected) =>
        Assert.Equal(expected, QontoFeedSync.BankMatchingName(bankName, "FR76 •••• 4821", taken));

    [Theory]
    [InlineData("FR7616958000010000000004821", "FR76 •••• 4821")]
    [InlineData("FR76 1695 8000 0100 0000 0004 821", "FR76 •••• 4821")]
    [InlineData("FR76XXXXXXXXXXXXXXXXXXXXXXX", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Mask_ShowsOnlyTheCountryAndLastFour(string? iban, string? expected) => Assert.Equal(expected, QontoFeedSync.Mask(iban));

    [Fact]
    public async Task Sync_BringsEachAccountsLinesIntoItsOwnSession()
    {
        _qonto.AddCorbelLines();

        var outcome = await Sync().SyncAsync(_data, Now);

        Assert.NotNull(outcome);
        Assert.Equal(("imported", 7), (outcome.Record.Outcome, outcome.Record.Lines));
        Assert.True(outcome.BooksChanged);
        Assert.Same(outcome.Record, Feed.SyncHistory.Last());

        var main = Session(QontoFeedFake.Main)!;
        Assert.Equal("Qonto principal", main.SourceFileName);
        Assert.Equal(6, main.Lines.Count);
        Assert.All(main.Lines, l => Assert.Equal("EUR", l.Currency));
        Assert.Equal(new[] { "Virement interne depuis Compte principal" }, Session(QontoFeedFake.Reserve)!.Lines.Select(l => l.Description));

        var raja = Line("t-raja");
        Assert.Equal((-118.32m, 118.32m), (raja.Amount, raja.Debit));
        Assert.Null(raja.Credit);
        Assert.Equal((new DateTime(2027, 1, 2), "RAJA EMBALLAGES"), (raja.Date, raja.CounterpartyName));
        Assert.Equal("facture-raja-FA2027-0012.pdf", raja.Attachments!.Single().FileName);
        var urssaf = Line("t-urssaf");
        Assert.Equal("COTISATIONS T4 2026", urssaf.RawReference);
        Assert.Equal("FR7630004000031234567890143", Line("t-sumup").CounterpartyAccount);
        Assert.Equal(804.15m, Line("t-sumup").Credit);
    }

    [Fact]
    public async Task Lines_AreInTheAmountTakenFromTheAccountAndItsCurrency()
    {
        var payment = QontoFeedFake.Transaction("t-figma", QontoFeedFake.Main, "2027-01-03", "FIGMA", -14.28m);
        payment["local_amount"] = 15.00m;
        payment["local_currency"] = "USD";
        _qonto.Transactions[QontoFeedFake.Main].Add(payment);
        var reserve = QontoFeedFake.Transaction("t-interest", QontoFeedFake.Reserve, "2027-01-03", "Intérêts", 3.10m, "income");
        reserve.Remove("currency");
        _qonto.Transactions[QontoFeedFake.Reserve].Add(reserve);
        _qonto.BankAccounts[1]!["currency"] = "CHF";

        await Sync().SyncAsync(_data, Now);

        Assert.Equal((-14.28m, "EUR"), (Line("t-figma").Amount, Line("t-figma").Currency));
        Assert.Equal((3.10m, "CHF"), (Line("t-interest").Amount, Line("t-interest").Currency));
    }

    [Fact]
    public async Task Sync_MatchesNewLinesAndAttachesTheReceiptsOfMatchedExpenses()
    {
        _qonto.AddCorbelLines();

        var outcome = await Sync().SyncAsync(_data, Now);

        Assert.Equal((3, 1), (outcome!.Record.Matched, outcome.Record.Receipts));
        var poste = Line("t-poste");
        Assert.Equal((BankLineMatchStatus.Matched, BookRecordType.Expense, "PUR-2027-00004"), (poste.MatchStatus, poste.MatchedRecordType, poste.MatchedRecordId));
        var receipt = Assert.Single(_data.Receipts);
        Assert.Equal(("PUR-2027-00004", "Expense", "la-poste-02-01.pdf", "application/pdf"), (receipt.TransactionId, receipt.TransactionType, receipt.FileName, receipt.FileType));
        Assert.Equal((QontoFeedSync.ReceiptSource, 27.60m), (receipt.Source, receipt.Amount));
        Assert.Equal(_qonto.Files["att-poste"].Bytes, Convert.FromBase64String(receipt.FileData!));
        Assert.Equal(receipt.Id, _data.Expenses.Single(e => e.Id == "PUR-2027-00004").ReceiptId);
        Assert.Equal(receipt.Id, poste.Attachments!.Single().ReceiptId);

        var again = await Sync().SyncAsync(_data, Now.AddHours(1));
        Assert.Equal(("nothing", 0), (again!.Record.Outcome, again.Record.Receipts));
        Assert.Single(_data.Receipts);
        Assert.Equal(1, _qonto.Downloads);
    }

    [Fact]
    public async Task WithReceiptsSwitchedOff_NothingIsDownloaded()
    {
        _qonto.AddCorbelLines();
        Feed.AttachReceipts = false;

        await Sync().SyncAsync(_data, Now);

        Assert.Equal(BankLineMatchStatus.Matched, Line("t-poste").MatchStatus);
        Assert.Empty(_data.Receipts);
        Assert.Equal(0, await Sync().AttachReceiptsAsync(_data, Line("t-poste")));
        Assert.Equal(0, _qonto.Downloads);
    }

    [Fact]
    public async Task AReceiptAddedInQontoLater_IsAttachedByTheNextSync()
    {
        _qonto.AddCorbelLines();
        await Sync().SyncAsync(_data, Now);
        var urssaf = _qonto.Transactions[QontoFeedFake.Main].Single(t => (string?)t["id"] == "t-urssaf");
        urssaf["attachment_ids"] = new System.Text.Json.Nodes.JsonArray("att-urssaf");
        urssaf["updated_at"] = "2027-01-04T09:30:00.000Z";
        _qonto.Files["att-urssaf"] = ("avis-urssaf-t4.pdf", "application/pdf", Encoding.UTF8.GetBytes("%PDF-1.7 avis"));

        var outcome = await Sync().SyncAsync(_data, Now.AddHours(1));

        Assert.Equal(("imported", 0, 1), (outcome!.Record.Outcome, outcome.Record.Lines, outcome.Record.Receipts));
        Assert.Contains(_data.Receipts, r => r.FileName == "avis-urssaf-t4.pdf" && r.TransactionId == "PUR-2027-00005");
    }

    [Fact]
    public async Task ASecondSync_UpdatesAChangedLineInPlace()
    {
        Feed.IncludePending = true;
        var pending = QontoFeedFake.Transaction("t-leroy", QontoFeedFake.Main, "2026-12-28", "LEROY MERLIN LYON 7E", -86.40m, status: "pending");
        _qonto.Transactions[QontoFeedFake.Main].Add(pending);
        await Sync().SyncAsync(_data, Now);
        var line = Line("t-leroy");
        var id = line.Id;
        Assert.True(line.IsPending);
        Assert.Null(line.Balance);

        _qonto.Transactions[QontoFeedFake.Main][0] = QontoFeedFake.Transaction("t-leroy", QontoFeedFake.Main, "2026-12-29", "LEROY MERLIN LYON 7E", -86.40m,
            vatAmount: 14.40m, vatRate: 20m, updatedAt: "2027-01-04T08:30:00.000Z");
        var outcome = await Sync().SyncAsync(_data, Now.AddHours(1));

        var settled = Assert.Single(Session(QontoFeedFake.Main)!.Lines);
        Assert.Equal(id, settled.Id);
        Assert.False(settled.IsPending);
        Assert.Equal((new DateTime(2026, 12, 29), 24318.72m, 14.40m), (settled.Date, settled.Balance, settled.VatAmount));
        Assert.Equal(("nothing", 0), (outcome!.Record.Outcome, outcome.Record.Lines));
        Assert.True(outcome.BooksChanged);
    }

    [Fact]
    public async Task PendingPayments_ComeInOnlyWhileSwitchedOn()
    {
        _qonto.Transactions[QontoFeedFake.Main].Add(
            QontoFeedFake.Transaction("t-card", QontoFeedFake.Main, "2027-01-03", "BOULANGERIE PAUL", -8.40m, status: "pending"));

        await Sync().SyncAsync(_data, Now);
        Assert.False(_qonto.TransactionReads(QontoFeedFake.Main).Single().GetProperty("include_pending").GetBoolean());
        Assert.Null(Session(QontoFeedFake.Main));

        Feed.IncludePending = true;
        await Sync().SyncAsync(_data, Now.AddHours(1));
        Assert.True(_qonto.TransactionReads(QontoFeedFake.Main).Last().GetProperty("include_pending").GetBoolean());
        Assert.True(Line("t-card").IsPending);

        Feed.IncludePending = false;
        await Sync().SyncAsync(_data, Now.AddHours(2));
        Assert.Empty(Session(QontoFeedFake.Main)!.Lines);
    }

    [Fact]
    public async Task AMatchedPendingLine_StaysWhenPendingPaymentsAreSwitchedOff()
    {
        Feed.IncludePending = true;
        _qonto.Transactions[QontoFeedFake.Main].Add(
            QontoFeedFake.Transaction("t-card", QontoFeedFake.Main, "2027-01-02", "LA POSTE", -27.60m, status: "pending"));
        await Sync().SyncAsync(_data, Now);
        Assert.Equal(BankLineMatchStatus.Matched, Line("t-card").MatchStatus);

        Feed.IncludePending = false;
        await Sync().SyncAsync(_data, Now.AddHours(1));

        Assert.Equal(BankLineMatchStatus.Matched, Line("t-card").MatchStatus);
    }

    [Fact]
    public async Task ADeclinedPayment_LeavesWhileUnmatched()
    {
        Feed.IncludePending = true;
        _qonto.ListsDeclined = true;
        _qonto.Transactions[QontoFeedFake.Main].Add(
            QontoFeedFake.Transaction("t-card", QontoFeedFake.Main, "2027-01-03", "BOULANGERIE PAUL", -8.40m, status: "pending"));
        await Sync().SyncAsync(_data, Now);
        Assert.Single(Session(QontoFeedFake.Main)!.Lines);

        _qonto.Transactions[QontoFeedFake.Main][0]["status"] = "declined";
        _qonto.Transactions[QontoFeedFake.Main].Add(
            QontoFeedFake.Transaction("t-never", QontoFeedFake.Main, "2027-01-03", "AMAZON", -19.99m, status: "reversed"));
        await Sync().SyncAsync(_data, Now.AddHours(1));

        Assert.Empty(Session(QontoFeedFake.Main)!.Lines);
    }

    [Fact]
    public async Task QontosOwnFees_AreMarkedAsFeeLines()
    {
        _qonto.AddCorbelLines();

        await Sync().SyncAsync(_data, Now);

        var fees = Line("t-fees");
        Assert.True(fees.IsFeeLine);
        Assert.Equal((5.80m, 20m), (fees.VatAmount, fees.VatRate));
        Assert.Single(_data.BankImportSessions.SelectMany(s => s.Lines), l => l.IsFeeLine);
    }

    [Fact]
    public void Vat_TakesTheAmountAndRateSetInQonto()
    {
        var one = Json(QontoFeedFake.Transaction("t", QontoFeedFake.Main, "2027-01-02", "RAJA", -118.32m, vatAmount: 19.72m, vatRate: 20m));
        var none = Json(QontoFeedFake.Transaction("t", QontoFeedFake.Main, "2027-01-02", "URSSAF", -412m));
        var zero = Json(QontoFeedFake.Transaction("t", QontoFeedFake.Main, "2027-01-02", "LA POSTE", -12m, vatAmount: 0m, vatRate: 0m));

        Assert.Equal(((decimal?)19.72m, (decimal?)20m), QontoFeedSync.Vat(one));
        Assert.Equal(((decimal?)null, (decimal?)null), QontoFeedSync.Vat(none));
        Assert.Equal(((decimal?)0m, (decimal?)0m), QontoFeedSync.Vat(zero));
    }

    [Fact]
    public void Vat_AtSeveralRates_AddsTheDetailsUpWithNoSingleRate()
    {
        var mixed = Json(QontoFeedFake.Transaction("t", QontoFeedFake.Main, "2027-01-02", "METRO LYON", -71.10m, vatAmount: 11.10m, vatRate: -1m,
            vatItems: [(10.00m, 20m), (1.10m, 5.5m)]));
        var sameRate = Json(QontoFeedFake.Transaction("t", QontoFeedFake.Main, "2027-01-02", "METRO LYON", -72.00m, vatAmount: 12.00m, vatRate: -1m,
            vatItems: [(10.00m, 20m), (2.00m, 20m)]));
        var noDetails = Json(QontoFeedFake.Transaction("t", QontoFeedFake.Main, "2027-01-02", "METRO LYON", -72.00m, vatAmount: 12.00m, vatRate: -1m));

        Assert.Equal(((decimal?)11.10m, (decimal?)null), QontoFeedSync.Vat(mixed));
        Assert.Equal(((decimal?)12.00m, (decimal?)20m), QontoFeedSync.Vat(sameRate));
        Assert.Equal(((decimal?)12.00m, (decimal?)null), QontoFeedSync.Vat(noDetails));
    }

    [Fact]
    public async Task Sync_ReadsEveryPage()
    {
        _qonto.AddCorbelLines();
        _qonto.PageSize = 2;

        var outcome = await Sync().SyncAsync(_data, Now);

        Assert.Equal(new[] { 1, 2, 3 }, _qonto.TransactionReads(QontoFeedFake.Main).Select(p => p.GetProperty("page").GetInt32()));
        Assert.Equal(6, Session(QontoFeedFake.Main)!.Lines.Count);
        Assert.Equal(7, outcome!.Record.Lines);
    }

    [Fact]
    public async Task Sync_ReadsFromTheStartDateThenFromJustBeforeTheLastSync()
    {
        _qonto.AddCorbelLines();

        await Sync().SyncAsync(_data, Now);
        var first = _qonto.TransactionReads(QontoFeedFake.Main).Single();
        Assert.Equal(Utc(new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Local)), first.GetProperty("updated_at_from").GetString());
        Assert.Equal(Utc(Now), first.GetProperty("updated_at_to").GetString());
        Assert.Equal(Now, Feed.LastSyncTime);
        Assert.All(Feed.Accounts, a => Assert.Equal(Now, a.LastSyncTime));

        await Sync().SyncAsync(_data, Now.AddHours(1));
        var second = _qonto.TransactionReads(QontoFeedFake.Reserve).Last();
        Assert.Equal(Utc(Now - QontoFeedSync.Overlap), second.GetProperty("updated_at_from").GetString());
    }

    [Fact]
    public async Task LinesFromBeforeTheStartDate_StayOut()
    {
        _qonto.Transactions[QontoFeedFake.Main].Add(
            QontoFeedFake.Transaction("t-old", QontoFeedFake.Main, "2026-08-31", "EDF", -142.18m, updatedAt: "2027-01-02T10:00:00.000Z"));

        var outcome = await Sync().SyncAsync(_data, Now);

        Assert.Null(Session(QontoFeedFake.Main));
        Assert.Equal("nothing", outcome!.Record.Outcome);
    }

    [Fact]
    public async Task AnAccountLeftOut_IsNotRead()
    {
        _qonto.AddCorbelLines();
        await Sync().ReadOrganizationAsync(_data);
        Feed.Accounts.Single(a => a.Id == QontoFeedFake.Reserve).Included = false;

        await Sync().SyncAsync(_data, Now);

        Assert.Empty(_qonto.TransactionReads(QontoFeedFake.Reserve));
        Assert.Null(Session(QontoFeedFake.Reserve));
        Assert.Null(Feed.Accounts.Single(a => a.Id == QontoFeedFake.Reserve).LastSyncTime);
    }

    [Fact]
    public async Task ASyncThatFailsOnOneAccount_BringsNothingInAndMovesNoSyncTime()
    {
        _qonto.AddCorbelLines();
        _qonto.Failures["transactions:" + QontoFeedFake.Reserve] = (HttpStatusCode.BadGateway, "PROVIDER_UNAVAILABLE", null);

        var outcome = await Sync().SyncAsync(_data, Now);

        Assert.Equal("failed", outcome!.Record.Outcome);
        Assert.IsType<FeedApiException>(outcome.Error);
        Assert.False(outcome.BooksChanged);
        Assert.Empty(_data.BankImportSessions);
        Assert.Null(Feed.LastSyncTime);
        Assert.All(Feed.Accounts, a => Assert.Null(a.LastSyncTime));
        Assert.True(Feed.Connected);

        _qonto.Failures.Clear();
        await Sync().SyncAsync(_data, Now.AddHours(1));
        Assert.Equal(6, Session(QontoFeedFake.Main)!.Lines.Count);
        Assert.Equal(Utc(new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Local)),
            _qonto.TransactionReads(QontoFeedFake.Main).Last().GetProperty("updated_at_from").GetString());
    }

    [Fact]
    public async Task WithNoNetwork_TheSyncIsRecordedAsFailed()
    {
        _qonto.Offline = true;

        var outcome = await Sync().SyncAsync(_data, Now);

        Assert.Equal("failed", outcome!.Record.Outcome);
        Assert.IsType<HttpRequestException>(outcome.Error);
        Assert.Equal("failed", Feed.SyncHistory.Single().Outcome);
        Assert.True(Feed.Connected);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("revoked")]
    public async Task AnEndedConnection_IsRecordedAndForgetsItsToken(string reason)
    {
        _qonto.AddCorbelLines();
        _qonto.Failures["organization"] = (HttpStatusCode.Gone, "CONNECTION_ENDED", reason);

        var outcome = await Sync().SyncAsync(_data, Now);

        Assert.Equal("ended", outcome!.Record.Outcome);
        Assert.False(Feed.Connected);
        Assert.Null(Feed.ConnectionToken);
        Assert.Equal((reason, Now), (Feed.EndedReason, Feed.EndedAt));
        Assert.Equal("ended", Feed.SyncHistory.Single().Outcome);
        Assert.Empty(_data.BankImportSessions);
        Assert.Null(Feed.LastSyncTime);
        Assert.Null(await Sync().SyncAsync(_data, Now.AddHours(1)));
    }

    [Fact]
    public async Task AConnectionEndedWhileFetchingReceipts_KeepsTheLinesAndEnds()
    {
        _qonto.AddCorbelLines();
        _qonto.Failures["attachment"] = (HttpStatusCode.Gone, "CONNECTION_ENDED", "revoked");

        var outcome = await Sync().SyncAsync(_data, Now);

        Assert.Equal(7, Session(QontoFeedFake.Main)!.Lines.Count + Session(QontoFeedFake.Reserve)!.Lines.Count);
        Assert.Equal(Now, Feed.LastSyncTime);
        Assert.Equal(("revoked", false), (Feed.EndedReason, Feed.Connected));
        Assert.Equal(new[] { "imported", "ended" }, Feed.SyncHistory.Select(h => h.Outcome));
        Assert.Empty(_data.Receipts);
        Assert.NotNull(outcome!.Error);
    }

    private static JsonElement Json(System.Text.Json.Nodes.JsonObject node) => JsonDocument.Parse(node.ToJsonString()).RootElement.Clone();
}
