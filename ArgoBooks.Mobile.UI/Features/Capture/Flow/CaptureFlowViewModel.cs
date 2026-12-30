using ArgoBooks.Mobile.UI.Features.Capture.Editor;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Features.Capture.Reading;
using ArgoBooks.Mobile.UI.Features.Capture.Sheets;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Features.SampleBooks;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Capture.Flow;

public enum CaptureStage { Starting, Unavailable, Reading, Offline, LimitReached, NotAReceipt, TryAgain, SeenBefore, ImportChoice, Review, Attach, Locked, Nothing }

/// <summary>How the flow was opened: the Scan button, Import, a share from another app, or a saved receipt.</summary>
public abstract record CaptureStart;

public sealed record ScanStart(string? AttachTo = null, string? AttachKind = null, bool Revenue = false) : CaptureStart;

public sealed record ImportStart(IReadOnlyList<string>? Files = null) : CaptureStart;

public sealed record SharedStart : CaptureStart;

/// <summary>Scans that finished while Android had closed the app, saved as drafts when it starts again.</summary>
public sealed record RecoveredStart(IReadOnlyList<ScanResult> Scans) : CaptureStart;

public sealed record DraftStart(string DraftId) : CaptureStart;

/// <summary>Everything the flow reaches outside itself, so tests can hand in fakes.</summary>
public sealed record CaptureDeps(
    IDocumentScanner Scanner,
    IFilePicker Picker,
    ISharedFileInbox Shared,
    IConnectivity Connectivity,
    IPreferences? Preferences,
    IReceiptReader Reader,
    IReadAllowance Allowance,
    CaptureStore Store,
    ICaptureSheets Sheets,
    ICaptureNav Nav)
{
    public static CaptureDeps ForApp()
    {
        var deps = new CaptureDeps(MobileApp.DocumentScanner, MobileApp.FilePicker, MobileApp.SharedFiles, MobileApp.Connectivity,
            MobileApp.Preferences, new AiReceiptReader(), new PhoneReadAllowance(), CaptureStore.ForApp(), CaptureSheets.Instance, AppCaptureNav.Instance);
        return SampleBooksActions.IsSample(MobileApp.Books) ? SampleBooksActions.ForSample(deps) : deps;
    }
}

/// <summary>From the Scan button to a saved item: saves the photos before anything else, reads them, and hands them to the editor or the attach step.</summary>
public sealed partial class CaptureFlowViewModel : BooksViewModel, IBackAware
{
    public const int MaxPages = 25;
    public const string TipsSeenKey = "capture.tips_seen";

    private readonly CaptureDeps _deps;
    private readonly Dictionary<string, Task<ReadOutcome>> _reads = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _readers = new(2, 2);
    private List<string> _queue = [];
    private int _index;
    private PendingItem? _current;
    private CaptureRecord? _record;
    private List<PendingItem> _imported = [];
    private string _source = PhoneOpSources.Scan;
    private bool _fromScanner = true;
    private bool _started;
    private bool _finished;

    public CaptureFlowViewModel(CaptureStart start, CaptureDeps deps, IBooksHub? hub = null) : base(hub)
    {
        Start = start;
        _deps = deps;
    }

