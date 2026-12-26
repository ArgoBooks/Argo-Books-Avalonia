using System.Security.Cryptography;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Mobile.V2.Engine;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Engine;

public class HubTests
{
    // The app's data folder, secure store and server, shared by every hub a test starts over them.
    private sealed class HubHarness : IAsyncDisposable
    {
        private readonly List<BooksHub> _hubs = [];

        public TempFolder Temp { get; } = new();
        public InMemorySecureStore Store { get; } = new();
        public ManualTime Time { get; } = new(EngineHarness.Start);
        public RoutingTransport Transport { get; } = new();
        public PairedCompanyStore Pairings => new(Store);

        public FakeSyncServer AddServer(string uid, string name)
        {
            var server = new FakeSyncServer(uid, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), Time);
            server.Publish(Books.Make(1, uid: uid, name: name));
            Transport.Add(server);
            return server;
        }

        public async Task PairAsync(FakeSyncServer server, string label) =>
            await Pairings.SaveAsync(new PairedCompanyRecord
            {
                CompanyUid = server.CompanyUid,
                CompanyLabel = label,
                DeviceToken = server.DeviceToken,
                SyncKeyBase64 = server.SyncKey
            });

        public BooksHub NewHub()
        {
            var hub = new BooksHub(new PhoneEngineOptions
            {
                DataDirectory = Temp.Path,
                SecureStore = Store,
                Transport = Transport,
                Time = Time,
                AppVersion = "1.0.0"
            })
            {
                PairingPollInterval = TimeSpan.FromMilliseconds(5),
                Random = () => 0.5
            };
            _hubs.Add(hub);
            return hub;
        }

        public async Task<BooksHub> StartAsync()
        {
            var hub = NewHub();
            await hub.InitializeAsync();
            await hub.WhenIdleAsync();
            return hub;
        }

