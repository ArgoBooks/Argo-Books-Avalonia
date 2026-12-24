using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Shared.Mobile.V2;

// In-memory books for previews, screenshots and view model tests: nothing touches storage or the network.
public sealed class FakeBooks : IBooks
{
    public const string FakeDeviceId = "fake-device";
    public const string FakeAppVersion = "0.0.0-preview";

    private readonly object _gate = new();
    private readonly string _label;
    private PhoneSnapshot? _snapshot;
    private List<PendingItem> _pending = [];
    private SyncStatus _status;

    public FakeBooks(PhoneSnapshot? snapshot, string? companyUid = null, string? label = null)
    {
        _snapshot = snapshot;
        CompanyUid = companyUid ?? (string.IsNullOrEmpty(snapshot?.Company.Uid) ? "fake-company" : snapshot.Company.Uid);
        _label = label ?? snapshot?.Company.Name ?? "Sample company";
        var now = DateTime.UtcNow;
        _status = new SyncStatus
        {
            Online = true,
            LastRefreshAt = now,
            LastAttemptAt = now,
            SnapshotGeneratedAt = snapshot?.GeneratedAt,
            BooksUpdatedAt = snapshot == null ? null : now.AddMinutes(-4),
            ComputerLastSeenAt = snapshot == null ? null : now.AddMinutes(-4),
            ServerQueueCount = 0,
            WaitingForFirstSync = snapshot == null,
            AsOf = now
        };
    }

    // Reads a snapshot fixture written with SyncJson, such as the sample company's.
    public static PhoneSnapshot LoadSnapshot(string jsonPath) => SyncJson.Deserialize<PhoneSnapshot>(File.ReadAllBytes(jsonPath));

    public static FakeBooks FromJsonFile(string jsonPath) => new(LoadSnapshot(jsonPath));

    // How long every call pretends to work, to show progress states.
    public TimeSpan Delay { get; set; }

    // How many times RefreshAsync ran.
    public int RefreshCount { get; private set; }

    // The ids handed to RetryAsync, in order.
    public List<string> Retried { get; } = [];

    public string CompanyUid { get; }

    public string? DeviceToken { get; set; }

    public string CompanyName
    {
        get
        {
            var name = Snapshot?.Company.Name;
            return string.IsNullOrWhiteSpace(name) ? _label : name;
        }
    }

    public bool IsLoaded => true;

    public PhoneSnapshot? Snapshot { get { lock (_gate) return _snapshot; } }

    public IReadOnlyList<PendingItem> Pending { get { lock (_gate) return _pending; } }

    public SyncStatus Status { get { lock (_gate) return _status; } }

    public event EventHandler? Changed;

