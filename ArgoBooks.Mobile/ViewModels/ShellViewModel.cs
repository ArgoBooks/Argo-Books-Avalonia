using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Mobile.Services;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Sync;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Networking;

namespace ArgoBooks.Mobile.ViewModels;

/// <summary>Which bottom-nav icon is highlighted.</summary>
public enum AppTab
{
    Home,
    Data,
    Capture,
    Analytics,
    Settings,
}

/// <summary>
/// App shell: owns the <see cref="SnapshotStore"/> refresh cycle, the icon-only bottom nav, and a
/// tiny single-level "push a detail page, then back" navigation stack (mirrors the prototype's
/// nav()/back pattern) for Data hub section -> item detail. Home/Data/Analytics/Settings are
/// persistent root pages; opening a section or an item detail pushes onto the back stack.
/// </summary>
public partial class ShellViewModel : ViewModelBase
{
    private readonly SnapshotStore _snapshotStore;
    private readonly PairedCompanyStore _pairedCompanyStore;
    private readonly ISecureStore _secureStore;
    private readonly IApiAuth _deviceApiAuth;
    private readonly CaptureDeliveryCoordinator _captureDelivery;
    private readonly PendingScanOutbox _pendingScanOutbox;
    private readonly Stack<(object Page, string Title, AppTab Tab)> _backStack = new();

    // Offline receipts the scan couldn't read this session, passed over so the ones behind them can still be reviewed.
    private readonly HashSet<string> _unreadableOfflineIds = new();

    // The outbox retry runs from several refresh paths at once (pull-to-refresh, foreground,
    // opening the Capture tab); this keeps them from stacking up duplicate pushes.
    private bool _isRetryingPushes;

    // Shared across every scan (rather than one HttpClient per GeminiReceiptScannerService instance) so repeated scans reuse connections instead of leaking a fresh HttpClient each time.
    private readonly HttpClient _scanHttpClient = new() { Timeout = TimeSpan.FromSeconds(180) };

