using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Mobile.V2.Engine;
using ArgoBooks.Shared.Mobile.V2.Storage;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using SkiaSharp;

namespace ArgoBooks.Mobile.Tests.Engine;

internal sealed class InMemorySecureStore : ISecureStore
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

internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "argo-mobile-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

// A clock the test moves by hand; timers made from it still count real time, which no test waits on.
internal sealed class ManualTime(DateTime start) : TimeProvider
{
    private long _ticks = start.Ticks;

    public DateTime Now => new(Interlocked.Read(ref _ticks), DateTimeKind.Utc);

    public override DateTimeOffset GetUtcNow() => new(Now);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
}

// One company on the sync server, plus enough of its computer to upload books and read what the phone pushed.
internal sealed class FakeSyncServer(string companyUid, string syncKey, TimeProvider time) : IMobileSyncTransport
{
    private readonly object _sync = new();
    private readonly List<(string OpId, string Ciphertext)> _queue = [];
    private readonly List<string?> _knownSent = [];
    private DateTime? _lastUpload;
    private int _inFlight;
    private int _maxInFlight;
    private int _snapshotCalls;
    private int _pushCalls;
    private volatile bool _offline;
    private volatile bool _revoked;
    private volatile bool _dropPushReply;

    public string CompanyUid => companyUid;
    public string SyncKey => syncKey;
    public string DeviceToken { get; set; } = "token-" + companyUid;
    public bool Offline { get => _offline; set => _offline = value; }
    public bool Revoked { get => _revoked; set => _revoked = value; }
    public bool DropPushReply { get => _dropPushReply; set => _dropPushReply = value; }
    public long? PushLimitBytes { get; set; }
    public TimeSpan Delay { get; set; }
    public string? Ciphertext { get; private set; }
    public string? UpdatedAt { get; private set; }
    public Func<SnapshotAnswer>? NextSnapshotAnswer { get; set; }

    // The next push gets this answer and stores nothing.
    public Func<PushAnswer>? NextPushAnswer { get; set; }

    // What the server says about the receiving copy: whether it says anything, its sealed label and when it last collected.
    public bool ReceiverKnown { get; set; }
    public string? ReceiverLabel { get; set; }
    public DateTime? ReceiverLastPullAt { get; set; }

    // Pushes never answer until the phone gives up on them, as a request cut off by a dropped connection can.
    public volatile bool HangPushes;

    public int SnapshotCalls => Volatile.Read(ref _snapshotCalls);
    public int PushCalls => Volatile.Read(ref _pushCalls);
    public int MaxInFlight => Volatile.Read(ref _maxInFlight);

    public IReadOnlyList<(string OpId, string Ciphertext)> Queue
    {
        get
        {
            lock (_sync)
                return _queue.ToList();
        }
    }

    public IReadOnlyList<string?> KnownSent
    {
        get
        {
            lock (_sync)
                return _knownSent.ToList();
        }
    }

    // The server's clock in whole seconds, as the real one answers.
    public DateTime ServerNow
    {
        get
        {
            var now = time.GetUtcNow().UtcDateTime;
            return new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        }
    }

    public async Task<SnapshotAnswer> GetSnapshotAsync(string deviceToken, string? knownUpdatedAt, CancellationToken ct)
    {
        Enter();
        try
        {
            if (Delay > TimeSpan.Zero)
                await Task.Delay(Delay, ct);
            Interlocked.Increment(ref _snapshotCalls);
            lock (_sync)
                _knownSent.Add(knownUpdatedAt);

            if (NextSnapshotAnswer is { } next)
            {
                NextSnapshotAnswer = null;
                return next();
            }

            if (Offline)
                return new SnapshotAnswer { Kind = SyncAnswerKind.Unreachable, Message = "Can't reach the server right now." };
            if (Revoked || deviceToken != DeviceToken)
                return new SnapshotAnswer { Kind = SyncAnswerKind.Revoked, HttpStatus = 401, ErrorCode = "DEVICE_REVOKED" };

            var serverNow = ServerNow;
            var queued = Queue.Count;
            if (Ciphertext == null)
            {
                return new SnapshotAnswer
                {
                    Kind = SyncAnswerKind.NotFound, HttpStatus = 404, ErrorCode = "NO_SNAPSHOT", ServerNowUtc = serverNow, QueueCount = queued
                };
            }

            var unchanged = knownUpdatedAt != null && knownUpdatedAt == UpdatedAt;
            return new SnapshotAnswer
            {
                Kind = SyncAnswerKind.Ok,
                HttpStatus = 200,
                Unchanged = unchanged,
                Ciphertext = unchanged ? null : Ciphertext,
                UpdatedAt = UpdatedAt,
                UpdatedAtUtc = MobileSyncClientV2.ParseUtc(UpdatedAt),
                ServerNowUtc = serverNow,
                QueueCount = queued,
                ReceiverKnown = ReceiverKnown,
                ReceiverLabel = ReceiverLabel,
                ReceiverLastPullAtUtc = ReceiverLastPullAt
            };
        }
        finally
        {
            Exit();
        }
    }

