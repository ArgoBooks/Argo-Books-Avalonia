using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Shared.Mobile.V2.Engine;
using ArgoBooks.Shared.Mobile.V2.Storage;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Shared.Localization;

namespace ArgoBooks.Shared.Mobile.V2;

// One paired company on this phone: its cached books, the items made for it and its sync runs, all disk and network work off the UI thread.
internal sealed class CompanyBooks : IBooks
{
    public static readonly TimeSpan BookedKeptFor = TimeSpan.FromDays(30);
    public static readonly TimeSpan StillWaitingAfter = TimeSpan.FromDays(7);

    // A second DEVICE_REVOKED counts only this long after the first, so two runs a moment apart can't unpair the phone over one hiccup.
    public static readonly TimeSpan RevokedStrikeGap = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan FetchBackoffBase = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SendBackoffBase = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan BackoffCap = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ItemWaitBase = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ItemWaitCap = TimeSpan.FromHours(1);

    // A page that can't be opened is tried this many times, in case the phone was short of memory, before the user is asked to fix it.
    private const int UnreadablePageTries = 3;

    // The JSON around the ciphertext in a push body, which the server's size limit counts too.
    private const int PushOverheadBytes = 128;

    private static readonly HashSet<string> ReceiptKinds = new(StringComparer.Ordinal)
        { PhoneOpKinds.ExpenseAdd, PhoneOpKinds.RevenueAdd, PhoneOpKinds.ReceiptAttach };

    private static readonly IReadOnlySet<string> NoKinds = new HashSet<string>();

    private readonly IMobileSyncTransport _transport;
    private readonly EngineContext _engine;
    private readonly SnapshotCache _cache;
    private readonly OpStore _store;
    private readonly string _statePath;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly RunGate _gate;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _loadSync = new();
    private readonly Backoff _fetchBackoff = new(FetchBackoffBase, BackoffCap);
    private readonly Backoff _sendBackoff = new(SendBackoffBase, BackoffCap);
    private readonly Dictionary<string, OpRecord> _records = new(StringComparer.Ordinal);

    private volatile CompanyCredentials _credentials;
    private Task? _loadTask;
    private CompanySyncState _state = new();
    private CachedBooks? _shown;
    private bool _online = true;
    private bool _refreshing;
    private bool _sendingNow;
    private DateTime? _lastFetchAt;
    private volatile bool _closed;
    private volatile bool _removed;

    private volatile PhoneSnapshot? _snapshot;
    private volatile IReadOnlyList<PendingItem> _pending = [];
    private volatile SyncStatus _status;
    private volatile IReadOnlySet<string> _kinds = NoKinds;
    private volatile bool _loaded;

    internal CompanyBooks(string folder, LocalVault vault, CompanyCredentials credentials, IMobileSyncTransport transport, EngineContext engine)
    {
        Folder = folder;
        CompanyUid = credentials.CompanyUid;
        _credentials = credentials;
        _transport = transport;
        _engine = engine;
        _cache = new SnapshotCache(folder, vault, credentials.CompanyUid);
        _store = new OpStore(Path.Combine(folder, "ops"), vault, credentials.CompanyUid);
        _statePath = Path.Combine(folder, "state.json");
        _gate = new RunGate(RunAsync);
        _status = new SyncStatus { Online = true, WaitingForFirstSync = true, AsOf = Now };
    }

    public string CompanyUid { get; }

    public string? DeviceToken => _credentials.IsComplete ? _credentials.DeviceToken : null;

    public string CompanyName
    {
        get
        {
            var name = _snapshot?.Company.Name;
            if (!string.IsNullOrWhiteSpace(name))
                return name;
            var label = _credentials.Label;
            return string.IsNullOrWhiteSpace(label) ? SharedText.Translate("Your company") : label;
        }
    }

    public bool IsLoaded => _loaded;

    public PhoneSnapshot? Snapshot => _snapshot;

    public IReadOnlyList<PendingItem> Pending => _pending;

    public SyncStatus Status => _status;

    public event EventHandler? Changed;

    internal string Folder { get; }

    internal CompanyCredentials Credentials => _credentials;

    // Items the computer hasn't settled yet, which keep this company in the minute timer even when another one is shown.
    internal bool HasUnfinishedWork => _unfinished;

    private volatile bool _unfinished;

    private DateTime Now => _engine.Time.GetUtcNow().UtcDateTime;

    public Task LoadAsync(CancellationToken ct = default)
    {
        Task task;
        lock (_loadSync)
        {
            if (_loadTask == null || _loadTask.IsFaulted)
                _loadTask = Task.Run(LoadCoreAsync);
            task = _loadTask;
        }

        return task.WaitAsync(ct);
    }

    public Task RefreshAsync(CancellationToken ct = default) => RequestRun(RunRequest.Everything).WaitAsync(ct);

    public bool Supports(string kind) => _kinds.Contains(kind);

    public PhoneOp CreateOp<T>(string kind, T data)
    {
        var books = _snapshot;
        return PhoneOp.Create(kind, data, _engine.InstallId, _engine.AppVersion, books?.Revision ?? 0, books?.LineageId);
    }

    public PendingItem? FindPending(string id) => _pending.FirstOrDefault(p => p.Id == id);

    public Task<PendingItem> SaveDraftAsync(IReadOnlyList<string> photoFiles, string kind = PhoneOpKinds.ExpenseAdd,
        string source = PhoneOpSources.Scan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(photoFiles);
        if (photoFiles.Count == 0)
            throw new ArgumentException("A draft needs at least one photo.", nameof(photoFiles));
        if (!PhoneOpKinds.IsKnown(kind))
            throw new ArgumentException($"Unknown op kind '{kind}'.", nameof(kind));
        ThrowIfClosed();

        return Task.Run(async () =>
        {
            foreach (var file in photoFiles)
            {
                if (!File.Exists(file))
                    throw new FileNotFoundException("The photo to save isn't there.", file);
            }

            await LoadAsync(ct).ConfigureAwait(false);
            var id = await MutateAsync(() =>
            {
                ThrowIfClosed();
                var now = Now;
                var files = photoFiles.Select(path => (Name: OpStore.NewAttachmentName(path), Source: path)).ToList();
                var record = new OpRecord
                {
                    Id = NewId(),
                    CompanyUid = CompanyUid,
                    Kind = kind,
                    State = PendingState.Draft,
                    CreatedAt = now,
                    UpdatedAt = now,
                    Title = PendingDescriber.DraftTitle,
                    Source = source,
                    Attachments = files.Select(f => new OpAttachment { File = f.Name, MimeType = OpStore.MimeTypeOf(f.Name) }).ToList()
                };

                // Copied with a flush and a rename before this returns, so clearing the scanner's cache can't take the photos.
                _store.Create(record, files.Select(f => (f.Name, (Action<string>)(target => AtomicFile.Copy(f.Source, target)))).ToList());
                _records[record.Id] = record;
                return record.Id;
            }).ConfigureAwait(false);
            return FindPending(id)!;
        }, CancellationToken.None);
    }

