using System.Globalization;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.Mobile.UI.Features.More;

public enum ActivityGroup { NeedsALook, Waiting, Booked }

public enum ConnectionState { Offline, Online, Checking, Sending }

/// <summary>One thing made on this phone as the activity list shows it.</summary>
public sealed record ActivityItem(PendingItem Item, ActivityGroup Group, string Subtitle, string? ValueText, string? Message)
{
    public bool ShowDivider { get; init; }

    public string Title => Item.Title;

    /// <summary>A short pill, since the group heading already says where the item is.</summary>
    public string PillText => Item.State switch
    {
        PendingState.Draft => "To review",
        PendingState.Ready when Item.WaitingForComputerUpdate => "Needs update",
        PendingState.Ready => "Waiting",
        PendingState.Sending => "Sending",
        PendingState.Sent when Item.StillWaiting => "Still waiting",
        PendingState.Sent => "Sent",
        PendingState.Booked => "Added",
        PendingState.Held => "On hold",
        _ => "Not added"
    };

    public PillKind PillKind => Item.State == PendingState.Sent && Item.StillWaiting ? PillKind.Warning : StatusPill.StyleFor(Item.State).Kind;

    public Geometry? PillIcon => StatusPill.StyleFor(Item.State).Icon;

    public bool PillBusy => Item.State == PendingState.Sending;

    public decimal? Amount => ValueText is null ? Item.Amount : null;

    /// <summary>The fix-it buttons show for items that need a look and for ones the computer still hasn't taken after a week.</summary>
    public bool ShowActions => Group == ActivityGroup.NeedsALook || (Item.State == PendingState.Sent && Item.StillWaiting);

    public bool CanEdit => ShowActions && Item.CanEdit && PendingRoutes.Edit(Item) is not null;

    public bool CanRetry => ShowActions && Item.CanRetry && Item.State != PendingState.Draft;

    public bool CanDiscard => ShowActions && Item.CanDiscard;

    public string EditText => Item.State == PendingState.Draft ? "Finish" : "Edit and send again";

    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);

    public bool ShowDetail => HasMessage || ShowActions;

    public Geometry Icon => Item.State == PendingState.Draft ? Icons.PhotoCamera : Item.Kind switch
    {
        PhoneOpKinds.RevenueAdd => Icons.Payments,
        PhoneOpKinds.TripAdd => Icons.DirectionsCar,
        PhoneOpKinds.ReceiptAttach => Icons.AttachFile,
        PhoneOpKinds.PaymentRecord => Icons.Wallet,
        PhoneOpKinds.InvoiceCreate => Icons.Description,
        PhoneOpKinds.InvoiceRemind => Icons.Email,
        _ => Icons.ReceiptLong
    };

    public int Tint => Item.Kind switch
    {
        PhoneOpKinds.RevenueAdd or PhoneOpKinds.PaymentRecord => 1,
        PhoneOpKinds.TripAdd => 2,
        PhoneOpKinds.InvoiceCreate or PhoneOpKinds.InvoiceRemind => 3,
        _ => 0
    };
}

/// <summary>A sync notice with the command its banner button runs, since a banner takes no command parameter.</summary>
public sealed record ActivityNotice(SyncNotice Notice, System.Windows.Input.ICommand? Action);

/// <summary>A heading and the items under it; empty groups are left out.</summary>
public sealed record ActivitySection(ActivityGroup Group, string Title, IReadOnlyList<ActivityItem> Items);

/// <summary>Sync and activity: whether the phone is online, how fresh the books are, and every item made on this phone with what to do about it.</summary>
public sealed partial class ActivityViewModel : BooksViewModel
{
    public const string OlderCopyKeptKeyPrefix = "activity.older_copy_kept.";

    private readonly IClock _clock;
    private readonly IPreferences _preferences;
    private readonly Func<ConfirmRequest, Task<ConfirmChoice>> _confirm;
    private readonly Action<string, object?> _open;

    public ActivityViewModel(IBooksHub? hub = null, IClock? clock = null, IPreferences? preferences = null,
        Func<ConfirmRequest, Task<ConfirmChoice>>? confirm = null, Action<string, object?>? open = null) : base(hub)
    {
        _clock = clock ?? MobileApp.Clock;
        _preferences = preferences ?? MobileApp.Preferences;
        _confirm = confirm ?? ConfirmSheet.ShowAsync;
        _open = open ?? ((route, parameter) => MobileApp.Navigator.Open(route, parameter));
        Build();
    }

    [ObservableProperty]
    public partial bool HasBooks { get; private set; }

