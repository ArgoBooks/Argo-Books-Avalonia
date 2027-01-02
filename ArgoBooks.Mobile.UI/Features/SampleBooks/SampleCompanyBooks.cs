using System.Reflection;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.SampleBooks;

/// <summary>The time on the sample books: real time moved to the books' own day, so "this month" and "overdue" read as they did when the books were made.</summary>
public sealed class SampleClock(int shiftDays) : IClock
{
    public int ShiftDays { get; } = shiftDays;

    public DateTimeOffset Now => DateTimeOffset.Now.AddDays(ShiftDays);

    public DateTime UtcNow => DateTime.UtcNow.AddDays(ShiftDays);

    /// <summary>The days from today to the books' day, fixed when the sample books are opened.</summary>
    public static int ShiftTo(DateOnly booksDay) => booksDay.DayNumber - DateOnly.FromDateTime(DateTime.Now).DayNumber;
}

/// <summary>The desktop's sample company on this phone alone: what is added is kept here, moves through sending as if a computer took it, and is never sent anywhere.</summary>
public sealed class SampleCompanyBooks : IBooks
{
    public const string Uid = "sample-books";
    public const string PendingFile = "pending.json";
    public const string FilesFolder = "files";

    private const string ResourceName = "ArgoBooks.Mobile.UI.SampleBooks.json";

    private readonly FakeBooks _books;
    private readonly string _folder;
    private readonly TimeSpan _step;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly List<Task> _running = [];
    private readonly HashSet<string> _moving = new(StringComparer.Ordinal);
    private bool _stopped;

    internal SampleCompanyBooks(PhoneSnapshot snapshot, string folder, SampleClock clock, TimeSpan step, IReadOnlyList<PendingItem>? restored = null)
    {
        _folder = folder;
        _step = step;
        Clock = clock;
        _books = new FakeBooks(snapshot, Uid, snapshot.Company.Name, () => clock.UtcNow);
        if (restored is { Count: > 0 })
            _books.SetPending(restored);
        Freshen();
        _books.Changed += OnChanged;
        foreach (var item in _books.Pending)
            Simulate(item.Id);
    }

    public SampleClock Clock { get; }

    public string CompanyUid => Uid;

    public string? DeviceToken => null;

    public string CompanyName => _books.CompanyName;

    public bool IsLoaded => true;

    public PhoneSnapshot? Snapshot => _books.Snapshot;

    public IReadOnlyList<PendingItem> Pending => _books.Pending;

    public SyncStatus Status => _books.Status;

    public event EventHandler? Changed;

