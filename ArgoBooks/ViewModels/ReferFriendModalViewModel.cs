using System.Collections.ObjectModel;
using ArgoBooks.Controls;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Refer a friend window: this copy's link to share, the friends who joined through it and the free months they earned.</summary>
public partial class ReferFriendModalViewModel : ViewModelBase
{
    private const string FallbackTermsUrl = "https://argorobots.com/legal/referral-terms.php";

    private readonly Func<CancellationToken, Task<ReferStatus?>> _fetch;
    private readonly Func<ReferStatus, Task> _apply;
    private readonly Func<string, Task<bool>> _copy;
    private readonly Func<string, bool> _openLink;
    private readonly TimeSpan _copiedFor;
    private CancellationTokenSource? _loading;
    private string _termsUrl = FallbackTermsUrl;

    public ReferFriendModalViewModel() : this(ReferFriendMonths.FetchAsync, ReferFriendMonths.ApplyAsync, App.CopyToClipboardAsync, UrlHelper.SafeOpenUrl, TimeSpan.FromSeconds(2))
    {
    }

    public ReferFriendModalViewModel(Func<CancellationToken, Task<ReferStatus?>> fetch, Func<ReferStatus, Task> apply,
        Func<string, Task<bool>> copy, Func<string, bool> openLink, TimeSpan copiedFor)
    {
        _fetch = fetch;
        _apply = apply;
        _copy = copy;
        _openLink = openLink;
        _copiedFor = copiedFor;
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasError;

    [ObservableProperty]
    private bool _isLoaded;

    [ObservableProperty]
    private string _link = string.Empty;

    [ObservableProperty]
    private string _message = string.Empty;

    [ObservableProperty]
    private int _joined;

    [ObservableProperty]
    private int _paying;

    [ObservableProperty]
    private int _monthsEarned;

    [ObservableProperty]
    private bool _showPanel;

    [ObservableProperty]
    private string _panelTitle = string.Empty;

    [ObservableProperty]
    private string _panelText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CopyLinkText))]
    private bool _linkCopied;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CopyMessageText))]
    private bool _messageCopied;

    public ObservableCollection<ReferFriendRow> Friends { get; } = [];

    public bool HasFriends => Friends.Count > 0;

    public bool ShowExplainer => !ShowPanel;

    public string CopyLinkText => LinkCopied ? "Copied".Translate() : "Copy link".Translate();

    public string CopyMessageText => MessageCopied ? "Copied".Translate() : "Copy message".Translate();

    partial void OnShowPanelChanged(bool value) => OnPropertyChanged(nameof(ShowExplainer));

    /// <summary>Opens the window and asks the website for the link and friends.</summary>
    [RelayCommand]
    public async Task OpenAsync()
    {
        LinkCopied = false;
        MessageCopied = false;
        IsOpen = true;
        await LoadAsync();
    }

    [RelayCommand]
    private Task RetryAsync() => LoadAsync();

    [RelayCommand]
    private void Close()
    {
        _loading?.Cancel();
        IsOpen = false;
    }

    private async Task LoadAsync()
    {
        _loading?.Cancel();
        var loading = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        _loading = loading;
        HasError = false;
        IsLoading = !IsLoaded;

        ReferStatus? status;
        try
        {
            status = await _fetch(loading.Token);
        }
        catch (OperationCanceledException)
        {
            status = null;
        }

        if (_loading != loading)
            return;

        IsLoading = false;
        if (status == null)
        {
            HasError = !IsLoaded;
            return;
        }

        Show(status);
        await _apply(status);
    }

    /// <summary>Fills the window from the website's answer.</summary>
    internal void Show(ReferStatus status)
    {
        Link = status.Link;
        Message = "I do my books in Argo Books. This link gets you your first month of Premium free: {0}".TranslateFormat(status.Link);
        _termsUrl = string.IsNullOrWhiteSpace(status.TermsUrl) ? FallbackTermsUrl : status.TermsUrl;
        Joined = status.Joined;
        Paying = status.Paying;
        MonthsEarned = status.MonthsEarned;

        var panel = Panel(status.Months);
        ShowPanel = panel != null;
        PanelTitle = panel?.Title ?? string.Empty;
        PanelText = panel?.Text ?? string.Empty;

        Friends.Clear();
        foreach (var friend in status.Friends)
            Friends.Add(ReferFriendRow.From(friend));
        OnPropertyChanged(nameof(HasFriends));

        HasError = false;
        IsLoaded = true;
    }

    /// <summary>The green panel's heading and line for what the earned months are doing, or null when there are none to describe.</summary>
    internal static (string Title, string Text)? Panel(ReferMonths? months)
    {
        var count = Math.Max(1, months?.Count ?? 0);
        switch (ReferFriendService.MonthsStateOf(months))
        {
            case ReferMonthsState.Moved when ReferFriendService.ParseDate(months!.MovedFrom) is { } from
                                             && ReferFriendService.ParseDate(months.MovedTo) is { } to:
                return (count == 1 ? "1 free month added to your plan".Translate() : "{0} free months added to your plan".TranslateFormat(count),
                    "Your next payment moves from {0} to {1}. Your plan and card stay the same.".TranslateFormat(PayrollDateText.DayMonth(from), PayrollDateText.ShortDate(to)));

            case ReferMonthsState.PremiumOn when ReferFriendService.ParseDate(months!.PremiumUntil) is { } until:
                return ("Premium is on until {0}".TranslateFormat(PayrollDateText.ShortDate(until)),
                    count == 1
                        ? "That's your free month. Then you go back to the Free plan, with nothing to cancel.".Translate()
                        : "That's your {0} free months, one after the other. Then you go back to the Free plan, with nothing to cancel.".TranslateFormat(count));

            case ReferMonthsState.Saved:
                return (count == 1 ? "1 free month waiting".Translate() : "{0} free months waiting".TranslateFormat(count),
                    count == 1 ? "It starts when your current Premium ends.".Translate() : "They start when your current Premium ends.".Translate());

            default:
                return null;
        }
    }

    [RelayCommand]
    private async Task CopyLinkAsync()
    {
        if (string.IsNullOrEmpty(Link) || !await _copy(Link))
            return;

        LinkCopied = true;
        await Task.Delay(_copiedFor);
        LinkCopied = false;
    }

    [RelayCommand]
    private async Task CopyMessageAsync()
    {
        if (string.IsNullOrEmpty(Message) || !await _copy(Message))
            return;

        MessageCopied = true;
        await Task.Delay(_copiedFor);
        MessageCopied = false;
    }

    [RelayCommand]
    private void OpenTerms() => _openLink(_termsUrl);
}