    public async Task<PushAnswer> PushAsync(string deviceToken, string ciphertext, string opId, CancellationToken ct)
    {
        Enter();
        try
        {
            if (Delay > TimeSpan.Zero)
                await Task.Delay(Delay, ct);
            Interlocked.Increment(ref _pushCalls);

            if (HangPushes)
                await Task.Delay(Timeout.Infinite, ct);
            if (NextPushAnswer is { } nextPush)
            {
                NextPushAnswer = null;
                return nextPush();
            }

            if (Offline)
                return new PushAnswer { Kind = SyncAnswerKind.Unreachable, Message = "Can't reach the server right now." };
            if (Revoked || deviceToken != DeviceToken)
                return new PushAnswer { Kind = SyncAnswerKind.Revoked, HttpStatus = 401, ErrorCode = "DEVICE_REVOKED" };
            if (!OpStore.IsValidId(opId))
                return new PushAnswer { Kind = SyncAnswerKind.Refused, HttpStatus = 400, ErrorCode = "INVALID_OP_ID" };
            if (PushLimitBytes is { } limit && ciphertext.Length > limit)
                return new PushAnswer { Kind = SyncAnswerKind.TooLarge, HttpStatus = 413, ErrorCode = "PAYLOAD_TOO_LARGE", LimitBytes = limit };

            lock (_sync)
                _queue.Add((opId, ciphertext));
            if (DropPushReply)
                return new PushAnswer { Kind = SyncAnswerKind.Unreachable, Message = "The server took too long to answer." };
            return new PushAnswer { Kind = SyncAnswerKind.Ok, HttpStatus = 200, OpId = opId };
        }
        finally
        {
            Exit();
        }
    }

    public Task<PairAnswer> RedeemAsync(string pairingToken, string deviceLabel, CancellationToken ct) =>
        Task.FromResult(new PairAnswer { Kind = SyncAnswerKind.Refused, HttpStatus = 410 });

    public Task<PairAnswer> ClaimAsync(string code, string phonePublicKeyBase64, string deviceLabel, CancellationToken ct) =>
        Task.FromResult(new PairAnswer { Kind = SyncAnswerKind.Refused, HttpStatus = 400 });

    public Task<PairKeyAnswer> FetchPairingKeyAsync(string deviceToken, CancellationToken ct) =>
        Task.FromResult(new PairKeyAnswer { Kind = SyncAnswerKind.NotFound, HttpStatus = 404 });

    public bool Unpaired { get; private set; }

    public Task<SyncAnswerKind> UnpairDeviceAsync(string deviceToken, CancellationToken ct)
    {
        if (Offline)
            return Task.FromResult(SyncAnswerKind.Unreachable);
        Unpaired = true;
        return Task.FromResult(SyncAnswerKind.Ok);
    }

    // Seals books the way the computer uploads them.
    public string Seal(PhoneSnapshot books, string? key = null) =>
        SyncEnvelope.Seal(SyncJson.Serialize(books), key ?? SyncKey,
            new EnvelopeHeader(EnvelopeKinds.Snapshot, books.LineageId + ":" + books.Revision, CompanyUid, Gzip: true));

    public void Publish(PhoneSnapshot books) => PublishRaw(Seal(books));

    // Each upload gets an updated_at later than the last one, even within a second, as the real server gives.
    public void PublishRaw(string ciphertext)
    {
        lock (_sync)
        {
            var at = ServerNow;
            if (_lastUpload is { } last && at <= last)
                at = last.AddSeconds(1);
            _lastUpload = at;
            Ciphertext = ciphertext;
            UpdatedAt = at.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        }
    }

    // Opens every queued op as the computer would.
    public List<PhoneOp> OpenQueue() =>
        Queue.Select(q => SyncJson.Deserialize<PhoneOp>(
            SyncEnvelope.Open(q.Ciphertext, SyncKey, new EnvelopeExpectation(EnvelopeKinds.Op, CompanyUid, q.OpId)))).ToList();

