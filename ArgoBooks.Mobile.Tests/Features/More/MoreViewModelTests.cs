using ArgoBooks.Mobile.Tests.Features.Capture;
using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.Platform.Fakes;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using static ArgoBooks.Mobile.Tests.Features.More.MoreTestData;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.More;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class MoreViewModelTests
{
    public MoreViewModelTests()
    {
        UiThread.Post = action => action();
    }

    private static MoreViewModel Model(FakeBooks books) =>
        new(new FakeBooksHub(books), new FixedClock(Now), new DisplaySettings(), new FakeAppInfo());

    [Fact]
    public void SaysHowFreshTheBooksAre()
    {
        var updated = Now.UtcDateTime.AddMinutes(-4);
        Assert.Equal("Updated 4 min ago", MoreViewModel.Freshness(new SyncStatus { Online = true, BooksUpdatedAt = updated }, Now));
        Assert.StartsWith("Offline, books from ", MoreViewModel.Freshness(new SyncStatus { Online = false, BooksUpdatedAt = updated }, Now));
        Assert.Equal("Not connected to your computer", MoreViewModel.Freshness(new SyncStatus { Revoked = true }, Now));
        Assert.Equal("Your books are on their way", MoreViewModel.Freshness(new SyncStatus { WaitingForFirstSync = true }, Now));
    }

    [Fact]
    public void ShowsThePlanAndTheVersion()
    {
        var snapshot = Books();
        snapshot.Company.Plan = SnapPlans.Free;
        var model = Model(new FakeBooks(snapshot));

        Assert.Equal("Free", model.PlanText);
        Assert.Equal("Argo Books 2.0.28", model.VersionText);
    }

    [Fact]
    public void PutsItemsThatNeedALookFirstOnTheSyncRow()
    {
        var books = new FakeBooks(Books());
        books.SetPending([Item("a", PendingState.Ready), Item("b", PendingState.Rejected, error: "Too much")]);
        var model = Model(books);

        Assert.Equal("1 need a look", model.ActivityPillText);
        Assert.Equal(PillKind.Warning, model.ActivityPillKind);

        books.SetPending([Item("a", PendingState.Ready), Item("c", PendingState.Sent)]);
        Assert.Equal("2 waiting", model.ActivityPillText);
    }

    [Fact]
    public void OnlyShowsNoticesThatStopTheBooks()
    {
        var books = new FakeBooks(Books());
        books.SetStatus(new SyncStatus { Online = true, BooksUpdatedAt = Now.UtcDateTime, OlderCopy = true });
        var model = Model(books);
        Assert.Null(model.Notice);

        books.SetStatus(new SyncStatus { Online = true, Revoked = true });
        Assert.Equal(SyncNoticeKind.Revoked, model.Notice?.Kind);
    }

    [Fact]
    public void ListsEveryRecordSectionWithCounts()
    {
        var rows = MoreViewModel.RecordRows(Books(), new DateOnly(2026, 12, 23));

        Assert.Equal(["Customers", "Suppliers", "Products and services", "Quotes", "Reports"],
            rows.Select(r => r.Title).Where(t => t is not "Mileage" and not "Payroll" and not "Sales tax"));
        Assert.All(rows.Skip(1), r => Assert.True(r.ShowDivider));
        Assert.Equal("Nobody owes you right now", rows[0].Subtitle);
    }
}

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class SettingsViewModelTests
{
    private readonly FakePreferences _preferences = new();
    private readonly FakeBiometricUnlock _biometrics = new();
    private readonly FakeSecureStore _secureStore = new();

    public SettingsViewModelTests()
    {
        UiThread.Post = action => action();
    }

    private SettingsViewModel Model(int? readsLeft = 10) =>
        new(new FakeBooksHub(new FakeBooks(Books())), _preferences, _biometrics, _secureStore, new FixedClock(Now), new DisplaySettings(), new FakeAppInfo(),
            new FakeAllowance(readsLeft));

    [Fact]
    public async Task TurnsTheLockOffOnlyAfterTheFingerprint()
    {
        var model = Model();
        Assert.True(model.LockEnabled);

        _biometrics.NextOutcome = UnlockOutcome.Cancelled;
        await model.ToggleLockCommand.ExecuteAsync(null);
        Assert.True(model.LockEnabled);

        _biometrics.NextOutcome = UnlockOutcome.Unlocked;
        await model.ToggleLockCommand.ExecuteAsync(null);
        Assert.False(model.LockEnabled);
        Assert.False(new PhoneSettings(_preferences).LockEnabled);
    }

    [Fact]
    public async Task ExplainsWhenThePhoneHasNoScreenLock()
    {
        _preferences.SetBool(PhoneSettings.LockEnabledKey, false);
        var model = Model();

        _biometrics.NextOutcome = UnlockOutcome.NotAvailable;
        await model.ToggleLockCommand.ExecuteAsync(null);

        Assert.False(model.LockEnabled);
        Assert.Equal(SettingsViewModel.NoScreenLockText, model.LockMessage);
    }

    [Fact]
    public async Task AsksToWaitAfterTooManyTries()
    {
        var model = Model();
        _biometrics.NextOutcome = UnlockOutcome.LockedOut;
        await model.ToggleLockCommand.ExecuteAsync(null);

        Assert.True(model.LockEnabled);
        Assert.Equal(SettingsViewModel.LockedOutText, model.LockMessage);
    }

    [Fact]
    public void SavesPhotosOnMobileDataAndTheLockTime()
    {
        var model = Model();
        model.TogglePhotosOnMobileDataCommand.Execute(null);
        model.SetLockAfter(900);

        var saved = new PhoneSettings(_preferences);
        Assert.False(saved.SendPhotosOnMobileData);
        Assert.Equal(900, saved.LockAfterSeconds);
        Assert.Equal("15 minutes", model.LockAfterText);
    }

    [Fact]
    public async Task ShowsThisMonthsReceiptReads()
    {
        var model = Model(readsLeft: ScanQuota.FreeMonthlyLimit - 3);
        await model.LoadScanUsageAsync();

        Assert.True(model.ScanUsageKnown);
        Assert.Equal($"3 of {ScanQuota.FreeMonthlyLimit} used this month", model.ScanUsedText);
    }

    [Fact]
    public async Task ShowsNoReadMeterOnAPlanWithNoLimit()
    {
        for (var i = 0; i < ScanQuota.FreeMonthlyLimit; i++)
            await ScanUsageStore.IncrementAsync(_secureStore);
        var model = Model(readsLeft: null);
        await model.LoadScanUsageAsync();

        Assert.False(model.ScanUsageKnown);
    }
}

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class ActivityViewModelTests
{
    private readonly FakeBooks _books = new(Books());
    private readonly FakePreferences _preferences = new();
    private readonly List<string> _opened = [];
    private ConfirmChoice _answer = ConfirmChoice.Confirm;

    public ActivityViewModelTests()
    {
        UiThread.Post = action => action();
        _books.SetStatus(new SyncStatus { Online = true, BooksUpdatedAt = Now.UtcDateTime.AddMinutes(-4), ComputerLastSeenAt = Now.UtcDateTime.AddMinutes(-4) });
    }

    private ActivityViewModel Model() =>
        new(new FakeBooksHub(_books), new FixedClock(Now), _ => Task.FromResult(_answer), (route, _) => _opened.Add(route));

    [Fact]
    public void GroupsItemsByWhatTheyNeed()
    {
        _books.SetPending([
            Item("ready", PendingState.Ready), Item("sent", PendingState.Sent), Item("draft", PendingState.Draft),
            Item("held", PendingState.Held), Item("booked", PendingState.Booked)
        ]);
        var model = Model();

        Assert.Equal(["Needs a look", "Waiting", "In your books for 30 days"], model.Sections.Select(s => s.Title));
        Assert.Equal(["draft", "held"], model.Sections[0].Items.Select(i => i.Item.Id).Order());
        Assert.Equal("1 item", model.WaitingToSendText);
        Assert.Equal("1 item", model.WaitingForComputerText);
        Assert.Equal("4 min ago", model.BooksText);
        Assert.False(model.IsEmpty);
    }

    [Fact]
    public void IsEmptyWithNothingMadeOnThePhone()
    {
        var model = Model();
        Assert.True(model.IsEmpty);
        Assert.Equal("Nothing", model.WaitingToSendText);
    }

    [Fact]
    public void OffersRetryAndDiscardOnlyWhereTheyHelp()
    {
        _books.SetPending([Item("rejected", PendingState.Rejected, error: "Too much"), Item("ready", PendingState.Ready),
            Item("late", PendingState.Sent, stillWaiting: true)]);
        var rows = Model().Sections.SelectMany(s => s.Items).ToDictionary(i => i.Item.Id);

        Assert.True(rows["rejected"].CanRetry && rows["rejected"].CanDiscard && rows["rejected"].CanEdit);
        Assert.Equal("Too much", rows["rejected"].Message);
        Assert.False(rows["ready"].ShowActions);
        Assert.True(rows["late"].CanRetry && rows["late"].CanDiscard);
        Assert.Equal("Still waiting", rows["late"].PillText);
    }

    [Fact]
    public async Task DiscardsOnlyAfterTheUserAgrees()
    {
        _books.SetPending([Item("r", PendingState.Rejected, error: "Too much")]);
        var model = Model();
        var row = model.Sections[0].Items[0];

        _answer = ConfirmChoice.Cancel;
        await model.DiscardItemCommand.ExecuteAsync(row);
        Assert.Single(_books.Pending);

        _answer = ConfirmChoice.Confirm;
        await model.DiscardItemCommand.ExecuteAsync(row);
        Assert.Empty(_books.Pending);
        Assert.True(model.IsEmpty);
    }

    [Fact]
    public async Task RetriesThroughTheEngineAndEditsInTheEditor()
    {
        _books.SetPending([Item("r", PendingState.Rejected, error: "Too much")]);
        var model = Model();
        var row = model.Sections[0].Items[0];

        await model.RetryItemCommand.ExecuteAsync(row);
        model.EditItemCommand.Execute(row);

        Assert.Equal(["r"], _books.Retried);
        Assert.Equal(["transaction/new?kind=expense&edit=r"], _opened);
    }

    [Fact]
    public async Task KeepingTheNewerCopyGoesThroughTheEngine()
    {
        _books.SetStatus(new SyncStatus { Online = true, OlderCopy = true, OlderCopyGeneratedAt = Now.UtcDateTime.AddDays(-9) });
        var model = Model();
        Assert.True(model.ShowOlderCopy);
        Assert.DoesNotContain(model.Notices, n => n.Notice.Kind == SyncNoticeKind.OlderCopy);

        await model.KeepNewerCopyCommand.ExecuteAsync(null);

        Assert.Equal(1, _books.NewerCopiesKept);
        Assert.False(_books.Status.OlderCopy);
        Assert.False(model.ShowOlderCopy);
    }

    [Fact]
    public async Task UsingTheOlderCopyGoesThroughTheEngine()
    {
        _books.SetStatus(new SyncStatus { Online = true, OlderCopy = true });
        var model = Model();

        await model.UseOlderCopyCommand.ExecuteAsync(null);

        Assert.False(_books.Status.OlderCopy);
        Assert.False(model.ShowOlderCopy);
    }

    [Fact]
    public void ShowsTripsByDistance()
    {
        var op = Op(PhoneOpKinds.TripAdd, new TripAddData { Date = new DateOnly(2026, 12, 23), WhereTo = "Client site", Distance = 42.5m }, "t");
        var row = ActivityViewModel.Row(Item("t", PendingState.Ready, PhoneOpKinds.TripAdd, op, title: "Client site"), ActivityGroup.Waiting, Books(), Now);

        Assert.Equal("42.5 km", row.ValueText);
        Assert.Null(row.Amount);
        Assert.Equal("Trip, saved 30 min ago", row.Subtitle);
    }
}

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class CompaniesViewModelTests
{
    public CompaniesViewModelTests()
    {
        UiThread.Post = action => action();
    }

    [Fact]
    public void ListsCompaniesWithTheCurrentOneMarked()
    {
        var first = new FakeBooks(Books("co-1", "Maple Bakery"));
        first.SetPending([Item("a", PendingState.Ready), Item("b", PendingState.Sent)]);
        var second = new FakeBooks(Books("co-2", "Northside Rentals"));
        second.SetPending([Item("c", PendingState.Rejected, error: "No")]);
        var hub = new FakeBooksHub(first, second);

        var model = new CompaniesViewModel(hub, new FixedClock(Now));

        Assert.Equal(["Maple Bakery", "Northside Rentals"], model.Rows.Select(r => r.Name));
        Assert.True(model.Rows[0].IsCurrent);
        Assert.Equal("2 waiting to send", model.Rows[0].Detail);
        Assert.Equal("1 needs a look", model.Rows[1].Detail);
        Assert.True(model.Rows[1].NeedsALook);
    }

    [Fact]
    public async Task SwitchesCompanies()
    {
        var hub = new FakeBooksHub(new FakeBooks(Books("co-1", "Maple Bakery")), new FakeBooks(Books("co-2", "Northside Rentals")));
        var model = new CompaniesViewModel(hub, new FixedClock(Now));

        await model.SelectCommand.ExecuteAsync(model.Rows[1]);

        Assert.Equal("co-2", hub.Current?.CompanyUid);
        Assert.True(model.Rows[1].IsCurrent);
    }
}
