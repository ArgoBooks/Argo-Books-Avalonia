using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Localization;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Shared.Telemetry;
using ArgoBooks.ViewModels;
using Avalonia.Threading;

namespace ArgoBooks;

/// <summary>Syncs the open company with its paired phones: books what they send and uploads the snapshot they read.</summary>
public partial class App
{
    private static readonly TimeSpan MobileSyncInterval = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan MobileSyncDelayAfterSave = TimeSpan.FromSeconds(20);

    private static Timer? _mobileSyncTimer;
    private static Timer? _mobileSyncAfterSaveTimer;
    private static int _isMobileSyncing;
    private static int _mobileSyncRequestedAgain;
    private static int _mobileSyncRetryHeldRequested;
    private static DesktopPhoneSync? _desktopPhoneSync;
    private static SyncService? _desktopPhoneSyncService;

    // Both are keyed by the open company itself, so reopening a file starts over and a closed company isn't kept in memory.
    private static readonly ConditionalWeakTable<CompanyData, object> HeldRetriedFor = new();
    private static readonly ConditionalWeakTable<CompanyData, StrongBox<long>> OlderCopies = new();
    private static readonly HashSet<string> LoggedMobileSyncErrors = [];

    /// <summary>Syncs with the paired phone every 2 minutes; a run with no paired company open returns at once, so the timer is never stopped.</summary>
    internal static void StartMobileSyncTimer()
    {
        _mobileSyncTimer ??= new Timer(
            _ => Dispatcher.UIThread.Post(() => { _ = AutoMobileSyncAsync(); }),
            null, MobileSyncInterval, MobileSyncInterval);
    }