    private void Enter()
    {
        lock (_sync)
        {
            _inFlight++;
            _maxInFlight = Math.Max(_maxInFlight, _inFlight);
        }
    }

    private void Exit()
    {
        lock (_sync)
            _inFlight--;
    }
}

// The server for several companies, sending each request to the company whose device token it carries, and answering pairing.
internal sealed class RoutingTransport : IMobileSyncTransport
{
    private readonly List<FakeSyncServer> _servers = [];

    public ConcurrentQueue<PairAnswer> RedeemAnswers { get; } = new();
    public ConcurrentQueue<PairAnswer> ClaimAnswers { get; } = new();
    public ConcurrentQueue<Func<string, PairKeyAnswer>> KeyAnswers { get; } = new();
    public string? ClaimedPublicKey { get; private set; }

    public void Add(FakeSyncServer server)
    {
        lock (_servers)
            _servers.Add(server);
    }

    public Task<SnapshotAnswer> GetSnapshotAsync(string deviceToken, string? knownUpdatedAt, CancellationToken ct) =>
        Find(deviceToken)?.GetSnapshotAsync(deviceToken, knownUpdatedAt, ct)
        ?? Task.FromResult(new SnapshotAnswer { Kind = SyncAnswerKind.Revoked, HttpStatus = 401, ErrorCode = "DEVICE_REVOKED" });

    public Task<PushAnswer> PushAsync(string deviceToken, string ciphertext, string opId, CancellationToken ct) =>
        Find(deviceToken)?.PushAsync(deviceToken, ciphertext, opId, ct)
        ?? Task.FromResult(new PushAnswer { Kind = SyncAnswerKind.Revoked, HttpStatus = 401, ErrorCode = "DEVICE_REVOKED" });

    public Task<PairAnswer> RedeemAsync(string pairingToken, string deviceLabel, CancellationToken ct) =>
        Task.FromResult(RedeemAnswers.TryDequeue(out var answer) ? answer : new PairAnswer { Kind = SyncAnswerKind.Refused, HttpStatus = 410 });

    public Task<PairAnswer> ClaimAsync(string code, string phonePublicKeyBase64, string deviceLabel, CancellationToken ct)
    {
        ClaimedPublicKey = phonePublicKeyBase64;
        return Task.FromResult(ClaimAnswers.TryDequeue(out var answer) ? answer : new PairAnswer { Kind = SyncAnswerKind.Refused, HttpStatus = 400 });
    }

    public Task<PairKeyAnswer> FetchPairingKeyAsync(string deviceToken, CancellationToken ct) =>
        Task.FromResult(KeyAnswers.TryDequeue(out var answer)
            ? answer(ClaimedPublicKey ?? string.Empty)
            : new PairKeyAnswer { Kind = SyncAnswerKind.NotFound, HttpStatus = 404, ErrorCode = "NOT_FOUND" });

    public Task<SyncAnswerKind> UnpairDeviceAsync(string deviceToken, CancellationToken ct) =>
        Find(deviceToken)?.UnpairDeviceAsync(deviceToken, ct) ?? Task.FromResult(SyncAnswerKind.Revoked);

    private FakeSyncServer? Find(string deviceToken)
    {
        lock (_servers)
            return _servers.FirstOrDefault(s => s.DeviceToken == deviceToken);
    }
}

// One company's engine over a temp folder and the fake server; opening it again over the same folder stands for the app starting again.
internal sealed class EngineHarness : IAsyncDisposable
{
    public const string Uid = "company-a";
    public static readonly DateTime Start = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    private readonly List<CompanyBooks> _opened = [];

    public EngineHarness()
    {
        Server = new FakeSyncServer(Uid, SyncKey, Time);
    }