    /// <summary>"You're online", "You're offline", "Checking for updates" or "Sending".</summary>
    [ObservableProperty]
    public partial string ConnectionText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectionIcon))]
    public partial ConnectionState Connection { get; private set; }

    public Geometry ConnectionIcon => Connection switch
    {
        ConnectionState.Checking => Icons.Sync,
        ConnectionState.Sending => Icons.CloudUpload,
        ConnectionState.Online => Icons.CloudDone,
        _ => Icons.CloudOff
    };

    [ObservableProperty]
    public partial bool IsOnline { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string BooksText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ComputerText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string WaitingToSendText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string WaitingForComputerText { get; private set; } = string.Empty;

    /// <summary>Notices other than the older copy, which has its own card.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ActivityNotice> Notices { get; private set; } = [];

    [ObservableProperty]
    public partial bool ShowOlderCopy { get; private set; }

    [ObservableProperty]
    public partial string OlderCopyText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<ActivitySection> Sections { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    protected override void OnBooksChanged() => Build();

    [RelayCommand]
    private void Pair() => _open(MoreRoutes.Pair, null);

    [RelayCommand]
    private void OpenItem(ActivityItem row) => _open(PendingRoutes.Open(row.Item), row.Item);

    [RelayCommand]
    private void EditItem(ActivityItem row)
    {
        if (PendingRoutes.Edit(row.Item) is { } route)
            _open(route, row.Item);
    }

    [RelayCommand]
    private async Task RetryItemAsync(ActivityItem row)
    {
        if (Books is { } books)
            await books.RetryAsync(row.Item.Id);
    }

    [RelayCommand]
    private async Task DiscardItemAsync(ActivityItem row)
    {
        if (Books is not { } books)
            return;
        var kind = row.Item.State == PendingState.Draft ? "receipt photo" : PendingDescriber.KindName(row.Item.Kind).ToLowerInvariant();
        var request = new ConfirmRequest($"Discard this {kind}?", DiscardMessage(row.Item), "Discard");
        if (await _confirm(request) != ConfirmChoice.Confirm)
            return;
        if (!await books.DiscardAsync(row.Item.Id) && MobileApp.HasRoot)
            MobileApp.Snackbars.Show("This one is already with your computer, so it stays.");
    }

    [RelayCommand]
    private async Task UseOlderCopyAsync()
    {
        if (Books is { } books)
            await books.AcceptOlderCopyAsync();
    }

    /// <summary>Hides the older-copy card until the computer sends a different older copy.</summary>
    [RelayCommand]
    private void KeepNewerCopy()
    {
        if (Books is not { } books)
            return;
        _preferences.SetString(OlderCopyKeptKeyPrefix + books.CompanyUid, OlderCopyStamp(Status));
        Build();
    }

    public async Task NoticeActionAsync(SyncNotice notice)
    {
        switch (notice.Kind)
        {
            case SyncNoticeKind.Revoked or SyncNoticeKind.NeedsPairing:
                _open(MoreRoutes.Pair, null);
                break;
            case SyncNoticeKind.AppNeedsUpdate:
                await MobileApp.Launcher.OpenUrlAsync(MoreRoutes.StoreUrl);
                break;
            case SyncNoticeKind.Problem:
                await RefreshCommand.ExecuteAsync(null);
                break;
        }
    }

    public async Task DismissNoticeAsync(SyncNotice notice)
    {
        if (notice.Kind == SyncNoticeKind.CopyReplaced && Books is { } books)
            await books.DismissNoticeAsync();
    }

    private void Build()
    {
        var now = _clock.Now;
        var status = Status;
        HasBooks = Books is not null;
        IsOnline = status.Online;
        IsBusy = status.Refreshing || status.Sending;
        (ConnectionText, Connection) = status switch
        {
            { Refreshing: true } => ("Checking for updates", ConnectionState.Checking),
            { Sending: true } => ("Sending", ConnectionState.Sending),
            { Online: true } => ("You're online", ConnectionState.Online),
            _ => ("You're offline", ConnectionState.Offline)
        };

        BooksText = status.BooksUpdatedAt is { } updated ? Ago(updated, now)
            : status.WaitingForFirstSync ? "On their way" : "Not yet";
        ComputerText = status.ComputerLastSeenAt is { } seen ? Ago(seen, now) : "Not yet";

        var pending = Pending;
        WaitingToSendText = Count(pending.Count(p => p.State is PendingState.Ready or PendingState.Sending));
        WaitingForComputerText = Count(pending.Count(p => p.State == PendingState.Sent));

        ShowOlderCopy = status.OlderCopy && Books is { } books
            && _preferences.GetString(OlderCopyKeptKeyPrefix + books.CompanyUid) != OlderCopyStamp(status);
        OlderCopyText = OlderCopyWords(status, DateOnly.FromDateTime(now.LocalDateTime));
        Notices = SyncNotices.All(status, now.UtcDateTime)
            .Where(n => n.Kind != SyncNoticeKind.OlderCopy)
            .Select(n => new ActivityNotice(n, n.ActionText is null ? null : new AsyncRelayCommand(() => NoticeActionAsync(n))))
            .ToList();

        Sections = Group(pending, Snapshot, now);
        IsEmpty = Sections.Count == 0;
    }

    /// <summary>Sorts the items into Needs a look, Waiting and In your books, newest first in each.</summary>
    public static IReadOnlyList<ActivitySection> Group(IReadOnlyList<PendingItem> pending, PhoneSnapshot? books, DateTimeOffset now)
    {
        var sections = new List<ActivitySection>();
        Add(ActivityGroup.NeedsALook, "Needs a look", pending.Where(p => p.NeedsAttention || p.State == PendingState.Draft));
        Add(ActivityGroup.Waiting, "Waiting", pending.Where(p => p.State is PendingState.Ready or PendingState.Sending or PendingState.Sent));
        Add(ActivityGroup.Booked, "In your books for 30 days", pending.Where(p => p.State == PendingState.Booked));
        return sections;

        void Add(ActivityGroup group, string title, IEnumerable<PendingItem> items)
        {
            var rows = items.OrderByDescending(p => p.UpdatedAt)
                .Select((p, i) => Row(p, group, books, now) with { ShowDivider = i > 0 })
                .ToList();
            if (rows.Count > 0)
                sections.Add(new ActivitySection(group, title, rows));
        }
    }

    public static ActivityItem Row(PendingItem item, ActivityGroup group, PhoneSnapshot? books, DateTimeOffset now)
    {
        var kind = item.State == PendingState.Draft ? "Receipt photo" : PendingDescriber.KindName(item.Kind);
        var when = item.State switch
        {
            PendingState.Booked when item.BookedAt is { } booked => "added " + Ago(booked, now),
            PendingState.Sent when item.SentAt is { } sent => "sent " + Ago(sent, now),
            _ => "saved " + Ago(item.CreatedAt, now)
        };
        var subtitle = kind == item.Title ? Capitalize(when) : $"{kind}, {when}";
        string? value = null;
        if (item.Kind == PhoneOpKinds.TripAdd && Distance(item) is { } distance)
        {
            var unit = books?.Company.MileageUnit == SnapCompany.Miles ? "mi" : "km";
            value = distance.ToString("#,0.#", CultureInfo.InvariantCulture) + " " + unit;
        }
        var message = group switch
        {
            ActivityGroup.NeedsALook when item.State == PendingState.Draft => "Photos saved. Add the details to send it.",
            ActivityGroup.NeedsALook => item.Error ?? item.Result?.Message,
            _ when item.WaitingForComputerUpdate => "Waits here until Argo Books on your computer is updated.",
            _ when item.State == PendingState.Sent && item.StillWaiting => "Your computer hasn't added this yet. Open Argo Books on it, or send it again.",
            _ => null
        };
        return new ActivityItem(item, group, subtitle, value, message);
    }

    public static string Count(int count) => count switch
    {
        0 => "Nothing",
        1 => "1 item",
        _ => $"{count:N0} items"
    };

    private static string DiscardMessage(PendingItem item) => item.State switch
    {
        PendingState.Booked => "It stays in your books on your computer. Only this phone's copy and its photos go.",
        PendingState.Sent => "It's removed from this phone. If your computer already has it, it still adds it.",
        _ => "It's removed from this phone and never reaches your computer."
    };

    public static string OlderCopyWords(SyncStatus status, DateOnly today)
    {
        var from = status.OlderCopyGeneratedAt is { } built
            ? DateText.Day(LocalDay(built), today) switch
            {
                "Today" => " from earlier today",
                "Yesterday" => " from yesterday",
                var day => " from " + day
            }
            : string.Empty;
        return $"Your computer sent a copy of your books{from}, older than the one on this phone. It may come from a backup or another copy of the company file.";
    }

    private static decimal? Distance(PendingItem item)
    {
        try
        {
            return item.Op?.DataAs<TripAddData>().Distance;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static string OlderCopyStamp(SyncStatus status) =>
        (status.OlderCopyGeneratedAt ?? DateTime.MinValue).Ticks.ToString(CultureInfo.InvariantCulture);

    private static string Ago(DateTime utc, DateTimeOffset now) =>
        RelativeTime.Format(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), now);

    private static DateOnly LocalDay(DateTime utc) =>
        DateOnly.FromDateTime(DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime());

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
