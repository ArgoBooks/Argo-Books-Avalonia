using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.Platform.Fakes;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using static ArgoBooks.Mobile.Tests.Features.More.MoreTestData;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.More;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class PhoneSettingsTests
{
    [Fact]
    public void StartsWithTheLockOnAfterOneMinuteAndPhotosOnMobileData()
    {
        var settings = new PhoneSettings(new FakePreferences());

        Assert.True(settings.LockEnabled);
        Assert.Equal(60, settings.LockAfterSeconds);
        Assert.True(settings.SendPhotosOnMobileData);
    }

    [Fact]
    public void KeepsOnlyTheOfferedLockTimes()
    {
        var settings = new PhoneSettings(new FakePreferences()) { LockAfterSeconds = 300 };
        Assert.Equal(300, settings.LockAfterSeconds);

        settings.LockAfterSeconds = 42;
        Assert.Equal(PhoneSettings.DefaultLockAfterSeconds, settings.LockAfterSeconds);
    }

    [Theory]
    [InlineData(0, "Immediately")]
    [InlineData(60, "1 minute")]
    [InlineData(300, "5 minutes")]
    [InlineData(900, "15 minutes")]
    public void NamesEachLockTime(int seconds, string text) => Assert.Equal(text, PhoneSettings.LockAfterText(seconds));
}

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class AppLockTests
{
    private DateTime _now = Now.UtcDateTime;
    private bool _locked;
    private int _locks;

    private AppLock Make(bool enabled = true, bool paired = true, int afterSeconds = 60)
    {
        var settings = new PhoneSettings(new FakePreferences()) { LockEnabled = enabled, LockAfterSeconds = afterSeconds };
        return new AppLock(settings, () => _now, () => paired, () => _locked, () => { _locked = true; _locks++; });
    }

    [Fact]
    public void LocksAColdStart()
    {
        Assert.True(Make().LockIfDue());
        Assert.Equal(1, _locks);
    }

    [Fact]
    public void LeavesTheAppOpenWhenTheLockIsOffOrNothingIsPaired()
    {
        Assert.False(Make(enabled: false).LockIfDue());
        Assert.False(Make(paired: false).LockIfDue());
        Assert.Equal(0, _locks);
    }

    [Fact]
    public void LocksOnlyAfterTheChosenTimeAway()
    {
        var appLock = Make(afterSeconds: 60);
        appLock.RecordUnlocked();

        appLock.OnBackgrounded();
        _now = _now.AddSeconds(30);
        appLock.OnForegrounded();
        Assert.Equal(0, _locks);

        appLock.OnBackgrounded();
        _now = _now.AddMinutes(5);
        appLock.OnForegrounded();
        Assert.Equal(1, _locks);
    }

    [Fact]
    public void StaysOpenWhileTheScannerCoversTheApp()
    {
        var appLock = Make(afterSeconds: 0);
        appLock.RecordUnlocked();
        using (appLock.Suspend())
        {
            appLock.OnBackgrounded();
            _now = _now.AddMinutes(2);
            appLock.OnForegrounded();
        }
        Assert.Equal(0, _locks);
    }

    [Fact]
    public async Task StartsWhenTheAppOpensToPairing()
    {
        MobileApp.UsePlatform(FakePlatform.Create());

        var paired = await MobileApp.OpenBooksAsync(new FakeBooksHub());

        Assert.False(paired);
        Assert.NotNull(AppLock.Current);
    }
}

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class PendingRoutesTests
{
    [Fact]
    public void OpensADraftInTheDrafts()
    {
        var draft = Item("d-1", PendingState.Draft);
        Assert.Equal(Routes.Drafts + "?open=d-1", PendingRoutes.Open(draft));
        Assert.Equal(Routes.Drafts + "?open=d-1", PendingRoutes.Edit(draft));
    }

    [Fact]
    public void OpensAWaitingItemOnItsOwnPage() =>
        Assert.Equal(Routes.Pending("w-1"), PendingRoutes.Open(Item("w-1", PendingState.Sent)));

    [Fact]
    public void OpensABookedItemAtItsRecord()
    {
        var booked = Item("b-1", PendingState.Booked,
            result: new PhoneOpResult { Status = PhoneOpStatus.Booked, RecordKind = PhoneRecordKinds.Expense, RecordId = "tx-9" });
        Assert.Equal(Routes.Transaction("tx-9"), PendingRoutes.Open(booked));
    }

    [Theory]
    [InlineData(PhoneOpKinds.ExpenseAdd, "transaction/new?kind=expense&edit=r-1")]
    [InlineData(PhoneOpKinds.RevenueAdd, "transaction/new?kind=revenue&edit=r-1")]
    [InlineData(PhoneOpKinds.TripAdd, "trip/new?edit=r-1")]
    [InlineData(PhoneOpKinds.InvoiceCreate, "invoice/new?edit=r-1")]
    public void EditsEachKindInItsEditor(string kind, string route) =>
        Assert.Equal(route, PendingRoutes.Edit(Item("r-1", PendingState.Rejected, kind)));

    [Fact]
    public void EditsAPaymentOnItsInvoice()
    {
        var op = Op(PhoneOpKinds.PaymentRecord, new PaymentRecordData { InvoiceId = "inv-7", Amount = 10m }, "p-1");
        var item = Item("p-1", PendingState.Rejected, PhoneOpKinds.PaymentRecord, op);
        Assert.Equal(Routes.Invoice("inv-7") + "/payment?edit=p-1", PendingRoutes.Edit(item));
    }

    [Fact]
    public void HasNoEditorForSentItems() => Assert.Null(PendingRoutes.Edit(Item("s-1", PendingState.Sent)));
}

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class CompanyRemovalTests
{
    [Fact]
    public void AsksPlainlyWhenNothingWaits()
    {
        var books = new FakeBooks(Books());
        var request = CompanyRemoval.Confirmation(books, isCurrent: true);

        Assert.Equal("Remove Maple Bakery?", request.Title);
        Assert.Null(request.Warning);
        Assert.Null(request.ExtraText);
        Assert.Equal("Remove this phone", request.ConfirmText);
    }

    [Fact]
    public void WarnsAboutItemsOnlyOnThisPhone()
    {
        var books = new FakeBooks(Books());
        books.SetPending([Item("a", PendingState.Ready), Item("b", PendingState.Draft), Item("c", PendingState.Sent)]);

        var request = CompanyRemoval.Confirmation(books, isCurrent: true);

        Assert.StartsWith("2 things you made on this phone", request.Warning);
        Assert.Equal("Remove anyway", request.ConfirmText);
        Assert.Equal("See the 2 items", request.ExtraText);
        Assert.Null(CompanyRemoval.Confirmation(books, isCurrent: false).ExtraText);
    }
}
