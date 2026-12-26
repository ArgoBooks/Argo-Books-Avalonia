using System.Globalization;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>The banner a contacts screen shows about the books' sync; Kind is null for the offline note.</summary>
public sealed record ContactsNotice(string Text, PillKind Tone, Geometry Icon, string? ActionText, bool CanDismiss, SyncNoticeKind? Kind);

/// <summary>What every contacts screen shares: the sync banner, opening routes, the phone's launcher and today's date.</summary>
public abstract partial class ContactsViewModel : BooksViewModel
{
    internal const string StaleDismissedKey = SyncNotices.StaleDismissedKey;

    private readonly IExternalLauncher? _launcher;

    protected ContactsViewModel(IBooksHub? hub, IExternalLauncher? launcher) : base(hub)
    {
        _launcher = launcher;
        DisplaySettings.Current.Changed += OnDisplayChanged;
    }

    /// <summary>Opens a route; tests replace it to see where a tap goes.</summary>
    public Action<string> Navigate { get; set; } = OpenRoute;

    /// <summary>The day "this year" and due dates count from: the phone's today.</summary>
    public DateOnly Today => DateText.Today;

    [ObservableProperty]
    public partial ContactsNotice? Notice { get; private set; }

    protected IExternalLauncher Launcher => _launcher ?? MobileApp.Launcher;

    /// <summary>True until the first copy of the books arrives after pairing.</summary>
    public bool IsWaitingForBooks => Snapshot is null;

    public override void OnClosed()
    {
        DisplaySettings.Current.Changed -= OnDisplayChanged;
        base.OnClosed();
    }

    /// <summary>Builds everything the screen shows again; runs after any change to the books, the status or the display settings.</summary>
    protected abstract void Rebuild();

    protected override void OnBooksChanged()
    {
        OnPropertyChanged(nameof(IsWaitingForBooks));
        Notice = NoticeFor(Status);
        Rebuild();
    }

    protected void RefreshNotice() => Notice = NoticeFor(Status);

    [RelayCommand]
    private async Task NoticeActionAsync()
    {
        switch (Notice?.Kind)
        {
            case SyncNoticeKind.Revoked or SyncNoticeKind.NeedsPairing:
                Navigate(ContactsText.PairRoute);
                break;
            case SyncNoticeKind.AppNeedsUpdate:
                await Launcher.OpenUrlAsync(ContactsText.StoreUrl);
                break;
            case SyncNoticeKind.OlderCopy when Books is { } books:
                await books.AcceptOlderCopyAsync();
                break;
            case SyncNoticeKind.Problem:
                await RefreshCommand.ExecuteAsync(null);
                break;
        }
    }

    [RelayCommand]
    private async Task DismissNoticeAsync()
    {
        switch (Notice?.Kind)
        {
            case SyncNoticeKind.CopyReplaced when Books is { } books:
                await books.DismissNoticeAsync();
                break;
            case SyncNoticeKind.Stale when MobileApp.HasPlatform:
                MobileApp.Preferences.SetString(StaleDismissedKey, DayKey(Today));
                break;
        }
        Notice = null;
    }

    private ContactsNotice? NoticeFor(SyncStatus status)
    {
        if (SyncNotices.For(status) is { } notice)
        {
            if (notice.Kind == SyncNoticeKind.Stale && StaleDismissedToday())
                return null;
            return new ContactsNotice(notice.Text, notice.Tone, notice.Icon, notice.ActionText, notice.CanDismiss, notice.Kind);
        }
        // The first copy has its own empty state, so offline only needs saying once there are books to read.
        if (!status.Online && Snapshot is not null)
            return new ContactsNotice(SyncNotices.OfflineText(status), PillKind.Info, Icons.CloudOff, null, false, null);
        return null;
    }

    private bool StaleDismissedToday() =>
        MobileApp.HasPlatform && MobileApp.Preferences.GetString(StaleDismissedKey) == DayKey(Today);

    private static string DayKey(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void OnDisplayChanged(object? sender, EventArgs e) => Rebuild();

    private static void OpenRoute(string route)
    {
        if (MobileApp.HasRoot)
            MobileApp.Navigator.Open(route);
    }
}