    private readonly DashboardViewModel _dashboard;
    private readonly DataHubViewModel _dataHub;
    private readonly AnalyticsViewModel _analytics;
    private readonly SettingsViewModel _settings;
    private readonly CaptureViewModel _capture;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPageVisible))]
    [NotifyPropertyChangedFor(nameof(IsWaitingPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsNotPairedPanelVisible))]
    private object _currentPage;

    [ObservableProperty]
    private AppTab _activeTab = AppTab.Home;

    [ObservableProperty]
    private string _headerTitle = "Dashboard";

    [ObservableProperty]
    private bool _canGoBack;

    [ObservableProperty]
    private bool _isRefreshing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotPairedPanelVisible))]
    private bool _isNotPaired;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWaitingPanelVisible))]
    private bool _isWaitingForSync;

    [ObservableProperty]
    private bool _isStale;

    [ObservableProperty]
    private string _lastSyncedText = "Not synced yet";

    /// <summary>True once a snapshot (fresh or cached) is loaded, so the root pages can render.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPageVisible))]
    private bool _isContentVisible;

    /// <summary>
    /// Pages that render from their own state instead of the synced snapshot. They must stay
    /// visible in the NotPaired and WaitingForFirstSync states, because those states otherwise
    /// swap a placeholder in over the whole content area and strand the user: tapping the company
    /// chip pushes the switcher, but the switcher never renders, so there is no way to change
    /// company, pair a different one, or reach Settings until a snapshot happens to arrive.
    /// </summary>
    private bool IsSnapshotIndependentPage =>
        CurrentPage is CompanySwitcherViewModel or PairingViewModel or SettingsViewModel;

    /// <summary>True when the current page should render: a snapshot is loaded, or the page does
    /// not need one.</summary>
    public bool IsPageVisible => IsContentVisible || IsSnapshotIndependentPage;

    /// <summary>The "waiting for first sync" placeholder. Suppressed while a snapshot-independent
    /// page is showing so it cannot cover the switcher, pairing, or Settings pages.</summary>
    public bool IsWaitingPanelVisible => IsWaitingForSync && !IsSnapshotIndependentPage;

    /// <summary>The "no desktop connected" placeholder. Suppressed for the same reason.</summary>
    public bool IsNotPairedPanelVisible => IsNotPaired && !IsSnapshotIndependentPage;

    /// <summary>The active paired company's label, shown in the chip at the top of the root pages.</summary>
    [ObservableProperty]
    private string _activeCompanyLabel = string.Empty;

    /// <summary>
    /// True on the root Dashboard/Data/Analytics pages once a company is paired - hidden on
    /// Settings (which has its own Companies section) and on any pushed detail/switcher/pairing
    /// page, so the chip never floats on top of unrelated content.
    /// </summary>
    [ObservableProperty]
    private bool _isCompanyChipVisible;

    /// <summary>Raised when the active company was unpaired and no paired companies remain, so the
    /// host (App.axaml.cs) should drop back to the full pairing screen.</summary>
    public event Action? RequestPairing;

    // Bottom-nav highlight flags, kept in sync with ActiveTab (see OnActiveTabChanged) so the
    // XAML doesn't need an enum-comparison converter.
    [ObservableProperty]
    private bool _isHomeActive = true;

    [ObservableProperty]
    private bool _isDataActive;

    [ObservableProperty]
    private bool _isCaptureActive;

    [ObservableProperty]
    private bool _isAnalyticsActive;

    [ObservableProperty]
    private bool _isSettingsActive;

    partial void OnActiveTabChanged(AppTab value)
    {
        IsHomeActive = value == AppTab.Home;
        IsDataActive = value == AppTab.Data;
        IsCaptureActive = value == AppTab.Capture;
        IsAnalyticsActive = value == AppTab.Analytics;
        IsSettingsActive = value == AppTab.Settings;
        UpdateCompanyChipVisibility();
    }

    partial void OnCanGoBackChanged(bool value) => UpdateCompanyChipVisibility();

    partial void OnIsNotPairedChanged(bool value) => UpdateCompanyChipVisibility();

    private void UpdateCompanyChipVisibility()
    {
        var isRootViewingTab = ActiveTab is AppTab.Home or AppTab.Data or AppTab.Analytics;
        IsCompanyChipVisible = isRootViewingTab && !CanGoBack && !IsNotPaired;
    }

    public ShellViewModel(SnapshotStore snapshotStore, PairedCompanyStore pairedCompanyStore, ISecureStore secureStore, IApiAuth deviceApiAuth, MobileSyncClient syncClient, PendingScanOutbox pendingScanOutbox)
    {
        _snapshotStore = snapshotStore ?? throw new ArgumentNullException(nameof(snapshotStore));
        _pairedCompanyStore = pairedCompanyStore ?? throw new ArgumentNullException(nameof(pairedCompanyStore));
        _deviceApiAuth = deviceApiAuth ?? throw new ArgumentNullException(nameof(deviceApiAuth));
        _secureStore = secureStore ?? throw new ArgumentNullException(nameof(secureStore));
        _pendingScanOutbox = pendingScanOutbox ?? throw new ArgumentNullException(nameof(pendingScanOutbox));
        if (syncClient == null) throw new ArgumentNullException(nameof(syncClient));
        _captureDelivery = new CaptureDeliveryCoordinator(
            new CapturePushCoordinator(syncClient, _pairedCompanyStore), _pendingScanOutbox, _snapshotStore.OffersTripsAsync);

        _dashboard = new DashboardViewModel(OpenItemDetail);
        _dataHub = new DataHubViewModel(OpenSection);
        _analytics = new AnalyticsViewModel(OpenItemDetail);
        _settings = new SettingsViewModel(this);
        _capture = new CaptureViewModel(secureStore, imageBytes => StartScanFlowAsync(imageBytes, offline: null), _pendingScanOutbox, _pairedCompanyStore, StartOfflineReviewAsync, OpenTripForm);

        _currentPage = _dashboard;
    }

    /// <summary>Fetches the initial snapshot. Call once after constructing the shell.</summary>
    public async Task InitializeAsync() => await RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsRefreshing = true;
        try
        {
            await LoadSnapshotAsync();
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    /// <summary>
    /// Fetches and applies the active company's snapshot. If the server reports this device was
    /// revoked, drops the paired company instead (see <see cref="DropRevokedActiveCompanyAsync"/>).
    /// </summary>
    private async Task LoadSnapshotAsync()
    {
        var state = await _snapshotStore.RefreshAsync(CancellationToken.None);
        if (state.Status == SnapshotStatus.Revoked)
        {
            await DropRevokedActiveCompanyAsync();
            return;
        }

        await ApplyAsync(state);
    }

    /// <summary>
    /// Handles a desktop-side revocation of the active company: removes it locally, then activates
    /// another paired company if one remains (loading its snapshot), or raises
    /// <see cref="RequestPairing"/> so the host returns to the pairing screen.
    /// </summary>
    private async Task DropRevokedActiveCompanyAsync()
    {
        var active = await _pairedCompanyStore.GetActiveAsync();
        if (active != null)
        {
            await _pairedCompanyStore.RemoveAsync(active.CompanyUid);
        }

        var remaining = await _pairedCompanyStore.GetAllAsync();
        if (remaining.Count == 0)
        {
            RequestPairing?.Invoke();
            return;
        }

        await _pairedCompanyStore.SetActiveAsync(remaining[0].CompanyUid);
        await LoadSnapshotAsync();
    }

    private async Task ApplyAsync(SnapshotState state)
    {
        IsNotPaired = state.Status == SnapshotStatus.NotPaired;
        IsWaitingForSync = state.Status == SnapshotStatus.WaitingForFirstSync;
        IsContentVisible = state.Status == SnapshotStatus.Loaded;
        IsStale = state.IsStale;
        LastSyncedText = FormatLastSynced(state.LastSyncedAt, state.IsStale);

        _dashboard.UpdateSnapshot(state.Snapshot);
        _dataHub.UpdateSnapshot(state.Snapshot);
        _analytics.UpdateSnapshot(state.Snapshot);

        var record = await _pairedCompanyStore.GetActiveAsync();
        ActiveCompanyLabel = record?.CompanyLabel ?? string.Empty;
        _settings.Update(ActiveCompanyLabel, LastSyncedText);
        _capture.SetActiveCompanyLabel(ActiveCompanyLabel);

        // A desktop from before trips sends no mileage, and would throw away a trip it can't read.
        var mileage = state.Snapshot?.Mileage;
        _capture.CanAddTrip = mileage != null;
        _capture.TripUnit = mileage?.Unit ?? MileageDto.Kilometres;

        // Send anything already confirmed but not yet delivered, and surface any receipts captured
        // while offline as a "ready to review" prompt on the Capture tab. Those are reviewed one at
        // a time (see StartOfflineReviewAsync), never auto-posted.
        await RefreshOfflineQueueAsync();
    }

    /// <summary>
    /// Offline-capture follow-up, review-gated: walks the receipts captured while offline
    /// through the SAME scan -> review -> confirm flow as an online capture, one at a time, so no
    /// unreviewed AI extraction is ever posted to the books. Invoked from the Capture tab's "Review
    /// now" prompt once connectivity is back (CaptureViewModel gates on network first).
    /// </summary>
    public async Task StartOfflineReviewAsync()
    {
        if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet)
        {
            return;
        }

        await StartNextOfflineReviewAsync(startOver: true);
    }

    /// <summary>
    /// Pulls the next queued offline image and drives it into the shared review flow, tagging it with
    /// its stable outbox id (reused as the ScanUid) and the company it was captured for. Returns true
    /// if a review screen was shown, false if there's nothing reviewable left. Receipts waiting on a
    /// company that is no longer paired are not offered: reviewing one could not send it anywhere.
    /// </summary>
    /// <param name="startOver">True when the user asks to review, so once only unreadable receipts are left they get another try.</param>
    private async Task<bool> StartNextOfflineReviewAsync(bool startOver = false)
    {
        var pairedCompanyUids = await GetPairedCompanyUidsAsync();
        var next = await _pendingScanOutbox.PeekNextAsync(pairedCompanyUids, _unreadableOfflineIds);
        if (next == null && startOver && _unreadableOfflineIds.Count > 0)
        {
            _unreadableOfflineIds.Clear();
            next = await _pendingScanOutbox.PeekNextAsync(pairedCompanyUids);
        }

        if (next == null)
        {
            return false;
        }

        await StartScanFlowAsync(next.Image, next);
        return true;
    }

    private async Task<IReadOnlyCollection<string>> GetPairedCompanyUidsAsync() =>
        (await _pairedCompanyStore.GetAllAsync()).Select(c => c.CompanyUid).ToList();

    private static string FormatLastSynced(DateTime? lastSyncedAt, bool isStale)
    {
        if (lastSyncedAt == null)
        {
            return "Not synced yet";
        }

        var age = DateTime.UtcNow - lastSyncedAt.Value;
        var when = age.TotalSeconds < 60 ? "just now"
            : age.TotalMinutes < 60 ? $"{(int)age.TotalMinutes} min ago"
            : age.TotalHours < 24 ? $"{(int)age.TotalHours} hr ago"
            : $"{(int)age.TotalDays} d ago";

        return isStale ? $"Synced {when} (offline)" : $"Synced {when}";
    }

    [RelayCommand]
    private void NavigateHome() => ResetToRoot(_dashboard, "Dashboard", AppTab.Home);

    [RelayCommand]
    private void NavigateData() => ResetToRoot(_dataHub, "Your data", AppTab.Data);

    [RelayCommand]
    private void NavigateAnalytics() => ResetToRoot(_analytics, "Analytics", AppTab.Analytics);

    [RelayCommand]
    private void NavigateSettings() => ResetToRoot(_settings, "Settings", AppTab.Settings);

    [RelayCommand]
    private void NavigateCapture()
    {
        ResetToRoot(_capture, "Scan receipt", AppTab.Capture);
        _ = _capture.RefreshScanUsageAsync();
        _ = RefreshOfflineQueueAsync();
    }

    /// <summary>
    /// Drains the capture outbox and refreshes the Capture tab's prompts. Re-sends every capture the
    /// user already confirmed but that never reached the desktop (a push that failed at confirm time
    /// is kept, not lost - see <see cref="CaptureDeliveryCoordinator"/>), then updates the "captured
    /// while offline" review prompt. Called after every snapshot refresh, on opening the Capture tab,
    /// and from the app's foreground hook (App.axaml.cs), so a capture confirmed with no signal goes
    /// out on its own as soon as there is one.
    /// </summary>
    public async Task RefreshOfflineQueueAsync()
    {
        if (!_isRetryingPushes)
        {
            _isRetryingPushes = true;
            try
            {
                await _captureDelivery.RetryAwaitingPushAsync(await GetPairedCompanyUidsAsync(), CancellationToken.None);
            }
            finally
            {
                _isRetryingPushes = false;
            }
        }

        await _capture.RefreshOutboxAsync();
        await RefreshTripsWaitingForUpdateAsync();
    }

    private async Task RefreshTripsWaitingForUpdateAsync() =>
        _capture.TripsWaitingForUpdate = await _captureDelivery.CountTripsWaitingForUpdateAsync(await GetPairedCompanyUidsAsync());

    /// <summary>Capture's "Add trip": pushes the trip form, which returns to Capture on save or cancel.</summary>
    private void OpenTripForm()
    {
        _backStack.Push((CurrentPage, HeaderTitle, ActiveTab));
        CurrentPage = new TripFormViewModel(_capture.TripUnit, OnTripSavedAsync, onCancel: ReturnToCaptureRoot);
        HeaderTitle = "Add trip";
        CanGoBack = true;
    }

    /// <summary>Delivers a saved trip to the active company and says on Capture what happened; a trip isn't a scan, so it isn't counted or listed as one.</summary>
    private async Task OnTripSavedAsync(CapturedTransaction trip)
    {
        var result = await _captureDelivery.DeliverTripAsync(trip, await GetActiveCompanyUidAsync(), CancellationToken.None);

        ReturnToCaptureRoot();
        await RefreshTripsWaitingForUpdateAsync();
        _capture.ShowConfirmation(result switch
        {
            TripDelivery.Sent => "Trip added.",
            TripDelivery.SavedOffline => "Saved. It will be sent when you're online.",
            _ => "Waiting for Argo Books on your computer to update.",
        });
    }

    /// <summary>
    /// CaptureViewModel's onImageCaptured callback: pushes the Scanning screen and kicks off the AI
    /// scan against the moved GeminiReceiptScannerService, authenticated with this device's own
    /// X-Device-Id (Option A - see DeviceApiAuth). Guards against a stale ScanningViewModel still
    /// completing in the background after the user has already navigated away from it.
    /// </summary>
    /// <param name="offline">The queued offline capture being reviewed, or null for a fresh scan. It travels with this one scan so leaving the screen can't hand it to the next.</param>
    private Task StartScanFlowAsync(byte[] imageBytes, PendingScan? offline)
    {
        var scanner = new GeminiReceiptScannerService(ArgoBooks.Core.Services.ApiConfig.BaseUrl, _deviceApiAuth, httpClient: _scanHttpClient);
        var coordinator = new ReceiptScanCoordinator(scanner);

        ScanningViewModel? scanningViewModel = null;
        scanningViewModel = new ScanningViewModel(
            imageBytes,
            coordinator,
            onSuccess: result =>
            {
                if (ReferenceEquals(CurrentPage, scanningViewModel))
                {
                    OnScanSucceeded(result, imageBytes, offline);
                }
            },
            onRetry: () =>
            {
                if (ReferenceEquals(CurrentPage, scanningViewModel))
                {
                    ReturnToCaptureRoot();
                }
            },
            onFailed: offline == null ? null : () => _unreadableOfflineIds.Add(offline.Id),
            onDiscard: offline == null ? null : () => DiscardOfflineScanAsync(offline.Id));

        _backStack.Push((CurrentPage, HeaderTitle, ActiveTab));
        CurrentPage = scanningViewModel;
        HeaderTitle = "Scanning";
        CanGoBack = true;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Pushes the editable review screen (supplier/customer, date, total/tax, and each line item's
    /// auto-suggested product, all editable) built from the scan result plus the active company's
    /// current snapshot (for supplier/product auto-suggest). Replaces (rather than pushes onto) the
    /// back stack entry the transient Scanning screen used, so GoBack from here returns straight to
    /// Capture.
    /// </summary>
    private void OnScanSucceeded(ReceiptScanResult result, byte[] imageBytes, PendingScan? offline)
    {
        var snapshot = _snapshotStore.Current?.Snapshot;
        CurrentPage = new ReviewViewModel(result, imageBytes, snapshot, transaction => OnReviewConfirmedAsync(transaction, offline), ReturnToCaptureRoot);
        HeaderTitle = "Review scan";
    }

    /// <summary>
    /// "Add to my books" callback from the review screen: hands the confirmed
    /// <see cref="CapturedTransaction"/> to <see cref="_captureDelivery"/>, which encrypts it with
    /// the sync key of the company it was captured for and pushes it onto that desktop's capture
    /// queue - or, if it can't be sent (offline, server error, no active company), keeps the
    /// reviewed transaction in the outbox so it goes out on a later retry with none of the user's
    /// corrections lost. Records it in Capture's "Recent scans" list either way, bumps the local
    /// monthly scan counter (<see cref="ScanUsageStore"/>), then returns to the Capture root.
    /// </summary>
    private async Task OnReviewConfirmedAsync(CapturedTransaction transaction, PendingScan? offline)
    {
        // A scan from the offline queue belongs to the company it was captured for, not whichever
        // one is active now; an online one belongs to the active company.
        var offlineId = offline?.Id;
        var companyUid = offline != null ? offline.CompanyUid : await GetActiveCompanyUidAsync();

        var delivered = await _captureDelivery.DeliverAsync(transaction, offlineId, companyUid, CancellationToken.None);
        await ScanUsageStore.IncrementAsync(_secureStore);

        _capture.AddRecentScan(transaction, delivered);
        await _capture.RefreshScanUsageAsync();
        await _capture.RefreshOutboxAsync();

        // Keep reviewing any offline captures that remain, so the user clears the whole backlog in one pass.
        if (offlineId != null && delivered && await StartNextOfflineReviewAsync())
        {
            return;
        }

        ReturnToCaptureRoot();
    }

    private async Task DiscardOfflineScanAsync(string queueId)
    {
        await _pendingScanOutbox.RemoveAsync(queueId);
        _unreadableOfflineIds.Remove(queueId);
        ReturnToCaptureRoot();
        await StartNextOfflineReviewAsync();
    }

    private void ReturnToCaptureRoot()
    {
        ResetToRoot(_capture, "Scan receipt", AppTab.Capture);
        _ = _capture.RefreshOutboxAsync();
    }

    [RelayCommand]
    private void OpenCompanySwitcher()
    {
        _backStack.Push((CurrentPage, HeaderTitle, ActiveTab));
        CurrentPage = new CompanySwitcherViewModel(_pairedCompanyStore, SwitchCompanyFromSwitcherAsync, OpenPairingFlow);
        HeaderTitle = "Switch company";
        CanGoBack = true;
    }

    private async Task SwitchCompanyFromSwitcherAsync(string companyUid)
    {
        await SwitchCompanyAsync(companyUid);
        ResetToRoot(_dashboard, "Dashboard", AppTab.Home);
    }

    /// <summary>
    /// Sets <paramref name="companyUid"/> active and refreshes the snapshot, unless it's already
    /// the active company (see <see cref="CompanySwitchDecision"/>). Shared by the company
    /// switcher page and the Settings "Companies" section.
    /// </summary>
    public async Task SwitchCompanyAsync(string companyUid)
    {
        var active = await _pairedCompanyStore.GetActiveAsync();
        if (!CompanySwitchDecision.ShouldSwitch(active?.CompanyUid, companyUid))
        {
            return;
        }

        await _pairedCompanyStore.SetActiveAsync(companyUid);
        await RefreshCommand.ExecuteAsync(null);
    }

    /// <summary>Pushes the pairing flow (same screen used for the very first pairing) so the user
    /// can connect a second company. On success, refreshes and returns to the Dashboard.</summary>
    public void OpenPairingFlow()
    {
        var pairingViewModel = new PairingViewModel();
        pairingViewModel.Paired += companyLabel => Dispatcher.UIThread.Post(() => { _ = OnPairedAnotherAsync(); });

        _backStack.Push((CurrentPage, HeaderTitle, ActiveTab));
        CurrentPage = pairingViewModel;
        HeaderTitle = "Pair another company";
        CanGoBack = true;
    }

    private async Task OnPairedAnotherAsync()
    {
        await RefreshCommand.ExecuteAsync(null);
        ResetToRoot(_dashboard, "Dashboard", AppTab.Home);
    }

    /// <summary>All paired companies, for the Settings "Companies" section.</summary>
    public Task<List<PairedCompanyRecord>> GetCompaniesAsync() => _pairedCompanyStore.GetAllAsync();

    /// <summary>The active company's UID, or null if none is active.</summary>
    public async Task<string?> GetActiveCompanyUidAsync() => (await _pairedCompanyStore.GetActiveAsync())?.CompanyUid;

    /// <summary>
    /// Removes the active paired company (local removal only - the server-side device revoke is
    /// handled desktop-side). If another paired company remains, it becomes active and the
    /// snapshot refreshes. If none remain, raises <see cref="RequestPairing"/> so the host drops
    /// back to the full pairing screen. Returns true if the shell is still usable (a company is
    /// still active), false if the caller should stop touching this shell instance.
    ///
    /// Captures queued for the removed company are deliberately left in the outbox: deleting them
    /// would throw away receipts the user has already photographed (and possibly reviewed), and
    /// sending them to whichever company is active now would file them in the wrong books. They sit
    /// there as <see cref="OutboxCounts.Stranded"/>, which the Capture tab reports, and become
    /// deliverable again if that company is paired back.
    /// </summary>
    public async Task<bool> UnpairActiveCompanyAsync()
    {
        var active = await _pairedCompanyStore.GetActiveAsync();
        if (active == null)
        {
            return true;
        }

        await _pairedCompanyStore.RemoveAsync(active.CompanyUid);

        var remaining = await _pairedCompanyStore.GetAllAsync();
        if (remaining.Count == 0)
        {
            RequestPairing?.Invoke();
            return false;
        }

        await _pairedCompanyStore.SetActiveAsync(remaining[0].CompanyUid);
        await RefreshCommand.ExecuteAsync(null);
        return true;
    }

    private void ResetToRoot(object page, string title, AppTab tab)
    {
        _backStack.Clear();
        CurrentPage = page;
        HeaderTitle = title;
        ActiveTab = tab;
        CanGoBack = false;
    }

    private void OpenSection(string sectionKey, string label, IReadOnlyList<RowDto> rows)
    {
        _backStack.Push((CurrentPage, HeaderTitle, ActiveTab));
        CurrentPage = new DataSectionListViewModel(label, rows, OpenItemDetail);
        HeaderTitle = label;
        CanGoBack = true;
    }

    private void OpenItemDetail(RowDto row)
    {
        _backStack.Push((CurrentPage, HeaderTitle, ActiveTab));
        CurrentPage = new ItemDetailViewModel(row);
        HeaderTitle = "Details";
        CanGoBack = true;
    }

    [RelayCommand]
    private void GoBack()
    {
        if (_backStack.Count == 0)
        {
            return;
        }

        var (page, title, tab) = _backStack.Pop();
        CurrentPage = page;
        HeaderTitle = title;
        ActiveTab = tab;
        CanGoBack = _backStack.Count > 0;
    }
}
