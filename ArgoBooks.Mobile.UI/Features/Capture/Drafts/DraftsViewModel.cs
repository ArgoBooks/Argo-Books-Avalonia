using System.Collections.ObjectModel;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Features.Capture.Reading;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Capture.Drafts;

/// <summary>One saved receipt waiting to be finished.</summary>
public sealed partial class DraftRow : ObservableObject
{
    public required string Id { get; init; }

    public required string CompanyUid { get; init; }

    public string? Thumbnail { get; init; }

    public bool IsPdf { get; init; }

    public int Pages { get; init; }

    [ObservableProperty]
    public partial string Title { get; set; } = Strings.ReceiptPhoto;

    [ObservableProperty]
    public partial string Subtitle { get; set; } = Strings.NotReadYet;

    [ObservableProperty]
    public partial string? AmountText { get; set; }
}

/// <summary>Receipts to finish: drafts saved by the scanner, imports and shares, oldest first.</summary>
public sealed partial class DraftsViewModel : BooksViewModel
{
    private static readonly HashSet<string> ReceiptKinds = [PhoneOpKinds.ExpenseAdd, PhoneOpKinds.RevenueAdd, PhoneOpKinds.ReceiptAttach];

    private readonly CaptureStore _store;
    private readonly ICaptureSheets _sheets;
    private readonly ICaptureNav _nav;
    private int _version;
    private bool _pruned;
    private string? _openId;

    public DraftsViewModel(IBooksHub? hub = null, CaptureStore? store = null, ICaptureSheets? sheets = null, ICaptureNav? nav = null, string? openId = null) : base(hub)
    {
        _openId = openId;
        _store = store ?? CaptureStore.ForApp();
        _sheets = sheets ?? Sheets.CaptureSheets.Instance;
        _nav = nav ?? AppCaptureNav.Instance;
        Load();
    }

    public ObservableCollection<DraftRow> Rows { get; } = [];

    public bool IsEmpty => Rows.Count == 0;

    public string CountText => StringExtensions.Plural(Rows.Count, "1 receipt".Translate(), "{0} receipts".Translate());

    protected override void OnBooksChanged() => Load();

    /// <summary>Opened with open={id}, the list shows and that receipt opens on top of it, once.</summary>
    public override void OnNavigatedTo(RouteRequest request)
    {
        if (_openId is not { } id)
            return;
        _openId = null;
        if (Rows.Any(r => r.Id == id))
            UiThread.Post(() => _nav.Open(CaptureRoutes.Draft(id)));
    }

    private void Load()
    {
        var drafts = Pending.Where(p => p.State == PendingState.Draft && ReceiptKinds.Contains(p.Kind)).OrderBy(p => p.CreatedAt).ToList();
        var keep = drafts.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
        for (var i = Rows.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(Rows[i].Id))
                Rows.RemoveAt(i);
        }
        for (var i = 0; i < drafts.Count; i++)
        {
            var existing = Rows.FirstOrDefault(r => r.Id == drafts[i].Id);
            if (existing is null)
                Rows.Insert(Math.Min(i, Rows.Count), ToRow(drafts[i]));
            else if (Rows.IndexOf(existing) != i)
                Rows.Move(Rows.IndexOf(existing), i);
        }
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CountText));
        _ = FillAsync(drafts, ++_version);
    }

    private static DraftRow ToRow(PendingItem item)
    {
        var first = item.Attachments.FirstOrDefault();
        return new DraftRow
        {
            Id = item.Id,
            CompanyUid = item.CompanyUid,
            Thumbnail = first,
            IsPdf = first is not null && ReadingCopy.IsPdf(first),
            Pages = item.Attachments.Count,
            Subtitle = Strings.SavedOn(DateText.Day(DateOnly.FromDateTime(item.CreatedAt.ToLocalTime())))
        };
    }

    /// <summary>Puts the supplier, date and total from each read on its row, reading the files off the screen's thread.</summary>
    private async Task FillAsync(IReadOnlyList<PendingItem> drafts, int version)
    {
        if (Books is not { } books)
            return;
        var records = await _store.LoadAllAsync(books.CompanyUid);
        if (version != _version)
            return;
        Apply(records);
        if (!_pruned)
        {
            _pruned = true;
            var live = drafts.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var orphan in records.Keys.Where(id => !live.Contains(id) && books.FindPending(id) is null).ToList())
                await _store.DeleteAsync(books.CompanyUid, orphan);
        }
    }

    /// <summary>Shows each draft's read or edits on its row.</summary>
    internal void Apply(IReadOnlyDictionary<string, CaptureRecord> records)
    {
        var currency = Snapshot is { } snapshot ? CurrencyInfo.From(snapshot.Company.Currency) : null;
        foreach (var row in Rows)
        {
            if (!records.TryGetValue(row.Id, out var record))
                continue;
            var edits = record.Edits;
            var read = record.Read;
            var name = edits?.CounterpartyName ?? read?.Supplier;
            var total = edits is { Total: > 0 } ? edits.Total : read?.Total;
            var date = edits?.Date ?? read?.Date;
            if (!string.IsNullOrWhiteSpace(name))
                row.Title = name;
            if (record.ReadState == ReadState.NotAReceipt && edits is null)
                row.Subtitle = Strings.NotRead;
            else if (date is { } day)
                row.Subtitle = DateText.Day(day);
            var code = edits is not null ? edits.Currency : read?.Currency;
            var foreign = Transactions.TransactionEntries.ForeignCode(code, currency?.Code);
            if (total is > 0)
                row.AmountText = Money.Format(total.Value, currency: foreign is null ? currency : Logic.CurrencyChoices.Foreign(Snapshot, foreign));
        }
    }

    [RelayCommand]
    private void Open(DraftRow? row)
    {
        if (row is not null)
            _nav.Open(CaptureRoutes.Draft(row.Id));
    }

    [RelayCommand]
    private async Task DiscardAsync(DraftRow? row)
    {
        if (row is null || Books is not { } books || !await _sheets.ConfirmDiscardAsync())
            return;
        await books.DiscardAsync(row.Id);
        await _store.DeleteAsync(row.CompanyUid, row.Id);
        Rows.Remove(row);
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CountText));
        _nav.Toast(Strings.DiscardedReceipt);
    }

    [RelayCommand]
    private void Scan() => _nav.Open(Routes.Scan);
}