    /// <summary>The sample company built into the app.</summary>
    public static PhoneSnapshot LoadSnapshot()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The sample books are missing from the app.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return SyncJson.Deserialize<PhoneSnapshot>(copy.ToArray());
    }

    /// <summary>What this phone added before the app last closed, or nothing when there is no saved list.</summary>
    internal static IReadOnlyList<PendingItem> ReadPending(string folder)
    {
        var path = Path.Combine(folder, PendingFile);
        if (!File.Exists(path))
            return [];
        try
        {
            return SyncJson.Deserialize<List<PendingItem>>(File.ReadAllBytes(path)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            System.Diagnostics.Debug.WriteLine($"The sample books' saved items couldn't be read: {ex.Message}");
            return [];
        }
    }

    public Task LoadAsync(CancellationToken ct = default) => Task.CompletedTask;

    public Task RefreshAsync(CancellationToken ct = default)
    {
        Freshen();
        return Task.CompletedTask;
    }

    /// <summary>Shows the sample books as just updated, so they never look out of date however long they stay open.</summary>
    internal void Freshen()
    {
        var now = Clock.UtcNow;
        _books.SetStatus(new SyncStatus
        {
            Online = true,
            LastRefreshAt = now,
            LastAttemptAt = now,
            SnapshotGeneratedAt = now.AddMinutes(-4),
            BooksUpdatedAt = now.AddMinutes(-4),
            ComputerLastSeenAt = now.AddMinutes(-4),
            ServerQueueCount = 0,
            AsOf = now
        });
    }

    public bool Supports(string kind) => _books.Supports(kind);

    public PhoneOp CreateOp<T>(string kind, T data) => _books.CreateOp(kind, data);

    public PendingItem? FindPending(string id) => _books.FindPending(id);

    public async Task<PendingItem> SaveDraftAsync(IReadOnlyList<string> photoFiles, string kind = PhoneOpKinds.ExpenseAdd,
        string source = PhoneOpSources.Scan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(photoFiles);
        return await _books.SaveDraftAsync(KeepCopies(photoFiles), kind, source, ct).ConfigureAwait(false);
    }

    public async Task<PendingItem> SaveAsync(PhoneOp op, IReadOnlyList<string> attachmentFiles, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(attachmentFiles);
        var item = await _books.SaveAsync(op, KeepCopies(attachmentFiles), ct).ConfigureAwait(false);
        Simulate(item.Id);
        return item;
    }

    public async Task RetryAsync(string id)
    {
        await _books.RetryAsync(id).ConfigureAwait(false);
        Simulate(id);
    }

    public async Task<bool> DiscardAsync(string id)
    {
        var item = _books.FindPending(id);
        if (!await _books.DiscardAsync(id).ConfigureAwait(false))
            return false;
        foreach (var file in item?.Attachments ?? [])
            TryDelete(file);
        return true;
    }

    public Task AcceptOlderCopyAsync() => _books.AcceptOlderCopyAsync();

    public Task KeepNewerCopyAsync() => _books.KeepNewerCopyAsync();

    public Task DismissNoticeAsync() => _books.DismissNoticeAsync();

    /// <summary>Waits until nothing is moving through sending, for tests.</summary>
    internal Task WhenIdleAsync()
    {
        lock (_gate)
            return Task.WhenAll(_running.ToList());
    }

    /// <summary>Stops the pretend sending and saving, before the sample books are deleted.</summary>
    internal async Task StopAsync()
    {
        Task running;
        lock (_gate)
        {
            _stopped = true;
            running = Task.WhenAll(_running.ToList());
        }
        _books.Changed -= OnChanged;
        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await running.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    // Each saved item goes from waiting to sending to sent to in the books, a step at a time, as it would with a computer on the other end.
    private void Simulate(string id)
    {
        lock (_gate)
        {
            if (_stopped || !_moving.Add(id))
                return;
            _running.RemoveAll(t => t.IsCompleted);
            _running.Add(Task.Run(() => SimulateAsync(id, _stop.Token)));
        }
    }

    private async Task SimulateAsync(string id, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var item = _books.FindPending(id);
                if (item is null || Next(item) is not { } next)
                    return;
                await Task.Delay(next == PendingState.Booked ? _step * 2 : _step, ct).ConfigureAwait(false);
                var now = _books.FindPending(id);
                if (now is null || now.State != item.State || now.UpdatedAt != item.UpdatedAt)
                    continue;
                _books.Move(id, next, next == PendingState.Booked ? BookedResult(now) : null);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            lock (_gate)
                _moving.Remove(id);
        }
    }

    private static PendingState? Next(PendingItem item) => item.State switch
    {
        PendingState.Ready when !item.WaitingForComputerUpdate => PendingState.Sending,
        PendingState.Sending => PendingState.Sent,
        PendingState.Sent => PendingState.Booked,
        _ => null
    };

    private PhoneOpResult BookedResult(PendingItem item) => new()
    {
        OpId = item.Id,
        Status = PhoneOpStatus.Booked,
        RecordKind = item.Kind switch
        {
            PhoneOpKinds.ExpenseAdd => PhoneRecordKinds.Expense,
            PhoneOpKinds.RevenueAdd => PhoneRecordKinds.Revenue,
            PhoneOpKinds.TripAdd => PhoneRecordKinds.Trip,
            PhoneOpKinds.PaymentRecord => PhoneRecordKinds.Payment,
            PhoneOpKinds.ReceiptAttach => PhoneRecordKinds.Receipt,
            _ => PhoneRecordKinds.Invoice
        },
        Message = SampleBooksText.Booked(item.Kind),
        At = Clock.UtcNow
    };

    private void OnChanged(object? sender, EventArgs e)
    {
        Save();
        Changed?.Invoke(this, e);
    }

    private void Save()
    {
        lock (_gate)
        {
            if (_stopped)
                return;
            try
            {
                Directory.CreateDirectory(_folder);
                var path = Path.Combine(_folder, PendingFile);
                var temp = path + ".tmp";
                File.WriteAllBytes(temp, SyncJson.Serialize(_books.Pending.ToList()));
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine($"The sample books' items couldn't be saved: {ex.Message}");
            }
        }
    }

    // The photos are copied in, so they last as long as the sample books and are deleted with them.
    private List<string> KeepCopies(IReadOnlyList<string> files)
    {
        var kept = Path.GetFullPath(Path.Combine(_folder, FilesFolder)) + Path.DirectorySeparatorChar;
        var copies = new List<string>(files.Count);
        string? into = null;
        foreach (var file in files)
        {
            if (Path.GetFullPath(file).StartsWith(kept, StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
            {
                copies.Add(file);
                continue;
            }
            into ??= Directory.CreateDirectory(Path.Combine(kept, Guid.NewGuid().ToString("N"))).FullName;
            var copy = Path.Combine(into, $"{copies.Count + 1}-{Path.GetFileName(file)}");
            File.Copy(file, copy, overwrite: true);
            copies.Add(copy);
        }
        return copies;
    }

    private void TryDelete(string file)
    {
        var kept = Path.GetFullPath(Path.Combine(_folder, FilesFolder)) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(file).StartsWith(kept, StringComparison.OrdinalIgnoreCase))
            return;
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"A sample books photo couldn't be removed: {ex.Message}");
        }
    }
}