    public CaptureStart Start { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(IsWorking), nameof(ProblemTitle), nameof(ProblemText), nameof(ProblemIcon), nameof(ShowProblem),
        nameof(ShowPhotoStage), nameof(CanDiscard))]
    public partial CaptureStage Stage { get; set; }

    /// <summary>The pages of the receipt on screen.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Files { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial TransactionEditorViewModel? Editor { get; set; }

    [ObservableProperty]
    public partial string? ReadsLeftText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AttachTitle), nameof(AttachDetail), nameof(AttachAmount))]
    public partial SnapTransaction? AttachTarget { get; set; }

    [ObservableProperty]
    public partial string? SeenText { get; set; }

    /// <summary>0 for separate receipts, 1 for pages of one receipt.</summary>
    [ObservableProperty]
    public partial int ImportModeIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCombine), nameof(ImportTitle))]
    public partial IReadOnlyList<string> ImportFiles { get; set; } = [];

    public IReadOnlyList<string> ImportModes { get; } = ["Separate receipts".Translate(), "Pages of one receipt".Translate()];

    public bool CanCombine => ImportFiles.Count > 1 && ImportFiles.All(f => !ReadingCopy.IsPdf(f));

    public string ImportTitle => StringExtensions.Plural(ImportFiles.Count, "1 file to add".Translate(), "{0} files to add".Translate());

    public string CompanyLine => "Goes into {0}".TranslateFormat(CompanyName);

    public IReadOnlyList<string> Queue => _queue;

    public int QueueIndex => _index;

    public string Title => Stage switch
    {
        CaptureStage.Review => Editor?.Title ?? Strings.ReviewReceipt,
        CaptureStage.Attach => Strings.AttachReceipt,
        CaptureStage.ImportChoice => "Add receipts".Translate(),
        CaptureStage.Unavailable or CaptureStage.Starting => "Scan".Translate(),
        _ => _queue.Count > 1 ? Strings.QueuePosition(_index + 1, _queue.Count) : "Receipt".Translate()
    };

    public bool IsWorking => Stage is CaptureStage.Starting or CaptureStage.Reading;

    public bool ShowPhotoStage => Stage is CaptureStage.Reading or CaptureStage.Offline or CaptureStage.LimitReached or CaptureStage.NotAReceipt
        or CaptureStage.TryAgain or CaptureStage.SeenBefore or CaptureStage.Attach;

    public bool ShowProblem => Stage is CaptureStage.Unavailable or CaptureStage.Locked or CaptureStage.Nothing;

    public bool CanDiscard => _current is not null && Stage is not CaptureStage.Starting && !_finished;

    public string? ProblemTitle => Stage switch
    {
        CaptureStage.Offline => Strings.OfflineTitle,
        CaptureStage.LimitReached => Strings.LimitTitle,
        CaptureStage.NotAReceipt => Strings.NotAReceiptTitle,
        CaptureStage.TryAgain => Strings.SlowTitle,
        CaptureStage.Unavailable => _scannerProblem is null ? Strings.UnavailableTitle : Strings.ScannerProblemTitle,
        CaptureStage.Locked => "This PDF is locked".Translate(),
        CaptureStage.Nothing => "Nothing to add".Translate(),
        CaptureStage.Reading => Strings.Reading,
        _ => null
    };

    private string? _scannerProblem;

    public string? ProblemText => Stage switch
    {
        CaptureStage.Offline => Strings.OfflineText,
        CaptureStage.LimitReached => Strings.LimitText,
        CaptureStage.NotAReceipt => Strings.NotAReceiptText,
        CaptureStage.TryAgain => Strings.SlowText,
        CaptureStage.Unavailable => _scannerProblem ?? Strings.UnavailableText,
        CaptureStage.Locked => Strings.LockedPdf,
        CaptureStage.Nothing => Strings.NothingShared,
        CaptureStage.Reading => Strings.ReadingHint,
        _ => null
    };

    public Avalonia.Media.Geometry? ProblemIcon => Stage switch
    {
        CaptureStage.Offline => Icons.CloudOff,
        CaptureStage.LimitReached => Icons.Schedule,
        CaptureStage.NotAReceipt => Icons.Receipt,
        CaptureStage.TryAgain => Icons.Schedule,
        CaptureStage.Unavailable => Icons.DocumentScanner,
        CaptureStage.Locked => Icons.Lock,
        CaptureStage.Nothing => Icons.Inbox,
        _ => null
    };

    public string? AttachTitle => AttachTarget is { } t ? t.CounterpartyName ?? t.Description : null;

    public string? AttachDetail => AttachTarget is { } t ? $"{DateText.Short(t.Date)} \u00b7 {(t.Kind == SnapTransactionKind.Revenue ? Strings.Revenue : Strings.Expense)}" : null;

    public string? AttachAmount => AttachTarget is { } t ? Money.Format(t.Total, currency: CurrencyInfo.From(Snapshot!.Company.Currency)) : null;

    public override void OnNavigatedTo(RouteRequest request)
    {
        if (_started)
            return;
        _started = true;
        _ = StartAsync();
    }

    public async Task StartAsync()
    {
        switch (Start)
        {
            case ScanStart scan:
                await ScanAsync(scan);
                break;
            case ImportStart import:
                _source = PhoneOpSources.Scan;
                _fromScanner = false;
                var files = import.Files;
                if (files is null)
                {
                    Stage = CaptureStage.Starting;
                    var picked = await AppLock.WhileAway(() => _deps.Picker.PickAsync(new PickRequest(PickKind.PhotosOrPdf, AllowMultiple: true)));
                    files = picked.Select(p => p.Path).ToList();
                }
                if (files.Count == 0)
                {
                    _deps.Nav.Close();
                    return;
                }
                await IntakeAsync(files, askFirst: files.Count > 1);
                break;
            case SharedStart:
                _source = PhoneOpSources.Share;
                _fromScanner = false;
                var shared = _deps.Shared.TakeAll().Select(f => f.Path).ToList();
                if (shared.Count == 0)
                {
                    Stage = CaptureStage.Nothing;
                    return;
                }
                await IntakeAsync(shared, askFirst: true);
                break;
            case RecoveredStart recovered:
                await RecoverAsync(recovered.Scans);
                break;
            case DraftStart draft:
                _queue = [draft.DraftId];
                _index = 0;
                await ShowCurrentAsync();
                break;
        }
    }

    /// <summary>Opens the scanner and saves what it returns before doing anything else with it.</summary>
    private async Task ScanAsync(ScanStart scan)
    {
        if (!_deps.Scanner.IsAvailable)
        {
            Stage = CaptureStage.Unavailable;
            return;
        }
        if (_deps.Preferences is { } preferences && !preferences.GetBool(TipsSeenKey, false))
        {
            preferences.SetBool(TipsSeenKey, true);
            await _deps.Sheets.ShowTipsAsync();
        }
        Stage = CaptureStage.Starting;
        var result = await AppLock.WhileAway(() => _deps.Scanner.ScanAsync(new ScanOptions(MaxPages: scan.AttachTo is null ? MaxPages : 10, AllowGalleryImport: true)));
        var pages = Pages(result);
        if (result.Outcome is ScanOutcome.Unavailable or ScanOutcome.Failed && pages.Count == 0)
        {
            // A scanner that is only not ready yet, or a scan that couldn't be saved, says so in its own words.
            _scannerProblem = string.IsNullOrWhiteSpace(result.Message) ? null : result.Message;
            Stage = CaptureStage.Unavailable;
            return;
        }
        if (pages.Count == 0 || Books is not { } books)
        {
            _deps.Nav.Close();
            return;
        }

        var kind = scan.AttachTo is not null ? PhoneOpKinds.ReceiptAttach : scan.Revenue ? PhoneOpKinds.RevenueAdd : PhoneOpKinds.ExpenseAdd;
        var draft = await books.SaveDraftAsync(pages, kind, PhoneOpSources.Scan);
        var record = await NewRecordAsync(draft, hashFiles: false);
        record.AttachTo = scan.AttachTo;
        record.AttachKind = scan.AttachTo is null ? null : scan.AttachKind ?? "expense";
        await _deps.Store.SaveAsync(record);

        if (scan.AttachTo is not null)
        {
            _queue = [draft.Id];
            _current = draft;
            _record = record;
            Files = draft.Attachments;
            AttachTarget = Snapshot?.Lists.Transactions.FirstOrDefault(t => t.Id == scan.AttachTo
                && (record.AttachKind == "revenue" ? t.Kind == SnapTransactionKind.Revenue : t.Kind == SnapTransactionKind.Expense));
            Stage = CaptureStage.Attach;
            return;
        }

        _queue = [draft.Id];
        if (pages.Count > 1)
        {
            var left = await _deps.Allowance.RemainingAsync(Snapshot);
            if (await _deps.Sheets.AskSeveralAsync(pages.Count, left) == SeveralChoice.Several)
                _queue = await SplitAsync(draft, record);
        }
        _index = 0;
        await ShowCurrentAsync();
        Prefetch();
    }

    private async Task RecoverAsync(IReadOnlyList<ScanResult> scans)
    {
        _source = PhoneOpSources.Scan;
        if (Books is not { } books)
            return;
        _queue = [];
        foreach (var pages in scans.Select(Pages).Where(p => p.Count > 0))
        {
            var draft = await books.SaveDraftAsync(pages, PhoneOpKinds.ExpenseAdd, PhoneOpSources.Scan);
            await _deps.Store.SaveAsync(await NewRecordAsync(draft, hashFiles: false));
            _queue.Add(draft.Id);
        }
        if (_queue.Count == 0)
        {
            _deps.Nav.Close();
            return;
        }
        _index = 0;
        await ShowCurrentAsync();
        Prefetch();
    }

    /// <summary>Saves files from Import or a share as drafts at once, then asks how they belong together when there is more than one.</summary>
    private async Task IntakeAsync(IReadOnlyList<string> files, bool askFirst)
    {
        if (Books is not { } books)
            return;
        var locked = await Task.Run(() => files.Where(ReadingCopy.IsLockedPdf).ToList());
        var usable = files.Except(locked).ToList();
        if (usable.Count == 0)
        {
            Stage = CaptureStage.Locked;
            return;
        }
        if (locked.Count > 0)
            _deps.Nav.Toast(Strings.LockedPdf);

        _imported = [];
        foreach (var file in usable)
        {
            var draft = await books.SaveDraftAsync([file], PhoneOpKinds.ExpenseAdd, _source);
            var record = await NewRecordAsync(draft, hashFiles: true, originals: [file]);
            await _deps.Store.SaveAsync(record);
            _imported.Add(draft);
        }
        _queue = _imported.Select(d => d.Id).ToList();
        ImportFiles = _imported.SelectMany(d => d.Attachments).ToList();
        ImportModeIndex = 0;

        if (askFirst)
        {
            ReadsLeftText = await ReadsLeftAsync();
            Stage = CaptureStage.ImportChoice;
            return;
        }
        _index = 0;
        await ShowCurrentAsync();
    }

    [RelayCommand]
    private async Task ReadNowAsync()
    {
        if (Books is not { } books)
            return;
        if (ImportModeIndex == 1 && CanCombine && _imported.Count > 1)
        {
            var combined = await books.SaveDraftAsync(_imported.SelectMany(d => d.Attachments).ToList(), PhoneOpKinds.ExpenseAdd, _source);
            var hashes = new List<string>();
            foreach (var part in _imported)
            {
                if (await _deps.Store.LoadAsync(part.CompanyUid, part.Id) is { } partRecord)
                    hashes.AddRange(partRecord.FileHashes);
            }
            var record = await NewRecordAsync(combined, hashFiles: false);
            record.FileHashes = hashes;
            await _deps.Store.SaveAsync(record);
            foreach (var part in _imported)
            {
                await books.DiscardAsync(part.Id);
                await _deps.Store.DeleteAsync(part.CompanyUid, part.Id);
            }
            _queue = [combined.Id];
        }
        _index = 0;
        await ShowCurrentAsync();
        Prefetch();
    }

    /// <summary>Shows the receipt at the head of the queue: straight to review once read, otherwise reads it first.</summary>
    private async Task ShowCurrentAsync()
    {
        if (Books is not { } books || _index >= _queue.Count)
        {
            _deps.Nav.Close();
            return;
        }
        var id = _queue[_index];
        _current = books.FindPending(id);
        if (_current is null)
        {
            _index++;
            await ShowCurrentAsync();
            return;
        }
        _record = await _deps.Store.LoadAsync(_current.CompanyUid, id) ?? await NewRecordAsync(_current, hashFiles: false);
        Files = _current.Attachments;
        OnPropertyChanged(nameof(CanDiscard));

        if (_current.Kind == PhoneOpKinds.ReceiptAttach && _record.AttachTo is { } target)
        {
            AttachTarget = Snapshot?.Lists.Transactions.FirstOrDefault(t => t.Id == target);
            Stage = CaptureStage.Attach;
            return;
        }

        var seen = _record.FileHashes.Count > 0
            ? await _deps.Store.FindSeenAsync(_current.CompanyUid, _record.FileHashes, DateTime.UtcNow)
            : null;
        if (seen is not null && seen.ItemId != id && _record.ReadState == ReadState.NotRead && _record.Edits is null)
        {
            _seen = seen;
            SeenText = Strings.AddedBefore(DateText.Short(DateOnly.FromDateTime(seen.AddedAt.ToLocalTime())));
            Stage = CaptureStage.SeenBefore;
            return;
        }

        if (_record.ReadState == ReadState.Read || _record.Edits is not null)
        {
            await OpenReviewAsync();
            return;
        }
        if (_record.ReadState == ReadState.NotAReceipt)
        {
            Stage = CaptureStage.NotAReceipt;
            return;
        }
        await ReadCurrentAsync();
    }

    private SeenFile? _seen;

    private async Task ReadCurrentAsync()
    {
        if (_current is not { } item || _record is null)
            return;
        if (!_deps.Connectivity.IsOnline)
        {
            Stage = CaptureStage.Offline;
            return;
        }
        var left = await _deps.Allowance.RemainingAsync(Snapshot);
        if (left == 0)
        {
            Stage = CaptureStage.LimitReached;
            return;
        }
        ReadsLeftText = left is { } n ? Strings.FreeReadsLeft(n) : null;
        Stage = CaptureStage.Reading;

        var outcome = await ReadAsync(item);
        if (_finished || _current?.Id != item.Id)
            return;
        _record = await _deps.Store.LoadAsync(item.CompanyUid, item.Id) ?? _record;
        switch (outcome.Result)
        {
            case ReadResult.Read:
                await OpenReviewAsync();
                break;
            case ReadResult.Offline:
                Stage = CaptureStage.Offline;
                break;
            case ReadResult.LimitReached:
                Stage = CaptureStage.LimitReached;
                break;
            case ReadResult.NotAReceipt:
                Stage = CaptureStage.NotAReceipt;
                break;
            default:
                Stage = CaptureStage.TryAgain;
                break;
        }
    }

    /// <summary>Reads one draft and keeps the result beside it, even if the screen has closed by the time it comes back.</summary>
    private Task<ReadOutcome> ReadAsync(PendingItem item)
    {
        lock (_reads)
        {
            if (_reads.TryGetValue(item.Id, out var running))
                return running;
            var task = ReadAndKeepAsync(item);
            _reads[item.Id] = task;
            return task;
        }
    }

    private async Task<ReadOutcome> ReadAndKeepAsync(PendingItem item)
    {
        await _readers.WaitAsync().ConfigureAwait(false);
        try
        {
            var outcome = await _deps.Reader.ReadAsync(item.Attachments, _fromScanner).ConfigureAwait(false);
            var record = await _deps.Store.LoadAsync(item.CompanyUid, item.Id).ConfigureAwait(false) ?? await NewRecordAsync(item, hashFiles: false).ConfigureAwait(false);
            if (outcome.Result == ReadResult.Read && outcome.Read is { } read)
            {
                record.Read = read;
                record.ReadState = ReadState.Read;
                await _deps.Store.SaveAsync(record).ConfigureAwait(false);
                await _deps.Allowance.UsedOneAsync().ConfigureAwait(false);
            }
            else if (outcome.Result == ReadResult.NotAReceipt)
            {
                record.ReadState = ReadState.NotAReceipt;
                await _deps.Store.SaveAsync(record).ConfigureAwait(false);
            }
            if (outcome.Result != ReadResult.Read)
            {
                lock (_reads)
                    _reads.Remove(item.Id);
            }
            return outcome;
        }
        finally
        {
            _readers.Release();
        }
    }

    /// <summary>Reads the next receipts in the queue in the background, two at a time, so review never waits long.</summary>
    private void Prefetch()
    {
        if (Books is not { } books || !_deps.Connectivity.IsOnline)
            return;
        foreach (var id in _queue.Skip(_index + 1).Take(2))
        {
            if (books.FindPending(id) is { } item)
                _ = PrefetchOneAsync(item);
        }
    }

    private async Task PrefetchOneAsync(PendingItem item)
    {
        var record = await _deps.Store.LoadAsync(item.CompanyUid, item.Id);
        if (record is { ReadState: not ReadState.NotRead } || record?.Edits is not null)
            return;
        if (await _deps.Allowance.RemainingAsync(Snapshot) == 0)
            return;
        await ReadAsync(item);
    }

    private async Task OpenReviewAsync()
    {
        if (_current is not { } item || _record is null)
            return;
        if (Editor is { } old)
        {
            old.Saved -= OnSaved;
            old.Discarded -= OnDiscarded;
            old.Dispose();
        }
        var editor = new TransactionEditorViewModel(Hub, _deps.Sheets, _deps.Nav, _deps.Store);
        editor.StartReview(item, _record);
        editor.QueueText = _queue.Count > 1 ? Strings.QueuePosition(_index + 1, _queue.Count) : null;
        editor.ReadsLeftText = _record.Read is not null ? await ReadsLeftAsync() : null;
        editor.Saved += OnSaved;
        editor.Discarded += OnDiscarded;
        Editor = editor;
        Stage = CaptureStage.Review;
    }

    private async void OnSaved(object? sender, PendingItem item)
    {
        var message = Editor?.LastSavedMessage ?? Strings.Saved(true);
        _index++;
        if (_index < _queue.Count)
        {
            _deps.Nav.Toast(message);
            await ShowCurrentAsync();
            Prefetch();
            return;
        }
        Finish();
        if (Start is ScanStart)
            _deps.Nav.Toast(message, Strings.ScanAnother, () => _deps.Nav.Open(Routes.Scan));
        else
            _deps.Nav.Toast(message);
        _deps.Nav.Close();
    }

    private async void OnDiscarded(object? sender, EventArgs e)
    {
        _index++;
        if (_index < _queue.Count)
        {
            _deps.Nav.Toast(Strings.DiscardedReceipt);
            await ShowCurrentAsync();
            return;
        }
        Finish();
        _deps.Nav.Toast(Strings.DiscardedReceipt);
        _deps.Nav.Close();
    }

    /// <summary>Opens the form with the photo and no read, for when reading isn't possible or wanted.</summary>
    [RelayCommand]
    private Task TypeItInAsync() => OpenReviewAsync();

    [RelayCommand]
    private Task TryAgainAsync() => ReadCurrentAsync();

    [RelayCommand]
    private void FinishLater()
    {
        if (_current is not null && !_finished)
            _deps.Nav.Toast(Strings.KeptForLater);
        Finish();
        _deps.Nav.Close();
    }

    /// <summary>Scans more pages onto this receipt: a new draft with every page is saved before the old one goes.</summary>
    [RelayCommand]
    private Task AddPartAsync() => RescanAsync(keepPages: true);

    [RelayCommand]
    private Task ScanAgainAsync() => RescanAsync(keepPages: false);

    private async Task RescanAsync(bool keepPages)
    {
        if (_current is not { } item || _record is not { } record || Books is not { } books || !_deps.Scanner.IsAvailable)
            return;
        if (Editor is { } editor)
            await editor.PersistNowAsync();
        var result = await AppLock.WhileAway(() => _deps.Scanner.ScanAsync(new ScanOptions(MaxPages: 10, AllowGalleryImport: true)));
        var pages = Pages(result);
        if (pages.Count == 0)
            return;
        var all = keepPages ? item.Attachments.Concat(pages).ToList() : pages;
        var draft = await books.SaveDraftAsync(all, item.Kind, item.Source ?? PhoneOpSources.Scan);
        await books.DiscardAsync(item.Id);
        record = await _deps.Store.LoadAsync(item.CompanyUid, item.Id) ?? record;
        record.Read = null;
        record.ReadState = ReadState.NotRead;
        // The new pages are read afresh whenever a read can run, so the form shows what they say rather than the earlier answers.
        if (_deps.Connectivity.IsOnline && await _deps.Allowance.RemainingAsync(Snapshot) != 0)
            record.Edits = null;
        record.SmallScan = await IsSmallAsync(pages);
        await _deps.Store.MoveAsync(record, draft.Id);
        Editor?.LetGoOfRecord();
        _queue[_index] = draft.Id;
        lock (_reads)
            _reads.Remove(item.Id);
        await ShowCurrentAsync();
    }

    [RelayCommand]
    private async Task AttachAsync()
    {
        if (_current is not { } item || _record is not { } record || Books is not { } books || record.AttachTo is not { } target)
            return;
        var outcome = await SaveOutcome.RunAsync(() =>
        {
            var op = books.CreateOp(PhoneOpKinds.ReceiptAttach, new ReceiptAttachData { TransactionId = target, TransactionKind = record.AttachKind ?? "expense" });
            op.OpId = item.Id;
            return books.SaveAsync(op, item.Attachments);
        });
        if (!outcome.Saved)
        {
            if (outcome.Message is { } problem)
                _deps.Nav.Toast(problem);
            return;
        }
        await _deps.Store.DeleteAsync(item.CompanyUid, item.Id);
        _deps.Nav.Haptic(HapticKind.Confirm);
        Finish();
        _deps.Nav.Toast(Strings.Attached);
        _deps.Nav.Close();
    }

    [RelayCommand]
    private async Task AddAnywayAsync()
    {
        if (_record is { } record)
        {
            record.FileHashes = [];
            await _deps.Store.SaveAsync(record);
        }
        await ReadCurrentAsync();
    }

    /// <summary>Opens the item added before; the new copy is the same file, so it goes.</summary>
    [RelayCommand]
    private async Task OpenSeenAsync()
    {
        if (_seen is not { } seen || Books is not { } books)
            return;
        if (_current is { } item)
        {
            await books.DiscardAsync(item.Id);
            await _deps.Store.DeleteAsync(item.CompanyUid, item.Id);
        }
        Finish();
        _deps.Nav.Close();
        var booked = Snapshot?.Lists.Transactions.FirstOrDefault(t => t.PhoneUid == seen.ItemId);
        _deps.Nav.Open(booked is not null ? Routes.Transaction(booked.Id) : Routes.Pending(seen.ItemId));
    }

    [RelayCommand]
    private async Task ImportInsteadAsync()
    {
        var picked = await AppLock.WhileAway(() => _deps.Picker.PickAsync(new PickRequest(PickKind.PhotosOrPdf, AllowMultiple: true)));
        if (picked.Count == 0)
            return;
        _source = PhoneOpSources.Scan;
        _fromScanner = false;
        await IntakeAsync(picked.Select(p => p.Path).ToList(), askFirst: picked.Count > 1);
    }

    [RelayCommand]
    private async Task DiscardAsync()
    {
        if (Stage == CaptureStage.Review && Editor is { } editor)
        {
            await editor.DiscardCommand.ExecuteAsync(null);
            return;
        }
        if (_current is not { } item || Books is not { } books || !await _deps.Sheets.ConfirmDiscardAsync())
            return;
        await books.DiscardAsync(item.Id);
        await _deps.Store.DeleteAsync(item.CompanyUid, item.Id);
        OnDiscarded(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Close() => FinishLater();

    public bool OnBackRequested()
    {
        FinishLater();
        return true;
    }

    public override void OnClosed()
    {
        Finish();
        base.OnClosed();
    }

    private void Finish()
    {
        if (_finished)
            return;
        _finished = true;
        if (Editor is { } editor)
        {
            _ = editor.PersistNowAsync();
            editor.Saved -= OnSaved;
            editor.Discarded -= OnDiscarded;
        }
        OnPropertyChanged(nameof(CanDiscard));
    }

    private async Task<List<string>> SplitAsync(PendingItem draft, CaptureRecord record)
    {
        var books = Books!;
        var batch = Guid.NewGuid().ToString("N");
        var ids = new List<string>();
        for (var i = 0; i < draft.Attachments.Count; i++)
        {
            var part = await books.SaveDraftAsync([draft.Attachments[i]], draft.Kind, PhoneOpSources.Scan);
            var partRecord = await NewRecordAsync(part, hashFiles: false);
            partRecord.BatchId = batch;
            partRecord.BatchIndex = i;
            partRecord.BatchCount = draft.Attachments.Count;
            await _deps.Store.SaveAsync(partRecord);
            ids.Add(part.Id);
        }
        await books.DiscardAsync(draft.Id);
        await _deps.Store.DeleteAsync(record.CompanyUid, record.DraftId);
        return ids;
    }

    private async Task<CaptureRecord> NewRecordAsync(PendingItem draft, bool hashFiles, IReadOnlyList<string>? originals = null) => new()
    {
        DraftId = draft.Id,
        CompanyUid = draft.CompanyUid,
        CreatedAt = draft.CreatedAt == default ? DateTime.UtcNow : draft.CreatedAt,
        FileHashes = hashFiles ? (await CaptureStore.HashAsync(originals ?? draft.Attachments)).Where(h => h.Length > 0).ToList() : [],
        SmallScan = _fromScanner && await IsSmallAsync(draft.Attachments)
    };

    private static Task<bool> IsSmallAsync(IReadOnlyList<string> files) =>
        Task.Run(() => files.Any(f => !ReadingCopy.IsPdf(f) && ReadingCopy.ShortSide(f) is { } side && side < ReadingCopy.SmallShortSide));

    private async Task<string?> ReadsLeftAsync() =>
        await _deps.Allowance.RemainingAsync(Snapshot) is { } left ? Strings.FreeReadsLeft(left) : null;

    private static List<string> Pages(ScanResult result)
    {
        if (result.Outcome != ScanOutcome.Scanned)
            return [];
        if (result.PageFiles.Count > 0)
            return result.PageFiles.ToList();
        return result.PdfFile is { } pdf ? [pdf] : [];
    }

    /// <summary>For the renderer: shows a stage over a saved draft without running the scanner or the reader.</summary>
    internal void ShowForPreview(PendingItem item, CaptureRecord record, CaptureStage stage, IReadOnlyList<string>? queue = null, int index = 0)
    {
        _started = true;
        _current = item;
        _record = record;
        _queue = queue?.ToList() ?? [item.Id];
        _index = index;
        Files = item.Attachments;
        if (record.AttachTo is { } target)
            AttachTarget = Snapshot?.Lists.Transactions.FirstOrDefault(t => t.Id == target);
        Stage = stage;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(CanDiscard));
    }

    internal void ShowImportForPreview(IReadOnlyList<PendingItem> drafts)
    {
        _started = true;
        _imported = drafts.ToList();
        _queue = drafts.Select(d => d.Id).ToList();
        ImportFiles = drafts.SelectMany(d => d.Attachments).ToList();
        Stage = CaptureStage.ImportChoice;
    }

    internal void ShowSeenForPreview(PendingItem item, CaptureRecord record, SeenFile seen)
    {
        _seen = seen;
        SeenText = Strings.AddedBefore(DateText.Short(DateOnly.FromDateTime(seen.AddedAt.ToLocalTime())));
        ShowForPreview(item, record, CaptureStage.SeenBefore);
    }

    internal Task OpenReviewForPreviewAsync() => OpenReviewAsync();

    internal void ShowStageForPreview(CaptureStage stage)
    {
        _started = true;
        Stage = stage;
    }
}
