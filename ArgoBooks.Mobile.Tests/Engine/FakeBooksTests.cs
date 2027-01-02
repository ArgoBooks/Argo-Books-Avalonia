using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Engine;

public class FakeBooksTests
{
    private static PhoneSnapshot Books() => new()
    {
        LineageId = "lineage-a",
        Revision = 7,
        GeneratedAt = DateTime.UtcNow,
        Today = new DateOnly(2026, 12, 23),
        Capabilities = new SnapCapabilities { OpKinds = [PhoneOpKinds.ExpenseAdd, PhoneOpKinds.RevenueAdd] },
        Company = new SnapCompany { Uid = "co-1", Name = "Maple Bakery" },
        Lists = new SnapLists
        {
            Suppliers = [new SnapSupplier { Id = "sup-1", Name = "Staples" }],
            Customers = [new SnapCustomer { Id = "cus-1", Name = "Jane Doe" }]
        }
    };

    [Fact]
    public async Task SaveAsync_AddsAReadyItemNamedFromTheBooks()
    {
        var books = new FakeBooks(Books());
        var op = books.CreateOp(PhoneOpKinds.ExpenseAdd, new TransactionAddData { CounterpartyId = "sup-1", Total = 42.18m });

        var item = await books.SaveAsync(op, []);

        Assert.Equal(PendingState.Ready, item.State);
        Assert.Equal("Staples", item.Title);
        Assert.Equal(42.18m, item.Amount);
        Assert.Equal(7, op.BaseRevision);
        Assert.Equal("lineage-a", op.BaseLineageId);
        Assert.Same(item, books.FindPending(op.OpId));
    }

    [Fact]
    public async Task SaveAsync_WithADraftsId_ReplacesTheDraft()
    {
        var books = new FakeBooks(Books());
        var draft = await books.SaveDraftAsync(["page-1.jpg"]);
        var op = books.CreateOp(PhoneOpKinds.ExpenseAdd, new TransactionAddData { CounterpartyName = "Shell", Total = 65m });
        op.OpId = draft.Id;

        await books.SaveAsync(op, draft.Attachments);

        var item = Assert.Single(books.Pending);
        Assert.Equal(PendingState.Ready, item.State);
        Assert.Equal(draft.Id, item.Id);
    }

    [Fact]
    public async Task KindTheComputerDoesNotTake_WaitsForAnUpdate()
    {
        var books = new FakeBooks(Books());
        var op = books.CreateOp(PhoneOpKinds.TripAdd, new TripAddData { WhereTo = "Client", Distance = 12 });

        var item = await books.SaveAsync(op, []);

        Assert.True(item.WaitingForComputerUpdate);
        Assert.Equal("Needs an update on your computer", item.StatusLabel);
    }

    [Fact]
    public void WithSamplePending_CoversEveryState()
    {
        var books = new FakeBooks(Books()).WithSamplePending();

        foreach (var state in Enum.GetValues<PendingState>().Where(s => s != PendingState.Sending))
            Assert.Contains(books.Pending, p => p.State == state);
    }

    [Fact]
    public async Task Discard_RefusesASentItem()
    {
        var books = new FakeBooks(Books()).WithSamplePending();
        var sent = books.Pending.First(p => p.State == PendingState.Sent);

        Assert.False(await books.DiscardAsync(sent.Id));
        Assert.NotNull(books.FindPending(sent.Id));
    }

    [Fact]
    public async Task Hub_PairingAddsACompanyAndMakesItCurrent()
    {
        var hub = FakeBooksHub.FromSnapshot(Books());
        var changed = 0;
        hub.Changed += (_, _) => changed++;

        var outcome = await hub.PairFromCodeAsync("ABCD-EFGH", "Pixel");

        Assert.True(outcome.Success);
        Assert.Equal(2, hub.Companies.Count);
        Assert.Equal(outcome.CompanyUid, hub.Current?.CompanyUid);
        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task Runner_RefreshesEveryCompany()
    {
        var first = new FakeBooks(Books());
        var second = new FakeBooks(null, "co-2", "Second");
        var runner = new PhoneSyncRunner(new FakeBooksHub(first, second));

        var result = await runner.RunOnceAsync();

        Assert.Equal(2, result.Companies);
        Assert.Equal(1, first.RefreshCount);
        Assert.Equal(1, second.RefreshCount);
    }
}