    public Task<PendingItem> SaveAsync(PhoneOp op, IReadOnlyList<string> attachmentFiles, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(op);
        ArgumentNullException.ThrowIfNull(attachmentFiles);
        if (!PhoneOpKinds.IsKnown(op.Kind))
            throw new ArgumentException($"Unknown op kind '{op.Kind}'.", nameof(op));
        if (op.Data.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("The op has no data.", nameof(op));
        if (string.IsNullOrEmpty(op.OpId))
            op.OpId = NewId();
        if (!OpStore.IsValidId(op.OpId))
            throw new ArgumentException("An op id is 1 to 64 letters, digits or dashes.", nameof(op));
        if (attachmentFiles.Count > 0 && !ReceiptKinds.Contains(op.Kind))
            throw new ArgumentException($"A {op.Kind} op takes no photos.", nameof(attachmentFiles));
        var pdfs = attachmentFiles.Count(ReceiptPreparer.IsPdf);
        if (pdfs > 1 || (pdfs == 1 && attachmentFiles.Count > 1))
            throw new ArgumentException("Attach one PDF on its own, or photos only.", nameof(attachmentFiles));
        ThrowIfClosed();

        return Task.Run(async () =>
        {
            var (stored, embedded) = SplitReceipt(op);
            if (embedded != null && attachmentFiles.Count > 0)
                throw new ArgumentException("Pass the receipt as a file or inside the op, not both.", nameof(op));
            if (op.Kind == PhoneOpKinds.ReceiptAttach && embedded == null && attachmentFiles.Count == 0)
                throw new ArgumentException("A receipt needs a photo or a PDF.", nameof(attachmentFiles));

            await LoadAsync(ct).ConfigureAwait(false);
            var id = await MutateAsync(() => SaveLocked(stored, attachmentFiles, embedded)).ConfigureAwait(false);
            var saved = FindPending(id)!;
            _ = RequestRun(RunRequest.SendNow);
            return saved;
        }, CancellationToken.None);
    }

    public Task RetryAsync(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return Task.Run(async () =>
        {
            if (_closed)
                return;
            await LoadAsync().ConfigureAwait(false);
            var changed = await MutateAsync(() => RetryLocked(id)).ConfigureAwait(false);
            if (changed)
                _ = RequestRun(RunRequest.Everything);
        });
    }

    public Task<bool> DiscardAsync(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return Task.Run(async () =>
        {
            if (_closed)
                return false;
            await LoadAsync().ConfigureAwait(false);
            return await MutateAsync(() =>
            {
                if (!_records.TryGetValue(id, out var record))
                    return false;
                var allowed = record.State is PendingState.Draft or PendingState.Ready or PendingState.Rejected or PendingState.Held
                    or PendingState.Booked || (record.State == PendingState.Sent && record.StillWaiting);
                if (!allowed)
                    return false;

                // A refused item is already set aside by the computer, and a booked one stays in the books, so only the rest need a cancel.
                var cancel = record.Kind != PhoneOpKinds.OpCancel && ComputerTakesReplacements && record.Op != null
                             && record.State is not (PendingState.Rejected or PendingState.Booked) && MayHaveReachedComputer(record);
                if (cancel)
                    QueueCancelLocked(record);
                _store.Delete(id);
                _records.Remove(id);
                if (cancel)
                    _ = RequestRun(RunRequest.SendNow);
                return true;
            }).ConfigureAwait(false);
        });
    }

    public Task KeepNewerCopyAsync() => Task.Run(async () =>
    {
        if (_closed)
            return;
        await LoadAsync().ConfigureAwait(false);
        await MutateAsync(() =>
        {
            if (_closed || _state.OlderCopy == null)
                return;
            _cache.DeleteOlder();
            _state.OlderCopy = null;
            // The computer still offers the same older copy, so it is remembered as one not to take again.
            if (_state.KnownCopy == KnownCopy.SetAside)
                MarkKnownUnusableLocked(_state.KnownUpdatedAt, _credentials);
            SaveStateLocked();
        }).ConfigureAwait(false);
    });

    public Task AcceptOlderCopyAsync() => Task.Run(async () =>
    {
        if (_closed)
            return;
        await LoadAsync().ConfigureAwait(false);
        await MutateAsync(() =>
        {
            if (_closed || _state.OlderCopy == null)
                return;

            CachedBooks? older;
            try
            {
                older = _cache.LoadOlder();
            }
            catch (CacheUnreadableException)
            {
                older = null;
            }

            if (older == null)
            {
                _cache.DeleteOlder();
                _state.OlderCopy = null;
                SaveStateLocked();
                return;
            }

            _cache.PromoteOlder();
            _shown = older;
            _state.OlderCopy = null;
            if (_state.KnownCopy == KnownCopy.SetAside)
                _state.KnownCopy = KnownCopy.Shown;
            var now = Now;
            ReconcileLocked(older.Snapshot, now);
            UpdateStillWaitingLocked(now);
            SaveStateLocked();
        }).ConfigureAwait(false);
    });

    public Task DismissNoticeAsync() => Task.Run(async () =>
    {
        if (_closed)
            return;
        await LoadAsync().ConfigureAwait(false);
        await MutateAsync(() =>
        {
            _state.CopyReplacedAt = null;
            SaveStateLocked();
        }).ConfigureAwait(false);
    });

    internal Task RequestRun(RunRequest request) => _closed ? Task.CompletedTask : _gate.Request(request);

    // Pairing again replaces the token and key, clears the revoked state and lets the waiting items go.
    internal Task UpdateCredentialsAsync(CompanyCredentials credentials) => Task.Run(() => MutateAsync(() =>
    {
        _credentials = credentials;
        AuthenticatedLocked();
        _state.KeyMismatch = false;
        _state.Problem = null;
        _fetchBackoff.Succeeded();
        _sendBackoff.Succeeded();
        SaveStateLocked();
    }));

    // The phone lost its connection; regaining it is handled by the run the hub starts.
    internal void ReportOffline() => _ = Task.Run(() => MutateAsync(() => { _online = false; }));

    // Stops new runs and waits a little for the one going; a company being removed writes nothing more, so its folder stays gone.
    internal async Task CloseAsync(bool removing = false)
    {
        if (removing)
            _removed = true;
        _closed = true;
        await _lifetime.CancelAsync().ConfigureAwait(false);
        try
        {
            await _gate.WhenIdle().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
        }

        // Lets a change already holding the lock finish before the caller removes the files.
        await _lock.WaitAsync().ConfigureAwait(false);
        _lock.Release();
    }

    // Waits for the current and any queued run, for tests and the background runner.
    internal Task WhenIdleAsync() => _gate.WhenIdle();

    private async Task LoadCoreAsync()
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_removed)
                return;
            Directory.CreateDirectory(Folder);
            AtomicFile.DeleteTemps(Folder);
            var now = Now;
            _state = CompanySyncState.Load(_statePath);

            try
            {
                _shown = _cache.LoadCurrent(out _);
            }
            catch (CacheUnreadableException)
            {
                // Neither saved copy opens, so the next refresh fetches the books whole.
                _shown = null;
            }

            if (_state.OlderCopy != null && !_cache.HasOlder)
                _state.OlderCopy = null;

            _records.Clear();
            foreach (var record in _store.LoadAll(now))
            {
                // A send the app was killed during is sent again; the computer books an op id once.
                if (record.State == PendingState.Sending)
                    record.State = PendingState.Ready;
                _records[record.Id] = record;
            }

            // Catches up items whose writes a crash cut off after the books that settle them were saved.
            if (_shown != null)
                ReconcileLocked(_shown.Snapshot, now);
            if (_state.OlderCopy != null)
            {
                try
                {
                    if (_cache.LoadOlder() is { } older)
                        ReconcileLocked(older.Snapshot, now);
                }
                catch (CacheUnreadableException)
                {
                    _cache.DeleteOlder();
                    _state.OlderCopy = null;
                }
            }