/// <summary>One friend in the list: the day they joined, a line on how far they have got, and a badge.</summary>
public sealed class ReferFriendRow
{
    public string Title { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;

    public string Badge { get; init; } = string.Empty;

    public BadgeVariant BadgeVariant { get; init; }

    public static ReferFriendRow From(ReferFriend friend)
    {
        var joined = ReferFriendService.ParseDate(friend.Joined);
        var freeUntil = ReferFriendService.ParseDate(friend.FreeMonthUntil);
        var payingSince = ReferFriendService.ParseDate(friend.PayingSince);
        var monthOn = ReferFriendService.ParseDate(friend.MonthOn);
        var title = joined is { } day ? "Joined {0}".TranslateFormat(PayrollDateText.ShortDate(day)) : string.Empty;

        return ReferFriendService.StateOf(friend.Status) switch
        {
            ReferFriendState.Paying => new ReferFriendRow
            {
                Title = title,
                Detail = payingSince is { } since && monthOn is { } on
                    ? "Paying since {0}. Your free month comes on {1}.".TranslateFormat(PayrollDateText.DayMonth(since), PayrollDateText.DayMonth(on))
                    : string.Empty,
                Badge = "Paying".Translate(),
                BadgeVariant = BadgeVariant.Success
            },
            ReferFriendState.MonthEarned => new ReferFriendRow
            {
                Title = title,
                Detail = payingSince is { } since && monthOn is { } on
                    ? "Paying since {0}. Your free month came on {1}.".TranslateFormat(PayrollDateText.DayMonth(since), PayrollDateText.DayMonth(on))
                    : string.Empty,
                Badge = "Month earned".Translate(),
                BadgeVariant = BadgeVariant.Primary
            },
            ReferFriendState.NotPaying => new ReferFriendRow
            {
                Title = title,
                Detail = freeUntil is { } ended ? "Their free month ended on {0}.".TranslateFormat(PayrollDateText.DayMonth(ended)) : string.Empty,
                Badge = "Not paying".Translate(),
                BadgeVariant = BadgeVariant.Neutral
            },
            ReferFriendState.NoMonth => new ReferFriendRow
            {
                Title = title,
                Detail = "Referring yourself doesn't earn a free month.".Translate(),
                Badge = "No free month".Translate(),
                BadgeVariant = BadgeVariant.Neutral
            },
            _ => new ReferFriendRow
            {
                Title = title,
                Detail = freeUntil is { } until ? "On their free month until {0}.".TranslateFormat(PayrollDateText.DayMonth(until)) : string.Empty,
                Badge = "Free month".Translate(),
                BadgeVariant = BadgeVariant.Info
            }
        };
    }
}