    /// <summary>Syncs 20 seconds after a save, once for a burst of saves, so the phone soon sees what was saved.</summary>
    internal static void ScheduleMobileSyncAfterSave()
    {
        if (CompanyManager?.CompanyData?.Settings.MobileSync.IsConfigured != true)
            return;

        _mobileSyncAfterSaveTimer ??= new Timer(
            _ => Dispatcher.UIThread.Post(() => { _ = AutoMobileSyncAsync(); }),
            null, Timeout.Infinite, Timeout.Infinite);
        _mobileSyncAfterSaveTimer.Change(MobileSyncDelayAfterSave, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Books what the phones sent, saves it, acknowledges it and uploads a fresh snapshot; a run asked for during another follows it.</summary>
    internal static async Task AutoMobileSyncAsync(bool retryHeld = false)
    {
        if (retryHeld)
            Interlocked.Exchange(ref _mobileSyncRetryHeldRequested, 1);
        if (Interlocked.CompareExchange(ref _isMobileSyncing, 1, 0) != 0)
        {
            Interlocked.Exchange(ref _mobileSyncRequestedAgain, 1);
            return;
        }

        try
        {
            var runs = 0;
            do
            {
                Interlocked.Exchange(ref _mobileSyncRequestedAgain, 0);
                await RunMobileSyncOnceAsync(Interlocked.Exchange(ref _mobileSyncRetryHeldRequested, 0) == 1);
            }
            while (++runs < 2 && Interlocked.Exchange(ref _mobileSyncRequestedAgain, 0) == 1);
        }
        catch (Exception ex)
        {
            LogMobileSyncError(ex);
        }
        finally
        {
            Interlocked.Exchange(ref _isMobileSyncing, 0);
        }
    }

    private static async Task RunMobileSyncOnceAsync(bool retryHeld)
    {
        var syncService = SyncService;
        var companyData = CompanyManager?.CompanyData;
        if (syncService == null || companyData == null || !companyData.Settings.MobileSync.IsConfigured)
            return;

        // Held items are tried again on the first run after each open, which is also the first run after an update.
        var firstRun = !HeldRetriedFor.TryGetValue(companyData, out _);
        var run = await DesktopPhoneSyncFor(syncService).RunAsync(companyData, new PhoneSyncOptions { RetryHeld = retryHeld || firstRun });
        if (run.Stopped == PhoneSyncStop.None)
            HeldRetriedFor.AddOrUpdate(companyData, true);

        foreach (var error in run.Errors)
            LogMobileSyncError(error);

        if (ReferenceEquals(CompanyManager?.CompanyData, companyData))
            ReportMobileSync(companyData, run);
    }

    // The sync runs every 2 minutes, so being offline isn't logged and any other failure is logged once a session.
    private static void LogMobileSyncError(Exception error)
    {
        var transient = error is OperationCanceledException
            || error is HttpRequestException { StatusCode: null }
            || error is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError };
        var key = error is SyncRequestException request ? $"{(int?)request.StatusCode}:{request.ErrorCode}" : $"{error.GetType().FullName}:{error.Message}";
        if (!transient && LoggedMobileSyncErrors.Add(key))
            ErrorLogger?.LogError(error, ErrorCategory.Api, "Mobile sync failed");
    }

    private static DesktopPhoneSync DesktopPhoneSyncFor(SyncService syncService)
    {
        if (_desktopPhoneSync == null || !ReferenceEquals(_desktopPhoneSyncService, syncService))
        {
            syncService.OwnerSecretFor ??= OwnerSecretFor;
            _desktopPhoneSync = new DesktopPhoneSync(syncService, new AppPhoneSyncHost(), () => PhoneInvoiceHandler, () => PhoneSnapshotSource);
            _desktopPhoneSyncService = syncService;
        }

        return _desktopPhoneSync;
    }

    /// <summary>The open company's owner secret for the sync server, once it is safely in the company file.</summary>
    private static string? OwnerSecretFor(string companyUid)
    {
        var data = CompanyManager?.CompanyData;
        var sync = data?.Settings.MobileSync;
        if (data == null || sync == null || string.IsNullOrEmpty(sync.OwnerSecretBase64))
            return null;
        if (companyUid.Length > 0 && companyUid != sync.CompanyUid)
            return null;
        if (_desktopPhoneSync?.IsSettlingIdentity(data) == true)
            return null;
        return sync.OwnerSecretBase64;
    }

    /// <summary>Whether the open company is an older copy than the one the phone last synced with.</summary>
    internal static bool IsOlderPhoneCopy =>
        CompanyManager?.CompanyData is { } data && OlderCopies.TryGetValue(data, out _);

    /// <summary>Makes the open company the copy the phone syncs with, after the user chose to receive phone items on it.</summary>
    internal static async Task ReceivePhoneItemsOnThisCopyAsync()
    {
        var companyData = CompanyManager?.CompanyData;
        if (companyData == null || CompanyManager == null || !OlderCopies.TryGetValue(companyData, out var newer))
            return;

        DesktopPhoneSync.TakeOver(companyData, newer.Value);
        OlderCopies.Remove(companyData);
        await CompanyManager.SaveSettingsNowOrLaterAsync();
        await AutoMobileSyncAsync(retryHeld: true);
    }

    /// <summary>Drops a held phone item at the user's word and saves that, or leaves it for the user's next save.</summary>
    internal static async Task DiscardHeldPhoneItemAsync(HeldPhoneItem held)
    {
        var companyData = CompanyManager?.CompanyData;
        if (companyData == null || CompanyManager == null || !companyData.PhoneSync.Held.Contains(held))
            return;

        PhoneOpApplier.Discard(companyData, held, DateTime.UtcNow);
        var saved = !companyData.ChangesMade && await CompanyManager.SavePaymentSyncAsync(companyData);
        if (!saved)
            CompanyManager.MarkChangedWithoutUndo();
        SettingsModalViewModel?.LoadHeldPhoneItems();

        // The phone learns of the discard from the next snapshot, which goes up once the file holds it.
        if (saved)
            _ = AutoMobileSyncAsync();
    }

    /// <summary>Tells the user what the run brought in or held back, and refreshes the pages that show it.</summary>
    private static void ReportMobileSync(CompanyData companyData, PhoneSyncRun run)
    {
        if (run.Stopped == PhoneSyncStop.OlderCopy)
        {
            var revision = run.ServerRevision ?? 0;
            if (OlderCopies.TryGetValue(companyData, out var newer))
                newer.Value = revision;
            else
            {
                OlderCopies.Add(companyData, new StrongBox<long>(revision));
                AddNotification(
                    "Phone sync paused".Translate(),
                    "This copy of the company is older than the one your phone last synced with, so phone items aren't added to it. Open Settings to receive them on this copy instead.".Translate(),
                    NotificationType.Warning,
                    () => SettingsModalViewModel?.OpenWithTab(SettingsTab.MobileApp));
            }
            SettingsModalViewModel?.LoadHeldPhoneItems();
            return;
        }

        if (run.Stopped is PhoneSyncStop.None or PhoneSyncStop.NotReceiving)
            OlderCopies.Remove(companyData);

        var batch = run.Batch;
        if (batch == null)
        {
            SettingsModalViewModel?.LoadHeldPhoneItems();
            return;
        }

        var booked = batch.Items.Where(i => i.Outcome == PhoneItemOutcome.Booked).ToList();
        var newlyHeld = batch.Items.Count(i => i.Outcome == PhoneItemOutcome.Held && !i.IsRetry);

        foreach (var invoiceId in batch.TouchedInvoiceIds)
            PortalBalanceSyncService?.Queue(invoiceId);
        foreach (var item in booked)
        {
            if (item.Kind == PhoneOpKinds.TripAdd)
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.TripAdded, "phone");
            else if (item.Kind == PhoneOpKinds.PaymentRecord)
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.PaymentRecorded, "phone");
        }