        public async Task StopAsync(BooksHub hub)
        {
            await hub.WhenIdleAsync();
            hub.Dispose();
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var hub in _hubs)
                await StopAsync(hub);
            Temp.Dispose();
        }
    }

    private static IBooks CompanyOf(BooksHub hub, string uid) => hub.Companies.Single(c => c.CompanyUid == uid);

    private static List<string> FileNames(string folder) =>
        Directory.GetFiles(folder).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public async Task The_previous_apps_waiting_scans_carry_over_once_to_the_right_company()
    {
        await using var h = new HubHarness();
        var a = h.AddServer("company-a", "Maple Bakery");
        var b = h.AddServer("company-b", "Birch Books");
        await h.PairAsync(a, "Maple Bakery");
        await h.PairAsync(b, "Birch Books");
        await h.Pairings.SetActiveAsync("company-a");

        var outbox = new PendingScanOutbox(new FilePendingScanStorage(h.Temp.Path));
        var photo = Images.Jpeg(64, 48);
        var forA = await outbox.EnqueueAsync(photo, "company-a");
        var noCompany = await outbox.EnqueueAsync(photo);
        var forGone = await outbox.EnqueueAsync(photo, "company-z");
        var scanUid = Guid.NewGuid().ToString("N");
        await outbox.SaveReviewedAsync(scanUid, new CapturedTransaction
        {
            Type = CapturedTransactionType.Expense,
            SupplierOrCustomer = "Staples",
            Date = new DateTime(2026, 11, 28),
            Total = 22.60m,
            Tax = 2.60m,
            LineItems = [new CapturedLineItem { Description = "Paper", Quantity = 2, UnitPrice = 10m, Total = 20m }],
            ImageBase64 = Convert.ToBase64String(photo),
            ScanUid = scanUid
        }, "company-b");
        var tripUid = Guid.NewGuid().ToString("N");
        await outbox.SaveReviewedAsync(tripUid, new CapturedTransaction
        {
            ScanUid = tripUid,
            Trip = new CapturedTrip { Date = new DateTime(2026, 11, 29), WhereTo = "Client office", Purpose = "Site visit", Distance = 42 }
        }, "company-a");
        File.WriteAllText(Path.Combine(h.Temp.Path, "snapshot-company-a.json"), "{}");

        var hub = await h.StartAsync();

        var booksA = CompanyOf(hub, "company-a");
        var booksB = CompanyOf(hub, "company-b");
        Assert.Equal(PendingState.Draft, booksA.FindPending(forA)!.State);
        Assert.True(File.Exists(Assert.Single(booksA.FindPending(forA)!.Attachments)));
        Assert.Equal(PendingState.Draft, booksA.FindPending(noCompany)!.State);
        Assert.Equal(PendingState.Sent, booksA.FindPending(tripUid)!.State);
        Assert.Equal(PhoneOpKinds.TripAdd, Assert.Single(a.OpenQueue()).Kind);
        Assert.Equal(PendingState.Sent, booksB.FindPending(scanUid)!.State);

        var sent = Assert.Single(b.OpenQueue());
        Assert.Equal(scanUid, sent.OpId);
        var data = sent.DataAs<TransactionAddData>();
        Assert.Equal("Staples", data.CounterpartyName);
        Assert.Equal(20m, data.Subtotal);
        Assert.Equal(22.60m, data.Total);
        Assert.Equal("Cash", data.PaymentMethod);
        Assert.Equal(new DateOnly(2026, 11, 28), data.Date);
        Assert.Equal("image/jpeg", data.Receipt!.MimeType);

        // The one for a company no longer paired stays put, and the plain copy of the books is gone.
        Assert.Equal(new[] { forGone + ".jpg", forGone + ".json" }, FileNames(Path.Combine(h.Temp.Path, "pending-scans")));
        Assert.False(File.Exists(Path.Combine(h.Temp.Path, "snapshot-company-a.json")));

        // Starting again carries nothing over twice.
        await h.StopAsync(hub);
        var again = await h.StartAsync();
        Assert.Equal(3, CompanyOf(again, "company-a").Pending.Count);
        Assert.Single(CompanyOf(again, "company-b").Pending);
        Assert.Single(b.Queue);
    }

    [Fact]
    public async Task The_saved_books_show_at_start_before_the_server_answers_and_without_it()
    {
        await using var h = new HubHarness();
        var a = h.AddServer("company-a", "Maple Bakery");
        await h.PairAsync(a, "Maple Bakery");
        await h.StopAsync(await h.StartAsync());

        a.Offline = true;
        var hub = h.NewHub();
        await hub.InitializeAsync();
        Assert.True(hub.IsInitialized);
        Assert.Equal(1, hub.Current!.Snapshot!.Revision);
        Assert.Equal("Maple Bakery", hub.Current.CompanyName);

        await hub.WhenIdleAsync();
        Assert.False(hub.Current.Status.Online);
        Assert.Equal(1, hub.Current.Snapshot!.Revision);
    }

    [Fact]
    public async Task Coming_back_online_sends_what_waited()
    {
        await using var h = new HubHarness();
        var a = h.AddServer("company-a", "Maple Bakery");
        await h.PairAsync(a, "Maple Bakery");
        var hub = await h.StartAsync();
        var books = hub.Current!;

        a.Offline = true;
        hub.OnConnectivityChanged(false);
        var op = Books.Expense(books);
        await books.SaveAsync(op, []);
        await hub.WhenIdleAsync();
        Assert.Equal(PendingState.Ready, books.FindPending(op.OpId)!.State);

        a.Offline = false;
        hub.OnConnectivityChanged(true);
        await hub.WhenIdleAsync();
        Assert.Equal(PendingState.Sent, books.FindPending(op.OpId)!.State);
        Assert.True(books.Status.Online);
    }

    [Fact]
    public async Task Pairing_by_qr_code_keeps_the_device_id_and_shows_the_new_company()
    {
        await using var h = new HubHarness();
        var a = h.AddServer("company-a", "Maple Bakery");
        var hub = await h.StartAsync();
        Assert.Empty(hub.Companies);
        Assert.Null(hub.Current);

        var notACode = await hub.PairFromQrAsync("https://example.com", "Pixel");
        Assert.False(notACode.Success);
        Assert.Equal(PhonePairing.PairingText.NotAQrCode, notACode.Error);

        var qr = SyncCrypto.BuildQrPayload("pairing-token", "company-a", "Maple Bakery", a.SyncKey);
        var expired = await hub.PairFromQrAsync(qr, "Pixel");
        Assert.Equal(PhonePairing.PairingText.QrExpired, expired.Error);
        Assert.Empty(await h.Pairings.GetAllAsync());

        h.Transport.RedeemAnswers.Enqueue(new PairAnswer
        {
            Kind = SyncAnswerKind.Ok, HttpStatus = 200, DeviceToken = a.DeviceToken, DeviceId = "17", CompanyUid = "company-a",
            CompanyLabel = "Maple Bakery"
        });
        var outcome = await hub.PairFromQrAsync(qr, "Pixel");

        Assert.True(outcome.Success);
        Assert.Equal("company-a", outcome.CompanyUid);
        Assert.Equal("company-a", hub.Current!.CompanyUid);
        var record = Assert.Single(await h.Pairings.GetAllAsync());
        Assert.Equal("17", record.DeviceId);
        Assert.Equal(a.SyncKey, record.SyncKeyBase64);
        Assert.Equal("company-a", (await h.Pairings.GetActiveAsync())!.CompanyUid);

        await hub.WhenIdleAsync();
        Assert.Equal(1, hub.Current.Snapshot!.Revision);
        Assert.Equal("Maple Bakery", hub.Current.CompanyName);
    }

    [Fact]
    public async Task Pairing_by_code_waits_for_the_computer_then_takes_the_key()
    {
        await using var h = new HubHarness();
        var a = h.AddServer("company-a", "Maple Bakery");
        var hub = await h.StartAsync();

        h.Transport.ClaimAnswers.Enqueue(new PairAnswer
        {
            Kind = SyncAnswerKind.Ok, HttpStatus = 200, DeviceToken = a.DeviceToken, DeviceId = "21", CompanyUid = "company-a",
            CompanyLabel = "Maple Bakery"
        });
        h.Transport.KeyAnswers.Enqueue(_ => new PairKeyAnswer { Kind = SyncAnswerKind.Ok, HttpStatus = 200, Pending = true });
        h.Transport.KeyAnswers.Enqueue(publicKey => new PairKeyAnswer
        {
            Kind = SyncAnswerKind.Ok, HttpStatus = 200,
            EncryptedSyncKey = PairingKeyExchange.EncryptSyncKey(publicKey, Convert.FromBase64String(a.SyncKey))
        });

        var outcome = await hub.PairFromCodeAsync("ab2c-3d4e", "Pixel");

        Assert.True(outcome.Success, outcome.Error);
        Assert.Equal("company-a", hub.Current!.CompanyUid);
        Assert.Equal("21", Assert.Single(await h.Pairings.GetAllAsync()).DeviceId);
        await hub.WhenIdleAsync();
        Assert.Equal(1, hub.Current.Snapshot!.Revision);
    }

    [Fact]
    public async Task A_key_reply_lost_on_the_way_says_to_pair_again()
    {
        await using var h = new HubHarness();
        var a = h.AddServer("company-a", "Maple Bakery");
        var hub = await h.StartAsync();

        h.Transport.ClaimAnswers.Enqueue(new PairAnswer
        {
            Kind = SyncAnswerKind.Ok, HttpStatus = 200, DeviceToken = a.DeviceToken, CompanyUid = "company-a", CompanyLabel = "Maple Bakery"
        });
        h.Transport.KeyAnswers.Enqueue(_ => new PairKeyAnswer { Kind = SyncAnswerKind.Unreachable });
        h.Transport.KeyAnswers.Enqueue(_ => new PairKeyAnswer { Kind = SyncAnswerKind.NotFound, HttpStatus = 404 });

        var outcome = await hub.PairFromCodeAsync("AB2C3D4E", "Pixel");

        Assert.False(outcome.Success);
        Assert.Equal(PhonePairing.PairingText.Dropped, outcome.Error);
        Assert.Empty(hub.Companies);
        Assert.Empty(await h.Pairings.GetAllAsync());
    }

    [Fact]
    public async Task Pairing_again_after_being_revoked_lets_the_waiting_items_go()
    {
        await using var h = new HubHarness();
        var a = h.AddServer("company-a", "Maple Bakery");
        await h.PairAsync(a, "Maple Bakery");
        var hub = await h.StartAsync();
        var books = hub.Current!;

        a.Revoked = true;
        await books.RefreshAsync();
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await books.RefreshAsync();
        var op = Books.Expense(books);
        await books.SaveAsync(op, []);
        await hub.WhenIdleAsync();
        Assert.True(books.Status.Revoked);
        Assert.Equal(PendingState.Ready, books.FindPending(op.OpId)!.State);

        a.Revoked = false;
        a.DeviceToken = "token-new";
        h.Transport.RedeemAnswers.Enqueue(new PairAnswer
        {
            Kind = SyncAnswerKind.Ok, HttpStatus = 200, DeviceToken = "token-new", CompanyUid = "company-a", CompanyLabel = "Maple Bakery"
        });
        var outcome = await hub.PairFromQrAsync(SyncCrypto.BuildQrPayload("pairing-2", "company-a", "Maple Bakery", a.SyncKey), "Pixel");
        await hub.WhenIdleAsync();

        Assert.True(outcome.Success);
        Assert.Same(books, hub.Current);
        Assert.False(books.Status.Revoked);
        Assert.Equal(PendingState.Sent, books.FindPending(op.OpId)!.State);
    }

    [Fact]
    public async Task Unpairing_removes_the_company_and_its_files_and_shows_the_next()
    {
        await using var h = new HubHarness();
        var a = h.AddServer("company-a", "Maple Bakery");
        var b = h.AddServer("company-b", "Birch Books");
        await h.PairAsync(a, "Maple Bakery");
        await h.PairAsync(b, "Birch Books");
        await h.Pairings.SetActiveAsync("company-a");
        var hub = await h.StartAsync();
        var folder = hub.CompanyFolder("company-a");
        Assert.True(File.Exists(Path.Combine(folder, "snapshot.bin")));

        await hub.UnpairAsync("company-a");

        Assert.Equal("company-b", hub.Current!.CompanyUid);
        Assert.Single(hub.Companies);
        Assert.False(Directory.Exists(folder));
        Assert.Equal("company-b", Assert.Single(await h.Pairings.GetAllAsync()).CompanyUid);
        Assert.Equal("company-b", (await h.Pairings.GetActiveAsync())!.CompanyUid);
        Assert.True(a.Unpaired);
        Assert.False(b.Unpaired);
    }

    [Fact]
    public async Task Removing_a_company_while_offline_still_takes_it_off_the_phone()
    {
        await using var h = new HubHarness();
        var a = h.AddServer("company-a", "Maple Bakery");
        await h.PairAsync(a, "Maple Bakery");
        var hub = await h.StartAsync();
        a.Offline = true;

        await hub.UnpairAsync("company-a");

        Assert.Empty(hub.Companies);
        Assert.False(a.Unpaired);
    }

    [Fact]
    public async Task Switching_companies_shows_the_other_and_remembers_it()
    {
        await using var h = new HubHarness();
        var a = h.AddServer("company-a", "Maple Bakery");
        var b = h.AddServer("company-b", "Birch Books");
        await h.PairAsync(a, "Maple Bakery");
        await h.PairAsync(b, "Birch Books");
        var hub = await h.StartAsync();

        await hub.SwitchToAsync("company-b");
        await hub.WhenIdleAsync();

        Assert.Equal("company-b", hub.Current!.CompanyUid);
        Assert.Equal("Birch Books", hub.Current.CompanyName);
        Assert.Equal("company-b", (await h.Pairings.GetActiveAsync())!.CompanyUid);
        await Assert.ThrowsAsync<ArgumentException>(() => hub.SwitchToAsync("company-z"));
    }
}
