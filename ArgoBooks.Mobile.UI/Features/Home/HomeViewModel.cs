using System.Globalization;
using ArgoBooks.Mobile.UI.Controls.Charts;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.Mobile.UI.Features.Home;

public enum HomeState { NotPaired, FirstSync, Ready }

/// <summary>The Home tab: profit for the chosen period, the four tiles, what waits and what needs a look, cash flow, spending and recent activity.</summary>
public sealed partial class HomeViewModel : BooksViewModel
{
    internal const string PeriodPreference = "home.period";
    internal const string StaleDismissedPreference = "home.stale_dismissed";

    private string _periodKey;
    private bool _copyNoticeDismissed;
    private bool _rebuilding;

    public HomeViewModel(IBooksHub? hub = null) : base(hub)
    {
        _periodKey = Preferences?.GetString(PeriodPreference) is { Length: > 0 } saved ? saved : SnapPeriodKeys.ThisMonth;
        DisplaySettings.Current.Changed += OnDisplayChanged;
        Rebuild();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowContent), nameof(ShowSkeleton), nameof(ShowNotPaired))]
    public partial HomeState State { get; private set; }

    public bool ShowContent => State == HomeState.Ready;

    public bool ShowSkeleton => State == HomeState.FirstSync;

    public bool ShowNotPaired => State == HomeState.NotPaired;

    [ObservableProperty]
    public partial string Title { get; private set; } = "Argo Books";

    /// <summary>The one sync banner under the title, or null.</summary>
    [ObservableProperty]
    public partial SyncNotice? Notice { get; private set; }

    [ObservableProperty]
    public partial string? OfflineNote { get; private set; }

    [ObservableProperty]
    public partial string SelectedPeriod { get; private set; } = SnapPeriodKeys.ThisMonth;

    [ObservableProperty]
    public partial string PeriodName { get; private set; } = HomeText.PeriodName(SnapPeriodKeys.ThisMonth);

    [ObservableProperty]
    public partial HeroFigures? Hero { get; private set; }

    [ObservableProperty]
    public partial bool AmountsHidden { get; private set; }

    [ObservableProperty]
    public partial KpiFigures? MoneyIn { get; private set; }

    [ObservableProperty]
    public partial KpiFigures? MoneyOut { get; private set; }

    [ObservableProperty]
    public partial KpiFigures? Owed { get; private set; }

    [ObservableProperty]
    public partial KpiFigures? Margin { get; private set; }

    /// <summary>What customers owe by age: current, 1 to 30, 31 to 60, 61 to 90 and over 90 days.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<decimal> OwedByAge { get; private set; } = [];

    [ObservableProperty]
    public partial OutboxFigures? Outbox { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNeedsLook))]
    public partial IReadOnlyList<NeedsLookItem> NeedsLook { get; private set; } = [];

    public bool HasNeedsLook => NeedsLook.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCashFlow))]
    public partial IReadOnlyList<CashFlowPoint> CashFlow { get; private set; } = [];

    public bool HasCashFlow => CashFlow.Count > 0;

    /// <summary>The month whose callout is open, or -1.</summary>
    [ObservableProperty]
    public partial int CashFlowSelection { get; set; } = -1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSpending))]
    public partial SpendingFigures? Spending { get; private set; }

    public bool HasSpending => Spending is { Items.Count: > 0 };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecent))]
    public partial IReadOnlyList<ActivityItem> Recent { get; private set; } = [];

    public bool HasRecent => Recent.Count > 0;

    [ObservableProperty]
    public partial IReadOnlyList<QuickAction> QuickActions { get; private set; } = HomeFigures.QuickActions(null);

    private static IPreferences? Preferences => MobileApp.HasPlatform ? MobileApp.Preferences : null;

    private static DateTimeOffset Now => MobileApp.Clock.Now;

    private static DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);

    /// <summary>Shows another period everywhere on Home and remembers it for next time.</summary>
    public void SelectPeriod(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return;
        _periodKey = key;
        Preferences?.SetString(PeriodPreference, key);
        CashFlowSelection = -1;
        Rebuild();
    }

    /// <summary>Closes a banner: the stale one for the rest of the day, the copy notice for good.</summary>
    public void DismissNotice(SyncNotice notice)
    {
        if (notice.Kind == SyncNoticeKind.Stale)
            Preferences?.SetString(StaleDismissedPreference, DayKey(Today));
        else if (notice.Kind == SyncNoticeKind.CopyReplaced)
        {
            _copyNoticeDismissed = true;
            if (Books is { } books)
                _ = books.DismissNoticeAsync();
        }
        Notice = PickNotice();
    }

    public override void OnNavigatedTo(RouteRequest request)
    {
        if (request.Get("period") is { Length: > 0 } period && period != SelectedPeriod)
            SelectPeriod(period);
    }

    public override void OnClosed()
    {
        DisplaySettings.Current.Changed -= OnDisplayChanged;
        base.OnClosed();
    }

    protected override void OnCompanyChanged()
    {
        _copyNoticeDismissed = false;
        CashFlowSelection = -1;
    }

    protected override void OnBooksChanged() => Rebuild();

    [RelayCommand]
    private async Task OpenPeriodAsync()
    {
        if (!MobileApp.HasRoot)
            return;
        if (await MobileApp.Navigator.ShowSheetAsync(HomeModule.PeriodRoute, SelectedPeriod) is string key)
            SelectPeriod(key);
    }

    [RelayCommand]
    private void OpenCompanies()
    {
        if (MobileApp.HasRoot)
            MobileApp.Navigator.Open(HomeModule.CompaniesRoute);
    }

    [RelayCommand]
    private void OpenSearch() => Open(HomeModule.SearchRoute);

    [RelayCommand]
    private void OpenMore() => Open(Routes.More);

    [RelayCommand]
    private void OpenRoute(string? route)
    {
        if (!string.IsNullOrWhiteSpace(route))
            Open(route);
    }

    [RelayCommand]
    private void Pair() => Open("settings/pair");

    [RelayCommand]
    private void ToggleHideAmounts()
    {
        DisplaySettings.Current.HideAmounts = !DisplaySettings.Current.HideAmounts;
        MobileApp.Haptic(HapticKind.Tick);
    }

    [RelayCommand]
    private async Task NoticeActionAsync()
    {
        switch (Notice?.Kind)
        {
            case SyncNoticeKind.Revoked or SyncNoticeKind.NeedsPairing:
                Open("settings/pair");
                break;
            case SyncNoticeKind.AppNeedsUpdate when MobileApp.HasPlatform:
                await MobileApp.Launcher.OpenUrlAsync(HomeText.AppStoreUrl);
                break;
            case SyncNoticeKind.OlderCopy when Books is { } books:
                await books.AcceptOlderCopyAsync();
                break;
            case SyncNoticeKind.Problem:
                await RefreshCommand.ExecuteAsync(null);
                break;
        }
    }

    private static void Open(string route)
    {
        if (MobileApp.HasRoot)
            MobileApp.Navigator.Open(route);
    }

    private void OnDisplayChanged(object? sender, EventArgs e)
    {
        AmountsHidden = DisplaySettings.Current.HideAmounts;
        // Amounts in another currency are written into the rows as text, so they are written again when hiding is switched.
        if (!_rebuilding)
            Rebuild();
    }

    private void Rebuild()
    {
        _rebuilding = true;
        try
        {
            var books = Snapshot;
            if (books is not null)
                DisplaySettings.Current.ApplyCompany(books.Company);
            var currency = DisplaySettings.Current.Currency;

            Title = string.IsNullOrWhiteSpace(CompanyName) ? "Argo Books" : CompanyName;
            State = Books is null ? HomeState.NotPaired : books is null ? HomeState.FirstSync : HomeState.Ready;
            AmountsHidden = DisplaySettings.Current.HideAmounts;
            Notice = PickNotice();
            OfflineNote = HomeFigures.OfflineNote(Status, books, Now);
            Outbox = HomeFigures.Outbox(Pending, Status, Now);
            NeedsLook = HomeFigures.NeedsLook(books, Pending, Today, currency);
            QuickActions = HomeFigures.QuickActions(books);
            Recent = HomeFigures.Recent(books, Pending, Today, currency);

            var period = books is null ? null : HomeFigures.Period(books, _periodKey);
            SelectedPeriod = period?.Key ?? _periodKey;
            PeriodName = HomeText.PeriodName(SelectedPeriod, period?.Label);
            if (books is null || period is null)
            {
                Hero = null;
                MoneyIn = MoneyOut = Margin = null;
                Owed = books is null ? null : HomeFigures.Owed(books);
                OwedByAge = books is null ? [] : HomeFigures.OwedByAge(books);
                CashFlow = [];
                Spending = null;
                return;
            }

            Hero = HomeFigures.Hero(period);
            MoneyIn = HomeFigures.MoneyIn(books, period);
            MoneyOut = HomeFigures.MoneyOut(books, period);
            Owed = HomeFigures.Owed(books);
            Margin = HomeFigures.Margin(books, period);
            OwedByAge = HomeFigures.OwedByAge(books);
            CashFlow = HomeFigures.CashFlow(books, period.To);
            Spending = HomeFigures.TopSpending(books, period.Key);
        }
        finally
        {
            _rebuilding = false;
        }
    }

    private SyncNotice? PickNotice()
    {
        var dismissedDay = Preferences?.GetString(StaleDismissedPreference);
        foreach (var notice in SyncNotices.All(Status, Now.UtcDateTime))
        {
            if (notice.Kind == SyncNoticeKind.Stale && dismissedDay == DayKey(Today))
                continue;
            if (notice.Kind == SyncNoticeKind.CopyReplaced && _copyNoticeDismissed)
                continue;
            return notice;
        }
        return null;
    }

    private static string DayKey(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
