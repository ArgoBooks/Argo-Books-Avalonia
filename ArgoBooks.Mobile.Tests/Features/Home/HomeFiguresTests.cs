using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.Home;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using static ArgoBooks.Mobile.Tests.Features.Home.HomeTestBooks;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Home;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class HomeFiguresTests
{
    private static readonly CurrencyInfo Cad = new("CAD", "$", 2);

    public HomeFiguresTests() => UseTestApp();

    [Fact]
    public void HeroShowsProfitWithAGoodChange()
    {
        var hero = HomeFigures.Hero(HomeFigures.Period(Make(), SnapPeriodKeys.ThisMonth)!);

        Assert.Equal("Profit this month", hero.Label);
        Assert.Equal(2325m, hero.Amount);
        Assert.Equal("179% vs November", hero.Delta!.Text);
        Assert.Equal(DeltaTone.Good, hero.Delta.Tone);
        Assert.True(hero.Delta.Up);
    }

    [Fact]
    public void HeroCallsANegativePeriodALoss()
    {
        var hero = HomeFigures.Hero(HomeFigures.Period(Make(), SnapPeriodKeys.LastMonth)!);

        Assert.Equal("Loss last month", hero.Label);
        Assert.True(hero.Amount < 0);
        Assert.Equal("124% vs October", hero.Delta!.Text);
        Assert.Equal(DeltaTone.NotGood, hero.Delta.Tone);
        Assert.False(hero.Delta.Up);
    }

    [Fact]
    public void HeroHasNoChangeWhenTheComputerGaveNone()
    {
        var hero = HomeFigures.Hero(HomeFigures.Period(Make(), SnapPeriodKeys.ThisYear)!);

        Assert.Null(hero.Delta);
    }

    [Fact]
    public void ASmallChangeReadsAsAboutTheSame()
    {
        Assert.Equal("About the same as November", HomeFigures.Change(0.4, "November", upIsGood: true, longWords: true)!.Text);
        Assert.Equal("About the same", HomeFigures.Change(-0.4, "Nov", upIsGood: true, longWords: false)!.Text);
        Assert.Equal(DeltaTone.Neutral, HomeFigures.Change(0.4, "Nov", upIsGood: true, longWords: false)!.Tone);
    }

    [Fact]
    public void MoreMoneyOutIsNotGood()
    {
        var books = Make();
        var tile = HomeFigures.MoneyOut(books, HomeFigures.Period(books, SnapPeriodKeys.ThisMonth)!);

        Assert.Equal(9867m, tile.Amount);
        Assert.Equal("42% vs Nov", tile.Delta!.Text);
        Assert.Equal(DeltaTone.NotGood, tile.Delta.Tone);
    }

    [Fact]
    public void SparklinesEndWithThePeriodsMonth()
    {
        var books = Make();
        var tile = HomeFigures.MoneyIn(books, HomeFigures.Period(books, SnapPeriodKeys.LastMonth)!);

        Assert.Equal(12, tile.Trend!.Count);
        Assert.Equal(11000d, tile.Trend[^1]);
        Assert.Equal(0d, tile.Trend[0]);
    }

    [Fact]
    public void WhoOwesYouShowsTheOverdueCount()
    {
        var tile = HomeFigures.Owed(Make());

        Assert.Equal(900m, tile.Amount);
        Assert.Equal("2 overdue", tile.PillText);
        Assert.Null(tile.Delta);
    }

    [Fact]
    public void WhoOwesYouCountsOpenInvoicesWhenNoneAreLate()
    {
        var books = Make();
        books.Figures.Receivables.OverdueCount = 0;
        books.Figures.Receivables.Overdue = 0;

        var tile = HomeFigures.Owed(books);

        Assert.Null(tile.PillText);
        Assert.Equal("3 invoices open", tile.Delta!.Text);
    }

    [Fact]
    public void MarginIsAWholePercentageOrADashWithoutSales()
    {
        var books = Make();
        Assert.Equal("19%", HomeFigures.Margin(books, HomeFigures.Period(books, SnapPeriodKeys.ThisMonth)!).Value);
        Assert.Equal("\u221238%", HomeFigures.Margin(books, HomeFigures.Period(books, SnapPeriodKeys.LastMonth)!).Value);

        var period = HomeFigures.Period(books, SnapPeriodKeys.ThisMonth)!;
        period.Margin = null;
        var empty = HomeFigures.Margin(books, period);
        Assert.Equal("\u2013", empty.Value);
        Assert.Equal(HomeText.NoSales, empty.Delta!.Text);
    }

    [Fact]
    public void CashFlowShowsSixMonthsUpToThePeriod()
    {
        var points = HomeFigures.CashFlow(Make(), new DateOnly(2026, 12, 23));

        Assert.Equal(["Jul", "Aug", "Sep", "Oct", "Nov", "Dec"], points.Select(p => p.Label));
        Assert.Equal(12000m, points[^1].MoneyIn);
    }

    [Fact]
    public void OutboxIsHiddenWithNothingWaiting()
    {
        Assert.Null(HomeFigures.Outbox([], Fresh(), Now));
        Assert.Null(HomeFigures.Outbox([Pending("d", PhoneOpKinds.ExpenseAdd, PendingState.Draft)], Fresh(), Now));
    }

    [Fact]
    public void OutboxNamesReceiptsWaitingToSend()
    {
        var outbox = HomeFigures.Outbox(
        [
            Pending("a", PhoneOpKinds.ExpenseAdd, PendingState.Ready, source: PhoneOpSources.Scan),
            Pending("b", PhoneOpKinds.ExpenseAdd, PendingState.Ready, source: PhoneOpSources.Share)
        ], Fresh(), Now)!;

        Assert.Equal("2 receipts waiting to send", outbox.Title);
        Assert.True(outbox.ShowSend);
        Assert.False(outbox.IsSending);
        Assert.Null(outbox.Detail);
    }

    [Fact]
    public void OutboxSaysMixedThingsAreItemsAndWaitsForTheConnection()
    {
        var outbox = HomeFigures.Outbox(
        [
            Pending("a", PhoneOpKinds.ExpenseAdd, PendingState.Ready, source: PhoneOpSources.Scan),
            Pending("b", PhoneOpKinds.TripAdd, PendingState.Ready)
        ], Fresh(online: false), Now)!;

        Assert.Equal("2 items waiting to send", outbox.Title);
        Assert.Equal("They send when you're back online.", outbox.Detail);
        Assert.False(outbox.ShowSend);
    }

    [Fact]
    public void OutboxShowsSending()
    {
        var outbox = HomeFigures.Outbox([Pending("a", PhoneOpKinds.RevenueAdd, PendingState.Sending)], Fresh(), Now)!;

        Assert.Equal("Sending 1 sale", outbox.Title);
        Assert.True(outbox.IsSending);
    }

    [Fact]
    public void OutboxWaitsForTheComputerOnceEverythingIsSent()
    {
        var outbox = HomeFigures.Outbox([Pending("a", PhoneOpKinds.RevenueAdd, PendingState.Sent)], Fresh(), Now)!;

        Assert.Equal("1 sale waiting for your computer", outbox.Title);
        Assert.True(outbox.WaitingForComputer);
        Assert.False(outbox.ShowSend);
        Assert.StartsWith("Your computer last synced", outbox.Detail);
    }

    [Fact]
    public void OutboxLeavesOutItemsWaitingForAComputerUpdate()
    {
        Assert.Null(HomeFigures.Outbox([Pending("a", PhoneOpKinds.TripAdd, PendingState.Ready, waitingForComputer: true)], Fresh(), Now));
    }

    [Fact]
    public void NeedsALookIsEmptyWhenNothingNeedsTheUser()
    {
        var books = Make();
        books.Figures.Receivables.OverdueCount = 0;

        Assert.Empty(HomeFigures.NeedsLook(books, [], Today, Cad));
    }

    [Fact]
    public void NeedsALookListsOverdueDraftsAttentionAndTaxInOrder()
    {
        var books = Make();
        books.Figures.SalesTax.Add(new SnapSalesTaxRow
        {
            Agency = "Canada Revenue Agency", PeriodLabel = "Q4 2026", Currency = "CAD", Owed = 584.66m,
            DueDate = Today.AddDays(12), Status = SnapSalesTaxStatus.Due
        });
        PendingItem[] pending =
        [
            Pending("d", PhoneOpKinds.ExpenseAdd, PendingState.Draft),
            Pending("r", PhoneOpKinds.PaymentRecord, PendingState.Rejected, error: "The payment is more than what is left to pay on this invoice."),
            Pending("h", PhoneOpKinds.InvoiceCreate, PendingState.Held)
        ];

        var items = HomeFigures.NeedsLook(books, pending, Today, Cad);

        Assert.Equal([NeedsLookKind.OverdueInvoices, NeedsLookKind.Drafts, NeedsLookKind.NeedsAttention, NeedsLookKind.SalesTax], items.Select(i => i.Kind));
        Assert.Equal("2 overdue invoices", items[0].Title);
        Assert.Equal("Robert Kim and Kevin Lee", items[0].Subtitle);
        Assert.Equal(600m, items[0].Amount);
        Assert.Equal(HomeText.Remind, items[0].ActionText);
        Assert.Equal("invoices?filter=overdue", items[0].Route);
        Assert.Equal("1 receipt to finish", items[1].Title);
        Assert.Equal(Routes.Drafts, items[1].Route);
        Assert.Equal("2 items need a look", items[2].Title);
        Assert.Equal("The payment is more than what is left to pay on this invoice.", items[2].Subtitle);
        Assert.Equal("Canada Revenue Agency", items[3].Title);
        Assert.Equal(584.66m, items[3].Amount);
        Assert.Equal("salestax", items[3].Route);
        Assert.False(items[0].ShowDivider);
        Assert.True(items[3].ShowDivider);
    }

    [Fact]
    public void SalesTaxShowsOnlyWhatIsDueWithinThirtyDays()
    {
        var books = Make();
        books.Figures.SalesTax.AddRange(
        [
            new SnapSalesTaxRow { Agency = "Due in 30", Owed = 10m, DueDate = Today.AddDays(30), Status = SnapSalesTaxStatus.Due },
            new SnapSalesTaxRow { Agency = "Due in 31", Owed = 10m, DueDate = Today.AddDays(31), Status = SnapSalesTaxStatus.Due },
            new SnapSalesTaxRow { Agency = "Late", Owed = 10m, DueDate = Today.AddDays(-3), Status = SnapSalesTaxStatus.Overdue },
            new SnapSalesTaxRow { Agency = "Filed", Owed = 10m, DueDate = Today.AddDays(5), Filed = true, Status = SnapSalesTaxStatus.Filed },
            new SnapSalesTaxRow { Agency = "Refund", Owed = -40m, DueDate = Today.AddDays(5), Status = SnapSalesTaxStatus.Due }
        ]);

        Assert.Equal(["Late", "Due in 30"], HomeFigures.SalesTaxDue(books, Today).Select(r => r.Agency));
    }

    [Fact]
    public void SalesTaxInAnotherCurrencyKeepsItsOwnAmount()
    {
        var books = Make();
        books.Figures.Receivables.OverdueCount = 0;
        books.Figures.SalesTax.Add(new SnapSalesTaxRow
        {
            Agency = "IRS", PeriodLabel = "Q4 2026", Currency = "USD", Owed = 120m, DueDate = Today.AddDays(5), Status = SnapSalesTaxStatus.Due, Pending = true
        });

        var item = Assert.Single(HomeFigures.NeedsLook(books, [], Today, Cad));

        Assert.Null(item.Amount);
        Assert.Contains("USD", item.AmountText);
        Assert.Equal(HomeText.RatePending, item.Meta);
    }

    [Fact]
    public void TopSpendingShowsFiveThenEverythingElse()
    {
        var books = Make();
        books.Figures.TopExpenseCategories.Add(new SnapCategoryTotals
        {
            PeriodKey = SnapPeriodKeys.ThisMonth,
            Total = 900m,
            Categories =
            [
                new SnapCategoryAmount { Name = "Rent", Amount = 400m },
                new SnapCategoryAmount { Name = "Fuel", Amount = 50m },
                new SnapCategoryAmount { Name = "Wages", Amount = 200m },
                new SnapCategoryAmount { Name = "Software", Amount = 100m },
                new SnapCategoryAmount { Name = "Meals", Amount = 80m },
                new SnapCategoryAmount { Name = "Phone", Amount = 60m },
                new SnapCategoryAmount { Name = "Bank", Amount = 10m }
            ]
        });

        var spending = HomeFigures.TopSpending(books, SnapPeriodKeys.ThisMonth);

        Assert.Equal(["Rent", "Wages", "Software", "Meals", "Phone", HomeText.EverythingElse], spending.Items.Select(i => i.Name));
        Assert.Equal(60m, spending.Items[^1].Amount);
        Assert.Equal(1d, spending.Items[0].Fraction);
        Assert.Equal(0.5d, spending.Items[1].Fraction);
        Assert.Equal("44% of spending", spending.Items[0].ShareText);
        Assert.Equal(900m, spending.Total);
    }

    [Fact]
    public void TopSpendingIsEmptyForAPeriodWithoutSpending()
    {
        Assert.Empty(HomeFigures.TopSpending(Make(), SnapPeriodKeys.LastYear).Items);
    }

    [Fact]
    public void RecentActivityPutsWaitingItemsFirstThenTheNewestRecords()
    {
        PendingItem[] pending =
        [
            Pending("old", PhoneOpKinds.ExpenseAdd, PendingState.Ready, "Older receipt", 5m, created: Now.UtcDateTime.AddHours(-3)),
            Pending("new", PhoneOpKinds.RevenueAdd, PendingState.Sent, "Amanda Foster", 350m, created: Now.UtcDateTime.AddHours(-1)),
            Pending("draft", PhoneOpKinds.ExpenseAdd, PendingState.Draft, "Draft"),
            Pending("trip", PhoneOpKinds.TripAdd, PendingState.Ready, "Trip")
        ];

        var rows = HomeFigures.Recent(Make(), pending, Today, Cad);

        Assert.Equal(["Amanda Foster", "Older receipt", "Staples", "Amanda Foster", "Robert Kim", "Shell", "Robert Smith", "Kevin Lee"], rows.Select(r => r.Title));
        Assert.Same(pending[1], rows[0].Pending);
        Assert.Equal(Routes.Pending("new"), rows[0].Route);
        Assert.Equal(HomeFigures.RecentCount, rows.Count);
    }

    [Fact]
    public void RecentActivityMarksInvoicesByStatus()
    {
        var rows = HomeFigures.Recent(Make(), [], Today, Cad);

        var late = rows.First(r => r.Route == Routes.Invoice("inv-2"));
        Assert.Equal("Overdue", late.PillText);
        Assert.Equal(PillKind.Critical, late.PillKind);
        var open = rows.First(r => r.Route == Routes.Invoice("inv-3"));
        Assert.Equal(PillKind.Info, open.PillKind);
    }

    [Fact]
    public void RecentActivityLinksARecordToTheItemThatMadeIt()
    {
        var books = Make();
        books.Lists.Transactions[0].PhoneUid = "phone-1";
        var booked = Pending("phone-1", PhoneOpKinds.ExpenseAdd, PendingState.Booked, "Staples");

        var rows = HomeFigures.Recent(books, [booked], Today, Cad);

        Assert.Same(booked, rows.First(r => r.Route == Routes.Transaction("t-1")).Pending);
    }

    [Fact]
    public void RecentActivityShowsAForeignAmountUntilItsRateArrives()
    {
        var books = Make();
        var foreign = books.Lists.Transactions[0];
        foreign.Currency = "USD";
        foreign.OriginalTotal = 61.50m;
        foreign.Pending = true;

        var row = HomeFigures.Recent(books, [], Today, Cad).First(r => r.Route == Routes.Transaction("t-1"));

        Assert.Null(row.Amount);
        Assert.Contains("USD", row.AmountText);
        Assert.Contains("61.50", row.AmountText);
        Assert.Equal(HomeText.RatePending, row.Meta);
    }

    [Fact]
    public void QuickActionsSwapTripsForSalesWithoutMileage()
    {
        var books = Make();
        Assert.Equal(Routes.NewTrip, HomeFigures.QuickActions(books)[^1].Route);

        books.Company.Features.Mileage = false;

        Assert.Equal(Routes.NewRevenue, HomeFigures.QuickActions(books)[^1].Route);
    }

    [Fact]
    public void PeriodRowsFollowTheSheetOrderAndMarkTheChoice()
    {
        var rows = HomeFigures.PeriodRows(Make(), SnapPeriodKeys.LastMonth, Today, dayFirst: false);

        Assert.Equal([SnapPeriodKeys.ThisMonth, SnapPeriodKeys.LastMonth, SnapPeriodKeys.ThisYear], rows.Select(r => r.Key));
        Assert.True(rows[1].IsSelected);
        Assert.Equal("Dec 1 – 23", rows[0].Range);
        Assert.Equal("Loss", rows[1].ProfitWord);
    }

    [Fact]
    public void AnUnknownPeriodFallsBackToTheFirst()
    {
        Assert.Equal(SnapPeriodKeys.ThisMonth, HomeFigures.Period(Make(), "next-decade")!.Key);
    }

    [Fact]
    public void CompaniesShowHowFreshEachCopyIs()
    {
        var current = new FakeBooks(Make(), CompanyUid);
        current.SetStatus(Fresh());
        current.SetPending([Pending("a", PhoneOpKinds.ExpenseAdd, PendingState.Ready), Pending("b", PhoneOpKinds.ExpenseAdd, PendingState.Draft)]);
        var revoked = new FakeBooks(null, "co-2", "Harbour Cafe");
        revoked.SetStatus(new SyncStatus { Revoked = true });
        var stale = new FakeBooks(null, "co-3", "Maple Leaf Studio");
        stale.SetStatus(new SyncStatus { Online = true, BooksUpdatedAt = Now.UtcDateTime.AddDays(-3) });
        stale.SetSnapshot(Make());

        var rows = HomeFigures.Companies(new FakeBooksHub(current, revoked, stale), Now);

        Assert.True(rows[0].IsCurrent);
        Assert.EndsWith("\u00B7 1 waiting to send", rows[0].Detail);
        Assert.False(rows[0].NeedsAttention);
        Assert.Equal("Disconnected from your computer", rows[1].Detail);
        Assert.True(rows[1].NeedsAttention);
        Assert.True(rows[2].NeedsAttention);
    }

    [Fact]
    public void OfflineNoteSaysWhenTheBooksAreFrom()
    {
        Assert.Null(HomeFigures.OfflineNote(Fresh(), Make(), Now));
        Assert.StartsWith("Showing your books from ", HomeFigures.OfflineNote(Fresh(online: false), Make(), Now));
        Assert.Null(HomeFigures.OfflineNote(Fresh(online: false), null, Now));
    }
}
