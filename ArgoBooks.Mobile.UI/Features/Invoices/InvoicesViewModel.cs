using System.Windows.Input;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

public enum InvoiceFilter { All, Outstanding, Overdue, Paid, Drafts }

public static class InvoiceFilters
{
    public static InvoiceFilter Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "outstanding" or "open" or "unpaid" => InvoiceFilter.Outstanding,
        "overdue" => InvoiceFilter.Overdue,
        "paid" => InvoiceFilter.Paid,
        "drafts" or "draft" => InvoiceFilter.Drafts,
        _ => InvoiceFilter.All
    };
}

/// <summary>A group title in the invoice list, such as "December 2026" or "31 to 60 days overdue", with its total.</summary>
public sealed record InvoiceGroupHeader(string Title, string? Trailing, Thickness Padding);

/// <summary>One invoice in the list: one from the books, or one made on this phone that the books do not have yet.</summary>
public sealed class InvoiceRowItem
{
    public required string Id { get; init; }

    public required string CustomerName { get; init; }

    /// <summary>When it is due, or where a phone-made invoice has got to.</summary>
    public required string Subtitle { get; init; }

    /// <summary>The invoice number, with part payments or a pending rate after it.</summary>
    public string? Detail { get; init; }

    /// <summary>A payment from this phone that is on its way to the computer.</summary>
    public string? Note { get; init; }

    public decimal? Amount { get; init; }

    public CurrencyInfo? Currency { get; init; }

    public required PillLook Pill { get; init; }

    /// <summary>Phone-made invoices have long status words, so their pill gets its own line.</summary>
    public bool PillBelow { get; init; }

    public int SubtitleSpan => PillBelow ? 2 : 1;

    public SegmentPosition Position { get; set; }

    public bool IsFromPhone { get; init; }

    public required ICommand OpenCommand { get; init; }
}

/// <summary>One figure of the summary strip; tapping it shows the matching invoices.</summary>
public sealed record SummaryFigure(string Label, decimal Amount, string Detail, ICommand Command, bool ShowWarning = false);

/// <summary>The Invoices tab: who owes what, filtered and searched, with invoices made on this phone on top until the books have them.</summary>
public sealed partial class InvoicesViewModel : BooksViewModel
{
    private const string StaleDismissedKey = SyncNotices.StaleDismissedKey;
    private static readonly Thickness FirstHeaderPadding = new(4, 4, 4, 8);
    private static readonly Thickness HeaderPadding = new(4, 20, 4, 8);

    private readonly IInvoiceUi _ui;
    private RouteRequest? _lastRequest;
    private bool _noticeDismissed;

    public InvoicesViewModel(string? filter = null, IBooksHub? hub = null, IInvoiceUi? ui = null) : base(hub)
    {
        _ui = ui ?? AppInvoiceUi.Instance;
        Filter = InvoiceFilters.Parse(filter);
        DisplaySettings.Current.Changed += OnDisplayChanged;
        Rebuild();
    }