    public TempFolder Temp { get; } = new();
    public ManualTime Time { get; } = new(Start);
    public byte[] VaultKey { get; } = RandomNumberGenerator.GetBytes(32);
    public string SyncKey { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    public FakeSyncServer Server { get; }
    public string Folder => Path.Combine(Temp.Path, "companies", Uid);

    public string OpFolder(string id) => Path.Combine(Folder, "ops", id);

    public bool HoldPhotos { get; set; }

    public TimeSpan PushWatchdog { get; set; } = TimeSpan.FromMinutes(5);

    public CompanyBooks Open()
    {
        var books = new CompanyBooks(Folder, LocalVault.FromKey(VaultKey),
            new CompanyCredentials(Uid, "Company A", Server.DeviceToken, SyncKey, "7"), Server,
            new EngineContext(Time, "1.0.0", "install-1", TimeSpan.FromSeconds(60))
            {
                Random = () => 0.5, HoldPhotos = () => HoldPhotos, PushWatchdog = PushWatchdog
            });
        lock (_opened)
            _opened.Add(books);
        return books;
    }

    public async Task<CompanyBooks> OpenLoadedAsync()
    {
        var books = Open();
        await books.LoadAsync();
        return books;
    }

    // Closes the books as the app does when it ends, then opens them from disk as the next start does.
    public async Task<CompanyBooks> RestartAsync(CompanyBooks books)
    {
        await books.CloseAsync();
        return await OpenLoadedAsync();
    }

    public string Photo(int width = 64, int height = 48) => WriteCameraFile(".jpg", Images.Jpeg(width, height));

    // A photo whose JPEG stays large, since noise doesn't compress.
    public string NoisyPhoto(int width, int height) => WriteCameraFile(".jpg", Images.NoisyJpeg(width, height));

    public string WriteCameraFile(string extension, byte[] bytes)
    {
        var folder = Path.Combine(Temp.Path, "camera");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Guid.NewGuid().ToString("N")[..8] + extension);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        List<CompanyBooks> opened;
        lock (_opened)
            opened = _opened.ToList();
        foreach (var books in opened)
            await books.CloseAsync();
        Temp.Dispose();
    }
}

internal static class Books
{
    public static PhoneSnapshot Make(long revision, string lineage = "lineage-1", DateTime? generatedAt = null, IEnumerable<string>? kinds = null,
        IEnumerable<PhoneOpResult>? results = null, IEnumerable<string>? phoneUids = null, int schema = PhoneSnapshot.CurrentSchema,
        long maxReceiptBytes = 5_000_000, string uid = EngineHarness.Uid, string name = "Company A") => new()
    {
        Schema = schema,
        DesktopVersion = "2.0.28",
        GeneratedAt = generatedAt ?? EngineHarness.Start.AddHours(-1).AddMinutes(revision),
        LineageId = lineage,
        Revision = revision,
        Today = new DateOnly(2026, 12, 1),
        HistoryFrom = new DateOnly(2024, 1, 1),
        Capabilities = new SnapCapabilities { OpKinds = (kinds ?? PhoneOpKinds.All).ToList(), MaxReceiptBytes = maxReceiptBytes },
        Company = new SnapCompany { Uid = uid, Name = name },
        Lists = new SnapLists
        {
            Transactions = (phoneUids ?? []).Select((phoneUid, i) => new SnapTransaction { Id = "t" + i, PhoneUid = phoneUid }).ToList()
        },
        AppliedOps = (results ?? []).ToList()
    };

    public static PhoneOpResult Result(string opId, PhoneOpStatus status, DateTime at, string? code = null, string? message = null) =>
        new() { OpId = opId, Status = status, Code = code, Message = message, At = at };

    public static PhoneOp Expense(IBooks books, decimal total = 12.50m) =>
        books.CreateOp(PhoneOpKinds.ExpenseAdd, new TransactionAddData
        {
            Date = new DateOnly(2026, 11, 30),
            CounterpartyName = "Staples",
            Description = "Paper",
            Subtotal = total,
            Total = total,
            Source = PhoneOpSources.Scan
        });

    public static PhoneOp Trip(IBooks books) =>
        books.CreateOp(PhoneOpKinds.TripAdd, new TripAddData
        {
            Date = new DateOnly(2026, 11, 30),
            WhereTo = "Client office",
            Purpose = "Site visit",
            Distance = 42
        });
}

internal static class Images
{
    public static byte[] Jpeg(int width, int height, SKColor? corner = null)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = corner ?? SKColors.DarkBlue };
        surface.Canvas.DrawRect(0, 0, width / 4f, height / 4f, paint);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 92);
        return data.ToArray();
    }

    public static byte[] NoisyJpeg(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        new Random(width * 31 + height).NextBytes(pixels);
        for (var i = 3; i < pixels.Length; i += 4)
            pixels[i] = 255;

        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        return data.ToArray();
    }

    // Adds an EXIF block saying how the camera was held, as a phone camera writes it.
    public static byte[] WithOrientation(byte[] jpeg, ushort orientation)
    {
        byte[] payload =
        [
            (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
            0x01, 0x00,
            0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)orientation, (byte)(orientation >> 8), 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00
        ];
        var length = payload.Length + 2;
        byte[] segment = [0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. payload];
        return [.. jpeg[..2], .. segment, .. jpeg[2..]];
    }
}
