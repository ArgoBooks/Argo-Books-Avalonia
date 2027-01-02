using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Mobile.Tests.UI;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class BooksViewModelTests
{
    public BooksViewModelTests()
    {
        // Engine changes reach view models through the UI thread, which tests replace with running the work at once.
        UiThread.Post = action => action();
    }

    private static PhoneSnapshot Books(string uid, string name) => new()
    {
        LineageId = "lineage-" + uid,
        Revision = 3,
        GeneratedAt = DateTime.UtcNow,
        Today = new DateOnly(2026, 12, 23),
        Company = new SnapCompany { Uid = uid, Name = name }
    };

    private sealed class CountingModel(IBooksHub hub) : BooksViewModel(hub)
    {
        public int Changes { get; private set; }

        public int CompanySwitches { get; private set; }

        protected override void OnBooksChanged() => Changes++;

        protected override void OnCompanyChanged() => CompanySwitches++;
    }

    [Fact]
    public void ShowsTheCurrentBooksFromTheStart()
    {
        var books = new FakeBooks(Books("co-1", "Maple Bakery"));
        var model = new CountingModel(new FakeBooksHub(books));

        Assert.Same(books, model.Books);
        Assert.Equal("Maple Bakery", model.CompanyName);
        Assert.Equal(3, model.Snapshot?.Revision);
        Assert.Equal(0, model.Changes);
    }

    [Fact]
    public void FollowsStatusChanges()
    {
        var books = new FakeBooks(Books("co-1", "Maple Bakery"));
        var model = new CountingModel(new FakeBooksHub(books));

        books.SetStatus(new SyncStatus { Online = false, Problem = "The server is busy. Trying again shortly." });

        Assert.Equal(1, model.Changes);
        Assert.False(model.Status.Online);
        Assert.Equal("The server is busy. Trying again shortly.", model.Status.Problem);
    }

    [Fact]
    public async Task FollowsTheHubToAnotherCompany()
    {
        var first = new FakeBooks(Books("co-1", "Maple Bakery"));
        var second = new FakeBooks(Books("co-2", "Riverside Repairs"));
        var hub = new FakeBooksHub(first, second);
        var model = new CountingModel(hub);

        await hub.SwitchToAsync("co-2");
        second.SetStatus(new SyncStatus { Online = true });

        Assert.Same(second, model.Books);
        Assert.Equal("Riverside Repairs", model.CompanyName);
        Assert.Equal(1, model.CompanySwitches);
        Assert.Equal(2, model.Changes);
    }

    [Fact]
    public void StopsListeningOnceClosed()
    {
        var books = new FakeBooks(Books("co-1", "Maple Bakery"));
        var model = new CountingModel(new FakeBooksHub(books));

        model.OnClosed();
        books.SetStatus(new SyncStatus { Online = true });

        Assert.Equal(0, model.Changes);
    }

    [Fact]
    public async Task SaveOutcome_GivesPlainWords()
    {
        var full = await SaveOutcome.RunAsync(() => throw new IOException("There is not enough space on the disk."));
        var sending = await SaveOutcome.RunAsync(() => throw new InvalidOperationException("This item is already on its way to your computer and can't be changed."));
        var pdf = await SaveOutcome.RunAsync(() => throw new ArgumentException("Attach one PDF on its own, or photos only.", "attachmentFiles"));
        var code = await SaveOutcome.RunAsync(() => throw new ArgumentException("Unknown op kind 'x'.", "op"));
        var cancelled = await SaveOutcome.RunAsync(() => throw new OperationCanceledException());

        Assert.Equal("This phone couldn't save it. Check there's free space, then try again.", full.Message);
        Assert.Equal("This item is already on its way to your computer and can't be changed.", sending.Message);
        Assert.Equal("Attach one PDF on its own, or photos only.", pdf.Message);
        Assert.Equal("This couldn't be saved as it is. Check the details, then try again.", code.Message);
        Assert.True(cancelled.Cancelled);
    }

    [Fact]
    public void SyncNotices_ShowTheEnginesProblemWordForWord()
    {
        var revoked = SyncNotices.For(new SyncStatus { Revoked = true, Problem = "This phone was disconnected from the company on your computer. Pair it again to keep sending." });
        var busy = SyncNotices.For(new SyncStatus { Online = true, Problem = "The server is busy. Trying again shortly." });
        var quiet = SyncNotices.For(new SyncStatus { Online = true, BooksUpdatedAt = DateTime.UtcNow }, DateTime.UtcNow);

        Assert.Equal(SyncNoticeKind.Revoked, revoked?.Kind);
        Assert.Equal("This phone was disconnected from the company on your computer. Pair it again to keep sending.", revoked?.Text);
        Assert.Equal("Pair again", revoked?.ActionText);
        Assert.Equal("The server is busy. Trying again shortly.", busy?.Text);
        Assert.Null(quiet);
    }

    [Fact]
    public void SyncNotices_ADisconnectedPhoneHearsOnlyThatItIsDisconnected()
    {
        var now = DateTime.UtcNow;
        var revoked = new SyncStatus { Revoked = true, Online = true, Stale = true, BooksUpdatedAt = now.AddDays(-5), CopyReplaced = true };
        var unpaired = new SyncStatus { NeedsPairing = true, Online = true, Stale = true, BooksUpdatedAt = now.AddDays(-5) };

        Assert.Equal(SyncNoticeKind.Revoked, Assert.Single(SyncNotices.All(revoked, now)).Kind);
        Assert.Equal(SyncNoticeKind.NeedsPairing, Assert.Single(SyncNotices.All(unpaired, now)).Kind);
    }
}