        if (batch.Changed)
        {
            _receiptsPageViewModel?.RefreshReceiptsCommand.Execute(null);
            _expensesPageViewModel?.RefreshExpensesCommand.Execute(null);
            _revenuePageViewModel?.RefreshRevenueCommand.Execute(null);
            _invoicesPageViewModel?.RefreshInvoicesCommand.Execute(null);
            _mileagePageViewModel?.LoadTrips();
        }

        if (companyData.Settings.MobileSync.NotifyOnCapture)
            AnnounceBookedPhoneItems(booked);

        if (newlyHeld > 0)
        {
            AddNotification(
                "Phone items need attention".Translate(),
                newlyHeld == 1
                    ? "1 item from your phone couldn't be added. Open Settings to try it again or discard it.".Translate()
                    : "{0} items from your phone couldn't be added. Open Settings to try them again or discard them.".TranslateFormat(newlyHeld),
                NotificationType.Warning,
                () => SettingsModalViewModel?.OpenWithTab(SettingsTab.MobileApp));
        }

        var notEmailed = booked.Count(i => i.Result?.Code is PhoneOpCodes.SendFailed or PhoneOpCodes.PortalNotSetUp);
        if (notEmailed > 0)
        {
            AddNotification(
                "Invoices from your phone".Translate(),
                notEmailed == 1
                    ? "1 invoice from your phone couldn't be emailed. Open it on the Invoices page to send it.".Translate()
                    : "{0} invoices from your phone couldn't be emailed. Open them on the Invoices page to send them.".TranslateFormat(notEmailed),
                NotificationType.Warning);
        }

