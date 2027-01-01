using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Where a connection to Square, Wise or Qonto stands.</summary>
public enum FeedConnectionState
{
    NotConnected,

    /// <summary>The provider's sign-in page is open in the browser and the app is waiting for argorobots.com to say it finished.</summary>
    Connecting,

    Connected,

    /// <summary>Connected before, but the provider stopped sharing: access removed, the authorization expired, or Wise wants its 90-day approval.</summary>
    NeedsAttention
}

/// <summary>One row of the sync status list.</summary>
public sealed record FeedSyncRow(string When, string WhatCameIn, string Result, bool IsProblem);

/// <summary>A category a feed can put records in.</summary>
public sealed record FeedCategoryOption(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// What the Square, Wise and Qonto tabs in Settings share: the Connect button and how connecting works, the wait while the
/// provider's page is open in the browser, the connected panel with Sync now, the panel shown when the provider stopped
/// sharing, and the sync status list. Each provider's view model adds what comes in and where it lands.
/// </summary>
public abstract partial class FeedConnectionViewModel : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotConnected), nameof(IsConnecting), nameof(IsConnected), nameof(NeedsAttention), nameof(IsSetUp))]
    private FeedConnectionState _state;

    public bool IsNotConnected => State == FeedConnectionState.NotConnected;
    public bool IsConnecting => State == FeedConnectionState.Connecting;
    public bool IsConnected => State == FeedConnectionState.Connected;
    public bool NeedsAttention => State == FeedConnectionState.NeedsAttention;

    /// <summary>True once the provider has been connected, so what comes in and the sync status are shown.</summary>
    public bool IsSetUp => State is FeedConnectionState.Connected or FeedConnectionState.NeedsAttention;

    /// <summary>The provider's own name, which stays the same in every language.</summary>
    public abstract string ProviderName { get; }

    /// <summary>The line under the heading, saying what comes in.</summary>
    public abstract string Summary { get; }

    /// <summary>The steps in the "How connecting works" box.</summary>
    public abstract IReadOnlyList<string> ConnectSteps { get; }

    /// <summary>What the provider lets Argo Books read, and what it cannot do, under the steps.</summary>
    public abstract string AccessText { get; }

    public string ConnectButtonText => "Connect {0}".TranslateFormat(ProviderName);

    public string WaitingTitle => "Waiting for {0}...".TranslateFormat(ProviderName);

    public string WaitingText => "Finish signing in on the {0} page that opened in your browser. This tab updates by itself when you are done.".TranslateFormat(ProviderName);

    public string OpenAgainText => "Open the {0} page again".TranslateFormat(ProviderName);

    public string GuideText => "Open the {0} guide".TranslateFormat(ProviderName);

    /// <summary>The business the provider shows, such as the Square business name or the Qonto organization.</summary>
    [ObservableProperty]
    private string _accountName = string.Empty;

    /// <summary>A short line under the name, such as "1 of 2 locations" or "3 balances".</summary>
    [ObservableProperty]
    private string _accountDetail = string.Empty;

    [ObservableProperty]
    private string? _lastSyncText;

    [ObservableProperty]
    private bool _isSyncing;

    [ObservableProperty]
    private string _syncStatus = string.Empty;

    [ObservableProperty]
    private string _attentionTitle = string.Empty;

    [ObservableProperty]
    private string _attentionText = string.Empty;

    /// <summary>The button that fixes it: "Connect again", or "Approve in Wise".</summary>
    [ObservableProperty]
    private string _attentionAction = string.Empty;

    /// <summary>How often the app checks and where it says so.</summary>
    public abstract string ScheduleText { get; }

    public ObservableCollection<FeedSyncRow> SyncHistory { get; } = [];

    /// <summary>A sentence under the sync list, such as how many payouts matched the bank.</summary>
    [ObservableProperty]
    private string? _syncFootnote;

    /// <summary>Set while showing the sample company, whose connection cannot be changed.</summary>
    [ObservableProperty]
    private bool _isReadOnly;

    /// <summary>Reads the company's connection and what it brings in.</summary>
    public abstract void Refresh(CompanyData data, DateTime now);

    /// <summary>Shows the wait while the provider's page is open in the browser.</summary>
    public void ShowConnecting() => State = FeedConnectionState.Connecting;

    [RelayCommand]
    private void Connect() => ShowConnecting();

    [RelayCommand]
    private void CancelConnecting() => State = FeedConnectionState.NotConnected;

    [RelayCommand]
    private void OpenSignInAgain() { }

    [RelayCommand]
    private void SyncNow() { }

    [RelayCommand]
    private void Disconnect() { }

    [RelayCommand]
    private void FixAttention() { }

    [RelayCommand]
    private void OpenGuide() { }

    /// <summary>"4 Jan 2027 at 08:20" in the company's date format and the user's clock.</summary>
    protected static string DateAndTime(DateTime at) =>
        "{0} at {1}".TranslateFormat(DateFormatService.Format(at), at.ToString(TimeZoneService.Is24HourFormat ? "HH:mm" : "h:mm tt"));

    protected static string LastSynced(DateTime? at) =>
        at is { } t ? "Last synced {0}".TranslateFormat(DateAndTime(t)) : "Not synced yet".Translate();

    private string ResultText(string outcome) => outcome switch
    {
        "imported" => "Brought in".Translate(),
        "nothing" => "Nothing new".Translate(),
        "cancelled" => "Cancelled".Translate(),
        "failed" => "Could not reach {0}".TranslateFormat(ProviderName),
        "approval" => "Waiting for your approval".Translate(),
        "ended" => "Connection ended".Translate(),
        _ => outcome
    };

    protected static List<FeedCategoryOption> CategoriesOf(CompanyData data, CategoryType type) =>
        data.Categories.Where(c => c.Type == type).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new FeedCategoryOption(c.Id, c.Name)).ToList();

    protected static void Fill<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
            target.Add(item);
    }

    protected static string Plural(int count, string one, string many) =>
        count == 1 ? one.Translate() : many.TranslateFormat(count);

    protected void FillHistory(IEnumerable<FeedSyncRecord> history, Func<FeedSyncRecord, string> whatCameIn) =>
        Fill(SyncHistory, history.OrderByDescending(h => h.At).Take(6)
            .Select(h => new FeedSyncRow(DateAndTime(h.At), h.Outcome == "imported" ? whatCameIn(h) : "-", ResultText(h.Outcome),
                h.Outcome is "failed" or "approval" or "ended")));
}