    [ObservableProperty]
    public partial InvoiceFilter Filter { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    /// <summary>Group headers and rows, in order, for the virtualized list.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<object> Items { get; private set; } = [];

    [ObservableProperty]
    public partial SummaryFigure? OutstandingFigure { get; private set; }

    [ObservableProperty]
    public partial SummaryFigure? OverdueFigure { get; private set; }

    [ObservableProperty]
    public partial SummaryFigure? PaidFigure { get; private set; }

    /// <summary>Shown under the summary when part of the receivables waits for an exchange rate.</summary>
    [ObservableProperty]
    public partial string? SummaryNote { get; private set; }

    /// <summary>"4 invoices · $11,361.37 to collect" above the list.</summary>
    [ObservableProperty]
    public partial string? CountLine { get; private set; }

    [ObservableProperty]
    public partial bool HasBooks { get; private set; }

    [ObservableProperty]
    public partial bool ShowEmpty { get; private set; }

    [ObservableProperty]
    public partial Geometry? EmptyIcon { get; private set; }

    [ObservableProperty]
    public partial string? EmptyTitle { get; private set; }

    [ObservableProperty]
    public partial string? EmptyMessage { get; private set; }

    [ObservableProperty]
    public partial string? EmptyActionText { get; private set; }

    [ObservableProperty]
    public partial ICommand? EmptyCommand { get; private set; }

    [ObservableProperty]
    public partial SyncNotice? Notice { get; private set; }

    /// <summary>The FAB shows once there are books to make an invoice in.</summary>
    [ObservableProperty]
    public partial bool CanCreate { get; private set; }

    /// <summary>The Clear button ends the chip row while a filter or search is on.</summary>
    [ObservableProperty]
    public partial bool CanClear { get; private set; }

    public bool IsAll
    {
        get => Filter == InvoiceFilter.All;
        set => SetChip(InvoiceFilter.All, value);
    }

    public bool IsOutstanding
    {
        get => Filter == InvoiceFilter.Outstanding;
        set => SetChip(InvoiceFilter.Outstanding, value);
    }

    public bool IsOverdue
    {
        get => Filter == InvoiceFilter.Overdue;
        set => SetChip(InvoiceFilter.Overdue, value);
    }

    public bool IsPaid
    {
        get => Filter == InvoiceFilter.Paid;
        set => SetChip(InvoiceFilter.Paid, value);
    }

    public bool IsDrafts
    {
        get => Filter == InvoiceFilter.Drafts;
        set => SetChip(InvoiceFilter.Drafts, value);
    }

    /// <summary>The rows the list shows, without the headers, for tests and for the count line.</summary>
    public IEnumerable<InvoiceRowItem> Rows => Items.OfType<InvoiceRowItem>();

    public override void OnNavigatedTo(RouteRequest request)
    {
        // Going back to the tab hands over the request it was opened with again, which must not undo a filter the user picked since.
        if (ReferenceEquals(request, _lastRequest))
            return;
        _lastRequest = request;
        if (request.Get("filter") is { } filter)
        {
            SearchText = string.Empty;
            Filter = InvoiceFilters.Parse(filter);
        }
    }

    public override void OnClosed()
    {
        DisplaySettings.Current.Changed -= OnDisplayChanged;
        base.OnClosed();
    }

    protected override void OnBooksChanged() => Rebuild();

    protected override void OnCompanyChanged()
    {
        _noticeDismissed = false;
        SearchText = string.Empty;
        Filter = InvoiceFilter.All;
    }

    partial void OnFilterChanged(InvoiceFilter value)
    {
        OnPropertyChanged(nameof(IsAll));
        OnPropertyChanged(nameof(IsOutstanding));
        OnPropertyChanged(nameof(IsOverdue));
        OnPropertyChanged(nameof(IsPaid));
        OnPropertyChanged(nameof(IsDrafts));
        Rebuild();
    }

    partial void OnSearchTextChanged(string value) => Rebuild();

    [RelayCommand]
    private void NewInvoice() => _ui.Open(Routes.NewInvoice);

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = string.Empty;
        Filter = InvoiceFilter.All;
    }

    [RelayCommand]
    private void ShowFilter(InvoiceFilter filter) => Filter = filter;

    [RelayCommand]
    private async Task NoticeActionAsync()
    {
        if (Notice is not { } notice || Books is not { } books)
            return;
        switch (notice.Kind)
        {
            case SyncNoticeKind.Revoked or SyncNoticeKind.NeedsPairing:
                _ui.Open("settings/pair");
                break;
            case SyncNoticeKind.AppNeedsUpdate:
                await _ui.OpenUrlAsync("https://play.google.com/store/apps/details?id=com.argorobots.argobooks");
                break;
            case SyncNoticeKind.OlderCopy:
                await books.AcceptOlderCopyAsync();
                break;
            case SyncNoticeKind.Problem:
                await RefreshCommand.ExecuteAsync(null);
                break;
        }
    }