        SettingsModalViewModel?.LoadHeldPhoneItems();
    }

    private static void AnnounceBookedPhoneItems(List<AppliedPhoneItem> booked)
    {
        int Count(params string[] kinds) => booked.Count(i => kinds.Contains(i.Kind));
        void Announce(int count, string title, string one, string many)
        {
            if (count > 0)
                AddNotification(title, count == 1 ? one : many, NotificationType.Success);
        }

        var receipts = Count(PhoneOpApplier.CaptureKind, PhoneOpKinds.ReceiptAttach);
        Announce(receipts, "Receipts from your phone".Translate(),
            "1 receipt added from your phone".Translate(), "{0} receipts added from your phone".TranslateFormat(receipts));
        var expenses = Count(PhoneOpKinds.ExpenseAdd);
        Announce(expenses, "Expenses from your phone".Translate(),
            "1 expense added from your phone".Translate(), "{0} expenses added from your phone".TranslateFormat(expenses));
        var sales = Count(PhoneOpKinds.RevenueAdd);
        Announce(sales, "Sales from your phone".Translate(),
            "1 sale added from your phone".Translate(), "{0} sales added from your phone".TranslateFormat(sales));
        var trips = Count(PhoneOpKinds.TripAdd);
        Announce(trips, "Trips from your phone".Translate(),
            "1 trip added from your phone".Translate(), "{0} trips added from your phone".TranslateFormat(trips));
        var payments = Count(PhoneOpKinds.PaymentRecord);
        Announce(payments, "Payments from your phone".Translate(),
            "1 payment recorded from your phone".Translate(), "{0} payments recorded from your phone".TranslateFormat(payments));
        var invoices = Count(PhoneOpKinds.InvoiceCreate);
        Announce(invoices, "Invoices from your phone".Translate(),
            "1 invoice created from your phone".Translate(), "{0} invoices created from your phone".TranslateFormat(invoices));
        var reminders = booked.Count(i => i.Kind == PhoneOpKinds.InvoiceRemind && i.Result?.Code == null);
        Announce(reminders, "Reminders from your phone".Translate(),
            "1 invoice reminder sent from your phone".Translate(), "{0} invoice reminders sent from your phone".TranslateFormat(reminders));
    }

    /// <summary>The sync loop's view of the app: the open company, its saves and its exchange rates.</summary>
    private sealed class AppPhoneSyncHost : IPhoneSyncHost
    {
        public bool IsCurrent(CompanyData data) => ReferenceEquals(CompanyManager?.CompanyData, data);

        public Task EnsureReceiptsLoadedAsync() => CompanyManager?.EnsureReceiptsLoadedAsync() ?? Task.CompletedTask;

        public Task<bool> SaveAsync(CompanyData data, CancellationToken ct) =>
            CompanyManager?.SavePaymentSyncAsync(data, ct) ?? Task.FromResult(false);

        public async Task<bool> SaveSettingsAsync(CompanyData data, CancellationToken ct) =>
            IsCurrent(data) && CompanyManager != null && await CompanyManager.SaveSettingsOnlyAsync(ct);

        public void MarkChanged(CompanyData data)
        {
            data.MarkAsModified();
            if (!IsCurrent(data))
                return;
            if (Dispatcher.UIThread.CheckAccess())
                CompanyManager?.MarkChangedWithoutUndo();
            else
                Dispatcher.UIThread.Post(() =>
                {
                    if (IsCurrent(data))
                        CompanyManager?.MarkChangedWithoutUndo();
                });
        }

        public Task<decimal?> FetchRateAsync(string currency, DateTime date) => UsdConversion.FetchRateAsync(currency, date);
    }

    /// <summary>Builds the phone's snapshot with what this desktop knows about itself: its version, plan and whether it can email invoices.</summary>
    private sealed class AppPhoneSnapshotSource : IPhoneSnapshotSource
    {
        public PhoneSnapshot Build(CompanyData data, PhoneSnapshotRequest request) =>
            SnapshotBuilderV2.Build(data, new SnapshotV2Context
            {
                CompanyUid = request.CompanyUid,
                LineageId = request.LineageId,
                Revision = request.Revision,
                FileSavedAt = FileSavedAt(),
                InstallId = InstallId(),
                DesktopVersion = AppInfo.VersionNumber,
                Plan = Plan(),
                InvoiceSend = PhoneInvoiceHandler is not HeldPhoneInvoiceHandler && PortalSettings.IsConfigured,
                OpKinds = request.OpKinds
            });

        public string ContentHash(PhoneSnapshot snapshot) => SnapshotBuilderV2.ContentHash(snapshot);

        public string Seal(PhoneSnapshot snapshot, string syncKeyBase64) => SnapshotBuilderV2.Seal(snapshot, syncKeyBase64);

        private static DateTime? FileSavedAt()
        {
            try
            {
                return CompanyManager?.CurrentFilePath is { } path && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        // The device id is also the key the licence is stored under, so the phone gets a one-way hash of it.
        private static string? InstallId() => LicenseAuthHelper.GetDeviceId() is { Length: > 0 } deviceId
            ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("ArgoBooks_PhoneInstall:" + deviceId)), 0, 8).ToLowerInvariant()
            : null;

        private static string Plan() => (_appShellViewModel?.SidebarViewModel.Plan ?? PlanTier.Free) switch
        {
            PlanTier.Premium => SnapPlans.Premium,
            PlanTier.PremiumPayroll or PlanTier.PremiumPayrollCanada => SnapPlans.PremiumPayroll,
            _ => SnapPlans.Free
        };
    }
}