            UpdateStillWaitingLocked(now);
            CleanUpBookedLocked(now);
            _loaded = true;
            PublishLocked();
        }
        finally
        {
            _lock.Release();
        }

        RaiseChanged();
    }

    private async Task RunAsync(RunRequest request)
    {
        var ct = _lifetime.Token;
        if (ct.IsCancellationRequested)
            return;

        try
        {
            await LoadAsync(ct).ConfigureAwait(false);
            var run = new RunState(_credentials);
            if (!run.Credentials.IsComplete)
            {
                await MutateAsync(() => { }, ct).ConfigureAwait(false);
                return;
            }

            var known = await MutateAsync(() => ShouldFetchLocked(request) ? StartFetchLocked(run) : null, ct).ConfigureAwait(false);
            if (run.Fetching)
                await FetchAsync(run, known, ct).ConfigureAwait(false);
            else
                run.FetchOk = await ReadAsync(() => _fetchBackoff.Failures == 0, ct).ConfigureAwait(false);

            if (await ReadAsync(() => ShouldSendLocked(request, run), ct).ConfigureAwait(false))
                await SendWaitingAsync(run, request.ForceSend, ct).ConfigureAwait(false);

            await MutateAsync(() =>
            {
                var now = Now;
                UpdateStillWaitingLocked(now);
                CleanUpBookedLocked(now);
                SaveStateLocked();
            }, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            await MutateAsync(() => { _state.Problem = EngineText.Interrupted; }).ConfigureAwait(false);
        }
        finally
        {
            await MutateAsync(() =>
            {
                _refreshing = false;
                _sendingNow = false;
            }).ConfigureAwait(false);
        }
    }

    private bool ShouldFetchLocked(RunRequest request)
    {
        var now = Now;
        if (_state.Revoked && !request.ForceFetch)
            return false;
        if (_fetchBackoff.IsWaiting(now, request.ForceFetch))
            return false;
        // Between timer ticks a save sends without asking for the books again.
        return request.ForceFetch || _fetchBackoff.Failures > 0 || _lastFetchAt is not { } last || now - last >= _engine.RefreshInterval / 2;
    }

    private string? StartFetchLocked(RunState run)
    {
        var now = Now;
        run.Fetching = true;
        _refreshing = true;
        _lastFetchAt = now;
        _state.LastAttemptAt = now;
        return KnownToSendLocked(run.Credentials);
    }

    // known_updated_at goes only while the copy it names is still on the phone, or still unusable for the same app and key.
    private string? KnownToSendLocked(CompanyCredentials credentials)
    {
        var known = _state.KnownUpdatedAt;
        if (string.IsNullOrEmpty(known))
            return null;

        return _state.KnownCopy switch
        {
            KnownCopy.Shown => _shown?.UpdatedAt == known ? known : null,
            KnownCopy.SetAside => _state.OlderCopy != null && _cache.HasOlder ? known : null,
            _ => _state.KnownAppVersion == _engine.AppVersion && _state.KnownKeyId != null && _state.KnownKeyId == credentials.KeyId
                ? known
                : null
        };
    }

    private async Task FetchAsync(RunState run, string? known, CancellationToken ct)
    {
        var answer = await _transport.GetSnapshotAsync(run.Credentials.DeviceToken, known, ct).ConfigureAwait(false);

        // Decrypting and parsing a big company's books takes a moment, so it happens before taking the lock.
        IncomingBooks? incoming = null;
        if (answer.Kind == SyncAnswerKind.Ok && !answer.Unchanged && !string.IsNullOrEmpty(answer.Ciphertext))
            incoming = SnapshotDecoder.Decode(answer.Ciphertext, run.Credentials.SyncKeyBase64, CompanyUid);

        await MutateAsync(() => HandleSnapshotAnswerLocked(answer, incoming, run, Now), CancellationToken.None).ConfigureAwait(false);
    }

    private void HandleSnapshotAnswerLocked(SnapshotAnswer answer, IncomingBooks? incoming, RunState run, DateTime now)
    {
        _refreshing = false;
        if (answer.ServerNowUtc is { } serverNow)
            _state.ClockOffsetSeconds = (serverNow - now).TotalSeconds;
        if (answer.QueueCount is { } queued)
            _state.QueueCount = queued;
        if (answer.Kind is SyncAnswerKind.Ok or SyncAnswerKind.NotFound)
        {
            _state.ReceiverKnown = answer.ReceiverKnown;
            _state.ReceiverComputer = answer.ReceiverLabel is { } label
                ? PhoneReceiverLabel.Open(label, run.Credentials.SyncKeyBase64, CompanyUid)?.ComputerName
                : null;
            _state.ReceiverLastPullAtUtc = answer.ReceiverLastPullAtUtc;
        }

        switch (answer.Kind)
        {
            case SyncAnswerKind.Ok:
                OnAuthenticatedAnswerLocked(now);
                _fetchBackoff.Succeeded();
                run.FetchOk = true;
                _state.NoSnapshotOnServer = false;
                if (answer.UpdatedAtUtc is { } updated)
                    _state.ServerUpdatedAtUtc = updated;
                if (incoming != null)
                    ApplyIncomingLocked(incoming, answer, run, now);
                break;

            case SyncAnswerKind.NotFound when answer.NoSnapshot:
                // The server knows this phone but holds no books, such as before the computer's first upload; the cached copy stays.
                OnAuthenticatedAnswerLocked(now);
                _fetchBackoff.Succeeded();
                run.FetchOk = true;
                _state.NoSnapshotOnServer = true;
                _state.KnownUpdatedAt = null;
                break;

            case SyncAnswerKind.Unreachable:
                _online = false;
                _fetchBackoff.Failed(now, answer.RetryAfter, _engine.Random());
                _state.Problem = EngineText.Offline;
                break;

            case SyncAnswerKind.BadAnswer:
                // A captive Wi-Fi page answers 200 with HTML, so this is treated as having no connection.
                _online = false;
                _fetchBackoff.Failed(now, answer.RetryAfter, _engine.Random());
                _state.Problem = EngineText.NotReachingServer;
                break;

            case SyncAnswerKind.RateLimited or SyncAnswerKind.ServerError:
                _online = true;
                _fetchBackoff.Failed(now, answer.RetryAfter, _engine.Random());
                _state.Problem = EngineText.ServerBusy;
                break;

            case SyncAnswerKind.Revoked:
                _online = true;
                StrikeLocked(run, now);
                _fetchBackoff.Failed(now, answer.RetryAfter, _engine.Random());
                _state.Problem = _state.Revoked ? null : EngineText.NotChecked;
                break;

            default:
                _online = true;
                _fetchBackoff.Failed(now, answer.RetryAfter, _engine.Random());
                _state.Problem = EngineText.ServerUnexpected;
                break;
        }

        SaveStateLocked();
    }

    private void ApplyIncomingLocked(IncomingBooks incoming, SnapshotAnswer answer, RunState run, DateTime now)
    {
        switch (incoming.Kind)
        {
            case IncomingKind.FromOldComputer:
                _state.ComputerTooOld = true;
                _state.AppTooOld = false;
                _state.KeyMismatch = false;
                _state.LatestCopyProblem = null;
                MarkKnownUnusableLocked(answer.UpdatedAt, run.Credentials);
                return;

            case IncomingKind.OtherKey:
                _state.KeyMismatch = true;
                MarkKnownUnusableLocked(answer.UpdatedAt, run.Credentials);
                return;

            case IncomingKind.NewerSchema:
                _state.AppTooOld = true;
                _state.ComputerTooOld = false;
                _state.KeyMismatch = false;
                // Ops the phone makes are still ones the computer takes, so its capabilities keep sending going.
                if (incoming.Capabilities != null)
                    _state.Computer = ComputerInfoFrom(incoming.Capabilities, _state.Computer?.Schema ?? 0, _state.Computer?.DesktopVersion);
                MarkKnownUnusableLocked(answer.UpdatedAt, run.Credentials);
                return;

            case IncomingKind.Unreadable:
                _state.LatestCopyProblem = EngineText.LatestCopyUnreadable;
                MarkKnownUnusableLocked(answer.UpdatedAt, run.Credentials);
                return;
        }

        var books = incoming.Snapshot!;
        _state.ComputerTooOld = false;
        _state.AppTooOld = false;
        _state.KeyMismatch = false;
        _state.LatestCopyProblem = null;
        _state.Computer = ComputerInfoFrom(books.Capabilities, books.Schema, books.DesktopVersion);

        var header = new CacheHeader { UpdatedAt = answer.UpdatedAt, UpdatedAtUtc = answer.UpdatedAtUtc, ReceivedAt = now };
        var shown = _shown?.Snapshot;
        var placement = shown == null ? Placement.Show
            : !string.Equals(books.LineageId, shown.LineageId, StringComparison.Ordinal) ? Placement.Replace
            : books.Revision > shown.Revision ? Placement.Show
            : books.Revision == shown.Revision ? books.GeneratedAt >= shown.GeneratedAt ? Placement.Show : Placement.Ignore
            : Placement.SetAside;

        switch (placement)
        {
            case Placement.Show or Placement.Replace:
                var saved = TrySaveLocked(() => _cache.SaveCurrent(incoming.Json, header));
                if (placement == Placement.Replace)
                    _state.CopyReplacedAt = now;
                _cache.DeleteOlder();
                _state.OlderCopy = null;
                _shown = new CachedBooks { Snapshot = books, UpdatedAt = answer.UpdatedAt, UpdatedAtUtc = answer.UpdatedAtUtc, ReceivedAt = now };
                if (saved)
                {
                    _state.KnownUpdatedAt = answer.UpdatedAt;
                    _state.KnownCopy = KnownCopy.Shown;
                }
                else
                {
                    _state.KnownUpdatedAt = null;
                }
                break;

            case Placement.SetAside:
                // An older revision of the same file stays aside until the user picks it, so a stale copy never quietly replaces newer books.
                if (TrySaveLocked(() => _cache.SaveOlder(incoming.Json, header)))
                {
                    _state.OlderCopy = new OlderCopyInfo { LineageId = books.LineageId, Revision = books.Revision, GeneratedAt = books.GeneratedAt };
                    _state.KnownUpdatedAt = answer.UpdatedAt;
                    _state.KnownCopy = KnownCopy.SetAside;
                }
                else
                {
                    _state.KnownUpdatedAt = null;
                }
                break;

            default:
                MarkKnownUnusableLocked(answer.UpdatedAt, run.Credentials);
                break;
        }

        // Results in any genuine copy are facts about the ops, whichever copy is shown.
        ReconcileLocked(books, now);
        UpdateStillWaitingLocked(now);
    }

    private enum Placement
    {
        Show,
        Replace,
        SetAside,
        Ignore
    }

    private void MarkKnownUnusableLocked(string? updatedAt, CompanyCredentials credentials)
    {
        _state.KnownUpdatedAt = updatedAt;
        _state.KnownCopy = KnownCopy.Unusable;
        _state.KnownAppVersion = _engine.AppVersion;
        _state.KnownKeyId = credentials.KeyId;
    }

    private static ComputerInfo ComputerInfoFrom(SnapCapabilities capabilities, int schema, string? desktopVersion) => new()
    {
        Schema = schema,
        DesktopVersion = desktopVersion,
        OpKinds = capabilities.OpKinds.Where(k => !string.IsNullOrEmpty(k)).Distinct(StringComparer.Ordinal).ToList(),
        MaxReceiptBytes = capabilities.MaxReceiptBytes,
        InvoiceSend = capabilities.InvoiceSend
    };

    private void OnAuthenticatedAnswerLocked(DateTime now)
    {
        _online = true;
        _state.LastRefreshAt = now;
        _state.Problem = null;
        AuthenticatedLocked();
    }

    // Any answer the server gives only to a known device proves the token still works.
    private void AuthenticatedLocked()
    {
        _state.RevokedStrikes = 0;
        _state.LastStrikeAt = null;
        _state.Revoked = false;
    }

    // Counts at most one DEVICE_REVOKED per run, and the second only after a gap, before the phone treats itself as removed.
    private void StrikeLocked(RunState run, DateTime now)
    {
        if (run.Struck)
            return;
        run.Struck = true;
        if (_state.RevokedStrikes > 0 && _state.LastStrikeAt is { } last && now - last < RevokedStrikeGap)
            return;
        _state.RevokedStrikes++;
        _state.LastStrikeAt = now;
        if (_state.RevokedStrikes >= 2)
            _state.Revoked = true;
    }

    private bool ShouldSendLocked(RunRequest request, RunState run)
    {
        if (!run.FetchOk || _state.Revoked || _state.KeyMismatch || _state.ComputerTooOld || _state.Computer == null)
            return false;
        if (_sendBackoff.IsWaiting(Now, request.ForceSend))
            return false;
        return _records.Values.Any(r => r.State == PendingState.Ready);
    }

    private async Task SendWaitingAsync(RunState run, bool forced, CancellationToken ct)
    {
        var tried = new HashSet<string>(StringComparer.Ordinal);
        await MutateAsync(() => { _sendingNow = true; }, ct).ConfigureAwait(false);
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var job = await MutateAsync(() => StartNextSendLocked(tried, forced, Now), ct).ConfigureAwait(false);
                if (job == null)
                    break;

                SendOutcome outcome;
                try
                {
                    outcome = await SendOneAsync(job, run, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    await MutateAsync(() => AbandonSendLocked(job.Work.Id), CancellationToken.None).ConfigureAwait(false);
                    throw;
                }
                catch (Exception)
                {
                    outcome = new SendOutcome(SendResult.ItemWait, Message: EngineText.NotPrepared);
                }

                var stop = await MutateAsync(() => FinishSendLocked(job.Work.Id, outcome, run, Now), CancellationToken.None)
                    .ConfigureAwait(false);
                if (stop)
                    break;
            }
        }
        finally
        {
            await MutateAsync(() => { _sendingNow = false; }, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private sealed record SendJob(OpRecord Work, long MaxReceiptBytes, long? ServerLimitBytes);

    // The oldest item ready to go to a computer that takes its kind; each item is tried once per run.
    private SendJob? StartNextSendLocked(HashSet<string> tried, bool forced, DateTime now)
    {
        var kinds = _kinds;
        var holdPhotos = _engine.HoldPhotos();
        var next = _records.Values
            .Where(r => r.State == PendingState.Ready && !r.Unreadable && r.Op != null && !tried.Contains(r.Id) && kinds.Contains(r.Kind)
                && (forced || r.WaitUntil is not { } wait || wait <= now) && (!holdPhotos || r.Attachments.Count == 0))
            .OrderBy(r => r.CreatedAt)
            .ThenBy(r => r.Id, StringComparer.Ordinal)
            .FirstOrDefault();
        if (next == null)
            return null;

        tried.Add(next.Id);
        next.State = PendingState.Sending;
        next.Attempts++;
        next.LastAttemptAt = now;

        // A size limit learned from a refusal saves uploading what can't fit, but only for a day in case the server's limit changes.
        var serverLimit = _state.ServerLimitAt is { } learned && now - learned < TimeSpan.FromDays(1) ? _state.ServerLimitBytes : null;
        return new SendJob(next.Clone(), _state.Computer?.MaxReceiptBytes ?? 0, serverLimit);
    }

    private void AbandonSendLocked(string id)
    {
        if (_records.TryGetValue(id, out var record) && record.State == PendingState.Sending)
            record.State = PendingState.Ready;
    }

    private enum SendResult
    {
        Accepted,
        RejectedHere,
        ItemWait,
        Revoked,
        Offline,
        NotReaching,
        Busy,
        Unexpected,
        NeedsPairing
    }

    private sealed record SendOutcome(SendResult Result, string? Code = null, string? Message = null, TimeSpan? RetryAfter = null,
        long? LimitBytes = null, PreparedReceipt? Prepared = null, string? PreparedFrom = null, int? UnreadablePage = null)
    {
        public bool StopsRun => Result is SendResult.Revoked or SendResult.Offline or SendResult.NotReaching or SendResult.Busy
            or SendResult.Unexpected or SendResult.NeedsPairing;
    }

    private async Task<SendOutcome> SendOneAsync(SendJob job, RunState run, CancellationToken ct)
    {
        var work = job.Work;
        if (run.Credentials.KeyId == null)
            return new SendOutcome(SendResult.NeedsPairing);

        PreparedReceipt? prepared = null;
        string? fingerprint = null;
        string ciphertext;
        try
        {
            var op = work.Op!;
            var data = op.Data;
            if (work.Attachments.Count > 0 && ReceiptKinds.Contains(work.Kind))
            {
                fingerprint = ReceiptPreparer.Fingerprint(work.Folder, work.Attachments);
                prepared = ReuseOrPrepare(work, fingerprint);
                if (job.MaxReceiptBytes > 0 && prepared.Length > job.MaxReceiptBytes)
                    return new SendOutcome(SendResult.RejectedHere, PendingCodes.TooLarge, TooLargeText(prepared), Prepared: prepared,
                        PreparedFrom: fingerprint);

                var receipt = new PhoneReceiptFile
                {
                    FileName = prepared.FileName,
                    MimeType = prepared.MimeType,
                    Base64 = Convert.ToBase64String(await File.ReadAllBytesAsync(prepared.Path, ct).ConfigureAwait(false))
                };
                data = WithReceipt(op.Data, receipt);
            }

            var outgoing = CopyOp(op, data);
            ciphertext = SyncEnvelope.Seal(SyncJson.Serialize(outgoing), run.Credentials.SyncKeyBase64,
                new EnvelopeHeader(EnvelopeKinds.Op, op.OpId, CompanyUid, Gzip: true));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new SendOutcome(SendResult.RejectedHere, PendingCodes.Unreadable, EngineText.PhotoMissing);
        }
        catch (UnreadablePageException ex)
        {
            return new SendOutcome(SendResult.ItemWait, Message: EngineText.NotPrepared, UnreadablePage: ex.Page);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
                                       or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return new SendOutcome(SendResult.ItemWait, Message: EngineText.NotPrepared, Prepared: prepared, PreparedFrom: fingerprint);
        }

        if (job.ServerLimitBytes is { } limit && ciphertext.Length + PushOverheadBytes > limit)
            return new SendOutcome(SendResult.RejectedHere, PendingCodes.TooLarge, TooLargeText(prepared), Prepared: prepared, PreparedFrom: fingerprint);

        var answer = await PushWithinWatchdogAsync(run, ciphertext, work.Id, ct).ConfigureAwait(false);
        var result = answer.Kind switch
        {
            SyncAnswerKind.Ok => SendResult.Accepted,
            SyncAnswerKind.TooLarge => SendResult.RejectedHere,
            SyncAnswerKind.Revoked => SendResult.Revoked,
            SyncAnswerKind.Unreachable => SendResult.Offline,
            SyncAnswerKind.BadAnswer => SendResult.NotReaching,
            SyncAnswerKind.RateLimited or SyncAnswerKind.ServerError => SendResult.Busy,
            SyncAnswerKind.Refused when answer.HttpStatus is 400 or 422 => SendResult.ItemWait,
            _ => SendResult.Unexpected
        };

        return result switch
        {
            SendResult.RejectedHere => new SendOutcome(result, PendingCodes.TooLarge, TooLargeText(prepared), LimitBytes: answer.LimitBytes,
                Prepared: prepared, PreparedFrom: fingerprint),
            SendResult.ItemWait => new SendOutcome(result, Message: EngineText.NotTakenYet, Prepared: prepared, PreparedFrom: fingerprint),
            _ => new SendOutcome(result, RetryAfter: answer.RetryAfter, Prepared: prepared, PreparedFrom: fingerprint)
        };
    }

    // A PDF has no pages to drop, so it gets its own advice.
    private static string TooLargeText(PreparedReceipt? prepared) =>
        prepared?.MimeType == "application/pdf" && !Path.GetFileName(prepared.Path).StartsWith(ReceiptPreparer.PreparedPrefix, StringComparison.Ordinal)
            ? EngineText.PdfTooLarge
            : EngineText.TooLarge;

    // A push the connection dropped can stay unanswered for good, which would keep this company's runs from ever starting again.
    private async Task<PushAnswer> PushWithinWatchdogAsync(RunState run, string ciphertext, string opId, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_engine.PushWatchdog);
        try
        {
            return await _transport.PushAsync(run.Credentials.DeviceToken, ciphertext, opId, limit.Token)
                .WaitAsync(_engine.PushWatchdog + TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is OperationCanceledException or TimeoutException)
        {
            return new PushAnswer { Kind = SyncAnswerKind.BadAnswer, Message = EngineText.NoAnswer };
        }
    }

    private static PreparedReceipt ReuseOrPrepare(OpRecord work, string fingerprint)
    {
        if (work.PreparedFile != null && work.PreparedFrom == fingerprint)
        {
            var path = Path.Combine(work.Folder, work.PreparedFile);
            var info = new FileInfo(path);
            if (info.Exists)
            {
                var stem = "receipt-" + (work.Id.Length > 8 ? work.Id[..8] : work.Id);
                return new PreparedReceipt(path, stem + Path.GetExtension(path), work.PreparedMimeType ?? OpStore.MimeTypeOf(path), info.Length);
            }
        }

        return ReceiptPreparer.Prepare(work.Folder, work.Attachments, work.Id);
    }

    private bool FinishSendLocked(string id, SendOutcome outcome, RunState run, DateTime now)
    {
        if (!_records.TryGetValue(id, out var record))
            return outcome.StopsRun;

        if (outcome.Prepared is { } prepared && outcome.PreparedFrom != null)
        {
            record.PreparedFile = Path.GetFileName(prepared.Path);
            record.PreparedMimeType = prepared.MimeType;
            record.PreparedFrom = outcome.PreparedFrom;
        }

        // Results that arrived while it was on its way already settled it.
        if (record.State != PendingState.Sending)
        {
            PersistLocked(record);
            return outcome.StopsRun;
        }

        record.State = PendingState.Ready;
        switch (outcome.Result)
        {
            case SendResult.Accepted:
                record.State = PendingState.Sent;
                record.SentAt = now;
                record.Code = null;
                record.Error = null;
                record.StillWaiting = false;
                record.WaitUntil = null;
                record.UpdatedAt = now;
                _sendBackoff.Succeeded();
                _online = true;
                AuthenticatedLocked();
                if (_state.Problem == EngineText.Offline || _state.Problem == EngineText.ServerBusy || _state.Problem == EngineText.NotReachingServer || _state.Problem == EngineText.ServerUnexpected)
                    _state.Problem = null;
                break;

            case SendResult.RejectedHere:
                record.State = PendingState.Rejected;
                record.Code = outcome.Code;
                record.Error = outcome.Message;
                record.Result = null;
                record.WaitUntil = null;
                record.UpdatedAt = now;
                if (outcome.LimitBytes is > 0)
                {
                    _state.ServerLimitBytes = outcome.LimitBytes;
                    _state.ServerLimitAt = now;
                }
                break;

            case SendResult.ItemWait:
                if (outcome.UnreadablePage is { } page && ++record.UnreadablePageTries >= UnreadablePageTries)
                {
                    record.State = PendingState.Rejected;
                    record.Code = PendingCodes.Unreadable;
                    record.Error = EngineText.PageUnreadable(page);
                    record.Result = null;
                    record.WaitUntil = null;
                    record.UpdatedAt = now;
                    break;
                }
                record.Error = outcome.Message;
                record.WaitUntil = now + Backoff.DelayFor(record.Attempts, ItemWaitBase, ItemWaitCap, _engine.Random());
                break;

            case SendResult.Revoked:
                _online = true;
                StrikeLocked(run, now);
                _sendBackoff.Failed(now, outcome.RetryAfter, _engine.Random());
                if (!_state.Revoked)
                    _state.Problem = EngineText.NotChecked;
                break;

            case SendResult.Offline:
                _online = false;
                _sendBackoff.Failed(now, outcome.RetryAfter, _engine.Random());
                _state.Problem = EngineText.Offline;
                break;

            case SendResult.NotReaching:
                _online = false;
                _sendBackoff.Failed(now, outcome.RetryAfter, _engine.Random());
                _state.Problem = EngineText.NotReachingServer;
                break;

            case SendResult.Busy:
                _online = true;
                _sendBackoff.Failed(now, outcome.RetryAfter, _engine.Random());
                _state.Problem = EngineText.ServerBusy;
                break;

            case SendResult.NeedsPairing:
                _state.KeyMismatch = true;
                break;

            default:
                _sendBackoff.Failed(now, outcome.RetryAfter, _engine.Random());
                _state.Problem = EngineText.ServerUnexpected;
                break;
        }

        PersistLocked(record);
        SaveStateLocked();
        return outcome.StopsRun;
    }

    private string SaveLocked(PhoneOp stored, IReadOnlyList<string> attachmentFiles, EmbeddedReceipt? embedded)
    {
        ThrowIfClosed();
        var now = Now;
        _records.TryGetValue(stored.OpId, out var existing);
        if (existing != null && existing.State is not (PendingState.Draft or PendingState.Ready or PendingState.Rejected or PendingState.Held))
            throw new InvalidOperationException("This item is already on its way to your computer and can't be changed.");

        // An edit of something the computer may have seen goes as a new item naming the old one, so only the edit is ever booked.
        OpRecord? replaced = null;
        if (existing is { Op: not null } && existing.Kind != PhoneOpKinds.OpCancel && ComputerTakesReplacements && MayHaveReachedComputer(existing))
        {
            replaced = existing;
            existing = null;
            stored.OpId = NewId();
            stored.Replaces = SentIds(replaced);
        }

        if (string.IsNullOrEmpty(stored.DeviceId))
            stored.DeviceId = _engine.InstallId;
        if (string.IsNullOrEmpty(stored.AppVersion))
            stored.AppVersion = _engine.AppVersion;
        if (stored.CreatedAt == default)
            stored.CreatedAt = now;
        if (stored.BaseLineageId == null && stored.BaseRevision == 0 && _shown?.Snapshot is { } books)
        {
            stored.BaseRevision = books.Revision;
            stored.BaseLineageId = books.LineageId;
        }

        var (title, amount, date) = PendingDescriber.Describe(stored.Kind, stored, _shown?.Snapshot);
        var source = existing?.Source ?? replaced?.Source ?? SourceOf(stored);

        if (existing == null)
        {
            var writers = new List<(string Name, Action<string> Write)>();
            var attachments = new List<OpAttachment>();
            foreach (var path in attachmentFiles)
            {
                var name = OpStore.NewAttachmentName(path);
                writers.Add((name, target => AtomicFile.Copy(path, target)));
                attachments.Add(new OpAttachment { File = name, MimeType = OpStore.MimeTypeOf(name) });
            }

            if (embedded != null)
            {
                var name = OpStore.NewAttachmentName(embedded.FileName);
                writers.Add((name, target => AtomicFile.Write(target, embedded.Bytes)));
                attachments.Add(new OpAttachment { File = name, MimeType = embedded.MimeType ?? OpStore.MimeTypeOf(name) });
            }

            var record = new OpRecord
            {
                Id = stored.OpId,
                CompanyUid = CompanyUid,
                Kind = stored.Kind,
                State = PendingState.Ready,
                CreatedAt = replaced?.CreatedAt ?? now,
                UpdatedAt = now,
                Op = stored,
                Attachments = attachments,
                Title = title,
                Amount = amount,
                Date = date,
                Source = source
            };
            _store.Create(record, writers);
            _records[record.Id] = record;
            if (replaced != null)
            {
                _store.Delete(replaced.Id);
                _records.Remove(replaced.Id);
            }
            return record.Id;
        }

        var folder = existing.Folder;
        var kept = new List<OpAttachment>();
        foreach (var path in attachmentFiles)
        {
            var own = existing.Attachments.FirstOrDefault(a => IsInFolder(path, folder) && a.File == Path.GetFileName(path));
            if (own != null)
            {
                kept.Add(own);
                continue;
            }

            var name = OpStore.NewAttachmentName(path);
            AtomicFile.Copy(path, Path.Combine(folder, name));
            kept.Add(new OpAttachment { File = name, MimeType = OpStore.MimeTypeOf(name) });
        }

        if (embedded != null)
        {
            var name = OpStore.NewAttachmentName(embedded.FileName);
            AtomicFile.Write(Path.Combine(folder, name), embedded.Bytes);
            kept.Add(new OpAttachment { File = name, MimeType = embedded.MimeType ?? OpStore.MimeTypeOf(name) });
        }

        var updated = new OpRecord
        {
            Id = existing.Id,
            CompanyUid = CompanyUid,
            Kind = stored.Kind,
            State = PendingState.Ready,
            CreatedAt = existing.CreatedAt,
            UpdatedAt = now,
            LastAttemptAt = existing.LastAttemptAt,
            Op = stored,
            Attachments = kept,
            // The answer to the version being replaced must not land on the new one.
            SupersededResultAt = existing.Result?.At ?? existing.SupersededResultAt,
            Title = title,
            Amount = amount,
            Date = date,
            Source = source,
            Folder = folder
        };
        _store.Write(updated);
        _records[updated.Id] = updated;

        // Photos the user took out of the item go once the new version is safely written.
        var keptNames = kept.Select(a => a.File).ToHashSet(StringComparer.Ordinal);
        foreach (var old in existing.Attachments.Where(a => !keptNames.Contains(a.File)))
            AtomicFile.TryDelete(Path.Combine(folder, old.File));
        DeletePreparedFile(existing);
        return updated.Id;
    }

    private bool RetryLocked(string id)
    {
        if (!_records.TryGetValue(id, out var record) || record.Unreadable || record.Op == null)
            return false;

        var now = Now;
        // The computer answers a refused id the same way every time, so trying again sends it as a new item that replaces the refused one.
        if (record.State == PendingState.Rejected && record.Kind != PhoneOpKinds.OpCancel && ComputerTakesReplacements)
        {
            SaveLocked(CopyOp(record.Op, record.Op.Data), record.Attachments.Select(a => Path.Combine(record.Folder, a.File)).ToList(), null);
            return true;
        }

        switch (record.State)
        {
            case PendingState.Ready:
                record.WaitUntil = null;
                record.Error = null;
                break;

            case PendingState.Rejected or PendingState.Held:
                record.SupersededResultAt = record.Result?.At ?? record.SupersededResultAt;
                record.State = PendingState.Ready;
                record.Result = null;
                record.Code = null;
                record.Error = null;
                record.Attempts = 0;
                record.UnreadablePageTries = 0;
                record.WaitUntil = null;
                record.UpdatedAt = now;
                break;

            case PendingState.Sent when record.StillWaiting:
                record.State = PendingState.Ready;
                record.StillWaiting = false;
                record.SentAt = null;
                record.Attempts = 0;
                record.WaitUntil = null;
                record.UpdatedAt = now;
                break;

            default:
                return false;
        }

        PersistLocked(record);
        return true;
    }

    private void ReconcileLocked(PhoneSnapshot books, DateTime now)
    {
        foreach (var record in Reconciler.Apply(_records.Values, books, now))
        {
            if (record.State == PendingState.Booked)
                DeletePreparedFile(record);
            PersistLocked(record);
        }
    }

    // A Sent item 7 days old that newer books still lack is flagged, never dropped, so the user can send it again.
    private void UpdateStillWaitingLocked(DateTime now)
    {
        var booksAt = BooksUpdatedAtLocked();
        if (booksAt is not { } uploaded)
            return;

        foreach (var record in _records.Values)
        {
            if (record.State != PendingState.Sent || record.StillWaiting || record.SentAt is not { } sentAt)
                continue;
            if (now - sentAt <= StillWaitingAfter || uploaded <= sentAt)
                continue;
            record.StillWaiting = true;
            record.UpdatedAt = now;
            PersistLocked(record);
        }
    }

    private void CleanUpBookedLocked(DateTime now)
    {
        foreach (var record in _records.Values.Where(r => r.State == PendingState.Booked && r.BookedAt is { } at && now - at > BookedKeptFor).ToList())
        {
            try
            {
                _store.Delete(record.Id);
                _records.Remove(record.Id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static void DeletePreparedFile(OpRecord record)
    {
        if (record.PreparedFile is { } file && file.StartsWith(ReceiptPreparer.PreparedPrefix, StringComparison.Ordinal))
            AtomicFile.TryDelete(Path.Combine(record.Folder, file));
    }

    // Keeps the item in memory when its write can't happen; the next change or the next books write it again.
    private void PersistLocked(OpRecord record)
    {
        if (record.Unreadable || _removed)
            return;
        var state = record.State;
        try
        {
            // A send in flight is kept as Ready on disk, so a crash mid-send sends it again.
            if (state == PendingState.Sending)
                record.State = PendingState.Ready;
            _store.Write(record);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            record.State = state;
        }
    }

    private void SaveStateLocked()
    {
        if (_removed)
            return;
        try
        {
            Directory.CreateDirectory(Folder);
            _state.Save(_statePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private bool TrySaveLocked(Action save)
    {
        if (_removed)
            return false;
        try
        {
            save();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private DateTime? BooksUpdatedAtLocked()
    {
        if (_shown == null)
            return null;
        var offset = TimeSpan.FromSeconds(_state.ClockOffsetSeconds);
        // Server time is moved onto the phone's clock, and never later than the moment the phone received the copy.
        return _shown.UpdatedAtUtc is { } updated ? Min(updated - offset, _shown.ReceivedAt) : _shown.ReceivedAt;
    }

    private void PublishLocked()
    {
        var now = Now;
        var computer = _state.ComputerTooOld ? null : _state.Computer;
        var kinds = computer == null ? NoKinds : new HashSet<string>(computer.OpKinds, StringComparer.Ordinal);
        _kinds = kinds;
        var holdPhotos = _engine.HoldPhotos();

        // A cancel is the engine's own errand; it shows only when the computer had already booked what it was to drop.
        var items = _records.Values
            .Where(r => r.Kind != PhoneOpKinds.OpCancel || r.State == PendingState.Rejected)
            .Select(r => ToItem(r, kinds, computer != null, holdPhotos))
            .OrderByDescending(i => i.CreatedAt)
            .ThenBy(i => i.Id, StringComparer.Ordinal)
            .ToList();
        _pending = items;
        _unfinished = _records.Values.Any(r => r.State is PendingState.Ready or PendingState.Sending or PendingState.Sent);
        _snapshot = _shown?.Snapshot;

        var booksAt = BooksUpdatedAtLocked();
        var offset = TimeSpan.FromSeconds(_state.ClockOffsetSeconds);
        var kindsNeedingUpdate = items.Where(i => i.WaitingForComputerUpdate).Select(i => i.Kind).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToList();
        _status = new SyncStatus
        {
            Online = _online,
            Refreshing = _refreshing,
            Sending = _sendingNow,
            LastRefreshAt = _state.LastRefreshAt,
            LastAttemptAt = _state.LastAttemptAt,
            SnapshotGeneratedAt = _shown?.Snapshot.GeneratedAt,
            BooksUpdatedAt = booksAt,
            ComputerLastSeenAt = _state.ServerUpdatedAtUtc is { } seen ? Min(seen - offset, now) : booksAt,
            ServerQueueCount = _state.QueueCount,
            OlderCopy = _state.OlderCopy != null,
            OlderCopyGeneratedAt = _state.OlderCopy?.GeneratedAt,
            CopyReplaced = _state.CopyReplacedAt != null,
            Revoked = _state.Revoked,
            NeedsPairing = _state.KeyMismatch || !_credentials.IsComplete,
            AppNeedsUpdate = _state.AppTooOld,
            ComputerNeedsUpdate = _state.ComputerTooOld || kindsNeedingUpdate.Count > 0,
            KindsNeedingUpdate = kindsNeedingUpdate,
            Stale = booksAt is { } at && now - at > SyncStatus.StaleAfter,
            WaitingForFirstSync = _shown == null,
            NotCollected = NotCollectedLocked(now, offset),
            SendsHeldUntil = _sendBackoff.ServerNotBefore is { } held && held > now ? held : null,
            Problem = ProblemLocked(),
            AsOf = now
        };
    }

    public static readonly TimeSpan NotCollectedAfter = TimeSpan.FromDays(3);

    // Items the server has had for 3 days that the receiving copy hasn't collected since, named by the computer that has to open it.
    private string? NotCollectedLocked(DateTime now, TimeSpan offset)
    {
        if (!_state.ReceiverKnown)
            return null;
        var oldest = _records.Values.Where(r => r.State == PendingState.Sent && r.SentAt is { } at && now - at > NotCollectedAfter)
            .Select(r => r.SentAt!.Value).DefaultIfEmpty().Min();
        if (oldest == default)
            return null;
        if (_state.ReceiverLastPullAtUtc is { } pulled && pulled - offset >= oldest)
            return null;
        return EngineText.NotCollected(_state.ReceiverComputer);
    }

    private string? ProblemLocked()
    {
        if (!_credentials.IsComplete)
            return EngineText.MissingPairing;
        if (_state.Revoked)
            return EngineText.Revoked;
        if (_state.KeyMismatch)
            return EngineText.NeedsPairing;
        if (_state.AppTooOld)
            return EngineText.AppTooOld;
        if (_state.ComputerTooOld)
            return EngineText.ComputerTooOld;
        return _state.Problem ?? _state.LatestCopyProblem;
    }

    private PendingItem ToItem(OpRecord record, IReadOnlySet<string> kinds, bool computerKnown, bool holdPhotos) => new()
    {
        Id = record.Id,
        CompanyUid = record.CompanyUid,
        Kind = record.Kind,
        State = record.State,
        CreatedAt = record.CreatedAt,
        UpdatedAt = record.UpdatedAt,
        LastAttemptAt = record.LastAttemptAt,
        Attempts = record.Attempts,
        SentAt = record.SentAt,
        BookedAt = record.BookedAt,
        Code = record.Code,
        Error = record.Error,
        Op = record.Op == null ? null : CopyOp(record.Op, record.Op.Data),
        Attachments = record.Attachments.Select(a => Path.Combine(record.Folder, a.File)).ToList(),
        Result = record.Result == null ? null : Reconciler.Copy(record.Result),
        Title = record.Title,
        Amount = record.Amount,
        Date = record.Date,
        Source = record.Source,
        WaitingForComputerUpdate = record.State == PendingState.Ready
            && (_state.ComputerTooOld || (computerKnown && !kinds.Contains(record.Kind))),
        WaitingForWifi = record.State == PendingState.Ready && record.Attachments.Count > 0 && holdPhotos,
        StillWaiting = record.StillWaiting
    };

    private async Task<T> MutateAsync<T>(Func<T> change, CancellationToken ct = default)
    {
        T result;
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            result = change();
            PublishLocked();
        }
        finally
        {
            _lock.Release();
        }

        RaiseChanged();
        return result;
    }

    private Task MutateAsync(Action change, CancellationToken ct = default) => MutateAsync(() =>
    {
        change();
        return true;
    }, ct);

    private async Task<T> ReadAsync<T>(Func<T> read, CancellationToken ct)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return read();
        }
        finally
        {
            _lock.Release();
        }
    }

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception)
        {
            // A screen's handler going wrong must not stop a save or a sync part way.
        }
    }

    private void ThrowIfClosed()
    {
        if (_closed)
            throw new InvalidOperationException("This company is no longer paired with this phone.");
    }

    private sealed class RunState(CompanyCredentials credentials)
    {
        public CompanyCredentials Credentials { get; } = credentials;
        public bool Fetching { get; set; }
        public bool FetchOk { get; set; }
        public bool Struck { get; set; }
    }

    private sealed record EmbeddedReceipt(byte[] Bytes, string FileName, string? MimeType);

    // Takes a receipt the caller put inside the op out into a file, so every receipt is resized and stored the same way.
    private static (PhoneOp Stored, EmbeddedReceipt? Embedded) SplitReceipt(PhoneOp op)
    {
        if (!op.Data.TryGetProperty("receipt", out var receipt) || receipt.ValueKind != JsonValueKind.Object)
            return (CopyOp(op, op.Data), null);

        var base64 = receipt.TryGetProperty("base64", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : null;
        var name = receipt.TryGetProperty("fileName", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
        var mime = receipt.TryGetProperty("mimeType", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;

        EmbeddedReceipt? embedded = null;
        if (!string.IsNullOrEmpty(base64))
        {
            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(base64);
            }
            catch (FormatException ex)
            {
                throw new ArgumentException("The receipt inside the op isn't base64.", nameof(op), ex);
            }

            embedded = new EmbeddedReceipt(bytes, string.IsNullOrWhiteSpace(name) ? "receipt.jpg" : name, string.IsNullOrWhiteSpace(mime) ? null : mime);
        }

        var node = JsonNode.Parse(op.Data.GetRawText())!.AsObject();
        node.Remove("receipt");
        return (CopyOp(op, JsonSerializer.SerializeToElement(node, SyncJson.Options)), embedded);
    }

    private static JsonElement WithReceipt(JsonElement data, PhoneReceiptFile receipt)
    {
        var node = JsonNode.Parse(data.GetRawText()) as JsonObject ?? throw new JsonException("The op's data isn't an object.");
        node["receipt"] = JsonSerializer.SerializeToNode(receipt, SyncJson.Options);
        return JsonSerializer.SerializeToElement(node, SyncJson.Options);
    }

    private static string? SourceOf(PhoneOp op) =>
        op.Kind is PhoneOpKinds.ExpenseAdd or PhoneOpKinds.RevenueAdd && op.Data.TryGetProperty("source", out var s)
            && s.ValueKind == JsonValueKind.String
            ? s.GetString()
            : null;

    private static PhoneOp CopyOp(PhoneOp op, JsonElement data) => new()
    {
        OpId = op.OpId,
        Kind = op.Kind,
        CreatedAt = op.CreatedAt,
        DeviceId = op.DeviceId,
        AppVersion = op.AppVersion,
        BaseRevision = op.BaseRevision,
        BaseLineageId = op.BaseLineageId,
        Replaces = op.Replaces?.ToList(),
        Data = data
    };

    // A computer that understands cancels also books only the newest version of an edited item, so edits and discards may name earlier sends.
    private bool ComputerTakesReplacements => _kinds.Contains(PhoneOpKinds.OpCancel);

    // Whether the item may already have reached the computer, so changing or dropping it has to tell the computer too.
    private static bool MayHaveReachedComputer(OpRecord record) =>
        !(record.State == PendingState.Rejected && record.Code == PendingCodes.TooLarge && record.SentAt == null)
        && (record.State is PendingState.Rejected or PendingState.Held or PendingState.Sent || record.SentAt != null || record.LastAttemptAt != null);

    // Every id the item went out under, oldest first.
    private static List<string> SentIds(OpRecord record) =>
        [.. record.Op?.Replaces ?? [], record.Op?.OpId ?? record.Id];

    // Queues a cancel the screens don't list, so the computer drops every version of a discarded item it hasn't booked.
    private void QueueCancelLocked(OpRecord discarded)
    {
        var now = Now;
        var op = PhoneOp.Create(PhoneOpKinds.OpCancel, new OpCancelData { OpIds = SentIds(discarded) }, _engine.InstallId, _engine.AppVersion,
            _shown?.Snapshot.Revision ?? 0, _shown?.Snapshot.LineageId);
        op.OpId = NewId();
        var record = new OpRecord
        {
            Id = op.OpId,
            CompanyUid = CompanyUid,
            Kind = PhoneOpKinds.OpCancel,
            State = PendingState.Ready,
            CreatedAt = now,
            UpdatedAt = now,
            Op = op,
            Title = string.IsNullOrWhiteSpace(discarded.Title) ? EngineText.DiscardedItemTitle : discarded.Title,
            Amount = discarded.Amount,
            Date = discarded.Date,
            Source = discarded.Source
        };
        _store.Create(record, []);
        _records[record.Id] = record;
    }

    private static bool IsInFolder(string path, string folder)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return directory != null && string.Equals(directory.TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar), comparison);
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;

    private static string NewId() => Guid.NewGuid().ToString("N");
}
