using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Helpers;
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
    [NotifyPropertyChangedFor(nameof(IsNotConnected), nameof(IsConnecting), nameof(IsConnected), nameof(NeedsAttention), nameof(IsSetUp), nameof(ShowsConnect))]
    private FeedConnectionState _state;

    public bool IsNotConnected => State == FeedConnectionState.NotConnected;
    public bool IsConnecting => State == FeedConnectionState.Connecting;
    public bool IsConnected => State == FeedConnectionState.Connected;
    public bool NeedsAttention => State == FeedConnectionState.NeedsAttention;

    /// <summary>Whether the provider can be connected through its sign-in page; Wise waits for a partnership.</summary>
    public virtual bool CanSignIn => true;

    public bool ShowsConnect => IsNotConnected && CanSignIn;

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

    /// <summary>The key argorobots.com knows the provider by.</summary>
    protected abstract string ProviderKey { get; }

    protected abstract string GuideUrl { get; }

    /// <summary>The token this company file sends to argorobots.com, or null while not connected.</summary>
    protected abstract string? ConnectionTokenOf(CompanyData data);

    /// <summary>Stores a new connection from argorobots.com and clears any earlier ending.</summary>
    protected abstract void StoreConnection(CompanyData data, string connectionToken, DateTime now);

    /// <summary>Forgets the connection after a disconnect, keeping what was brought in and the settings.</summary>
    protected abstract void ClearConnection(CompanyData data);

    /// <summary>Reads the business and its locations or accounts right after it allowed access.</summary>
    protected virtual Task AfterConnectAsync(CompanyData data, FeedApiClient api, DateTime now, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Asks the provider for what is new and brings it in or offers it.</summary>
    protected virtual Task RunSyncAsync(CompanyData data, FeedApiClient api) => Task.CompletedTask;

    /// <summary>Whether the tab's settings differ from the company file's.</summary>
    public virtual bool HasChanges(CompanyData data) => false;

    /// <summary>Writes the tab's settings into the company file.</summary>
    public virtual void Apply(CompanyData data) { }

    /// <summary>Why the last connect did not start or finish, shown under the Connect button.</summary>
    [ObservableProperty]
    private string? _connectError;

    internal Func<FeedApiClient?> ApiFactory { get; set; } = () => App.SharedHttpClient is { } http ? new FeedApiClient(http) : null;

    internal Action<string> OpenUrl { get; set; } = url => UrlHelper.SafeOpenUrl(url);

    internal Func<DateTime> Clock { get; set; } = () => DateTime.Now;

    internal TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(3);

    private CancellationTokenSource? _connecting;
    private string? _pollToken;
    private string? _authorizeUrl;

    /// <summary>Shows the wait while the provider's page is open in the browser.</summary>
    public void ShowConnecting() => State = FeedConnectionState.Connecting;

    /// <summary>What the Connect button says when argorobots.com cannot connect this provider yet.</summary>
    public string NotAvailableText => "Connecting to {0} isn't available yet. Please try again after the next Argo Books update.".TranslateFormat(ProviderName);

    [RelayCommand]
    private async Task Connect()
    {
        var data = App.CompanyManager?.CompanyData;
        if (IsReadOnly || data == null || IsConnecting)
            return;
        if (ApiFactory() is not { } api)
        {
            ConnectError = "Argo Books couldn't reach the server. Check your internet connection, then try again.".Translate();
            return;
        }

        ConnectError = null;
        FeedConnectStart start;
        try
        {
            start = await api.ConnectAsync(ProviderKey, LicenseAuthHelper.GetDeviceId());
        }
        catch (FeedApiException ex) when (ex.NotAvailable)
        {
            ConnectError = NotAvailableText;
            return;
        }
        catch (Exception ex) when (ex is FeedApiException or HttpRequestException or TaskCanceledException)
        {
            ConnectError = ErrorText.For(ex);
            return;
        }

        _pollToken = start.PollToken;
        _authorizeUrl = start.AuthorizeUrl;
        OpenUrl(start.AuthorizeUrl);
        ShowConnecting();

        _connecting?.Cancel();
        var connecting = new CancellationTokenSource(TimeSpan.FromSeconds(start.ExpiresIn > 0 ? start.ExpiresIn : 1800));
        _connecting = connecting;
        await WaitForConsentAsync(api, data, start.PollToken, connecting.Token);
    }

    /// <summary>Asks argorobots.com every few seconds whether the business finished on the provider's page.</summary>
    private async Task WaitForConsentAsync(FeedApiClient api, CompanyData data, string pollToken, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(PollInterval, ct);
                var answer = await api.StatusAsync(pollToken, ct);
                if (answer.Status == "pending")
                    continue;
                if (answer.Status == "connected" && !string.IsNullOrEmpty(answer.ConnectionToken))
                {
                    await FinishConnectingAsync(api, data, answer.ConnectionToken);
                    return;
                }
                if (answer.Status == "connected")
                    continue;

                State = FeedConnectionState.NotConnected;
                ConnectError = answer.Status == "denied"
                    ? "{0} wasn't given access. Click Connect {0} and choose Allow.".TranslateFormat(ProviderName)
                    : answer.Status == "cancelled" ? null
                    : "The sign-in took too long. Click Connect {0} to try again.".TranslateFormat(ProviderName);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (FeedApiException ex) when (ex.Code == "INVALID_POLL")
            {
                State = FeedConnectionState.NotConnected;
                ConnectError = "The sign-in took too long. Click Connect {0} to try again.".TranslateFormat(ProviderName);
                return;
            }
            catch (Exception ex) when (ex is FeedApiException or HttpRequestException or TaskCanceledException)
            {
                // A dropped connection while waiting is tried again at the next poll.
            }
        }

        if (IsConnecting && _pollToken == pollToken)
        {
            State = FeedConnectionState.NotConnected;
            ConnectError = "The sign-in took too long. Click Connect {0} to try again.".TranslateFormat(ProviderName);
        }
    }

    private async Task FinishConnectingAsync(FeedApiClient api, CompanyData data, string connectionToken)
    {
        _pollToken = null;
        _authorizeUrl = null;
        if (App.CompanyManager?.CompanyData != data)
            return;

        var now = Clock();
        StoreConnection(data, connectionToken, now);
        try
        {
            await AfterConnectAsync(data, api, now, CancellationToken.None);
        }
        catch (Exception ex) when (ex is FeedApiException or HttpRequestException or TaskCanceledException)
        {
            ConnectError = ErrorText.For(ex);
        }
        data.MarkAsModified();
        await App.SaveSettingChangeAsync("an integration change");
        Refresh(data, Clock());

        if (IsConnected)
            await SyncNowCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private async Task CancelConnecting()
    {
        _connecting?.Cancel();
        _connecting = null;
        State = FeedConnectionState.NotConnected;
        var pollToken = _pollToken;
        _pollToken = null;
        _authorizeUrl = null;
        if (pollToken == null || ApiFactory() is not { } api)
            return;
        try
        {
            await api.CancelAsync(pollToken);
        }
        catch (Exception ex) when (ex is FeedApiException or HttpRequestException or TaskCanceledException)
        {
            // The sign-in ends by itself on argorobots.com after half an hour.
        }
    }

    [RelayCommand]
    private void OpenSignInAgain()
    {
        if (_authorizeUrl != null)
            OpenUrl(_authorizeUrl);
    }

    [RelayCommand]
    private async Task SyncNow()
    {
        var data = App.CompanyManager?.CompanyData;
        if (IsSyncing || IsReadOnly || data == null || ApiFactory() is not { } api)
            return;

        IsSyncing = true;
        try
        {
            await RunSyncAsync(data, api);
        }
        finally
        {
            IsSyncing = false;
            SyncStatus = string.Empty;
            if (App.CompanyManager?.CompanyData == data)
                Refresh(data, Clock());
        }
    }

    [RelayCommand]
    private async Task Disconnect()
    {
        var data = App.CompanyManager?.CompanyData;
        if (IsReadOnly || data == null)
            return;

        if (ConnectionTokenOf(data) is { } token && ApiFactory() is { } api)
        {
            try
            {
                await api.DisconnectAsync(token);
            }
            catch (Exception ex) when (ex is FeedApiException or HttpRequestException or TaskCanceledException)
            {
                App.ErrorLogger?.LogError(ex, ErrorCategory.Network, $"Ending the {ProviderName} connection on argorobots.com failed");
            }
        }

        ClearConnection(data);
        ConnectError = null;
        data.MarkAsModified();
        await App.SaveSettingChangeAsync("an integration change");
        Refresh(data, Clock());
    }

    [RelayCommand]
    private Task FixAttention() => ConnectCommand.ExecuteAsync(null);

    [RelayCommand]
    private void OpenGuide() => OpenUrl(GuideUrl);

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
