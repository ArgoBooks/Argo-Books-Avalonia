using ArgoBooks.Mobile.Tests.Engine;
using ArgoBooks.Mobile.Tests.UI;
using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Features.Capture.Flow;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Features.Capture.Reading;
using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Features.Onboarding;
using ArgoBooks.Mobile.UI.Features.SampleBooks;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.Platform.Fakes;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Features.SampleBooks;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public sealed class SampleBooksTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly List<string> _deletedFor = [];

    public void Dispose() => _temp.Dispose();

    private string Folder => Path.Combine(_temp.Path, SampleBooksHub.FolderName);

    private SampleBooksHub Hub(IBooksHub? real = null) =>
        new(real ?? new FakeBooksHub(), _temp.Path, uid =>
        {
            _deletedFor.Add(uid);
            return Task.CompletedTask;
        }) { Step = TimeSpan.Zero };

    private static async Task<PendingItem> AddExpenseAsync(IBooks books, decimal total = 42.18m)
    {
        var op = books.CreateOp(PhoneOpKinds.ExpenseAdd, new TransactionAddData
        {
            Date = books.Snapshot!.Today, CounterpartyName = "SupplyMart Business", Description = "Printer paper",
            Subtotal = total, Total = total, PaymentMethod = "CreditCard", Source = PhoneOpSources.Manual
        });
        return await books.SaveAsync(op, []);
    }

    private string Photo()
    {
        var path = Path.Combine(_temp.Path, "camera", Guid.NewGuid().ToString("N") + ".jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0xFF, 0xD8, 0xFF, 0xD9]);
        return path;
    }

    [Fact]
    public async Task Entering_ShowsTheSampleCompanyOnItsOwnDay()
    {
        var hub = Hub();
        await hub.InitializeAsync();
        Assert.True(hub.CanExploreSample);

        Assert.True(await hub.EnterSampleAsync());

        var books = Assert.IsType<SampleCompanyBooks>(Assert.Single(hub.Companies));
        Assert.Same(books, hub.Current);
        var snapshot = books.Snapshot!;
        Assert.NotEmpty(snapshot.Lists.Transactions);
        Assert.NotEmpty(snapshot.Lists.Invoices);
        Assert.NotEmpty(snapshot.Lists.Customers);
        Assert.NotEmpty(snapshot.Lists.Suppliers);
        Assert.NotEmpty(snapshot.Lists.Trips);
        Assert.Contains(snapshot.Figures.Periods, p => p.Revenue > 0);
        Assert.Null(books.DeviceToken);
        Assert.IsType<SampleClock>(MobileApp.Clock);
        Assert.Equal(snapshot.Today, DateOnly.FromDateTime(MobileApp.Clock.Now.LocalDateTime));
        Assert.False(hub.CanExploreSample);
    }

    [Fact]
    public async Task Entering_IsRefused_WhenACompanyIsPaired()
    {
        var real = new FakeBooksHub(new FakeBooks(null, "real-company", "Maple Bakery"));
        var hub = Hub(real);

        Assert.False(await hub.EnterSampleAsync());

        Assert.False(hub.IsSampleActive);
        Assert.Equal("real-company", hub.Current?.CompanyUid);
    }

    [Fact]
    public async Task WhatIsAdded_MovesThroughSendingIntoTheBooks()
    {
        var hub = Hub();
        await hub.EnterSampleAsync();
        var books = hub.Sample!;

        var item = await AddExpenseAsync(books);
        await books.WhenIdleAsync();

        var booked = books.FindPending(item.Id)!;
        Assert.Equal(PendingState.Booked, booked.State);
        Assert.NotNull(booked.SentAt);
        Assert.Equal(PhoneRecordKinds.Expense, booked.Result?.RecordKind);
        Assert.Equal(SampleBooksText.Booked(PhoneOpKinds.ExpenseAdd), booked.Result?.Message);
        Assert.Equal(books.Snapshot!.Today, DateOnly.FromDateTime(DateTime.SpecifyKind(booked.CreatedAt, DateTimeKind.Utc).ToLocalTime()));
    }

    [Fact]
    public async Task NothingIsEverSent_ToTheServer()
    {
        var transport = new RefusingTransport();
        using var engine = new BooksHub(new PhoneEngineOptions
        {
            DataDirectory = _temp.Path,
            SecureStore = new InMemorySecureStore(),
            AppVersion = "1.0.0",
            Transport = transport
        });
        var hub = Hub(engine);
        await hub.InitializeAsync();
        await hub.EnterSampleAsync();
        var books = hub.Sample!;

        await AddExpenseAsync(books);
        var invoice = books.Snapshot!.Lists.Invoices.First(i => i.IsOpen);
        await books.SaveAsync(books.CreateOp(PhoneOpKinds.PaymentRecord, new PaymentRecordData
        {
            InvoiceId = invoice.Id, Date = books.Snapshot.Today, Amount = 10m, PaymentMethod = "Cash"
        }), []);
        await books.SaveAsync(books.CreateOp(PhoneOpKinds.TripAdd, new TripAddData { Date = books.Snapshot.Today, WhereTo = "Client site", Distance = 12m }), []);
        await books.SaveDraftAsync([Photo()]);
        await books.WhenIdleAsync();
        hub.OnForegrounded();
        hub.OnConnectivityChanged(true);
        await books.RefreshAsync();
        var run = await new PhoneSyncRunner(hub).RunOnceAsync();
        var engineRun = await new PhoneSyncRunner(hub.Real).RunOnceAsync();
        hub.OnBackgrounded();

        Assert.Equal(0, transport.Calls);
        Assert.Equal(0, run.WaitingToSend);
        Assert.Equal(0, engineRun.Companies);
        Assert.Empty(engine.Companies);
        Assert.All(books.Pending.Where(p => p.State != PendingState.Draft), p => Assert.Equal(PendingState.Booked, p.State));
    }

    [Fact]
    public async Task ScanningSampleBooks_ReadsOnThePhone_AndCountsNoFreeReads()
    {
        var deps = new CaptureDeps(new FakeDocumentScanner(), new FakeFilePicker(), new FakeSharedFileInbox(), new FakeConnectivity { IsOnline = false },
            null, new AiReceiptReader(), new PhoneReadAllowance(), new CaptureStore(_temp.Path), null!, null!);

        var sample = SampleBooksActions.ForSample(deps);
        var outcome = await new SampleReceiptReader(TimeSpan.Zero).ReadAsync([Photo()], fromScanner: true);

        Assert.IsType<SampleReceiptReader>(sample.Reader);
        Assert.IsType<SampleReadAllowance>(sample.Allowance);
        Assert.True(sample.Connectivity.IsOnline);
        Assert.Equal(ReadResult.Read, outcome.Result);
        Assert.Equal(outcome.Read!.Total, outcome.Read.Subtotal + outcome.Read.Tax);
        Assert.Equal(outcome.Read.Subtotal, outcome.Read.Lines.Sum(l => l.Total));
        Assert.Null(await sample.Allowance.RemainingAsync(null));
    }

    [Fact]
    public async Task Leaving_DeletesEverythingTheSampleBooksKept()
    {
        var hub = Hub();
        await hub.EnterSampleAsync();
        var books = hub.Sample!;
        var draft = await books.SaveDraftAsync([Photo()]);
        await AddExpenseAsync(books);
        await books.WhenIdleAsync();
        Assert.StartsWith(Folder, Assert.Single(draft.Attachments));
        Assert.True(File.Exists(Path.Combine(Folder, SampleCompanyBooks.PendingFile)));

        await hub.LeaveSampleAsync();

        Assert.False(hub.IsSampleActive);
        Assert.Empty(hub.Companies);
        Assert.Null(hub.Current);
        Assert.False(Directory.Exists(Folder));
        Assert.Equal([SampleCompanyBooks.Uid], _deletedFor);
        Assert.Same(SystemClock.Instance, MobileApp.Clock);
        Assert.True(hub.CanExploreSample);
    }

    [Fact]
    public async Task RemovingTheSampleCompany_AsksToLeaveTheSampleBooks()
    {
        var hub = Hub();
        await hub.EnterSampleAsync();

        Assert.Same(SampleBooksActions.LeaveConfirmation, CompanyRemoval.Confirmation(hub.Sample!, isCurrent: true));

        await hub.UnpairAsync(SampleCompanyBooks.Uid);
        Assert.False(hub.IsSampleActive);
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public async Task Pairing_LeavesTheSampleBooksFirst()
    {
        var real = new FakeBooksHub();
        var hub = Hub(real);
        await hub.EnterSampleAsync();
        await AddExpenseAsync(hub.Sample!);
        bool? sampleOpenWhilePairing = null;
        real.Changed += (_, _) => sampleOpenWhilePairing = hub.IsSampleActive;

        var outcome = await hub.PairFromCodeAsync("K7MX-3QPA", "Pixel");

        Assert.True(outcome.Success);
        Assert.False(sampleOpenWhilePairing);
        Assert.False(hub.IsSampleActive);
        var paired = Assert.Single(hub.Companies);
        Assert.IsNotType<SampleCompanyBooks>(paired);
        Assert.Empty(paired.Pending);
        Assert.False(Directory.Exists(Folder));
        Assert.Equal([SampleCompanyBooks.Uid], _deletedFor);
    }

    [Fact]
    public async Task Restarting_KeepsTheSampleBooksAndWhatWasAdded()
    {
        var first = Hub();
        await first.EnterSampleAsync();
        var item = await AddExpenseAsync(first.Sample!);
        var draft = await first.Sample!.SaveDraftAsync([Photo()]);
        await first.Sample!.WhenIdleAsync();
        var shift = ((SampleClock)MobileApp.Clock).ShiftDays;
        MobileApp.Clock = SystemClock.Instance;

        var second = Hub();
        await second.InitializeAsync();

        Assert.True(second.IsSampleActive);
        var books = Assert.IsType<SampleCompanyBooks>(second.Current);
        Assert.Equal(PendingState.Booked, books.FindPending(item.Id)?.State);
        var kept = books.FindPending(draft.Id)!;
        Assert.Equal(PendingState.Draft, kept.State);
        Assert.True(File.Exists(Assert.Single(kept.Attachments)));
        Assert.Equal(shift, Assert.IsType<SampleClock>(MobileApp.Clock).ShiftDays);
    }

    [Fact]
    public async Task Restarting_WithACompanyPaired_DropsLeftoverSampleBooks()
    {
        var first = Hub();
        await first.EnterSampleAsync();
        await AddExpenseAsync(first.Sample!);
        await first.Sample!.WhenIdleAsync();

        var second = Hub(new FakeBooksHub(new FakeBooks(null, "real-company", "Maple Bakery")));
        await second.InitializeAsync();

        Assert.False(second.IsSampleActive);
        Assert.Equal("real-company", Assert.Single(second.Companies).CompanyUid);
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public async Task WelcomeScreen_OffersTheSampleBooks()
    {
        var explored = 0;
        var model = new OnboardingViewModel(_ => { }, () =>
        {
            explored++;
            return Task.CompletedTask;
        });

        await model.ExploreCommand.ExecuteAsync(null);

        Assert.Equal(SampleBooksText.Explore, model.ExploreText);
        Assert.Equal(1, explored);
    }

    [Fact]
    public async Task MoreTab_OffersTheSampleBooks_OnlyWithNoCompany()
    {
        var hub = Hub();
        await hub.InitializeAsync();
        var model = new MoreViewModel(hub, new FixedClock(DateTimeOffset.Now), new ArgoBooks.Mobile.UI.DisplaySettings(), new FakeAppInfo());
        Assert.True(model.ShowExplore);

        await hub.EnterSampleAsync();
        var after = new MoreViewModel(hub, new FixedClock(DateTimeOffset.Now), new ArgoBooks.Mobile.UI.DisplaySettings(), new FakeAppInfo());

        Assert.False(after.ShowExplore);
        Assert.True(after.HasBooks);
    }

    // Fails the test the moment the engine reaches for the network.
    private sealed class RefusingTransport : IMobileSyncTransport
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        private Task<T> Refuse<T>()
        {
            Interlocked.Increment(ref _calls);
            return Task.FromException<T>(new InvalidOperationException("The sample books reached the server."));
        }

        public Task<SnapshotAnswer> GetSnapshotAsync(string deviceToken, string? knownUpdatedAt, CancellationToken ct) => Refuse<SnapshotAnswer>();

        public Task<PushAnswer> PushAsync(string deviceToken, string ciphertext, string opId, CancellationToken ct) => Refuse<PushAnswer>();

        public Task<PairAnswer> RedeemAsync(string pairingToken, string deviceLabel, CancellationToken ct) => Refuse<PairAnswer>();

        public Task<PairAnswer> ClaimAsync(string code, string phonePublicKeyBase64, string deviceLabel, CancellationToken ct) => Refuse<PairAnswer>();

        public Task<PairKeyAnswer> FetchPairingKeyAsync(string deviceToken, CancellationToken ct) => Refuse<PairKeyAnswer>();

        public Task<SyncAnswerKind> UnpairDeviceAsync(string deviceToken, CancellationToken ct) => Refuse<SyncAnswerKind>();
    }
}