    public Task LoadAsync(CancellationToken ct = default) => Task.CompletedTask;

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        await PauseAsync(ct).ConfigureAwait(false);
        lock (_gate)
        {
            RefreshCount++;
            var now = DateTime.UtcNow;
            _status = Copy(_status, now, lastRefreshAt: _status.Online ? now : _status.LastRefreshAt);
        }
        RaiseChanged();
    }

    public bool Supports(string kind) => Snapshot?.Capabilities.OpKinds.Contains(kind, StringComparer.Ordinal) == true;

    public PhoneOp CreateOp<T>(string kind, T data)
    {
        var books = Snapshot;
        return PhoneOp.Create(kind, data, FakeDeviceId, FakeAppVersion, books?.Revision ?? 0, books?.LineageId);
    }

    public PendingItem? FindPending(string id)
    {
        lock (_gate)
            return _pending.FirstOrDefault(p => p.Id == id);
    }

    public async Task<PendingItem> SaveDraftAsync(IReadOnlyList<string> photoFiles, string kind = PhoneOpKinds.ExpenseAdd,
        string source = PhoneOpSources.Scan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(photoFiles);
        if (photoFiles.Count == 0)
            throw new ArgumentException("A draft needs at least one photo.", nameof(photoFiles));

        await PauseAsync(ct).ConfigureAwait(false);
        var now = DateTime.UtcNow;
        var item = new PendingItem
        {
            Id = Guid.NewGuid().ToString("N"),
            CompanyUid = CompanyUid,
            Kind = kind,
            State = PendingState.Draft,
            CreatedAt = now,
            UpdatedAt = now,
            Attachments = photoFiles.ToList(),
            Title = PendingDescriber.DraftTitle,
            Source = source
        };
        Put(item);
        return item;
    }

    public async Task<PendingItem> SaveAsync(PhoneOp op, IReadOnlyList<string> attachmentFiles, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(op);
        ArgumentNullException.ThrowIfNull(attachmentFiles);
        if (!PhoneOpKinds.IsKnown(op.Kind))
            throw new ArgumentException($"Unknown op kind '{op.Kind}'.", nameof(op));

        await PauseAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(op.OpId))
            op.OpId = Guid.NewGuid().ToString("N");

        var existing = FindPending(op.OpId);
        if (existing is { CanEdit: false })
            throw new InvalidOperationException("This item is already on its way to your computer and can't be changed.");

        var now = DateTime.UtcNow;
        var (title, amount, date) = PendingDescriber.Describe(op.Kind, op, Snapshot);
        var item = new PendingItem
        {
            Id = op.OpId,
            CompanyUid = CompanyUid,
            Kind = op.Kind,
            State = PendingState.Ready,
            CreatedAt = existing?.CreatedAt ?? now,
            UpdatedAt = now,
            Op = op,
            Attachments = attachmentFiles.ToList(),
            Title = title,
            Amount = amount,
            Date = date,
            Source = existing?.Source,
            WaitingForComputerUpdate = !Supports(op.Kind)
        };
        Put(item);
        return item;
    }

    public async Task RetryAsync(string id)
    {
        await PauseAsync(CancellationToken.None).ConfigureAwait(false);
        lock (_gate)
            Retried.Add(id);

        var item = FindPending(id);
        if (item is { CanRetry: true })
            Move(id, PendingState.Ready);
    }

    public async Task<bool> DiscardAsync(string id)
    {
        await PauseAsync(CancellationToken.None).ConfigureAwait(false);
        lock (_gate)
        {
            var item = _pending.FirstOrDefault(p => p.Id == id);
            if (item is not { CanDiscard: true })
                return false;
            _pending = _pending.Where(p => p.Id != id).ToList();
        }
        RaiseChanged();
        return true;
    }

    public int NewerCopiesKept { get; private set; }

    public Task KeepNewerCopyAsync()
    {
        lock (_gate)
        {
            NewerCopiesKept++;
            _status = Copy(_status, DateTime.UtcNow, olderCopy: false);
        }
        RaiseChanged();
        return Task.CompletedTask;
    }

    public Task AcceptOlderCopyAsync()
    {
        lock (_gate)
            _status = Copy(_status, DateTime.UtcNow, olderCopy: false);
        RaiseChanged();
        return Task.CompletedTask;
    }

    public Task DismissNoticeAsync()
    {
        lock (_gate)
            _status = Copy(_status, DateTime.UtcNow, copyReplaced: false);
        RaiseChanged();
        return Task.CompletedTask;
    }

    // Replaces the books shown.
    public void SetSnapshot(PhoneSnapshot? snapshot)
    {
        lock (_gate)
            _snapshot = snapshot;
        RaiseChanged();
    }

    // Replaces the status, to show offline, stale, revoked and the other states.
    public void SetStatus(SyncStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        lock (_gate)
            _status = status;
        RaiseChanged();
    }

    public void SetPending(IEnumerable<PendingItem> items)
    {
        lock (_gate)
            _pending = items.OrderByDescending(p => p.CreatedAt).ToList();
        RaiseChanged();
    }

    // Adds an item, or replaces the one with its id.
    public void Put(PendingItem item)
    {
        lock (_gate)
            _pending = _pending.Where(p => p.Id != item.Id).Append(item).OrderByDescending(p => p.CreatedAt).ToList();
        RaiseChanged();
    }

    // Moves an item to another state, as the real engine does when the server or the computer answers.
    public void Move(string id, PendingState state, PhoneOpResult? result = null, string? error = null)
    {
        var item = FindPending(id) ?? throw new ArgumentException($"No item '{id}'.", nameof(id));
        var now = DateTime.UtcNow;
        Put(new PendingItem
        {
            Id = item.Id,
            CompanyUid = item.CompanyUid,
            Kind = item.Kind,
            State = state,
            CreatedAt = item.CreatedAt,
            UpdatedAt = now,
            LastAttemptAt = state is PendingState.Sending or PendingState.Sent ? now : item.LastAttemptAt,
            Attempts = item.Attempts,
            SentAt = state == PendingState.Sent ? now : item.SentAt,
            BookedAt = state == PendingState.Booked ? now : item.BookedAt,
            Code = result?.Code ?? (state is PendingState.Rejected or PendingState.Held ? item.Code : null),
            Error = error ?? result?.Message,
            Op = item.Op,
            Attachments = item.Attachments,
            Result = result ?? item.Result,
            Title = item.Title,
            Amount = item.Amount,
            Date = item.Date,
            Source = item.Source,
            WaitingForComputerUpdate = state == PendingState.Ready && item.WaitingForComputerUpdate
        });
    }

    // Fills the list with one item in every state, named from the books, for previews and screenshots.
    public FakeBooks WithSamplePending()
    {
        var books = Snapshot;
        var supplier = books?.Lists.Suppliers.FirstOrDefault();
        var customer = books?.Lists.Customers.FirstOrDefault();
        var invoice = books?.Lists.Invoices.FirstOrDefault(i => i.IsOpen) ?? books?.Lists.Invoices.FirstOrDefault();
        var today = books?.Today ?? DateOnly.FromDateTime(DateTime.Today);
        var now = DateTime.UtcNow;

        var items = new List<PendingItem>
        {
            Sample(null, PhoneOpKinds.ExpenseAdd, PendingState.Draft, now.AddMinutes(-3), source: PhoneOpSources.Scan),
            Sample(CreateOp(PhoneOpKinds.ExpenseAdd, new TransactionAddData
            {
                Date = today, CounterpartyId = supplier?.Id, CounterpartyName = supplier?.Name ?? "Staples",
                Description = "Office supplies", Subtotal = 37.66m, Tax = 4.52m, Total = 42.18m,
                PaymentMethod = "CreditCard", Source = PhoneOpSources.Scan
            }), PhoneOpKinds.ExpenseAdd, PendingState.Ready, now.AddMinutes(-10), source: PhoneOpSources.Scan),
            Sample(CreateOp(PhoneOpKinds.RevenueAdd, new TransactionAddData
            {
                Date = today.AddDays(-1), CounterpartyId = customer?.Id, CounterpartyName = customer?.Name ?? "Walk-in customer",
                Description = "Consulting", Subtotal = 350m, Total = 350m, PaymentMethod = "BankTransfer", Source = PhoneOpSources.Manual
            }), PhoneOpKinds.RevenueAdd, PendingState.Sent, now.AddHours(-2), source: PhoneOpSources.Manual),
            Sample(CreateOp(PhoneOpKinds.ExpenseAdd, new TransactionAddData
            {
                Date = today.AddDays(-2), CounterpartyName = "Shell", Description = "Fuel", Subtotal = 61.90m, Tax = 3.10m,
                Total = 65.00m, PaymentMethod = "DebitCard", Source = PhoneOpSources.Scan
            }), PhoneOpKinds.ExpenseAdd, PendingState.Booked, now.AddDays(-2), source: PhoneOpSources.Scan,
                result: new PhoneOpResult { Status = PhoneOpStatus.Booked, RecordKind = PhoneRecordKinds.Expense, Message = "Added to your expenses.", At = now.AddDays(-2) }),
            Sample(CreateOp(PhoneOpKinds.PaymentRecord, new PaymentRecordData
            {
                InvoiceId = invoice?.Id ?? "inv-1", Date = today, Amount = (invoice?.OriginalBalance ?? 120m) + 50m, PaymentMethod = "BankTransfer"
            }), PhoneOpKinds.PaymentRecord, PendingState.Rejected, now.AddHours(-5),
                result: new PhoneOpResult { Status = PhoneOpStatus.Rejected, Code = PhoneOpCodes.Overpayment, Message = "The payment is more than what is left to pay on this invoice.", At = now.AddHours(-4) }),
            Sample(CreateOp(PhoneOpKinds.InvoiceCreate, new InvoiceCreateData
            {
                CustomerId = customer?.Id, IssueDate = today, DueDate = today.AddDays(30), Send = true,
                Lines = [new PhoneLine { Description = "Website design", Quantity = 1, UnitPrice = 1200m }],
                PhoneEstimate = new PhoneEstimate { Subtotal = 1200m, Tax = 156m, Total = 1356m }
            }), PhoneOpKinds.InvoiceCreate, PendingState.Held, now.AddDays(-1),
                result: new PhoneOpResult { Status = PhoneOpStatus.Held, Code = PhoneOpCodes.UnsupportedKind, Message = "Your computer needs a newer version of Argo Books to add this.", At = now.AddDays(-1) }),
            Sample(CreateOp(PhoneOpKinds.TripAdd, new TripAddData
            {
                Date = today, WhereTo = "Client site", Purpose = "Site visit", Distance = 42.5m
            }), PhoneOpKinds.TripAdd, PendingState.Ready, now.AddMinutes(-30))
        };
        SetPending(items);
        return this;
    }

    private PendingItem Sample(PhoneOp? op, string kind, PendingState state, DateTime createdAt, string? source = null, PhoneOpResult? result = null)
    {
        var (title, amount, date) = PendingDescriber.Describe(kind, op, Snapshot);
        if (op != null)
        {
            op.CreatedAt = createdAt;
            if (result != null)
                result.OpId = op.OpId;
        }

        return new PendingItem
        {
            Id = op?.OpId ?? Guid.NewGuid().ToString("N"),
            CompanyUid = CompanyUid,
            Kind = kind,
            State = state,
            CreatedAt = createdAt,
            UpdatedAt = createdAt,
            LastAttemptAt = state is PendingState.Sent or PendingState.Booked or PendingState.Rejected or PendingState.Held ? createdAt : null,
            SentAt = state is PendingState.Sent or PendingState.Booked or PendingState.Rejected or PendingState.Held ? createdAt : null,
            BookedAt = state == PendingState.Booked ? result?.At : null,
            Code = result?.Status is PhoneOpStatus.Rejected or PhoneOpStatus.Held ? result.Code : null,
            Error = result?.Status is PhoneOpStatus.Rejected or PhoneOpStatus.Held ? result.Message : null,
            Op = op,
            Result = result,
            Title = title,
            Amount = amount,
            Date = date,
            Source = source,
            WaitingForComputerUpdate = state == PendingState.Ready && !Supports(kind)
        };
    }

    private async Task PauseAsync(CancellationToken ct)
    {
        if (Delay > TimeSpan.Zero)
            await Task.Delay(Delay, ct).ConfigureAwait(false);
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private static SyncStatus Copy(SyncStatus s, DateTime now, DateTime? lastRefreshAt = null, bool? olderCopy = null, bool? copyReplaced = null) => new()
    {
        Online = s.Online,
        Refreshing = s.Refreshing,
        Sending = s.Sending,
        LastRefreshAt = lastRefreshAt ?? s.LastRefreshAt,
        LastAttemptAt = now,
        SnapshotGeneratedAt = s.SnapshotGeneratedAt,
        BooksUpdatedAt = s.BooksUpdatedAt,
        ComputerLastSeenAt = s.ComputerLastSeenAt,
        ServerQueueCount = s.ServerQueueCount,
        OlderCopy = olderCopy ?? s.OlderCopy,
        OlderCopyGeneratedAt = olderCopy == false ? null : s.OlderCopyGeneratedAt,
        CopyReplaced = copyReplaced ?? s.CopyReplaced,
        Revoked = s.Revoked,
        AppNeedsUpdate = s.AppNeedsUpdate,
        ComputerNeedsUpdate = s.ComputerNeedsUpdate,
        KindsNeedingUpdate = s.KindsNeedingUpdate,
        Stale = s.Stale,
        WaitingForFirstSync = s.WaitingForFirstSync,
        Problem = s.Problem,
        AsOf = now
    };
}
