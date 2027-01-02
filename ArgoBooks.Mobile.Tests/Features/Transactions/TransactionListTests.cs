using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.Transactions;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using static ArgoBooks.Mobile.Tests.Features.Transactions.TransactionsTestData;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Transactions;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class TransactionListTests
{
    public TransactionListTests()
    {
        ArgoBooks.Mobile.Tests.UI.HeadlessAvalonia.Ensure();
    }

    [Theory]
    [InlineData(PeriodChoice.ThisMonth, "2026-12-01", "2026-12-23")]
    [InlineData(PeriodChoice.LastMonth, "2026-11-01", "2026-11-30")]
    [InlineData(PeriodChoice.ThisQuarter, "2026-10-01", "2026-12-23")]
    [InlineData(PeriodChoice.ThisYear, "2026-01-01", "2026-12-23")]
    [InlineData(PeriodChoice.LastYear, "2025-01-01", "2025-12-31")]
    public void PeriodsRunToTodayLikeTheComputer(PeriodChoice period, string from, string to)
    {
        var range = Periods.Range(period, Today);

        Assert.Equal(new DayRange(DateOnly.Parse(from), DateOnly.Parse(to)), range);
    }

    [Fact]
    public void AllTimeHasNoRange()
    {
        Assert.Null(Periods.Range(PeriodChoice.AllTime, Today));
    }

    [Theory]
    [InlineData("this-month", PeriodChoice.ThisMonth)]
    [InlineData("last-12-months", PeriodChoice.Last12Months)]
    [InlineData("all", PeriodChoice.AllTime)]
    public void ReadsPeriodKeysFromRoutes(string key, PeriodChoice expected)
    {
        Assert.Equal(expected, Periods.FromKey(key));
    }

    [Fact]
    public void SearchMatchesNamesWithoutCaringForAccents()
    {
        var entries = TransactionEntries.Build(Books(), []);

        var found = entries.Where(e => TransactionSearch.Matches(e, TransactionSearch.Tokens("cafe lumiere"))).ToList();

        Assert.Equal("PUR-4", Assert.Single(found).Booked!.Id);
    }

    [Fact]
    public void SearchNeedsEveryWord()
    {
        var entries = TransactionEntries.Build(Books(), []);

        Assert.Empty(entries.Where(e => TransactionSearch.Matches(e, TransactionSearch.Tokens("computehub nicole"))));
    }

    [Theory]
    [InlineData("149", "PUR-10")]
    [InlineData("$149.00", "PUR-10")]
    [InlineData("84.2", "PUR-4")]
    [InlineData("1,000", "SAL-2")]
    public void SearchFindsAmounts(string query, string id)
    {
        var entries = TransactionEntries.Build(Books(), []);

        var found = entries.Where(e => TransactionSearch.Matches(e, TransactionSearch.Tokens(query))).Select(e => e.Booked!.Id).ToList();

        Assert.Contains(id, found);
    }

    [Fact]
    public void AWholeNumberDoesNotMatchALargerAmount()
    {
        var entries = TransactionEntries.Build(Books(), []);

        Assert.DoesNotContain(entries, e => e.Booked?.Id == "SAL-2" && TransactionSearch.Matches(e, TransactionSearch.Tokens("100")));
    }

    [Fact]
    public void SearchFindsInvoiceNumbers()
    {
        var entries = TransactionEntries.Build(Books(), []);

        var found = entries.Where(e => TransactionSearch.Matches(e, TransactionSearch.Tokens("INV-2025-001"))).ToList();

        Assert.Equal("SAL-1", Assert.Single(found).Booked!.Id);
    }

    [Fact]
    public void GroupsNewestDayFirstWithPhoneItemsOnTop()
    {
        var (books, _) = Company();
        var pending = Item(books, "phone-1", PendingState.Ready, Data(new DateOnly(2026, 12, 19), "Lakeside Roasters", 23.63m));
        var entries = TransactionEntries.Build(books.Snapshot, [pending]);

        var days = TransactionList.Group(entries, TransactionSegment.All, Today);

        Assert.Equal(new DateOnly(2026, 12, 19), days[0].Date);
        Assert.Equal("phone-1", days[0].Rows[0].Entry.Pending!.Id);
        Assert.Equal(3, days[0].Rows.Count);
        Assert.True(days[0].Rows[0].ShowDivider);
        Assert.False(days[0].Rows[^1].ShowDivider);
    }

    [Fact]
    public void DayTotalsLeaveOutPhoneItemsAndPendingRates()
    {
        var (books, _) = Company();
        var pending = Item(books, "phone-1", PendingState.Ready, Data(new DateOnly(2026, 12, 19), "Lakeside Roasters", 23.63m));
        var entries = TransactionEntries.Build(books.Snapshot, [pending]);

        var days = TransactionList.Group(entries, TransactionSegment.MoneyOut, Today);

        // 149.00 out less the 79.64 refund; the phone's 23.63 isn't in the books yet.
        Assert.Equal(69.36m, days.First(d => d.Date == new DateOnly(2026, 12, 19)).Total);
        Assert.Null(days.First(d => d.Date == new DateOnly(2026, 12, 10)).Total);
    }

    [Fact]
    public void SummaryCountsExpensesAndNotesPhoneItems()
    {
        var (books, _) = Company();
        var pending = Item(books, "phone-1", PendingState.Ready, Data(Today, "Lakeside Roasters", 23.63m));
        var entries = TransactionEntries.Build(books.Snapshot, [pending]);
        var visible = TransactionList.Filter(entries, TransactionFilter.Default with { Segment = TransactionSegment.MoneyOut }, Today);

        var text = TransactionList.SummaryText(TransactionList.Totals(visible), TransactionSegment.MoneyOut);

        Assert.NotNull(text);
        Assert.StartsWith("$245.18 across 3 expenses", text);
        Assert.Contains("1 not in your books yet", text);
        Assert.Contains("1 waiting for an exchange rate", text);
    }

    [Fact]
    public void ABookedPhoneItemLeavesItsRowToTheBooks()
    {
        var (books, _) = Company();
        var booked = Item(books, "phone-refund", PendingState.Booked, Data(new DateOnly(2026, 12, 19), "ComputeHub Distributors", -79.64m));
        var answered = Item(books, "phone-x", PendingState.Booked, Data(Today, "Apex", 20m),
            result: new PhoneOpResult { Status = PhoneOpStatus.Booked, RecordId = "PUR-10" });

        var entries = TransactionEntries.Build(books.Snapshot, [booked, answered]);

        Assert.DoesNotContain(entries, e => e.Pending is not null);
    }

    [Fact]
    public void ADraftStaysOnTheList()
    {
        var (books, _) = Company();
        var draft = Item(books, "draft-1", PendingState.Draft, null, attachments: ["C:/photos/1.jpg"]);

        var entry = Assert.Single(TransactionEntries.Build(books.Snapshot, [draft]), e => e.Pending is not null);
        var row = TransactionRows.For(entry, Today);

        Assert.Equal("To review", row.PillText);
        Assert.Equal("Scanned on this phone", row.Subtitle);
        Assert.True(entry.HasReceipt);
    }

    [Fact]
    public void ReceiptAttachMarksItsTransaction()
    {
        var (books, _) = Company();
        var attach = new PendingItem
        {
            Id = "attach-1",
            CompanyUid = books.CompanyUid,
            Kind = PhoneOpKinds.ReceiptAttach,
            State = PendingState.Sent,
            Op = books.CreateOp(PhoneOpKinds.ReceiptAttach, new ReceiptAttachData { TransactionId = "PUR-10", TransactionKind = "expense" })
        };

        var entries = TransactionEntries.Build(books.Snapshot, [attach]);

        Assert.True(entries.Single(e => e.Booked?.Id == "PUR-10").HasReceipt);
    }

    [Fact]
    public void PillsSayRefundOverdueAndNothingForPaid()
    {
        var books = Books();
        Assert.Equal("Refund", TransactionRows.PillFor(books.Lists.Transactions.Single(t => t.Id == "PUR-11"), Today).Text);
        var overdue = TransactionRows.PillFor(books.Lists.Transactions.Single(t => t.Id == "SAL-2"), Today);
        Assert.Equal(("Overdue", PillKind.Critical), (overdue.Text, overdue.Kind));
        Assert.Null(TransactionRows.PillFor(books.Lists.Transactions.Single(t => t.Id == "SAL-1"), Today).Text);
    }

    [Fact]
    public void ARatePendingRowShowsItsOwnCurrency()
    {
        var entry = TransactionEntries.Build(Books(), []).Single(e => e.Booked?.Id == "PUR-4");

        var row = TransactionRows.For(entry, Today);

        Assert.Null(row.Amount);
        Assert.Equal("84.20\u00A0EUR", row.ValueText);
        Assert.Equal("Rate pending", row.Meta);
    }

    [Fact]
    public void APhoneItemInAnotherCurrencyShowsItsOwnCurrency()
    {
        var (books, _) = Company();
        var data = Data(Today, "Cafe de Flore", 84.20m);
        data.Currency = "EUR";
        var item = Item(books, "phone-eur", PendingState.Sent, data);

        var entry = Assert.Single(TransactionEntries.Build(books.Snapshot, [item]), e => e.Pending is not null);
        var row = TransactionRows.For(entry, Today);

        Assert.Null(row.Amount);
        Assert.Equal("84.20\u00A0EUR", row.ValueText);
    }

    [Fact]
    public void FiltersCombineCategoryMethodAndReceipt()
    {
        var entries = TransactionEntries.Build(Books(), []);
        var filter = TransactionFilter.Default with { PaymentMethod = "CreditCard", Receipt = ReceiptChoice.With };

        var found = TransactionList.Filter(entries, filter, Today);

        Assert.Equal("PUR-3", Assert.Single(found).Booked!.Id);
        Assert.Equal(2, filter.Count);
    }
}
