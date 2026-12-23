using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>What every insights page shares: the sync banner, whether the books have arrived, and the company's currency.</summary>
public abstract partial class InsightsViewModel : BooksViewModel
{
    private SyncNotice? _notice;

    protected InsightsViewModel(IBooksHub? hub) : base(hub)
    {
    }

    /// <summary>The banner's words, or null when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string? NoticeText { get; private set; }

    [ObservableProperty]
    public partial PillKind NoticeKind { get; private set; }

    [ObservableProperty]
    public partial Geometry? NoticeIcon { get; private set; }

    [ObservableProperty]
    public partial string? NoticeAction { get; private set; }

    /// <summary>True until the first copy of the books arrives from the computer.</summary>
    [ObservableProperty]
    public partial bool IsWaiting { get; private set; }

    /// <summary>The company's currency from the books, or the phone's setting before they arrive.</summary>
    protected CurrencyInfo CompanyCurrency =>
        Snapshot is { } books ? CurrencyInfo.From(books.Company.Currency) : DisplaySettings.Current.Currency;

    /// <summary>Reads the sync status into the banner; call it at the start of every rebuild.</summary>
    protected void UpdateNotice()
    {
        IsWaiting = Snapshot is null;
        var notice = SyncNotices.For(Status);
        // The page's own "on their way" state says this already.
        if (notice?.Kind == SyncNoticeKind.FirstSync)
            notice = null;
        _notice = notice;
        if (notice is not null)
        {
            NoticeText = notice.Text;
            NoticeKind = notice.Tone;
            NoticeIcon = notice.Icon;
            NoticeAction = notice.Kind is SyncNoticeKind.Problem or SyncNoticeKind.Revoked or SyncNoticeKind.NeedsPairing or SyncNoticeKind.OlderCopy
                ? notice.ActionText
                : null;
        }
        else if (!Status.Online && Snapshot is not null)
        {
            NoticeText = SyncNotices.OfflineText(Status);
            NoticeKind = PillKind.Neutral;
            NoticeIcon = Icons.CloudOff;
            NoticeAction = null;
        }
        else
        {
            NoticeText = null;
            NoticeAction = null;
            NoticeIcon = null;
        }
    }

    [RelayCommand]
    private async Task NoticeActionAsync()
    {
        switch (_notice?.Kind)
        {
            case SyncNoticeKind.Problem:
                await RefreshCommand.ExecuteAsync(null);
                break;
            case SyncNoticeKind.Revoked or SyncNoticeKind.NeedsPairing:
                if (MobileApp.HasRoot)
                    MobileApp.Navigator.Open("settings/pair");
                break;
            case SyncNoticeKind.OlderCopy:
                if (Books is { } books)
                    await books.AcceptOlderCopyAsync();
                break;
        }
    }

    /// <summary>Opens a route when the app is running; tests have no app, so it records the route instead.</summary>
    protected void Open(string route, object? parameter = null)
    {
        LastRoute = route;
        if (MobileApp.HasRoot)
            MobileApp.Navigator.Open(route, parameter);
    }

    /// <summary>The route the page last asked to open, for tests.</summary>
    public string? LastRoute { get; private set; }
}