    /// <summary>Closing the stale notice hides it for the rest of the day; closing the copy notice hides it for good.</summary>
    public void DismissNotice()
    {
        if (Notice is not { } notice)
            return;
        if (notice.Kind == SyncNoticeKind.CopyReplaced && Books is { } books)
            _ = books.DismissNoticeAsync();
        else if (notice.Kind == SyncNoticeKind.Stale && MobileApp.HasPlatform)
            MobileApp.Preferences.SetString(StaleDismissedKey, DateText.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        _noticeDismissed = true;
        Notice = null;
    }

    private void SetChip(InvoiceFilter chip, bool on)
    {
        if (on)
            Filter = chip;
        else if (Filter == chip && chip != InvoiceFilter.All)
            Filter = InvoiceFilter.All;
        else if (chip == InvoiceFilter.All)
            // A tap on the chip that is already on would turn it off, so the chip is told to show it on again.
            UiThread.Post(() => OnPropertyChanged(nameof(IsAll)));
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Rebuild();

    private void Rebuild()
    {
        var books = Snapshot;
        var today = DateText.Today;
        Notice = PickNotice();
        HasBooks = books is not null;
        CanCreate = books is not null;
        CanClear = Filter != InvoiceFilter.All || SearchText.Trim().Length > 0;

        if (books is null)
        {
            Items = [];
            OutstandingFigure = OverdueFigure = PaidFigure = null;
            SummaryNote = null;
            CountLine = null;
            if (Books is null)
                SetEmpty(Icons.Link, "Pair this phone to see your invoices".Translate(), "Open Argo Books on your computer, then pair this phone from Settings.".Translate(),
                    "Pair this phone".Translate(), new RelayCommand(() => _ui.Open("settings/pair")));
            else
                SetEmpty(Icons.Schedule, "Your books are on their way".Translate(), "Keep Argo Books open on your computer for a moment.".Translate(), null, null);
            return;
        }

        BuildSummary(books, today);
        SummaryNote = books.Figures.Receivables.Pending ? "Part of this waits for an exchange rate on your computer.".Translate() : null;

        var query = SearchText.Trim();
        var phoneMade = Filter is InvoiceFilter.All or InvoiceFilter.Outstanding
            ? Pending.Where(p => p.Kind == PhoneOpKinds.InvoiceCreate && !InvoiceLook.HasArrived(p, books) && Matches(p, books, query)).ToList()
            : [];
        var paymentsOnTheirWay = Pending
            .Where(p => p.Kind == PhoneOpKinds.PaymentRecord && p.State != PendingState.Booked)
            .Select(p => (Item: p, InvoiceId: InvoiceLook.TargetInvoiceId(p)))
            .Where(p => p.InvoiceId is not null)
            .GroupBy(p => p.InvoiceId!)
            .ToDictionary(g => g.Key, g => g.First().Item);

        var shown = books.Lists.Invoices.Where(i => InFilter(i, today) && Matches(i, query)).ToList();
        var items = new List<object>();
        if (phoneMade.Count > 0)
            AddGroup(items, "From this phone".Translate(), null, phoneMade.Select(p => PhoneRow(p, books)).ToList());
        foreach (var (title, trailing, invoices) in Group(shown, today))
            AddGroup(items, title, trailing, invoices.Select(i => BookRow(i, today, paymentsOnTheirWay.GetValueOrDefault(i.Id))).ToList());
        Items = items;

        CountLine = shown.Count + phoneMade.Count == 0 ? null : CountText(shown, phoneMade.Count);
        if (items.Count > 0)
        {
            ShowEmpty = false;
            return;
        }
        if (books.Lists.Invoices.Count == 0 && query.Length == 0 && Filter == InvoiceFilter.All)
            SetEmpty(Icons.ReceiptLong, "No invoices yet".Translate(), "Invoices you make here or on your computer show up here.".Translate(), "New invoice".Translate(), NewInvoiceCommand);
        else if (query.Length > 0)
            SetEmpty(Icons.Search, "No invoices match “{0}”".TranslateFormat(query), "Try a customer's name, an invoice number or an item.".Translate(), "Clear search".Translate(), ClearFiltersCommand);
        else
        {
            var (title, message) = Filter switch
            {
                InvoiceFilter.Outstanding => ("Nothing left to collect".Translate(), "Every invoice you've sent is paid.".Translate()),
                InvoiceFilter.Overdue => ("Nothing overdue".Translate(), "Invoices that pass their due date show up here.".Translate()),
                InvoiceFilter.Paid => ("No paid invoices yet".Translate(), "Invoices show up here once they're paid in full.".Translate()),
                InvoiceFilter.Drafts => ("No drafts".Translate(), "Invoices you start on your computer and haven't sent show up here.".Translate()),
                _ => ("Nothing matches these filters".Translate(), "Try another filter.".Translate())
            };
            SetEmpty(Icons.FilterList, title, message, "Show all invoices".Translate(), ClearFiltersCommand);
        }
    }

    private void SetEmpty(Geometry icon, string title, string? message, string? actionText, ICommand? command)
    {
        ShowEmpty = true;
        EmptyIcon = icon;
        EmptyTitle = title;
        EmptyMessage = message;
        EmptyActionText = actionText;
        EmptyCommand = command;
    }

    private SyncNotice? PickNotice()
    {
        var notice = SyncNotices.For(Status);
        if (notice is null)
            return null;
        // The empty state already says the books are on their way.
        if (notice.Kind == SyncNoticeKind.FirstSync && Snapshot is null)
            return null;
        if (_noticeDismissed && notice.CanDismiss)
            return null;
        if (notice.Kind == SyncNoticeKind.Stale && MobileApp.HasPlatform
            && MobileApp.Preferences.GetString(StaleDismissedKey) == DateText.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
            return null;
        return notice;
    }

    private void BuildSummary(PhoneSnapshot books, DateOnly today)
    {
        var receivables = books.Figures.Receivables;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        // The money that came in this month on invoices in the company's currency, refunds and write-offs left out.
        var paid = books.Lists.Invoices
            .Where(i => !i.Pending)
            .SelectMany(i => i.Payments)
            .Where(p => p.Amount > 0 && !p.IsRefund && !p.IsCreditNote && !p.IsBadDebt && p.Date >= monthStart && p.Date <= today)
            .Sum(p => p.Amount);
        OutstandingFigure = new SummaryFigure("Outstanding".Translate(), receivables.Outstanding, Count(receivables.OutstandingCount),
            ShowFilterCommand.WithParameter(InvoiceFilter.Outstanding));
        OverdueFigure = new SummaryFigure("Overdue".Translate(), receivables.Overdue, Count(receivables.OverdueCount),
            ShowFilterCommand.WithParameter(InvoiceFilter.Overdue), receivables.OverdueCount > 0);
        PaidFigure = new SummaryFigure("Paid".Translate(), paid, "this month".Translate(), ShowFilterCommand.WithParameter(InvoiceFilter.Paid));
    }

    private bool InFilter(SnapInvoice invoice, DateOnly today) => Filter switch
    {
        InvoiceFilter.Outstanding => invoice.IsOpen,
        InvoiceFilter.Overdue => invoice.IsOpen && InvoiceLook.IsOverdue(invoice, today),
        InvoiceFilter.Paid => InvoiceLook.IsPaid(invoice),
        InvoiceFilter.Drafts => invoice.IsDraft,
        _ => true
    };

    private IEnumerable<(string Title, string? Trailing, IReadOnlyList<SnapInvoice> Invoices)> Group(List<SnapInvoice> invoices, DateOnly today)
    {
        switch (Filter)
        {
            case InvoiceFilter.Outstanding:
            {
                var late = invoices.Where(i => InvoiceLook.IsOverdue(i, today)).OrderBy(i => i.DueDate).ToList();
                var onTime = invoices.Where(i => !InvoiceLook.IsOverdue(i, today)).OrderBy(i => i.DueDate).ToList();
                if (late.Count > 0)
                    yield return ("Overdue".Translate(), SumOfBalances(late), late);
                if (onTime.Count > 0)
                    yield return ("Not due yet".Translate(), SumOfBalances(onTime), onTime);
                break;
            }
            case InvoiceFilter.Overdue:
            {
                // Oldest debts first, in the same age bands as the receivables report.
                (string Title, Func<int, bool> Holds)[] bands =
                [
                    ("Over 90 days overdue".Translate(), d => d > 90),
                    ("61 to 90 days overdue".Translate(), d => d is > 60 and <= 90),
                    ("31 to 60 days overdue".Translate(), d => d is > 30 and <= 60),
                    ("1 to 30 days overdue".Translate(), d => d <= 30)
                ];
                foreach (var (title, holds) in bands)
                {
                    var band = invoices.Where(i => holds(InvoiceLook.DaysOverdue(i, today))).OrderBy(i => i.DueDate).ToList();
                    if (band.Count > 0)
                        yield return (title, SumOfBalances(band), band);
                }
                break;
            }
            default:
                foreach (var month in invoices.GroupBy(i => new DateOnly(i.IssueDate.Year, i.IssueDate.Month, 1)).OrderByDescending(g => g.Key))
                {
                    var list = month.OrderByDescending(i => i.IssueDate).ToList();
                    yield return (DateText.Month(month.Key), SumOf(list, i => i.Total), list);
                }
                break;
        }
    }

    private static string? SumOfBalances(IReadOnlyList<SnapInvoice> invoices) => SumOf(invoices, i => i.Balance);

    /// <summary>The group's total in the company's currency; invoices still waiting for a rate stay out of it.</summary>
    private static string? SumOf(IReadOnlyList<SnapInvoice> invoices, Func<SnapInvoice, decimal> amount)
    {
        var counted = invoices.Where(i => !i.Pending).ToList();
        return counted.Count == 0 ? null : Money.Display(counted.Sum(amount));
    }

    private void AddGroup(List<object> items, string title, string? trailing, List<InvoiceRowItem> rows)
    {
        if (rows.Count == 0)
            return;
        items.Add(new InvoiceGroupHeader(title, trailing, items.Count == 0 ? FirstHeaderPadding : HeaderPadding));
        for (var i = 0; i < rows.Count; i++)
        {
            rows[i].Position = CardSegment.For(i, rows.Count);
            items.Add(rows[i]);
        }
    }

    private InvoiceRowItem BookRow(SnapInvoice invoice, DateOnly today, PendingItem? paymentOnItsWay)
    {
        var currency = InvoiceLook.CurrencyOf(invoice, Snapshot);
        var detail = string.IsNullOrWhiteSpace(invoice.Number) ? "Invoice".Translate() : invoice.Number;
        if (invoice.Pending)
            detail += " \u00B7 " + "In {0}, rate pending".TranslateFormat(invoice.Currency);
        else if (invoice.IsOpen && invoice.AmountPaid > 0)
            detail += " \u00B7 " + "{0} paid".TranslateFormat(Money.Display(invoice.AmountPaid, currency: currency));
        return new InvoiceRowItem
        {
            Id = invoice.Id,
            CustomerName = string.IsNullOrWhiteSpace(invoice.CustomerName) ? "Customer".Translate() : invoice.CustomerName,
            Subtitle = InvoiceLook.DueText(invoice, today),
            Detail = detail,
            Note = paymentOnItsWay is null ? null : InvoiceLook.PendingPaymentNote(paymentOnItsWay, InvoiceLook.OriginalCurrencyOf(invoice, Snapshot)),
            Amount = invoice.IsOpen ? invoice.Balance : invoice.Total,
            Currency = currency,
            Pill = InvoiceLook.Pill(invoice, today),
            OpenCommand = new RelayCommand(() => _ui.Open(Routes.Invoice(invoice.Id)))
        };
    }

    private InvoiceRowItem PhoneRow(PendingItem item, PhoneSnapshot books)
    {
        var subtitle = item.State switch
        {
            PendingState.Booked when item.Result?.RecordLabel is { Length: > 0 } number => number,
            PendingState.Rejected or PendingState.Held => "Tap to see what it needs".Translate(),
            PendingState.Draft => "Not sent to your computer yet".Translate(),
            _ => "Waiting for your computer".Translate()
        };
        return new InvoiceRowItem
        {
            Id = item.Id,
            CustomerName = string.IsNullOrWhiteSpace(item.Title) ? "New invoice".Translate() : item.Title,
            Subtitle = subtitle,
            Amount = item.Amount,
            Currency = DisplaySettings.Current.Currency,
            Pill = PillLook.ForRow(item),
            PillBelow = true,
            IsFromPhone = true,
            OpenCommand = new RelayCommand(() => _ui.Open(Routes.Invoice(item.Id)))
        };
    }

    private bool Matches(SnapInvoice invoice, string query)
    {
        if (query.Length == 0)
            return true;
        return Contains(invoice.CustomerName, query)
            || Contains(invoice.Number, query)
            || invoice.Lines.Any(l => Contains(l.Description, query) || Contains(l.ProductName, query))
            || Contains(Money.Format(invoice.Total), query)
            || Contains(Money.Format(invoice.Balance), query);
    }

    private static bool Matches(PendingItem item, PhoneSnapshot books, string query) =>
        query.Length == 0 || Contains(item.Title, query) || Contains(item.Result?.RecordLabel, query);

    private static bool Contains(string? text, string query) =>
        text is not null && text.Contains(query, StringComparison.OrdinalIgnoreCase);

    private string CountText(IReadOnlyList<SnapInvoice> invoices, int fromPhone)
    {
        var total = invoices.Count + fromPhone;
        if (SearchText.Trim().Length > 0)
            return total == 1 ? "1 invoice matches".Translate() : "{0} invoices match".TranslateFormat(total.ToString("N0", PhoneLanguage.Culture));
        var count = Count(total);
        var open = invoices.Where(i => i.IsOpen && !i.Pending).ToList();
        if (Filter is InvoiceFilter.Outstanding or InvoiceFilter.Overdue && open.Count > 0)
            return count + " \u00B7 " + "{0} to collect".TranslateFormat(Money.Display(open.Sum(i => i.Balance)));
        return count;
    }

    private static string Count(int count) => StringExtensions.Plural(count, "1 invoice".Translate(), "{0} invoices".Translate());
}

internal static class CommandParameters
{
    /// <summary>A command that runs this one with a fixed parameter, for buttons in lists built in code.</summary>
    public static ICommand WithParameter<T>(this IRelayCommand<T> command, T parameter) =>
        new RelayCommand(() => command.Execute(parameter));
}
