using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Mobile.V2.Engine;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using SkiaSharp;
using Xunit;

namespace ArgoBooks.Tests.EndToEnd.Sync;

/// <summary>The phone's secure storage, kept in memory for one test.</summary>
internal sealed class E2ESecureStore : ISecureStore
{
    public ConcurrentDictionary<string, string> Values { get; } = new();

    public Task SetAsync(string key, string value)
    {
        Values[key] = value;
        return Task.CompletedTask;
    }

    public Task<string?> GetAsync(string key) => Task.FromResult(Values.TryGetValue(key, out var value) ? value : null);

    public Task RemoveAsync(string key)
    {
        Values.TryRemove(key, out _);
        return Task.CompletedTask;
    }
}

/// <summary>The phone's clock, moved by hand; it starts at real time plus an offset, since the server stamps times by its own clock.</summary>
internal sealed class E2EClock(DateTime start) : TimeProvider
{
    private long _ticks = start.Ticks;

    public DateTime Now => new(Interlocked.Read(ref _ticks), DateTimeKind.Utc);

    public override DateTimeOffset GetUtcNow() => new(Now);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
}

/// <summary>The real phone engine with its files in a temp folder, a clock the test moves and every request through the fault handler.</summary>
internal sealed class HarnessPhone : IAsyncDisposable
{
    private readonly SyncServer _server;

    private HarnessPhone(SyncServer server, TimeSpan clockOffset)
    {
        _server = server;
        Root = TestTempFolder.New("argo-e2e-phone-");
        Directory.CreateDirectory(Root);
        Time = new E2EClock(DateTime.UtcNow + clockOffset);
        (Http, Faults, Harness) = HarnessClient.Create();
        Hub = NewHub();
    }

    public string Root { get; }

    public E2ESecureStore Store { get; } = new();

    public E2EClock Time { get; }

    public HttpClient Http { get; }

    public FaultHandler Faults { get; }

    public HarnessHandler Harness { get; }

    public BooksHub Hub { get; private set; }

    public IBooks Books => Hub.Current ?? throw new InvalidOperationException("No company is paired with this phone.");

    internal CompanyBooks Company => (CompanyBooks)Books;

    public SyncStatus Status => Books.Status;

    public static async Task<HarnessPhone> StartAsync(SyncServer server, TimeSpan clockOffset = default)
    {
        var phone = new HarnessPhone(server, clockOffset);
        await phone.Hub.InitializeAsync();
        await phone.Hub.WhenIdleAsync();
        return phone;
    }

    private BooksHub NewHub() => new(new PhoneEngineOptions
    {
        DataDirectory = Root,
        SecureStore = Store,
        ServerBaseUrl = _server.BaseUrl,
        Http = Http,
        Time = Time,
        AppVersion = "2.0.28",
        // The test starts every run itself, so the minute timer never fires during one.
        RefreshInterval = TimeSpan.FromHours(4)
    })
    {
        PairingPollInterval = TimeSpan.FromMilliseconds(200),
        PairingPollTimeout = TimeSpan.FromMinutes(1),
        Random = () => 0.5
    };

    /// <summary>Pull to refresh: fetches the books and sends what waits, skipping the phone's own waits but not the server's.</summary>
    public async Task RefreshAsync()
    {
        await Books.RefreshAsync();
        await Hub.WhenIdleAsync();
    }

    /// <summary>What the minute timer does: fetches and sends only when due.</summary>
    public async Task RunWhenDueAsync()
    {
        await Company.RequestRun(RunRequest.WhenDue);
        await Hub.WhenIdleAsync();
    }

    /// <summary>Saves an item as the review screen does and waits for the send that follows.</summary>
    public async Task<PendingItem> SaveAsync(PhoneOp op, params string[] attachments)
    {
        var saved = await Books.SaveAsync(op, attachments);
        await Hub.WhenIdleAsync();
        return Item(saved.Id);
    }

    public PendingItem Item(string id) => Books.FindPending(id) ?? throw new InvalidOperationException($"The phone has no item {id}.");

    public PhoneOp Expense(decimal total, string supplier = "Corner Hardware", DateOnly? date = null, string description = "Supplies") =>
        Books.CreateOp(PhoneOpKinds.ExpenseAdd, new TransactionAddData
        {
            Date = date ?? DateOnly.FromDateTime(DateTime.Today),
            CounterpartyName = supplier,
            Description = description,
            Lines = [new PhoneLine { Description = description, Quantity = 1, UnitPrice = total }],
            Subtotal = total,
            Total = total,
            PaymentMethod = "Cash",
            Source = PhoneOpSources.Manual
        });

    public PhoneOp Payment(string invoiceId, decimal amount, DateOnly? date = null) =>
        Books.CreateOp(PhoneOpKinds.PaymentRecord, new PaymentRecordData
        {
            InvoiceId = invoiceId,
            Amount = amount,
            Date = date ?? DateOnly.FromDateTime(DateTime.Today),
            PaymentMethod = "BankTransfer",
            InvoiceRevision = Books.Snapshot?.Lists.Invoices.FirstOrDefault(i => i.Id == invoiceId)?.Revision
        });

    /// <summary>Closes the engine as the app does when it is killed, then starts a new one on the same folder and secure store.</summary>
    public async Task RestartAsync()
    {
        await Hub.WhenIdleAsync();
        foreach (var company in Hub.Companies.OfType<CompanyBooks>())
            await company.CloseAsync();
        Hub.Dispose();
        Hub = NewHub();
        await Hub.InitializeAsync();
        await Hub.WhenIdleAsync();
    }

    /// <summary>The pairing the phone keeps, with its device token, for tests that call the server as this phone.</summary>
    public async Task<PairedCompanyRecord> PairingAsync() => Assert.Single(await new PairedCompanyStore(Store).GetAllAsync());

    /// <summary>The phone's own client, for tests that send what the engine never would.</summary>
    public MobileSyncClientV2 RawClient() => new(Http, _server.BaseUrl);

    /// <summary>A JPEG photo file of the given size, written to the phone's camera folder.</summary>
    public string Photo(int width, int height, bool noisy = false, int quality = 92)
    {
        var folder = Path.Combine(Root, "camera");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Guid.NewGuid().ToString("N")[..8] + ".jpg");
        File.WriteAllBytes(path, noisy ? NoisyJpeg(width, height, quality) : PlainJpeg(width, height));
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Hub.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(30));
            foreach (var company in Hub.Companies.OfType<CompanyBooks>())
                await company.CloseAsync();
        }
        catch (Exception ex) when (ex is TimeoutException or ObjectDisposedException)
        {
        }

        Hub.Dispose();
        Http.Dispose();
    }

    private static byte[] PlainJpeg(int width, int height)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = SKColors.DarkBlue };
        surface.Canvas.DrawRect(0, 0, width / 4f, height / 4f, paint);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 92);
        return data.ToArray();
    }

    // Noise barely compresses, so the file stays as large as a real receipt photo.
    private static byte[] NoisyJpeg(int width, int height, int quality)
    {
        var pixels = new byte[width * height * 4];
        new Random(width * 31 + height).NextBytes(pixels);
        for (var i = 3; i < pixels.Length; i += 4)
            pixels[i] = 255;

        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        return data.ToArray();
    }
}
