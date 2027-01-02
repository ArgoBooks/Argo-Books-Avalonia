using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.AI;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Rentals;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.CentralBankRates;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.Layout;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using ArgoBooks.ViewModels;
using ArgoBooks.Views;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks;

public partial class App : Application
{
    /// <summary>
    /// Gets or sets the update service. Set by the platform-specific host (e.g., Desktop)
    /// before the application starts. Null on platforms that don't support auto-update.
    /// </summary>
    public static IUpdateService? UpdateService { get; set; }

    /// <summary>
    /// Builds the platform's update service once the first window is showing, since building it at startup would delay the first paint.
    /// </summary>
    public static Func<IUpdateService?>? UpdateServiceFactory { get; set; }

    /// <summary>
    /// Gets the navigation service instance.
    /// </summary>
    public static NavigationService? NavigationService { get; private set; }

    /// <summary>
    /// Gets the company manager instance.
    /// </summary>
    public static CompanyManager? CompanyManager { get; private set; }

    /// <summary>
    /// Test-only hook to inject an in-memory <see cref="Core.Services.CompanyManager"/> so unit tests
    /// can drive ViewModels that read <c>App.CompanyManager.CompanyData</c>. Not used in production.
    /// </summary>
    internal static void SetCompanyManagerForTesting(CompanyManager? manager) => CompanyManager = manager;
    internal static void SetPaymentPortalServiceForTesting(PaymentPortalService? service) => PaymentPortalService = service;

    /// <summary>
    /// Gets the global settings service instance.
    /// </summary>
    public static GlobalSettingsService? SettingsService { get; private set; }

    /// <summary>
    /// Gets the file service instance for sample company creation.
    /// </summary>
    private static FileService? _fileService;

    /// <summary>
    /// Gets the payment portal service instance for online payment integration.
    /// </summary>
    public static PaymentPortalService? PaymentPortalService { get; private set; }

    /// <summary>
    /// Pushes locally-recorded invoice payments up to the portal, so the server
    /// stops treating cash-paid invoices as unpaid and chasing the customer.
    /// </summary>
    public static PortalBalanceSyncService? PortalBalanceSyncService { get; private set; }

    /// <summary>
    /// Gets the mobile-sync service instance used to upload company snapshots and pull
    /// the capture queue from the phone-pairing backend.
    /// </summary>
    public static SyncService? SyncService { get; private set; }

    /// <summary>Creates and emails the invoices the phone asks for; the default holds them until a desktop that can do it.</summary>
    public static IPhoneInvoiceHandler PhoneInvoiceHandler { get; set; } = new HeldPhoneInvoiceHandler();

    /// <summary>Builds the snapshot the phone reads; while it is null, nothing is uploaded.</summary>
    public static IPhoneSnapshotSource? PhoneSnapshotSource { get; set; } = new AppPhoneSnapshotSource();

    /// <summary>
    /// Client for the portal refund + email-verification + email-change endpoints.
    /// Created once at startup; reads the active per-company API key on each call.
    /// </summary>
    public static RefundService? RefundService { get; private set; }

    /// <summary>
    /// The long-lived <see cref="HttpClient"/> shared across services created at startup
    /// (RefundService, SyncService, telemetry, source-survey). Reuse this instead of
    /// creating a new HttpClient per call.
    /// </summary>
    public static HttpClient? SharedHttpClient { get; private set; }

    /// <summary>
    /// Coordinator for the refund / email-verify / email-change modals.
    /// Hosted at AppShell level so the ModalOverlay can dim the whole window.
    /// </summary>
    public static RefundModalsViewModel? RefundModalsViewModel => _appShellViewModel?.RefundModalsViewModel;

    public static GstNoteModalViewModel? GstNoteModalViewModel => _appShellViewModel?.GstNoteModalViewModel;

    /// <summary>
    /// The Company-details editor. Exposed so the portal email sync can tell
    /// whether the owner email is being hand-edited and avoid clobbering an
    /// in-flight edit.
    /// </summary>
    public static EditCompanyModalViewModel? EditCompanyModalViewModel => _appShellViewModel?.EditCompanyModalViewModel;

    /// <summary>
    /// Gets the invoice usage service for tracking free-tier send limits.
    /// </summary>
    public static UsageLimitService? InvoiceUsageService { get; private set; }

    /// <summary>
    /// Gets the license service instance for secure license storage.
    /// </summary>
    public static LicenseService? LicenseService { get; private set; }

    /// <summary>
    /// Gets the error logger instance for centralized error logging.
    /// </summary>
    public static IErrorLogger? ErrorLogger { get; private set; }

    /// <summary>The main window, which owns file pickers and dialogs; null when not running on a desktop.</summary>
    public static Window? DesktopMainWindow =>
        Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop ? desktop.MainWindow : null;

    /// <summary>
    /// Gets the telemetry manager instance for anonymous usage tracking.
    /// </summary>
    public static ITelemetryManager? TelemetryManager { get; private set; }

    /// <summary>
    /// Gets the reporter used by the post-onboarding source survey overlay.
    /// </summary>
    public static SourceSurveyReporter? SourceSurveyReporter { get; private set; }

    /// <summary>
    /// Gets the service that fetches the source survey's answer options from the
    /// website, so new options appear without an app release.
    /// </summary>
    public static SourceSurveyOptionsService? SourceSurveyOptionsService { get; private set; }

    /// <summary>
    /// Gets the shared undo/redo manager instance.
    /// </summary>
    public static UndoRedoManager UndoRedoManager => HeaderViewModel.SharedUndoRedoManager;

    /// <summary>
    /// Gets the customer modals view model for shared access.
    /// </summary>
    public static CustomerModalsViewModel? CustomerModalsViewModel => _appShellViewModel?.CustomerModalsViewModel;

    /// <summary>
    /// Gets the product modals view model for shared access.
    /// </summary>
    public static ProductModalsViewModel? ProductModalsViewModel => _appShellViewModel?.ProductModalsViewModel;

    /// <summary>
    /// Gets the category modals view model for shared access.
    /// </summary>
    public static CategoryModalsViewModel? CategoryModalsViewModel => _appShellViewModel?.CategoryModalsViewModel;

    /// <summary>
    /// Gets the supplier modals view model for shared access.
    /// </summary>
    public static SupplierModalsViewModel? SupplierModalsViewModel => _appShellViewModel?.SupplierModalsViewModel;

    /// <summary>
    /// Gets the rental inventory modals view model for shared access.
    /// </summary>
    public static RentalInventoryModalsViewModel? RentalInventoryModalsViewModel => _appShellViewModel?.RentalInventoryModalsViewModel;

    /// <summary>
    /// Gets the rental availability modal view model for shared access (per-item calendar).
    /// </summary>
    public static RentalAvailabilityModalViewModel? RentalAvailabilityModalViewModel => _appShellViewModel?.RentalAvailabilityModalViewModel;

    /// <summary>
    /// Gets the rental records modals view model for shared access.
    /// </summary>
    public static RentalRecordsModalsViewModel? RentalRecordsModalsViewModel => _appShellViewModel?.RentalRecordsModalsViewModel;

    /// <summary>
    /// Gets the payment modals view model for shared access.
    /// </summary>
    public static PaymentModalsViewModel? PaymentModalsViewModel => _appShellViewModel?.PaymentModalsViewModel;

    /// <summary>
    /// Gets the invoice modals view model for shared access.
    /// </summary>
    public static InvoiceModalsViewModel? InvoiceModalsViewModel => _appShellViewModel?.InvoiceModalsViewModel;

    /// <summary>
    /// Gets the quotes modals view model for shared access.
    /// </summary>
    public static QuotesModalsViewModel? QuotesModalsViewModel => _appShellViewModel?.QuotesModalsViewModel;

    /// <summary>
    /// Gets the invoice template designer view model for shared access.
    /// </summary>
    public static InvoiceTemplateDesignerViewModel? InvoiceTemplateDesignerViewModel => _appShellViewModel?.InvoiceTemplateDesignerViewModel;

    /// <summary>
    /// Gets the expense modals view model for shared access.
    /// </summary>
    public static ExpenseModalsViewModel? ExpenseModalsViewModel => _appShellViewModel?.ExpenseModalsViewModel;

    /// <summary>
    /// Gets the revenue modals view model for shared access.
    /// </summary>
    public static RevenueModalsViewModel? RevenueModalsViewModel => _appShellViewModel?.RevenueModalsViewModel;

    /// <summary>
    /// Gets the stock levels modals view model for shared access.
    /// </summary>
    public static StockLevelsModalsViewModel? StockLevelsModalsViewModel => _appShellViewModel?.StockLevelsModalsViewModel;

    /// <summary>
    /// Gets the locations modals view model for shared access.
    /// </summary>
    public static LocationsModalsViewModel? LocationsModalsViewModel => _appShellViewModel?.LocationsModalsViewModel;

    public static AssetModalsViewModel? AssetModalsViewModel => _appShellViewModel?.AssetModalsViewModel;
    public static OwnerMoneyModalsViewModel? OwnerMoneyModalsViewModel => _appShellViewModel?.OwnerMoneyModalsViewModel;
    public static LoanModalsViewModel? LoanModalsViewModel => _appShellViewModel?.LoanModalsViewModel;
    public static MileageModalsViewModel? MileageModalsViewModel => _appShellViewModel?.MileageModalsViewModel;
    public static CarModalsViewModel? CarModalsViewModel => _appShellViewModel?.CarModalsViewModel;
    public static MileagePageViewModel? MileagePageViewModel => _mileagePageViewModel;
    public static SalesTaxModalsViewModel? SalesTaxModalsViewModel => _appShellViewModel?.SalesTaxModalsViewModel;
    public static PayrollModalsViewModel? PayrollModalsViewModel => _appShellViewModel?.PayrollModalsViewModel;
    public static UsEmployeeModalViewModel? UsEmployeeModalViewModel => _appShellViewModel?.UsEmployeeModalViewModel;
    public static IndiaEmployeeModalViewModel? IndiaEmployeeModalViewModel => _appShellViewModel?.IndiaEmployeeModalViewModel;
    public static IndiaPayrollSetupModalViewModel? IndiaPayrollSetupModalViewModel => _appShellViewModel?.IndiaPayrollSetupModalViewModel;
    public static IndiaSalaryComponentsModalViewModel? IndiaSalaryComponentsModalViewModel => _appShellViewModel?.IndiaSalaryComponentsModalViewModel;
    public static IndiaPayRunModalViewModel? IndiaPayRunModalViewModel => _appShellViewModel?.IndiaPayRunModalViewModel;
    public static IndiaPayrollFilingsModalViewModel? IndiaPayrollFilingsModalViewModel => _appShellViewModel?.IndiaPayrollFilingsModalViewModel;
    public static IndiaRemittanceModalViewModel? IndiaRemittanceModalViewModel => _appShellViewModel?.IndiaRemittanceModalViewModel;
    public static IndiaFinalSettlementModalViewModel? IndiaFinalSettlementModalViewModel => _appShellViewModel?.IndiaFinalSettlementModalViewModel;
    public static IndiaBonusGratuityModalViewModel? IndiaBonusGratuityModalViewModel => _appShellViewModel?.IndiaBonusGratuityModalViewModel;
    public static ZaPayrollHubViewModel? ZaPayrollHub => _appShellViewModel?.ZaPayrollHub;
    public static SgPayrollHubViewModel? SgPayrollHub => _appShellViewModel?.SgPayrollHub;
    public static IePayrollHubViewModel? IePayrollHub => _appShellViewModel?.IePayrollHub;

    public static CoPayrollHubViewModel? CoPayrollHub => _appShellViewModel?.CoPayrollHub;

    public static DianResolutionModalViewModel? DianResolutionModal => _appShellViewModel?.DianResolutionModalViewModel;
    public static UsPayrollSetupModalViewModel? UsPayrollSetupModalViewModel => _appShellViewModel?.UsPayrollSetupModalViewModel;
    public static UsRemittanceModalViewModel? UsRemittanceModalViewModel => _appShellViewModel?.UsRemittanceModalViewModel;
    public static UsYearEndModalViewModel? UsYearEndModalViewModel => _appShellViewModel?.UsYearEndModalViewModel;

    public static PayRunModalsViewModel? PayRunModalsViewModel => _appShellViewModel?.PayRunModalsViewModel;

    public static YearEndModalViewModel? YearEndModalViewModel => _appShellViewModel?.YearEndModalViewModel;
    public static ContractorSlipsModalViewModel? ContractorSlipsModalViewModel => _appShellViewModel?.ContractorSlipsModalViewModel;
    public static TaxSummaryModalViewModel? TaxSummaryModalViewModel => _appShellViewModel?.TaxSummaryModalViewModel;
    public static IndiaTaxSummaryModalViewModel? IndiaTaxSummaryModalViewModel => _appShellViewModel?.IndiaTaxSummaryModalViewModel;
    public static SupplierTdsModalViewModel? SupplierTdsModalViewModel => _appShellViewModel?.SupplierTdsModalViewModel;
    public static DueDatesModalViewModel? DueDatesModalViewModel => _appShellViewModel?.DueDatesModalViewModel;
    public static DocumentNumbersModalViewModel? DocumentNumbersModalViewModel => _appShellViewModel?.DocumentNumbersModalViewModel;
    public static EwayBillsModalViewModel? EwayBillsModalViewModel => _appShellViewModel?.EwayBillsModalViewModel;
    public static GstFileModalViewModel? GstFileModalViewModel => _appShellViewModel?.GstFileModalViewModel;
    public static NilReturnSmsModalViewModel? NilReturnSmsModalViewModel => _appShellViewModel?.NilReturnSmsModalViewModel;
    public static ImportGstr2bModalViewModel? ImportGstr2bModalViewModel => _appShellViewModel?.ImportGstr2bModalViewModel;
    public static CompositionReturnModalViewModel? CompositionReturnModalViewModel => _appShellViewModel?.CompositionReturnModalViewModel;
    public static Gstr1ModalViewModel? Gstr1ModalViewModel => _appShellViewModel?.Gstr1ModalViewModel;
    public static Gstr1ChangesModalViewModel? Gstr1ChangesModalViewModel => _appShellViewModel?.Gstr1ChangesModalViewModel;

    public static Gstr3bModalViewModel? Gstr3bModalViewModel => _appShellViewModel?.Gstr3bModalViewModel;
    public static SpainReturnModalViewModel? SpainReturnModalViewModel => _appShellViewModel?.SpainReturnModalViewModel;
    public static VerifactuRecordsModalViewModel? VerifactuRecordsModalViewModel => _appShellViewModel?.VerifactuRecordsModalViewModel;
    public static VerifactuDeclarationModalViewModel? VerifactuDeclarationModalViewModel => _appShellViewModel?.VerifactuDeclarationModalViewModel;
    public static Gstr9ModalViewModel? Gstr9ModalViewModel => _appShellViewModel?.Gstr9ModalViewModel;
    public static ShareOnWhatsAppViewModel? ShareOnWhatsAppViewModel => _appShellViewModel?.ShareOnWhatsAppViewModel;
    public static SendToAccountantModalViewModel? SendToAccountantModalViewModel => _appShellViewModel?.SendToAccountantModalViewModel;
    public static GifiExportModalViewModel? GifiExportModalViewModel => _appShellViewModel?.GifiExportModalViewModel;
    public static DatevExportModalViewModel? DatevExportModalViewModel => _appShellViewModel?.DatevExportModalViewModel;
    public static DominioExportModalViewModel? DominioExportModalViewModel => _appShellViewModel?.DominioExportModalViewModel;
    public static SimplesDasModalViewModel? SimplesDasModalViewModel => _appShellViewModel?.SimplesDasModalViewModel;
    public static PohodaExportModalViewModel? PohodaExportModalViewModel => _appShellViewModel?.PohodaExportModalViewModel;
    public static CzechFlatTaxModalViewModel? CzechFlatTaxModalViewModel => _appShellViewModel?.CzechFlatTaxModalViewModel;

    /// <summary>
    /// Gets the stock adjustments modals view model for shared access.
    /// </summary>
    public static StockAdjustmentsModalsViewModel? StockAdjustmentsModalsViewModel => _appShellViewModel?.StockAdjustmentsModalsViewModel;

    public static BankMatchingModalsViewModel? BankMatchingModalsViewModel => _appShellViewModel?.BankMatchingModalsViewModel;

    /// <summary>
    /// Gets the bank statement import modal view model for shared access.
    /// </summary>
    public static BankStatementImportModalViewModel? BankStatementImportModalViewModel => _appShellViewModel?.BankStatementImportModalViewModel;

    /// <summary>
    /// Gets the import format picker view model for shared access.
    /// </summary>
    public static ImportModalViewModel? ImportModalViewModel => _appShellViewModel?.ImportModalViewModel;

    /// <summary>
    /// Gets the product-update sign-up modal for shared access.
    /// </summary>
    public static UpdateEmailModalViewModel? UpdateEmailModalViewModel => _appShellViewModel?.UpdateEmailModalViewModel;

    /// <summary>
    /// Re-applies the optional sidebar sections after the feature toggles or the industry change.
    /// </summary>
    public static void ApplyFeatureVisibility(CompanySettings? settings) =>
        _appShellViewModel?.ApplyFeatureVisibility(settings);

    /// <summary>
    /// Gets the purchase orders modals view model for shared access.
    /// </summary>
    public static PurchaseOrdersModalsViewModel? PurchaseOrdersModalsViewModel => _appShellViewModel?.PurchaseOrdersModalsViewModel;

    /// <summary>
    /// Gets the receipts modals view model for shared access.
    /// </summary>
    public static ReceiptsModalsViewModel? ReceiptsModalsViewModel => _appShellViewModel?.ReceiptsModalsViewModel;

    /// <summary>
    /// Gets the lost/damaged modals view model for shared access.
    /// </summary>
    public static LostDamagedModalsViewModel? LostDamagedModalsViewModel => _appShellViewModel?.LostDamagedModalsViewModel;

    /// <summary>
    /// Gets the returns modals view model for shared access.
    /// </summary>
    public static ReturnsModalsViewModel? ReturnsModalsViewModel => _appShellViewModel?.ReturnsModalsViewModel;

    /// <summary>
    /// Gets the prediction info modal view model for shared access.
    /// </summary>
    public static PredictionInfoModalViewModel? PredictionInfoModalViewModel => _appShellViewModel?.PredictionInfoModalViewModel;

    /// <summary>
    /// Gets the past predictions modal view model for shared access.
    /// </summary>
    public static PastPredictionsModalViewModel? PastPredictionsModalViewModel => _appShellViewModel?.PastPredictionsModalViewModel;

    /// <summary>
    /// Gets the settings modal view model for shared access.
    /// </summary>
    public static SettingsModalViewModel? SettingsModalViewModel => _appShellViewModel?.SettingsModalViewModel;

    /// <summary>
    /// Gets the header view model for shared access.
    /// </summary>
    public static HeaderViewModel? HeaderViewModel => _appShellViewModel?.HeaderViewModel;

    /// <summary>
    /// Gets the event log service for version history tracking.
    /// </summary>
    public static EventLogService? EventLogService { get; private set; }

    /// <summary>
    /// Gets the categories tutorial view model for first-visit tutorial.
    /// </summary>
    public static PageTutorialViewModel? CategoriesTutorialViewModel => _mainWindowViewModel?.CategoriesTutorialViewModel;

    /// <summary>
    /// Gets the products tutorial view model for first-visit tutorial.
    /// </summary>
    public static PageTutorialViewModel? ProductsTutorialViewModel => _mainWindowViewModel?.ProductsTutorialViewModel;

    /// <summary>
    /// Adds a notification to the notification panel.
    /// </summary>
    /// <param name="title">The notification title.</param>
    /// <param name="message">The notification message.</param>
    /// <param name="type">The notification type.</param>
    /// <param name="onClick">Runs when the notification is clicked, if given.</param>
    public static void AddNotification(string title, string message, NotificationType type = NotificationType.Info,
        Action? onClick = null)
    {
        _appShellViewModel?.AddNotification(title, message, type, onClick);
    }

    /// <summary>Applies a plan change to every screen, as a licence adopted outside the upgrade modal needs.</summary>
    public static void SetPlanStatus(bool hasPremium) => _appShellViewModel?.SetPlanStatus(hasPremium);

    /// <summary>Applies a plan tier to every screen.</summary>
    public static void SetPlanStatus(PlanTier tier) => _appShellViewModel?.SetPlanStatus(tier);

    /// <summary>Navigates to the Invoices page and selects its Recurring tab (tab index 3).</summary>
    public static void OpenRecurringInvoicesTab()
    {
        NavigationService?.NavigateTo("Invoices", new Dictionary<string, object?> { ["selectedTabIndex"] = 3 });
    }

    private static int _unsavedMarkerHolds;

    /// <summary>True while a change that saves itself waits on the server and the save, when the unsaved asterisk stays hidden.</summary>
    internal static bool UnsavedMarkerHeld => _unsavedMarkerHolds > 0;

    /// <summary>Hides the unsaved asterisk until the returned hold is disposed, so a change that saves itself a second later doesn't flash it.</summary>
    internal static IDisposable HoldUnsavedMarker()
    {
        _unsavedMarkerHolds++;
        RefreshUnsavedMarker();
        return new UnsavedMarkerHold();
    }

    private static void RefreshUnsavedMarker()
    {
        _mainWindowViewModel?.RefreshUnsavedMarker();
        _appShellViewModel?.HeaderViewModel.RefreshUnsavedMarker();
    }

    private sealed class UnsavedMarkerHold : IDisposable
    {
        private bool _released;

        public void Dispose()
        {
            if (_released) return;
            _released = true;
            _unsavedMarkerHolds--;
            RefreshUnsavedMarker();
        }
    }

    /// <summary>Opens the Revenue page and starts one of its banner imports there, so the import's progress shows on that banner.</summary>
    public static async Task OpenRevenueImportAsync(Func<RevenuePageViewModel, IAsyncRelayCommand> import)
    {
        if (NavigationService == null || !await NavigationService.NavigateToAsync(PageNames.Revenue))
            return;
        var command = _revenuePageViewModel == null ? null : import(_revenuePageViewModel);
        if (command?.CanExecute(null) == true)
            await command.ExecuteAsync(null);
    }

    private static readonly CancellationTokenSource AppLinkListening = new();

    /// <summary>Registers the argobooks:// scheme and starts listening for links a second launch forwards.</summary>
    private void StartAppLinks()
    {
        AppLinkRegistration.EnsureRegistered();
        AppLinkForwarder.Listen(HandleAppLink, AppLinkListening.Token);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Exit += (_, _) => AppLinkListening.Cancel();
    }

    /// <summary>Brings the window forward and acts on a link; the Shopify link opens Revenue and runs the same check the page runs on load.</summary>
    private static void HandleAppLink(AppLink link) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = HandleAppLinkAsync(link));

    private static async Task HandleAppLinkAsync(AppLink link)
    {
        try
        {
            if (DesktopMainWindow is { } window)
            {
                if (window.WindowState == WindowState.Minimized)
                    window.WindowState = WindowState.Normal;
                window.Show();
                window.Activate();
            }

            if (link.Target != "shopify" || NavigationService == null)
                return;

            var alreadyThere = NavigationService.CurrentPageName == PageNames.Revenue;
            if (!await NavigationService.NavigateToAsync(PageNames.Revenue))
                return;

            // Navigating to the page it is already on does not trigger its on-load check.
            if (alreadyThere && _revenuePageViewModel != null)
                await _revenuePageViewModel.CheckShopifyPendingNowAsync();
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogWarning($"Failed to handle an argobooks link: {ex.Message}", "AppLink");
        }
    }

    /// <summary>Shows an error notice with an OK button.</summary>
    internal static Task ShowErrorDialogAsync(string title, string message) =>
        ShowNoticeAsync(DialogIcon.Error, title, message);

    /// <summary>Shows an information notice with an OK button.</summary>
    internal static Task ShowInfoDialogAsync(string title, string message) =>
        ShowNoticeAsync(DialogIcon.Info, title, message);

    /// <summary>Shows a warning notice with an OK button.</summary>
    public static Task ShowWarningDialogAsync(string title, string message) =>
        ShowNoticeAsync(DialogIcon.Warning, title, message);

    private static async Task ShowNoticeAsync(DialogIcon icon, string title, string message)
    {
        if (ConfirmationDialog is { } dialog)
            await dialog.ShowNoticeAsync(icon, title, message);
    }

    /// <summary>
    /// Asks the user to confirm, returning false when the dialog cannot be shown so a caller
    /// never takes an irreversible action unasked.
    /// </summary>
    internal static async Task<bool> ConfirmDialogAsync(
        string title, string message, string confirmText, string cancelText)
    {
        if (ConfirmationDialog is not { } dialog)
            return false;

        var result = await dialog.ShowAsync(new ConfirmationDialogOptions
        {
            Title = title,
            Message = message,
            PrimaryButtonText = confirmText,
            CancelButtonText = cancelText
        });
        return result == ConfirmationResult.Primary;
    }

    /// <summary>
    /// Shows the one, consistent connectivity-error dialog (same title, body, and style)
    /// used everywhere an online action fails because the device is offline or the server
    /// is unreachable. A warning rather than an error, since being offline is a normal,
    /// recoverable situation.
    /// </summary>
    public static Task ShowConnectivityErrorAsync(string? message = null) =>
        ShowWarningDialogAsync(
            ConnectivityMessage.Title.Translate(),
            // Localize the known connectivity constants (they're translation keys) instead of showing
            // them verbatim; leave any other caller-supplied message untouched.
            string.IsNullOrWhiteSpace(message)
                ? ConnectivityMessage.NoInternet.Translate()
                : (ConnectivityMessage.IsConnectivityMessage(message) ? message.Translate() : message));

    /// <summary>
    /// Shows the global indeterminate loading overlay. Exposed so view models that can't reach the
    /// main window view model directly (e.g. modal VMs) can give instant feedback during slow work.
    /// </summary>
    internal static void ShowBusyOverlay(string message) => _mainWindowViewModel?.ShowLoading(message);

    /// <summary>Hides the global loading overlay shown by <see cref="ShowBusyOverlay"/>.</summary>
    internal static void HideBusyOverlay() => _mainWindowViewModel?.HideLoading();


    /// <summary>
    /// Puts text on the clipboard from the main window's top level.
    ///
    /// Used for values a message box shows but the user cannot select out of it, an
    /// API secret above all: it is shown exactly once and never recoverable, so
    /// telling someone to retype it from a dialog is not an option.
    /// </summary>
    internal static async Task<bool> CopyToClipboardAsync(string text)
    {
        try
        {
            if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
                && desktop.MainWindow is { } window
                && TopLevel.GetTopLevel(window)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(text);
                return true;
            }
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogWarning($"Copying to the clipboard failed: {ex.Message}", "Clipboard");
        }

        return false;
    }


    private static int _isAutoSyncing;
    private static Timer? _portalSyncTimer;
    private static int _portalSyncTimerMinutes;

    /// <summary>
    /// Runs the periodic portal sync at the open company's chosen interval, or not at all for
    /// "Manual" (0). A timer already running at that interval is left alone, so saving other
    /// settings doesn't push the next sync back.
    /// </summary>
    internal static void ApplyPortalSyncInterval()
    {
        var minutes = CompanyManager?.IsCompanyOpen == true
            ? CompanyManager.CompanyData?.Settings.PaymentPortal.AutoSyncIntervalMinutes ?? 0
            : 0;
        if (_portalSyncTimer != null && minutes == _portalSyncTimerMinutes) return;

        StopPortalSyncTimer();
        if (minutes <= 0) return;

        // Run the sync on the UI thread, not the timer's: it adds payments, bumps the payment id
        // counter, updates invoices and saves, all of which the UI thread does too.
        var interval = TimeSpan.FromMinutes(minutes);
        _portalSyncTimer = new Timer(
            state => Avalonia.Threading.Dispatcher.UIThread.Post(() => { _ = AutoSyncPortalPaymentsAsync(); }),
            null, interval, interval);
        _portalSyncTimerMinutes = minutes;
    }

    private static void StopPortalSyncTimer()
    {
        _portalSyncTimer?.Dispose();
        _portalSyncTimer = null;
        _portalSyncTimerMinutes = 0;
    }

    /// <summary>
    /// Auto-syncs online payments from the portal so invoice statuses stay up-to-date.
    /// Safe to call from multiple places, concurrent calls are deduplicated.
    /// </summary>
    internal static async Task AutoSyncPortalPaymentsAsync()
    {
        if (Interlocked.CompareExchange(ref _isAutoSyncing, 1, 0) != 0) return;
        try
        {
            var portalService = PaymentPortalService;
            var companyData = CompanyManager?.CompanyData;
            if (portalService == null || companyData == null || !PortalSettings.IsConfigured)
                return;

            var portalSettings = companyData.Settings.PaymentPortal;

            // The replies describe the company whose key asked. Opening another swaps both the key
            // and CompanyData, and nothing from these replies may then land in it.
            bool CompanyChanged() => !ReferenceEquals(CompanyManager?.CompanyData, companyData);

            // Force sync also recovers a payment confirmed on the server but never saved here, and ProcessSyncedPayments already prevents duplicates.
            var syncResponse = await portalService.SyncPaymentsAsync(since: null, force: true);

            if (!syncResponse.Success || CompanyChanged())
                return;

            // Always advance the sync timestamp on success to avoid re-querying the same window
            portalSettings.LastSyncTime = syncResponse.SyncTimestamp ?? DateTime.UtcNow;

            // Local balances go up to the server while the connection is open, so the reminder cron stops chasing an invoice already settled in cash or elsewhere.
            if (PortalBalanceSyncService != null)
            {
                await PortalBalanceSyncService.ReconcileAsync();
                if (CompanyChanged()) return;
            }

            if (syncResponse.Payments.Count == 0)
                return;

            var syncResult = PaymentPortalService.ProcessSyncedPayments(
                syncResponse.Payments, companyData);
            var newPayments = syncResult.NewPayments;
            if (syncResult.Unmatched.Count > 0)
                Avalonia.Threading.Dispatcher.UIThread.Post(() => AnnounceUnmatchedPortalPayments(syncResult.Unmatched));

            // Only confirm payments that were actually processed into local records.
            var processedPortalIds = newPayments
                .Where(p => p.PortalPaymentId != null)
                .Select(p => int.Parse(p.PortalPaymentId!))
                .ToList();
            if (processedPortalIds.Count > 0)
            {
                await portalService.ConfirmSyncAsync(processedPortalIds);
                if (CompanyChanged()) return;
            }

            // Saved for a new row, and for a sync that fills a field an existing row lacks, such as a processing fee, which would otherwise live only in memory.
            if (newPayments.Count > 0 || syncResult.BackfilledRows > 0)
            {
                // Only auto-persist when the user has no unsaved edits.
                if (!CompanyManager!.HasUnsavedChanges)
                {
                    try { await CompanyManager.SavePaymentSyncAsync(companyData); }
                    catch (Exception ex)
                    {
                        ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to persist synced payments");
                    }

                    if (CompanyChanged()) return;
                }

                // Refresh any already-instantiated page ViewModels so the UI reflects the new data
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    _invoicesPageViewModel?.RefreshInvoicesCommand.Execute(null);
                    _revenuePageViewModel?.RefreshRevenueCommand.Execute(null);

                    // Send "Payment Received" notification if enabled. Skipped
                    // for the backfill-only path (no new payments), there's
                    // nothing the user just received to be notified about.
                    if (newPayments.Count > 0 && companyData.Settings.PaymentPortal.NotifyOnPayment)
                    {
                        var total = CurrencyService.FormatSumDisplayFromUSD(
                            newPayments, p => p.Amount, p => p.OriginalCurrency, p => p.EffectiveAmountUSD, p => p.Date);
                        var message = newPayments.Count == 1
                            ? "{0} online payment received ({1})".TranslateFormat(newPayments.Count, total)
                            : "{0} online payments received ({1})".TranslateFormat(newPayments.Count, total);

                        AddNotification(
                            "Payment Received".Translate(),
                            message,
                            NotificationType.Success);
                    }
                });
            }
        }
        catch
        {
            // Auto-sync failures are non-critical; silently ignore
        }
        finally
        {
            Interlocked.Exchange(ref _isAutoSyncing, 0);
        }

        // After the payments, on the same trigger and the same connection: an accepted quote is as time-sensitive as a paid invoice, and nothing else pulls it.
        await AutoSyncPortalQuoteResponsesAsync();
    }

    private static readonly HashSet<int> AnnouncedUnmatchedPayments = [];

    /// <summary>Tells the user once a session about a portal payment for an invoice not in this company, since the payment cannot be recorded without it.</summary>
    internal static void AnnounceUnmatchedPortalPayments(IEnumerable<PortalPaymentRecord> unmatched)
    {
        foreach (var payment in unmatched)
        {
            if (!AnnouncedUnmatchedPayments.Add(payment.Id))
                continue;
            AddNotification(
                "Payment for a Missing Invoice".Translate(),
                "A customer paid {0} {1} on your payment portal for invoice {2}, which is not in this company, so the payment has not been recorded."
                    .TranslateFormat(payment.Amount.ToString("N2"), payment.Currency, payment.InvoiceId),
                NotificationType.Warning);
        }
    }

    /// <summary>
    /// Pulls the accept / decline answers customers left on the portal and applies them to the
    /// local quotes.
    /// </summary>
    private static int _isSyncingQuotes;

    private static async Task AutoSyncPortalQuoteResponsesAsync()
    {
        // Its own guard: this runs outside the payment sync's, and two passes over the same
        // answers would apply them twice and notify twice.
        if (Interlocked.CompareExchange(ref _isSyncingQuotes, 1, 0) != 0)
            return;

        try
        {
            var portalService = PaymentPortalService;
            var companyData = CompanyManager?.CompanyData;
            if (portalService == null || companyData == null || !PortalSettings.IsConfigured)
                return;

            // The replies describe the company whose key asked. Opening another swaps both the key
            // and CompanyData, and nothing from these replies may then land in it.
            bool CompanyChanged() => !ReferenceEquals(CompanyManager?.CompanyData, companyData);

            var response = await portalService.SyncQuoteResponsesAsync();
            if (!response.Success || response.Quotes.Count == 0 || CompanyChanged())
                return;

            var (settledIds, localIds, applied) = PaymentPortalService.ApplyQuoteResponses(response.Quotes, companyData);

            // No local quote to lose, so confirming costs nothing, and leaving them unconfirmed
            // brings a quote deleted here back on every sync for ever.
            if (settledIds.Count > 0)
            {
                await portalService.ConfirmQuoteSyncAsync(settledIds);
                if (CompanyChanged()) return;
            }

            if (localIds.Count == 0) return;

            // Same rule as the payment sync: only auto-persist when the user has no edits of their
            // own in flight, so a background sync can't commit their half-finished work.
            var persisted = false;
            if (!CompanyManager!.HasUnsavedChanges)
            {
                try
                {
                    await CompanyManager.SavePaymentSyncAsync(companyData);
                    persisted = true;
                }
                catch (Exception ex)
                {
                    ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to persist synced quote responses");
                }

                if (CompanyChanged()) return;
            }

            // Confirmed only once the answer is in the file, because the server drops it on confirm and would never offer it again.
            if (persisted)
            {
                await portalService.ConfirmQuoteSyncAsync(localIds);
                if (CompanyChanged()) return;
            }

            // Only what this pass changed. A repeat pass over answers that could not be confirmed
            // yet has already been announced.
            if (applied == 0) return;

            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _quotesPageViewModel?.RefreshQuotesCommand.Execute(null);

                var message = applied == 1
                    ? "{0} quote was answered by a customer.".TranslateFormat(applied)
                    : "{0} quotes were answered by customers.".TranslateFormat(applied);

                AddNotification("Quote response".Translate(), message, NotificationType.Info);
            });
        }
        catch
        {
            // Auto-sync failures are non-critical; silently ignore
        }
        finally
        {
            Interlocked.Exchange(ref _isSyncingQuotes, 0);
        }
    }

    /// <summary>
    /// Checks for low stock items, out of stock items, overdue invoices, and overdue rentals,
    /// and sends notifications if enabled. Only sends once per day to avoid duplicates.
    /// </summary>
    private static void CheckAndSendNotifications()
    {
        var companyData = CompanyManager?.CompanyData;
        if (companyData == null)
            return;

        // Never for the sample company: its data is time-shifted on every open, so its invoices are permanently overdue and its stock permanently low.
        if (CompanyManager?.IsSampleCompany == true)
            return;

        var settings = companyData.Settings.Notifications;

        // Only send startup notifications once per day to avoid duplicates
        var today = DateTime.Today;
        if (settings.LastAlertCheckDate.HasValue && settings.LastAlertCheckDate.Value.Date == today)
            return;

        // Update the last check date
        settings.LastAlertCheckDate = today;

        // Check for low stock items
        if (settings.LowStockAlert)
        {
            var lowStockItems = companyData.Inventory
                .Where(item => item.CalculateStatus() == InventoryStatus.LowStock)
                .ToList();

            if (lowStockItems.Count > 0)
            {
                var message = lowStockItems.Count == 1
                    ? "1 item is running low on stock.".Translate()
                    : "{0} items are running low on stock.".TranslateFormat(lowStockItems.Count);

                AddNotification(
                    "Low Stock Alert".Translate(),
                    message,
                    NotificationType.Warning);
            }
        }

        // Check for out of stock items
        if (settings.OutOfStockAlert)
        {
            var outOfStockItems = companyData.Inventory
                .Where(item => item.CalculateStatus() == InventoryStatus.OutOfStock)
                .ToList();

            if (outOfStockItems.Count > 0)
            {
                var message = outOfStockItems.Count == 1
                    ? "1 item is out of stock.".Translate()
                    : "{0} items are out of stock.".TranslateFormat(outOfStockItems.Count);

                AddNotification(
                    "Out of Stock Alert".Translate(),
                    message,
                    NotificationType.Warning);
            }
        }

        // Check for overdue invoices
        if (settings.InvoiceOverdueAlert)
        {
            var overdueInvoices = companyData.Invoices.Where(invoice => invoice.IsOverdue).ToList();

            if (overdueInvoices.Count > 0)
            {
                var message = overdueInvoices.Count == 1
                    ? "1 invoice is overdue.".Translate()
                    : "{0} invoices are overdue.".TranslateFormat(overdueInvoices.Count);

                AddNotification(
                    "Invoice Overdue".Translate(),
                    message,
                    NotificationType.Warning);
            }
        }

        // Check for overdue rentals
        if (settings.RentalOverdueAlert)
        {
            var overdueRentals = companyData.Rentals
                .Where(rental => rental.IsOverdue)
                .ToList();

            if (overdueRentals.Count > 0)
            {
                var message = overdueRentals.Count == 1
                    ? "1 rental is overdue.".Translate()
                    : "{0} rentals are overdue.".TranslateFormat(overdueRentals.Count);

                AddNotification(
                    "Rental Overdue".Translate(),
                    message,
                    NotificationType.Warning);
            }
        }

        DueDateReminders.Send(companyData, today);
    }

    /// <summary>
    /// Checks if an inventory item is low stock or out of stock and sends a notification if enabled.
    /// Call this after saving a stock adjustment.
    /// </summary>
    /// <param name="item">The inventory item to check.</param>
    public static void CheckAndNotifyStockStatus(InventoryItem item)
    {
        var settings = CompanyManager?.CompanyData?.Settings.Notifications;
        if (settings == null)
            return;

        var status = item.CalculateStatus();

        if (settings.OutOfStockAlert && status == InventoryStatus.OutOfStock)
        {
            var product = CompanyManager?.CompanyData?.GetProduct(item.ProductId);
            var productName = product?.Name ?? "Item";
            AddNotification(
                "Out of Stock".Translate(),
                "{0} is now out of stock.".TranslateFormat(productName),
                NotificationType.Warning);
        }
        else if (settings.LowStockAlert && status == InventoryStatus.LowStock)
        {
            var product = CompanyManager?.CompanyData?.GetProduct(item.ProductId);
            var productName = product?.Name ?? "Item";
            AddNotification(
                "Low Stock".Translate(),
                "{0} is running low on stock.".TranslateFormat(productName),
                NotificationType.Warning);
        }
    }

    /// <summary>
    /// Like <see cref="CheckAndNotifyStockStatus(InventoryItem)"/>, but only alerts when this change
    /// lowered stock into a new status. Transactions call this on every stock change, so without the
    /// check each sale from an already-low item would repeat the same alert.
    /// </summary>
    public static void CheckAndNotifyStockStatus(InventoryItem item, decimal previousStock)
    {
        if (item.InStock >= previousStock || item.CalculateStatus(previousStock) == item.CalculateStatus())
            return;

        CheckAndNotifyStockStatus(item);
    }

    /// <summary>
    /// Checks if a rental is overdue and sends a notification if enabled.
    /// Call this after saving a rental record.
    /// </summary>
    /// <param name="rental">The rental record to check.</param>
    public static void CheckAndNotifyRentalOverdue(RentalRecord rental)
    {
        var settings = CompanyManager?.CompanyData?.Settings.Notifications;
        if (settings == null || !settings.RentalOverdueAlert)
            return;

        if (rental.IsOverdue)
        {
            var customer = CompanyManager?.CompanyData?.GetCustomer(rental.CustomerId);
            var customerName = customer?.Name ?? "Customer";
            AddNotification(
                "Rental Overdue".Translate(),
                "Rental for {0} is overdue.".TranslateFormat(customerName),
                NotificationType.Warning);
        }
    }

    #region Plan Status Events

    /// <summary>
    /// Event raised when the plan status changes (e.g., user upgrades).
    /// </summary>
    public static event EventHandler<PlanStatusChangedEventArgs>? PlanStatusChanged;

    /// <summary>
    /// Raises the PlanStatusChanged event.
    /// </summary>
    public static void RaisePlanStatusChanged(bool hasPremium, bool hasTrialFeatures, bool hasPayrollFeatures, bool canadianPayrollOnly = false)
    {
        PlanStatusChanged?.Invoke(null, new PlanStatusChangedEventArgs(hasPremium, hasTrialFeatures, hasPayrollFeatures, canadianPayrollOnly));
    }

    /// <summary>Whether the plan, or a running trial, unlocks payroll for the open company.</summary>
    public static bool HasPayrollFeatures => PayrollAccess.Allows(
        _appShellViewModel?.SidebarViewModel.Plan ?? PlanTier.Free,
        IsPremiumTrialActive,
        PayrollAccess.CountryFor(CompanyManager?.CompanyData));

    /// <summary>Whether the plan, or a running trial, includes Premium's features.</summary>
    public static bool HasPremiumFeatures => _appShellViewModel?.SidebarViewModel.HasTrialFeatures == true || IsPremiumTrialActive;

    /// <summary>Whether the plan is Canadian payroll and the open company is outside Canada.</summary>
    public static bool PayrollCoversCanadaOnly => PayrollAccess.CoversCanadaOnly(
        _appShellViewModel?.SidebarViewModel.Plan ?? PlanTier.Free,
        IsPremiumTrialActive,
        PayrollAccess.CountryFor(CompanyManager?.CompanyData));

    /// <summary>Checks the stored licence online and applies the plan the website now has for it.</summary>
    public static async Task RefreshPlanAsync()
    {
        try
        {
            if (LicenseService is not { } licenseService || !licenseService.LoadLicense())
                return;

            await ApplyValidatedPlanAsync(licenseService, await licenseService.ValidateLicenseOnlineAsync());
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.License, "Plan refresh failed");
        }
    }

    /// <summary>Stores the plan, AppSumo flag and partner name from a passed licence check when any differs from what is stored, and shows the change.</summary>
    private static async Task ApplyValidatedPlanAsync(LicenseService licenseService, LicenseValidationResult result)
    {
        var storedPlan = licenseService.GetStoredPlan();
        var storedAppSumo = licenseService.IsAppSumoLicense();
        var storedPartner = licenseService.GetPartnerName();
        var plan = LicensePlanSync.PlanToStore(storedPlan, result);
        var appSumo = LicensePlanSync.AppSumoToStore(storedAppSumo, result);
        var partnerChanged = LicensePlanSync.PartnerNameChanged(storedPartner, result);
        if (plan == null && appSumo == null && !partnerChanged)
            return;

        var partner = partnerChanged ? result.PartnerName : storedPartner;
        await licenseService.SaveLicenseAsync(true, licenseService.GetLicenseKey(), plan ?? storedPlan, appSumo ?? storedAppSumo, partner);
        if (plan != null)
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => SetPlanStatus(PlanTiers.FromServer(plan)));
        else if (partnerChanged)
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => _appShellViewModel?.SetPartnerName(partner));
    }

    /// <summary>Whether this computer's Premium trial is running, from the end date last read from the website.</summary>
    public static bool IsPremiumTrialActive =>
        PremiumTrialService.IsActive(SettingsService?.GlobalSettings.PremiumTrialEndsUtc, PremiumTrialNowUtc);

    /// <summary>Whether the trial, and not a licence, is what unlocks Premium right now. False until the plan has been applied at startup.</summary>
    public static bool IsOnPremiumTrial =>
        _appShellViewModel?.SidebarViewModel is { HasTrialFeatures: true, HasPremium: false } && IsPremiumTrialActive;

    /// <summary>Counts one use of a Premium feature toward what the trial's last days and its end describe.</summary>
    public static void RecordPremiumTrialUse(PremiumTrialUse use)
    {
        if (!IsOnPremiumTrial || SettingsService is not { } settingsService)
            return;

        PremiumTrialUsageTracker.Record(settingsService.GlobalSettings.PremiumTrialUsage, use);
        _ = settingsService.SaveGlobalSettingsAsync();
    }

    /// <summary>Goes to a page and runs one of its actions, the same way a quick action does.</summary>
    public static void RunQuickAction(string? pageName, string actionName) =>
        _appShellViewModel?.QuickActionsViewModel.ExecuteActionCommand.Execute(
            new QuickActionItem(string.Empty, string.Empty, string.Empty, QuickActionType.QuickAction, pageName, actionName));

    private static readonly System.Diagnostics.Stopwatch _premiumTrialClockWatch = new();

    /// <summary>The time the trial is measured at, which keeps moving forward with the time the app has run even when the computer's clock is turned back.</summary>
    public static DateTime PremiumTrialNowUtc
    {
        get
        {
            var latest = SettingsService?.GlobalSettings.PremiumTrialClockUtc;
            if (latest != null && _premiumTrialClockWatch.IsRunning)
                latest += _premiumTrialClockWatch.Elapsed;
            return PremiumTrialService.TrialNow(DateTime.UtcNow, latest);
        }
    }

    /// <summary>Keeps the time the trial has been measured at, so a restart with the clock turned back still counts from it.</summary>
    private static void AdvancePremiumTrialClock()
    {
        if (SettingsService is not { } settingsService || settingsService.GlobalSettings.PremiumTrialEndsUtc == null)
            return;

        settingsService.GlobalSettings.PremiumTrialClockUtc = PremiumTrialNowUtc;
        _premiumTrialClockWatch.Restart();
        _ = settingsService.SaveGlobalSettingsAsync();
    }

    private static Task<bool>? _startupLicenseLoad;

    /// <summary>
    /// Whether the plan includes fingerprint and face sign-in, waiting for the saved licence when a company opens at startup before the plan is applied.
    /// </summary>
    private static async Task<bool> PlanIncludesBiometricLoginAsync()
    {
        if (_appShellViewModel?.SidebarViewModel.HasTrialFeatures == true || IsPremiumTrialActive)
        {
            return true;
        }

        return _startupLicenseLoad is { } pending && await pending;
    }

    /// <summary>
    /// Opens the upgrade modal from anywhere in the app.
    /// </summary>
    /// <param name="source">Where it was opened from, recorded so a limit someone hit is
    /// separable from a deliberate visit.</param>
    public static void OpenUpgradeModal(string source = "unknown")
    {
        _ = TelemetryManager?.TrackFeatureAsync(FeatureName.UpgradeModalOpened, source);
        if (_appShellViewModel?.UpgradeModalViewModel is { } upgrade)
        {
            upgrade.OpenedFrom = source;
            upgrade.OpenCommand.Execute(null);
        }
    }

    /// <summary>
    /// Opens the upgrade window with a line saying payroll needs the payroll plan.
    /// </summary>
    public static void OpenPayrollUpgrade()
    {
        if (_appShellViewModel?.UpgradeModalViewModel is { } upgrade)
        {
            if (PayrollCoversCanadaOnly)
                upgrade.Notice = UpgradeModalViewModel.CanadaOnlyNoteFor(PayrollAccess.CountryFor(CompanyManager?.CompanyData));
            else
                upgrade.ShowPayrollNotice();
        }

        OpenUpgradeModal("payroll");
    }

    #endregion

    #region Shared Table Column Widths

    /// <summary>
    /// Gets the shared column widths for the Revenue table.
    /// </summary>
    public static Controls.ColumnWidths.RevenueTableColumnWidths RevenueColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Expenses table.
    /// </summary>
    public static Controls.ColumnWidths.TableColumnWidths ExpensesColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Invoices table.
    /// </summary>
    public static Controls.ColumnWidths.InvoicesTableColumnWidths InvoicesColumnWidths { get; } = new();

    public static Controls.ColumnWidths.RecurringTableColumnWidths RecurringColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Customers table.
    /// </summary>
    public static Controls.ColumnWidths.CustomersTableColumnWidths CustomersColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Suppliers table.
    /// </summary>
    public static Controls.ColumnWidths.SuppliersTableColumnWidths SuppliersColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Products table.
    /// </summary>
    public static Controls.ColumnWidths.ProductsTableColumnWidths ProductsColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Categories table.
    /// </summary>
    public static Controls.ColumnWidths.CategoriesTableColumnWidths CategoriesColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Stock Levels table.
    /// </summary>
    public static Controls.ColumnWidths.StockLevelsTableColumnWidths StockLevelsColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Receipts table.
    /// </summary>
    public static Controls.ColumnWidths.ReceiptsTableColumnWidths ReceiptsColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Returns table.
    /// </summary>
    public static Controls.ColumnWidths.ReturnsTableColumnWidths ReturnsColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Lost/Damaged table.
    /// </summary>
    public static Controls.ColumnWidths.LostDamagedTableColumnWidths LostDamagedColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Rental Records table.
    /// </summary>
    public static Controls.ColumnWidths.RentalRecordsTableColumnWidths RentalRecordsColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Rental Inventory table.
    /// </summary>
    public static Controls.ColumnWidths.RentalInventoryTableColumnWidths RentalInventoryColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Locations table.
    /// </summary>
    public static Controls.ColumnWidths.LocationsTableColumnWidths LocationsColumnWidths { get; } = new();

    public static Controls.ColumnWidths.AssetsTableColumnWidths AssetsColumnWidths { get; } = new();
    public static Controls.ColumnWidths.OwnerMoneyTableColumnWidths OwnerMoneyColumnWidths { get; } = new();
    public static Controls.ColumnWidths.LoansTableColumnWidths LoansColumnWidths { get; } = new();
    public static Controls.ColumnWidths.LoanEntriesTableColumnWidths LoanEntriesColumnWidths { get; } = new();
    public static Controls.ColumnWidths.MileageTableColumnWidths MileageColumnWidths { get; } = new();
    public static Controls.ColumnWidths.RollUpTableColumnWidths RollUpColumnWidths { get; } = new();
    public static Controls.ColumnWidths.CompareTableColumnWidths CompareColumnWidths { get; } = new();
    public static Controls.ColumnWidths.FranchiseesTableColumnWidths FranchiseesColumnWidths { get; } = new();
    public static Controls.ColumnWidths.RoyaltiesTableColumnWidths RoyaltiesColumnWidths { get; } = new();
    public static Controls.ColumnWidths.FundsTableColumnWidths FundsColumnWidths { get; } = new();
    public static Controls.ColumnWidths.GrantsTableColumnWidths GrantsColumnWidths { get; } = new();
    public static Controls.ColumnWidths.DonationReceiptsTableColumnWidths DonationReceiptsColumnWidths { get; } = new();
    public static Controls.ColumnWidths.GiftAidTableColumnWidths GiftAidColumnWidths { get; } = new();
    public static Controls.ColumnWidths.SalesTaxTableColumnWidths SalesTaxColumnWidths { get; } = new();
    public static Controls.ColumnWidths.EmployeesTableColumnWidths EmployeesColumnWidths { get; } = new();

    public static Controls.ColumnWidths.PayRunsTableColumnWidths PayRunsColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Stock Adjustments table.
    /// </summary>
    public static Controls.ColumnWidths.StockAdjustmentsTableColumnWidths StockAdjustmentsColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Purchase Orders table.
    /// </summary>
    public static Controls.ColumnWidths.PurchaseOrdersTableColumnWidths PurchaseOrdersColumnWidths { get; } = new();

    /// <summary>
    /// Gets the shared column widths for the Quotes table.
    /// </summary>
    public static Controls.ColumnWidths.QuotesTableColumnWidths QuotesColumnWidths { get; } = new();

    #endregion

    // View models stored for event wiring
    private static MainWindowViewModel? _mainWindowViewModel;

    /// <summary>
    /// Read-only view of the main window's view model, for the handful of call sites that
    /// need to nudge window-level state from deeper in the app. Kept internal and
    /// get-only so nothing outside can swap it out.
    /// </summary>
    internal static MainWindowViewModel? MainWindowViewModel => _mainWindowViewModel;
    private static AppShellViewModel? _appShellViewModel;
    private static WelcomeScreenViewModel? _welcomeScreenViewModel;
    private static IdleDetectionService? _idleDetectionService;
    private static Timer? _pendingConversionTimer;

    // Captured in OnFrameworkInitializationCompleted; InitializeAsync runs later and the
    // lifetime is not reachable from there.
    private static string[] _startupArgs = [];

    // macOS hands a double-clicked document to a running app as an Apple Event rather than on the command line, so _startupArgs is always empty there.
    private static string? _macActivationFile;
    private static bool _startupCompanyHandled;
    private static string? _fileToOpenAfterUpdate;

    // Cached page ViewModels to improve performance and prevent memory leaks from event subscriptions
    private static DashboardPageViewModel? _dashboardPageViewModel;
    private static AnalyticsPageViewModel? _analyticsPageViewModel;
    private static InsightsPageViewModel? _insightsPageViewModel;
    private static ReportsPageViewModel? _reportsPageViewModel;
    private static RevenuePageViewModel? _revenuePageViewModel;
    private static ExpensesPageViewModel? _expensesPageViewModel;
    private static InvoicesPageViewModel? _invoicesPageViewModel;
    private static QuotesPageViewModel? _quotesPageViewModel;
    private static BankMatchingPageViewModel? _bankMatchingPageViewModel;
    private static ProductsPageViewModel? _productsPageViewModel;
    private static StockLevelsPageViewModel? _stockLevelsPageViewModel;
    private static LocationsPageViewModel? _locationsPageViewModel;
    private static EmployeesPageViewModel? _employeesPageViewModel;
    private static PayRunsPageViewModel? _payRunsPageViewModel;
    private static StockAdjustmentsPageViewModel? _stockAdjustmentsPageViewModel;
    private static PurchaseOrdersPageViewModel? _purchaseOrdersPageViewModel;
    private static CategoriesPageViewModel? _categoriesPageViewModel;
    private static CustomersPageViewModel? _customersPageViewModel;
    private static SuppliersPageViewModel? _suppliersPageViewModel;
    private static AssetsPageViewModel? _assetsPageViewModel;
    private static OwnerMoneyPageViewModel? _ownerMoneyPageViewModel;
    private static LoansPageViewModel? _loansPageViewModel;
    private static MileagePageViewModel? _mileagePageViewModel;
    private static RoyaltyRollUpPageViewModel? _royaltyRollUpPageViewModel;
    private static FranchiseesPageViewModel? _franchiseesPageViewModel;
    private static RoyaltiesPageViewModel? _royaltiesPageViewModel;
    private static FundsPageViewModel? _fundsPageViewModel;
    private static GrantsPageViewModel? _grantsPageViewModel;
    private static DonationReceiptsPageViewModel? _donationReceiptsPageViewModel;
    private static GiftAidPageViewModel? _giftAidPageViewModel;
    private static SalesTaxPageViewModel? _salesTaxPageViewModel;
    private static GstReturnsPageViewModel? _gstReturnsPageViewModel;
    private static SpainReturnsPageViewModel? _spainReturnsPageViewModel;
    private static SimplesNacionalPageViewModel? _simplesNacionalPageViewModel;
    private static RentalInventoryPageViewModel? _rentalInventoryPageViewModel;
    private static RentalRecordsPageViewModel? _rentalRecordsPageViewModel;
    private static ReturnsPageViewModel? _returnsPageViewModel;
    private static LostDamagedPageViewModel? _lostDamagedPageViewModel;
    private static ReceiptsPageViewModel? _receiptsPageViewModel;

    /// <summary>
    /// Clears all cached page ViewModels to ensure fresh state when opening a new company.
    /// </summary>
    private static void ClearPageCaches()
    {
        // Each cached page view model is unsubscribed before being dropped, or the static LanguageChanged and CurrencyChanged events keep it alive past a company switch.
        foreach (var vm in new object?[]
        {
            _dashboardPageViewModel, _analyticsPageViewModel, _insightsPageViewModel, _reportsPageViewModel,
            _revenuePageViewModel, _expensesPageViewModel, _invoicesPageViewModel, _quotesPageViewModel,
            _bankMatchingPageViewModel, _productsPageViewModel, _stockLevelsPageViewModel, _locationsPageViewModel,
            _stockAdjustmentsPageViewModel, _purchaseOrdersPageViewModel, _categoriesPageViewModel,
            _customersPageViewModel, _suppliersPageViewModel, _assetsPageViewModel, _salesTaxPageViewModel, _gstReturnsPageViewModel, _spainReturnsPageViewModel, _simplesNacionalPageViewModel, _rentalInventoryPageViewModel,
            _rentalRecordsPageViewModel, _returnsPageViewModel, _lostDamagedPageViewModel, _receiptsPageViewModel,
            _employeesPageViewModel, _payRunsPageViewModel, _ownerMoneyPageViewModel, _loansPageViewModel,
            _mileagePageViewModel, _royaltyRollUpPageViewModel, _franchiseesPageViewModel, _royaltiesPageViewModel,
            _fundsPageViewModel, _grantsPageViewModel, _donationReceiptsPageViewModel, _giftAidPageViewModel
        })
            (vm as ICleanupViewModel)?.Cleanup();

        Helpers.AvatarBitmapLoader.Clear();

        _dashboardPageViewModel = null;
        _analyticsPageViewModel = null;
        _insightsPageViewModel = null;
        _reportsPageViewModel = null;
        _revenuePageViewModel = null;
        _expensesPageViewModel = null;
        _invoicesPageViewModel = null;
        _quotesPageViewModel = null;
        _bankMatchingPageViewModel = null;
        _productsPageViewModel = null;
        _stockLevelsPageViewModel = null;
        _locationsPageViewModel = null;
        _stockAdjustmentsPageViewModel = null;
        _purchaseOrdersPageViewModel = null;
        _categoriesPageViewModel = null;
        _customersPageViewModel = null;
        _suppliersPageViewModel = null;
        _assetsPageViewModel = null;
        _salesTaxPageViewModel = null;
        _gstReturnsPageViewModel = null;
        _spainReturnsPageViewModel = null;
        _simplesNacionalPageViewModel = null;
        _rentalInventoryPageViewModel = null;
        _rentalRecordsPageViewModel = null;
        _returnsPageViewModel = null;
        _lostDamagedPageViewModel = null;
        _receiptsPageViewModel = null;
        _employeesPageViewModel = null;
        _payRunsPageViewModel = null;
        _ownerMoneyPageViewModel = null;
        _loansPageViewModel = null;
        _mileagePageViewModel = null;
        _royaltyRollUpPageViewModel = null;
        _franchiseesPageViewModel = null;
        _royaltiesPageViewModel = null;
        _fundsPageViewModel = null;
        _grantsPageViewModel = null;
        _donationReceiptsPageViewModel = null;
        _giftAidPageViewModel = null;

        // The "N recurring invoices were generated" banner count is process-wide static state.
        RecurringInvoiceService.ClearPendingGenerated();
        RecurringTransactionService.ClearPendingExpenses();
        RecurringTransactionService.ClearPendingRevenues();
    }

    // File watchers for recent companies - watches directories containing recent company files
    private static readonly Dictionary<string, FileSystemWatcher> RecentCompanyWatchers = new();

    // When true, the CompanySaved event handler skips showing the "Saved" indicator
    private static bool _suppressSavedFeedback;
    private static bool _isOpeningCompany;

    // True while the password prompt waits for another retry at opening a company.
    private static bool _awaitingOpenPassword;

    // Started by each way of opening a company and reported once its dashboard is showing. The path
    // stops a created company, which also raises CompanyOpened, reporting a failed open's timer.
    private sealed record CompanyOpenTiming(System.Diagnostics.Stopwatch Timer, string Kind, string FilePath);
    private static CompanyOpenTiming? _companyOpenTiming;

    private static void StartCompanyOpenTiming(string kind, string filePath) =>
        _companyOpenTiming = new CompanyOpenTiming(System.Diagnostics.Stopwatch.StartNew(), kind, filePath);

    /// <summary>
    /// Starts the timing for a file opened by path, which may be the sample company's. The source says
    /// how it was reached: recent (welcome screen), menu-recent, switcher, browse, shell (double-clicked), update or backup.
    /// </summary>
    private static void StartFileOpenTiming(string filePath, string source) =>
        StartCompanyOpenTiming(
            string.Equals(filePath, SampleCompanyService.GetSampleCompanyPath(), StringComparison.OrdinalIgnoreCase) ? "sample" : source,
            filePath);

    private static void CancelCompanyOpenTiming() => _companyOpenTiming = null;

    private static void ReportCompanyOpenTiming(CompanyOpenedEventArgs args)
    {
        var timing = _companyOpenTiming;
        _companyOpenTiming = null;
        if (timing == null || !string.Equals(timing.FilePath, args.FilePath, StringComparison.OrdinalIgnoreCase))
            return;

        _ = TelemetryManager?.TrackFeatureAsync(
            FeatureName.CompanyOpened,
            TimingContext(timing.Kind, args.IsEncrypted, FileSizeOrZero(args.FilePath)),
            timing.Timer.ElapsedMilliseconds);
    }

    /// <summary>
    /// The context for open and save timings: what prompted it, whether the file is encrypted, and
    /// a size band, which is what the time mostly depends on without identifying the file.
    /// </summary>
    private static string TimingContext(string kind, bool isEncrypted, long fileSizeBytes)
    {
        const long mb = 1024 * 1024;
        var size = fileSizeBytes switch
        {
            < mb => "<1MB",
            < 10 * mb => "1-10MB",
            < 50 * mb => "10-50MB",
            _ => "50MB+"
        };
        return $"{kind}:{(isEncrypted ? "encrypted" : "plain")}:{size}";
    }

    private static long FileSizeOrZero(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    // When true, a new company is being created.
    private static bool _isCreatingCompany;

    /// <summary>
    /// Suppresses the "Saved" feedback label for the next save operation.
    /// </summary>
    public static void SuppressNextSavedFeedback() => _suppressSavedFeedback = true;

    /// <summary>
    /// Reports a save that failed behind an invoice action. The work is still in memory and the
    /// unsaved flag is still set, so closing will prompt, but the user has just been told the
    /// action succeeded and would otherwise have no reason to think anything was wrong.
    /// </summary>
    public static void ReportInvoiceSaveFailure(Exception ex)
    {
        ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Save after an invoice action failed");
        _appShellViewModel?.AddNotification(
            "Not saved yet".Translate(),
            "Your invoice is recorded but could not be written to the company file. Use Save to try again.".Translate(),
            NotificationType.Warning);
    }

    /// <summary>
    /// Gets the confirmation dialog ViewModel for showing confirmation dialogs from anywhere.
    /// </summary>
    public static ConfirmationDialogViewModel? ConfirmationDialog { get; private set; }

    /// <summary>The Shopify preview, shown over any page or modal before a sync imports anything.</summary>
    public static ShopifyImportPreviewViewModel? ShopifyImportPreview { get; private set; }

    /// <summary>The Square preview, shown over any page or modal before a sync imports anything.</summary>
    public static SquareImportPreviewViewModel? SquareImportPreview { get; private set; }

    /// <summary>Sends the books summary to the connected store's Overview after the books change.</summary>
    public static ShopifySummarySync? ShopifySummary { get; private set; }

    /// <summary>Restarts the wait before the books summary goes to Shopify, on the UI thread where the company is read.</summary>
    public static void ScheduleShopifySummary()
    {
        if (ShopifySummary is not { } summary)
            return;

        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            summary.Schedule();
        else
            Avalonia.Threading.Dispatcher.UIThread.Post(summary.Schedule);
    }

    /// <summary>The one recurring schedule editor, shared by the Expenses and Revenue tabs.</summary>
    public static RecurringScheduleEditorViewModel? RecurringScheduleEditor =>
        _appShellViewModel?.RecurringScheduleEditorViewModel;

    /// <summary>
    /// Gets the unsaved changes dialog ViewModel for showing save prompts with change lists.
    /// </summary>
    public static UnsavedChangesDialogViewModel? UnsavedChangesDialog { get; private set; }

    /// <summary>
    /// Gets the receipt viewer modal ViewModel for viewing receipt images.
    /// </summary>
    public static ReceiptViewerModalViewModel? ReceiptViewerModal { get; private set; }

    /// <summary>
    /// Gets the custom date range modal ViewModel for date range selection from anywhere.
    /// </summary>
    public static CustomDateRangeModalViewModel? CustomDateRangeModal { get; private set; }

    /// <summary>
    /// Checks if the reports page has unsaved changes.
    /// </summary>
    public static bool HasReportsPageUnsavedChanges => _appShellViewModel?.HasReportsPageUnsavedChanges ?? false;

    /// <summary>
    /// Gets whether the open company has edits that are not in its file: undoable ones since the last
    /// save, or a change with no undo entry.
    /// </summary>
    public static bool HasUnsavedCompanyChanges =>
        !UndoRedoManager.IsAtSavedState || CompanyManager?.HasChangesWithoutUndo == true;

    /// <summary>
    /// Writes a settings change that has no undo entry to the company's file at once; when it can't
    /// be written now, it waits for the next save and closing asks about it.
    /// </summary>
    public static async Task SaveSettingChangeAsync(string description)
    {
        if (CompanyManager is not { } manager)
            return;

        // The sample company is only ever saved as a new file.
        if (manager.IsSampleCompany)
        {
            manager.MarkChangedWithoutUndo();
            return;
        }

        try
        {
            await manager.SaveSettingsNowOrLaterAsync();
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, $"Failed to save {description}");
            manager.MarkChangedWithoutUndo();
        }
    }

    /// <summary>
    /// Shows a confirmation dialog for reports unsaved changes and returns whether to proceed.
    /// </summary>
    public static Task<bool> ConfirmReportsUnsavedChangesAsync()
    {
        return _appShellViewModel?.ConfirmReportsUnsavedChangesAsync() ?? Task.FromResult(true);
    }

    /// <summary>
    /// Gets the pending conversion service for processing offline transactions.
    /// </summary>
    public static PendingConversionService? PendingConversionService { get; private set; }

    /// <summary>
    /// Gets the PDF bank statement extractor (premium-gated AI service).
    /// </summary>
    public static IPdfStatementExtractor? PdfStatementExtractor { get; private set; }

    public override void Initialize()
    {
        Utilities.NumberCulture.Apply();
        // The library's own speed is long enough that a page feels slow while its charts are still drawing in.
        LiveChartsCore.LiveCharts.Configure(settings => settings.WithAnimationsSpeed(TimeSpan.FromMilliseconds(300)));
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _startupArgs = desktop.Args ?? [];
            WireMacFileActivation();
            StartAppLinks();
            _ = InstallMacApplicationMenuAsync(desktop);

            // Initialize error logging first so it's available for all services
            var errorLogger = new ErrorLogger();
            ErrorLogger = errorLogger;

            // Let crash reports captured by the global handlers include recent log
            // entries as breadcrumbs.
            CrashReporter.SetBreadcrumbSource(errorLogger);

            // A web view that cannot start throws from an async void attach handler, which lands on the dispatcher as an unhandled exception and ends the process (https://github.com/AvaloniaUI/Avalonia.Controls.WebView/issues/100).
            WebViewEnvironment.InstallDispatcherGuard(errorLogger);

            Helpers.ChartRedraw.Register();

            // Before any window exists: RequestedThemeVariant is "Default" (follows the OS) until the saved theme is applied, so applying it late flashes the wrong palette.
            SettingsService = new GlobalSettingsService(errorLogger);
            try
            {
                SettingsService.LoadGlobalSettings();
                ThemeService.Instance.SetGlobalSettingsService(SettingsService);
                ThemeService.Instance.Initialize();
                ZoomService.Instance.Initialize(SettingsService);
            }
            catch (Exception ex)
            {
                errorLogger.LogWarning($"Failed to apply saved theme during startup: {ex.Message}", "Startup");
            }

            var sendUsageData = SettingsService.GlobalSettings.SendUsageData;
            CrashReporter.Enabled = sendUsageData;

            // Also before any XAML is built: {loc:Loc} reads the language once, when the view is
            // created, so applying it after the window opens shows English and then rewrites every
            // label. A language not yet on disk is downloaded later, in InitializeAsync.
            try
            {
                ApplyStartupLanguageFromCache();
            }
            catch (Exception ex)
            {
                errorLogger.LogWarning($"Failed to apply saved language during startup: {ex.Message}", "Startup");
            }

            // A splash goes up at once, because Avalonia shows MainWindow only when this method returns and the service graph below takes seconds.
            SplashWindow? splash;
            try
            {
                splash = new SplashWindow();
                splash.Show();

                // Show() only queues the window, so the dispatcher is pumped: without it layout and render never run and the window stays blank.
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                // Marked after RunJobs, not after Show(), because Show() alone only queues the window. This is the first moment the user has something to look at, which is what the measurement is for.
                StartupTimeline.MarkFirstPaint();
            }
            catch (Exception ex)
            {
                errorLogger.LogWarning($"Failed to show splash window: {ex.Message}", "Startup");
                splash = null;
            }

            // Now that there is something on screen, pay for the update service.
            if (UpdateService == null && UpdateServiceFactory != null)
            {
                try
                {
                    UpdateService = UpdateServiceFactory();
                    if (UpdateService != null)
                        UpdateService.ApplyingUpdate += SaveBeforeUpdate;
                }
                catch (Exception ex)
                {
                    // Creating the service does no network work, so a failure here is our code or a damaged install.
                    errorLogger.LogError(ex, ErrorCategory.Unknown, "Could not create the update service");
                }
            }

            // Initialize core services
            var compressionService = new CompressionService();
            var footerService = new FooterService();
            var encryptionService = new EncryptionService();
            _fileService = new FileService(compressionService, footerService, encryptionService);
            // SettingsService is built and loaded above; re-creating it would discard those settings.
            LicenseService = new LicenseService(encryptionService, SettingsService, errorLogger);
            CompanyManager = new CompanyManager(_fileService, SettingsService, footerService, errorLogger);

            // Initialize telemetry services
            var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            SharedHttpClient = httpClient;
            var geoLocationService = new GeoLocationService(httpClient, errorLogger);
            var telemetryStorageService = new TelemetryStorageService(errorLogger: errorLogger);
            var appVersion = AppInfo.VersionNumber;
            var telemetryUploadService = new TelemetryUploadService(telemetryStorageService, httpClient, errorLogger, appVersion);
            var telemetryManager = new TelemetryManager(
                telemetryStorageService,
                telemetryUploadService,
                geoLocationService,
                errorLogger,
                appVersion)
            {
                LanguageProvider = () => SettingsService?.GlobalSettings.Ui.Language is { Length: > 0 } language ? language : "English",
                IsEnabled = sendUsageData
            };
            telemetryManager.FeatureTracked += (_, feature) =>
            {
                if (PremiumTrialUsageTracker.UseFor(feature) is { } use)
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => RecordPremiumTrialUse(use));
            };
            TelemetryManager = telemetryManager;

            // Initialize payment portal service
            PaymentPortalService = new PaymentPortalService { IsOnFreePlan = () => !HasPremiumFeatures };
            // Resolves the company lazily: this is built once at startup but the
            // open company changes over the session.
            PortalBalanceSyncService = new PortalBalanceSyncService(
                PaymentPortalService,
                () => CompanyManager?.CompanyData,
                errorLogger);
            InvoiceUsageService = new UsageLimitService(UsageLimit.InvoiceSends, LicenseService, ErrorLogger);
            PhoneInvoiceHandler = new PhoneInvoiceHandler(
                () => new InvoiceSendService(
                    PaymentPortalService,
                    InvoiceUsageService,
                    TelemetryManager,
                    PaymentProviderService.UpdateFromPaymentMethods,
                    () => _appShellViewModel?.SidebarViewModel.HasPremium == true),
                telemetry: TelemetryManager);

            // Initialize mobile-sync service (shares the same long-lived HttpClient)
            SyncService = new SyncService(httpClient);

            // Initialize refund service (uses the same shared HttpClient)
            RefundService = new RefundService(httpClient);

            // Source survey reporter shares the long-lived telemetry HttpClient.
            SourceSurveyReporter = new SourceSurveyReporter(httpClient, appVersion, errorLogger);

            // Fetches the survey's answer options from the website (shares the same
            // long-lived HttpClient). Falls back to a bundled default list offline.
            SourceSurveyOptionsService = new SourceSurveyOptionsService(httpClient, errorLogger);

            // Create navigation service
            NavigationService = new NavigationService();

            // Everything above is the service graph; everything below builds view models.
            StartupTimeline.MarkServicesReady();

            _mainWindowViewModel = new MainWindowViewModel(SettingsService);
            ConfirmationDialog = new ConfirmationDialogViewModel();
            ShopifyImportPreview = new ShopifyImportPreviewViewModel();
            SquareImportPreview = new SquareImportPreviewViewModel();
            ShopifySummary = new ShopifySummarySync(new ShopifyApiClient(httpClient), () => CompanyManager?.CompanyData, errorLogger);
            UnsavedChangesDialog = new UnsavedChangesDialogViewModel();
            ReceiptViewerModal = new ReceiptViewerModalViewModel();
            PendingConversionService = new PendingConversionService(errorLogger)
            {
                CurrentCompany = () => CompanyManager?.CompanyData
            };
            PdfStatementExtractor = new PdfStatementExtractor(ErrorLogger);
            _idleDetectionService = new IdleDetectionService();

            // Create app shell with navigation service and optional update service
            _appShellViewModel = new AppShellViewModel(NavigationService, UpdateService);
            StartupTimeline.MarkShellViewModel();
            CustomDateRangeModal = _appShellViewModel.CustomDateRangeModalViewModel;

            // Ensure no unsaved changes indicator on startup
            _mainWindowViewModel.HasUnsavedChanges = false;
            _appShellViewModel.HeaderViewModel.HasUnsavedChanges = false;

            var appShell = new AppShell
            {
                DataContext = _appShellViewModel
            };

            RegisterPages(NavigationService);

            // Set navigation callback to update current page in AppShell
            NavigationService.SetNavigationCallback(page => _appShellViewModel.CurrentPage = page);

            // Dismiss tutorial completion guidance when user navigates
            NavigationService.Navigated += (_, _) =>
            {
                TutorialService.Instance.DismissCompletionGuidance();
            };

            // Consecutive repeats are dropped: re-navigating to the current page is a
            // no-op to the user and would only pad the timeline.
            var lastTrackedPage = string.Empty;
            NavigationService.Navigated += (sender, e) =>
            {
                if (string.IsNullOrWhiteSpace(e.PageName) || e.PageName == lastTrackedPage)
                {
                    return;
                }

                lastTrackedPage = e.PageName;
                // Raises the PageView event for the page being left, timed and idle-aware.
                TelemetryManager?.NoteCurrentPage(e.PageName);

                // The registered page name; Reports has no PageNames constant.
                if (e.PageName == "Reports")
                    _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ReportOpened);

                if (PremiumTrialUsageTracker.UseForPage(e.PageName) is { } trialUse)
                    RecordPremiumTrialUse(trialUse);
            };

            // Chart text (axis labels, titles, legends) is drawn by LiveCharts with baked-in SkiaSharp paints.
            ThemeService.Instance.ThemeChanged += (_, _) =>
            {
                var page = NavigationService.CurrentPageName;
                if (page is PageNames.Dashboard or PageNames.Analytics)
                    Avalonia.Threading.Dispatcher.UIThread.Post(NavigationService.RefreshCurrentPage);
            };

            // Set initial view
            _mainWindowViewModel.NavigateTo(appShell);

            WireCompanyManagerEvents();
            WireBirSignIn();

            // Wire up pending conversion events
            PendingConversionService.PendingConversionsProcessed += (_, args) =>
            {
                var message = args.ConvertedCount == 1
                    ? "1 pending transaction has been processed successfully.".Translate()
                    : string.Format("{0} pending transactions have been processed successfully.".Translate(), args.ConvertedCount);

                // Said once, for the run that was actually waiting on the connection coming back.
                var afterOutage = _pendingConversionsWaitedForNetwork;
                _pendingConversionsWaitedForNetwork = false;

                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    // Announced only when the wait was worth announcing.
                    if (afterOutage && args.ConvertedCount > 0 && CompanyManager?.IsSampleCompany != true)
                    {
                        AddNotification(
                            "Back Online".Translate(),
                            message,
                            NotificationType.Success);
                    }

                    // Refresh ViewModels so converted transactions show updated status and amounts
                    _expensesPageViewModel?.RefreshExpensesCommand.Execute(null);
                    _revenuePageViewModel?.RefreshRevenueCommand.Execute(null);
                    NavigationService.RefreshCurrentPage();
                });
            };

            WireModalChangeEvents();

            WireSourceSurveyEvents();

            // Sync HasUnsavedChanges with undo/redo state (both MainWindow and Header)
            UndoRedoManager.StateChanged += (_, _) =>
            {
                var hasChanges = HasUnsavedCompanyChanges;
                _mainWindowViewModel.HasUnsavedChanges = hasChanges;
                _appShellViewModel.HeaderViewModel.HasUnsavedChanges = hasChanges;
            };

            // After any undo/redo, fire CompanyDataChanged so pages subscribed to it (Dashboard, Analytics, Invoices, etc.) refresh their derived data.
            void RefreshDerivedDataAfterUndoRedo()
            {
                CompanyManager?.NotifyDataChanged();
                var hasChanges = HasUnsavedCompanyChanges;
                if (_mainWindowViewModel != null)
                    _mainWindowViewModel.HasUnsavedChanges = hasChanges;
                if (_appShellViewModel != null)
                    _appShellViewModel.HeaderViewModel.HasUnsavedChanges = hasChanges;
            }
            UndoRedoManager.ActionUndone += (_, _) => RefreshDerivedDataAfterUndoRedo();
            UndoRedoManager.ActionRedone += (_, _) => RefreshDerivedDataAfterUndoRedo();

            // Puts back any step that changed a record locked by a filed sales tax return.
            var filedPeriodGuard = new FiledPeriodGuard(UndoRedoManager, () => CompanyManager?.CompanyData,
                message => _ = ShowInfoDialogAsync("Filed period".Translate(), message),
                ex => ErrorLogger?.LogError(ex, ErrorCategory.Unknown, "Filed period guard"));
            CompanyManager!.CompanyOpened += (_, _) => filedPeriodGuard.Rebaseline();
            WireAccountantBooks(filedPeriodGuard.Rebaseline);

            // Puts back any step that changed a posted record of a company whose books are registered with the BIR.
            var birPostedGuard = new BirPostedGuard(UndoRedoManager, () => CompanyManager?.CompanyData,
                message => _ = ShowInfoDialogAsync("Posted record".Translate(), message),
                ex => ErrorLogger?.LogError(ex, ErrorCategory.Unknown, "BIR posted record guard"));
            CompanyManager.CompanyOpened += (_, _) => birPostedGuard.Rebaseline();
            CompanyManager.CompanySaved += (_, _) => birPostedGuard.MarkSaved();

            WireEInvoiceOutbox();
            WireFeedSchedule();

            WireFileMenuEvents(desktop);

            WireCreateCompanyEvents(desktop);

            WireWelcomeScreenEvents(desktop);

            WireCompanySwitcherEvents(desktop);

            WireAccountantMode();

            WireFranchise(desktop);

            WireSettingsModalEvents();

            WireExportEvents(desktop);

            WireImportEvents(desktop);

            // Wire up header save request
            _appShellViewModel.HeaderViewModel.SaveRequested += async (_, _) =>
            {
                if (CompanyManager?.IsCompanyOpen == true)
                {
                    // Sample company cannot be saved directly - redirect to Save As
                    if (CompanyManager.IsSampleCompany)
                    {
                        var saved = await SaveCompanyAsDialogAsync(desktop);
                        if (!saved)
                            _appShellViewModel.HeaderViewModel.ShowSavingIndicator = false;
                        return;
                    }

                    try
                    {
                        var saved = await SaveCompanyWithSecurityGuidanceAsync();
                        if (!saved)
                            _appShellViewModel.HeaderViewModel.ShowSavingIndicator = false;
                    }
                    catch (Exception ex)
                    {
                        _appShellViewModel.HeaderViewModel.ShowSavingIndicator = false;
                        ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to save company");
                        await ShowErrorDialogAsync("Error".Translate(), GetFriendlySaveErrorMessage(ex));
                    }
                }
            };

            // Share CreateCompanyViewModel with MainWindow for full-screen overlay
            _mainWindowViewModel.CreateCompanyViewModel = _appShellViewModel.CreateCompanyViewModel;

            // Share WelcomeScreenViewModel with MainWindow for full-screen overlay
            _mainWindowViewModel.WelcomeScreenViewModel = _welcomeScreenViewModel;

            // Share PasswordPromptModalViewModel with MainWindow for password dialog overlay
            _mainWindowViewModel.PasswordPromptModalViewModel = _appShellViewModel.PasswordPromptModalViewModel;
            _mainWindowViewModel.CheckForUpdateModalViewModel = _appShellViewModel.CheckForUpdateModalViewModel;

            // Share ConfirmationDialogViewModel with MainWindow for confirmation dialogs
            _mainWindowViewModel.ConfirmationDialogViewModel = ConfirmationDialog;
            _mainWindowViewModel.ShopifyImportPreviewViewModel = ShopifyImportPreview;
            _mainWindowViewModel.SquareImportPreviewViewModel = SquareImportPreview;

            // Share UnsavedChangesDialogViewModel with MainWindow for unsaved changes dialogs
            _mainWindowViewModel.UnsavedChangesDialogViewModel = UnsavedChangesDialog;

            // Share ReceiptViewerModalViewModel with MainWindow for receipt viewing
            _mainWindowViewModel.ReceiptViewerModalViewModel = ReceiptViewerModal;

            // Initialize tutorial ViewModels for first-time user experience
            _mainWindowViewModel.TutorialWelcomeViewModel = new TutorialWelcomeViewModel();
            _mainWindowViewModel.AppTourViewModel = new AppTourViewModel();
            _mainWindowViewModel.CategoriesTutorialViewModel = new PageTutorialViewModel(TutorialService.Pages.Categories, PageTutorialViewModel.CategoriesSteps);
            _mainWindowViewModel.ProductsTutorialViewModel = new PageTutorialViewModel(TutorialService.Pages.Products, PageTutorialViewModel.ProductsSteps);

            // Wire up tutorial flow: Welcome -> App Tour
            _mainWindowViewModel.TutorialWelcomeViewModel.StartTourRequested += (_, _) =>
            {
                _mainWindowViewModel.AppTourViewModel?.StartTour();
            };

            // Each first step runs the same action as its entry in Quick Actions.
            _mainWindowViewModel.TutorialWelcomeViewModel.FirstStepRequested += (_, step) =>
            {
                var (target, action) = step switch
                {
                    FirstStep.ScanReceipt => ("Receipts", "OpenScanModal"),
                    FirstStep.BankStatement => ((string?)null, "OpenBankImport"),
                    FirstStep.Import => (null, "OpenImport"),
                    _ => ("Expenses", "OpenAddModal")
                };
                RunQuickAction(target, action);
            };

            // Final reset of unsaved changes before window is shown - ensures clean startup state
            _mainWindowViewModel.HasUnsavedChanges = false;
            _appShellViewModel.HeaderViewModel.HasUnsavedChanges = false;
            SyncSampleCompanyState();

            // Apply saved sidebar collapsed state after settings are loaded from disk.
            var savedCollapsed = SettingsService.GlobalSettings.Ui.SidebarCollapsed;
            if (savedCollapsed)
            {
                _appShellViewModel.SidebarViewModel.IsCollapsed = true;
            }

            StartupTimeline.MarkViewModelsReady();

            // Before the window exists, so it opens at the saved size and state rather than
            // opening at the default and then resizing in front of the user.
            _mainWindowViewModel.LoadWindowState();

            desktop.MainWindow = new MainWindow
            {
                DataContext = _mainWindowViewModel
            };
            StartupTimeline.MarkWindowBuilt();

            // Exiting does not close the company, so its decrypted copy is removed here.
            static void RemoveDecryptedCopies()
            {
                CompanyManager?.DeleteWorkingDirectoryOnExit();
                ReceiptTempCleanup.ClearProtected();
            }
            desktop.Exit += (_, _) => RemoveDecryptedCopies();
            // Installing an update ends the process directly, which skips the Exit event above.
            AppDomain.CurrentDomain.ProcessExit += (_, _) => RemoveDecryptedCopies();

            // Close the splash only once the main window is actually on screen.
            if (splash != null)
            {
                desktop.MainWindow.Opened += (_, _) =>
                {
                    try
                    {
                        splash.Close();
                    }
                    catch (Exception ex)
                    {
                        errorLogger.LogWarning($"Failed to close splash window: {ex.Message}", "Startup");
                    }
                };
            }

            // The window covers the app as soon as it appears, so nobody is halfway through a form when the update restarts it.
            desktop.MainWindow.Opened += (_, _) =>
            {
                if (UpdateService is { IsMoveToNewInstall: true } && _appShellViewModel != null)
                    _ = _appShellViewModel.CheckForUpdateModalViewModel.FinishUpdateAsync();
            };

            // Record how long this launch took, once the main window is genuinely on screen.
            desktop.MainWindow.Opened += (_, _) =>
            {
                if (!StartupTimeline.TryClaimReport())
                {
                    return;
                }

                _ = TelemetryManager?.TrackStartupAsync(
                    toMainMs: StartupTimeline.ToMainMs,
                    toFirstPaintMs: StartupTimeline.ToFirstPaintMs,
                    toServicesReadyMs: StartupTimeline.ToServicesReadyMs,
                    toShellViewModelMs: StartupTimeline.ToShellViewModelMs,
                    toViewModelsReadyMs: StartupTimeline.ToViewModelsReadyMs,
                    toWindowBuiltMs: StartupTimeline.ToWindowBuiltMs,
                    toReadyMs: StartupTimeline.ToReadyMs(),
                    coldStart: StartupTimeline.IsColdStart);
            };

            // Process pending conversions when window is activated (e.g., user returns after going offline)
            desktop.MainWindow.Activated += async (_, _) =>
            {
                // Coming back from a file manager is exactly when a backup may have been deleted
                // behind the settings modal's back.
                _appShellViewModel?.SettingsModalViewModel.RefreshBackupsIfShowing();
                await TryProcessPendingConversionsAsync();
            };

            WireIdleDetection(desktop);

            // Load settings and recent companies asynchronously after window is shown
            _ = InitializeAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Settles which language this launch uses and switches to it when its translations are
    /// already cached. Runs before any window is built.
    /// </summary>
    private static void ApplyStartupLanguageFromCache()
    {
        if (SettingsService == null)
            return;

        var language = SettingsService.GlobalSettings.Ui.Language;

        // A fresh install starts in the machine's own language when we have that translation.
        if (SettingsService.IsFirstRun
            && Data.Languages.MatchSystemLanguage(System.Globalization.CultureInfo.CurrentUICulture.Name)
                is { } detected
            && detected != language)
        {
            language = detected;
            SettingsService.GlobalSettings.Ui.Language = detected;
            _ = SettingsService.SaveGlobalSettingsAsync();
        }

        if (!string.IsNullOrEmpty(language) && language != "English")
        {
            LanguageService.Instance.TrySetCachedLanguage(language);
        }
    }

    /// <summary>
    /// Performs async initialization after the main window is displayed.
    /// </summary>
    private static async Task InitializeAsync()
    {
        try
        {
            // Decrypting the license is a deliberately slow key-stretching pass, so it runs off the UI thread alongside the work below.
            var licenseLoad = LicenseService is { } licenseService
                ? Task.Run(() => licenseService.LoadLicense())
                : Task.FromResult(false);
            _startupLicenseLoad = licenseLoad;

            // Load recent companies asynchronously (footer reads from .argo files)
            await LoadRecentCompaniesAsync();

            await ClearLegacyFileAssociationsAsync();

            // Converted logo and avatar picks from earlier runs. Each one was copied into a
            // company at the time, so the staged file has no reader left.
            Helpers.ImageFileLoader.ClearConvertedCache();

            // Open the file the shell handed us (.argo double-click), or the last company
            // after an update restart
            await TryOpenStartupCompanyAsync();

            // A link that started the app is handled once the shell is up.
            if (_startupArgs.Select(AppLink.Parse).FirstOrDefault(l => l != null) is { } startupLink)
                HandleAppLink(startupLink);

            // Initialize services that depend on settings.
            if (SettingsService != null)
            {
                // Initialize theme service with settings
                ThemeService.Instance.SetGlobalSettingsService(SettingsService);
                ThemeService.Instance.Initialize();

                // Initialize tutorial service with settings
                TutorialService.Instance.SetGlobalSettingsService(SettingsService);

                // Initialize welcome screen tutorial mode after tutorial service is set up
                _welcomeScreenViewModel?.InitializeTutorialMode();
            }

            // Initialize telemetry session
            if (TelemetryManager != null)
            {
                await TelemetryManager.InitializeAsync();

                // After InitializeAsync, or the event has no session to land in.
                if (_mainWindowViewModel?.ShowWelcomeScreen == true)
                    MainWindowViewModel.ReportWelcomeShown();
            }

            // Delivers what a previous run left behind, crash reports and telemetry whose on-close upload never ran, both best effort.
            try
            {
                var flushVersion = AppInfo.VersionNumber;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        // With usage data off, a crash report written before this launch read the setting is deleted rather than kept.
                        if (!CrashReporter.Enabled)
                        {
                            CrashReporter.DeletePending();
                        }
                        else if (SharedHttpClient is { } crashClient)
                        {
                            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                            await CrashReporter.UploadPendingAsync(crashClient, flushVersion, timeout.Token);
                        }
                    }
                    catch
                    {
                        // Best-effort; never disrupt launch.
                    }

                    try
                    {
                        if (TelemetryManager != null)
                        {
                            await TelemetryManager.UploadPendingDataAsync();
                        }
                    }
                    catch
                    {
                        // Best-effort; the next clean close will retry.
                    }
                });
            }
            catch (Exception ex)
            {
                ErrorLogger?.LogWarning(
                    $"Failed to start startup flush: {ex.Message}",
                    context: "App.InitializeAsync");
            }

            // Report first-run install for referral funnel attribution. Fire-and-forget so app startup isn't blocked on network I/O.
            try
            {
                var appVersion = AppInfo.VersionNumber;
                var capturedErrorLogger = ErrorLogger;
                if (SettingsService?.GlobalSettings.SendUsageData == true && SharedHttpClient is { } firstRunClient)
                {
                    _ = Task.Run(async () =>
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                        var firstRunReporter = new FirstRunReporter(
                            firstRunClient,
                            appVersion,
                            capturedErrorLogger);
                        await firstRunReporter.ReportIfFirstRunAsync(timeout.Token);
                    });
                }
            }
            catch (Exception ex)
            {
                ErrorLogger?.LogWarning(
                    $"Failed to start FirstRunReporter: {ex.Message}",
                    context: "App.OnFrameworkInitializationCompleted");
            }

            // Remove stale cached receipt preview/render files from temp (fire-and-forget).
            _ = ReceiptTempCleanup.CleanOldFilesAsync();

            // Company folders a crash or a forced shutdown left in temp.
            _ = Task.Run(() => CompanyManager.DeleteAbandonedWorkingDirectories());

            // Initialize language service for localization
            LanguageService.Instance.Initialize();

            // Apply global language setting
            if (SettingsService != null)
            {
                var language = SettingsService.GlobalSettings.Ui.Language;

                // Only reached when startup found no cached file for it, so this downloads.
                if (!string.IsNullOrEmpty(language) && language != "English"
                    && LanguageService.Instance.CurrentLanguage != language)
                {
                    await LanguageService.Instance.SetLanguageAsync(language);
                }

                // Cached translations refresh once per app version, because DownloadAndCacheLanguageAsync skips a language that already has a cached file.
                var currentVersion = AppInfo.VersionNumber;
                if (SettingsService.GlobalSettings.Ui.LastLanguageVersion != currentVersion)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var refreshed = await LanguageService.Instance.UpdateAllCachedTranslationsAsync();
                            if (refreshed)
                            {
                                SettingsService.GlobalSettings.Ui.LastLanguageVersion = currentVersion;
                                await SettingsService.SaveGlobalSettingsAsync();
                            }
                        }
                        catch (Exception ex)
                        {
                            NetworkFailure.Report(ErrorLogger, ex, "Translation cache refresh failed");
                        }
                    });
                }
            }

            // Initialize exchange rate service for currency conversion
            await InitializeExchangeRateServiceAsync();

            // Initialize AI operation timing (pooled duration priors that drive accurate progress bars).
            InitializeOperationTimingService();

            // Load and apply saved license status
            if (LicenseService != null && _appShellViewModel != null)
            {
                var hasPremium = await licenseLoad;
                if (hasPremium)
                {
                    var tier = LicenseService.LoadPlanTier();
                    await PrepareAccountantModeAsync(tier);
                    _appShellViewModel.SetPlanStatus(tier);
                    StartAccountantMode();

                    // Validate license online in the background
                    _ = ValidateLicenseOnStartupAsync();
                }
                else
                {
                    AdvancePremiumTrialClock();
                    if (IsPremiumTrialActive)
                    {
                        _appShellViewModel.SetPlanStatus(false);
                    }

                    // Fetch plan details from API so the upgrade modal is ready
                    _ = _appShellViewModel.UpgradeModalViewModel.FetchPlansAsync();
                    _ = RefreshPremiumTrialAsync();
                    _ = ReferFriendMonths.PickUpAsync();
                }
            }
            _startupLicenseLoad = null;

            // Check for updates in the background (desktop only)
            await CheckForUpdatesInBackgroundAsync();
        }
        catch (Exception ex)
        {
            // Log error but don't crash the app
            ErrorLogger?.LogError(ex, ErrorCategory.Unknown, "Error during async initialization");
        }
    }

    /// <summary>
    /// Reads this computer's Premium trial from the website and applies it, then shows the end notice once when it has run out.
    /// </summary>
    private static async Task RefreshPremiumTrialAsync()
    {
        try
        {
            if (SharedHttpClient is not { } client || SettingsService is not { } settingsService)
            {
                return;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var status = await PremiumTrialService.FetchAsync(client, LicenseAuthHelper.GetDeviceId(), timeout.Token);
            if (status != null)
            {
                var settings = settingsService.GlobalSettings;
                var ends = PremiumTrialService.EndsFrom(status, DateTime.UtcNow);

                // The end time is worked out from seconds left, so it moves a little on every check and is saved only when it really changed.
                var changed = (settings.PremiumTrialEndsUtc, ends) switch
                {
                    (null, null) => false,
                    ({ } saved, { } fresh) => Math.Abs((saved - fresh).TotalMinutes) >= 1,
                    _ => true
                };

                // The website's answer is timed from this computer's clock as it reads now, so the kept measuring time starts again from it.
                if (changed || settings.PremiumTrialClockUtc != null)
                {
                    settings.PremiumTrialEndsUtc = ends;
                    settings.PremiumTrialClockUtc = null;
                    await settingsService.SaveGlobalSettingsAsync();
                }
            }

            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(async () =>
            {
                if (_appShellViewModel is not { } shell || shell.SidebarViewModel.HasPremium)
                {
                    return;
                }

                shell.SetPlanStatus(false);
                await ShowTrialEndedOnceAsync();
            });
        }
        catch (Exception ex)
        {
            NetworkFailure.Report(ErrorLogger, ex, "Premium trial check failed");
        }
    }

    private static Avalonia.Threading.DispatcherTimer? _premiumTrialTimer;

    /// <summary>
    /// Wakes the app every hour while the trial runs to move the header's countdown, and at its end to turn the trial features off.
    /// Called on every plan change, so it also settles whether the trial's end still needs announcing.
    /// </summary>
    public static void SchedulePremiumTrialCheck(bool hasPremium)
    {
        _premiumTrialTimer?.Stop();
        _premiumTrialTimer = null;

        // Someone who has had Premium is not told their trial ended when the subscription later lapses.
        if (hasPremium && SettingsService is { GlobalSettings.PremiumTrialEndShown: false } settingsService)
        {
            settingsService.GlobalSettings.PremiumTrialEndShown = true;
            _ = settingsService.SaveGlobalSettingsAsync();
        }

        var ends = SettingsService?.GlobalSettings.PremiumTrialEndsUtc;
        if (hasPremium || ends is not { } endsUtc || !PremiumTrialService.IsActive(endsUtc, PremiumTrialNowUtc))
        {
            return;
        }

        var untilEnd = (endsUtc - PremiumTrialNowUtc).Ticks;
        var timer = new Avalonia.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromTicks(Math.Clamp(untilEnd, TimeSpan.TicksPerSecond, TimeSpan.TicksPerHour))
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_premiumTrialTimer != timer)
            {
                return;
            }

            _premiumTrialTimer = null;
            OnPremiumTrialTimerTick();
        };
        _premiumTrialTimer = timer;
        timer.Start();
    }

    private static void OnPremiumTrialTimerTick()
    {
        if (_appShellViewModel is not { } shell || shell.SidebarViewModel.HasPremium)
        {
            return;
        }

        AdvancePremiumTrialClock();
        if (IsPremiumTrialActive)
        {
            shell.HeaderViewModel.RefreshTrial();
            _dashboardPageViewModel?.RefreshBanners();
            SchedulePremiumTrialCheck(hasPremium: false);
            return;
        }

        shell.SetPlanStatus(false);
        _ = ShowTrialEndedOnceAsync();
    }

    /// <summary>
    /// Opens the upgrade screen with a note the first time the app sees that the trial has ended.
    /// </summary>
    private static async Task ShowTrialEndedOnceAsync()
    {
        if (SettingsService is not { } settingsService || _appShellViewModel is not { } shell)
        {
            return;
        }

        var settings = settingsService.GlobalSettings;
        if (settings.PremiumTrialEndShown || !PremiumTrialService.HasEnded(settings.PremiumTrialEndsUtc, PremiumTrialNowUtc))
        {
            return;
        }

        settings.PremiumTrialEndShown = true;
        await settingsService.SaveGlobalSettingsAsync();

        var offersPayroll = PayrollAccess.CoversCountry(PayrollAccess.CountryFor(CompanyManager?.CompanyData));
        shell.UpgradeModalViewModel.Notice = PremiumTrialMessages.EndedNotice(settings.PremiumTrialUsage, offersPayroll);
        OpenUpgradeModal("trial-ended");
    }

    /// <summary>
    /// Validates the stored license key online on startup.
    /// Checks subscription status and device ownership. If invalid, clears premium and shows a message.
    /// </summary>
    private static async Task ValidateLicenseOnStartupAsync()
    {
        try
        {
            if (LicenseService == null || _appShellViewModel == null)
                return;

            var result = await LicenseService.ValidateLicenseOnlineAsync();

            switch (result.Status)
            {
                case LicenseValidationStatus.Valid:
                    await ApplyValidatedPlanAsync(LicenseService, result);
                    await RecordAccountantCheckAsync(result);
                    return;

                case LicenseValidationStatus.NetworkError:
                    // No internet or server unreachable, allow offline use
                    return;

                case LicenseValidationStatus.RateLimited:
                    // The check could not be completed, which is not a verdict on the licence. Allow offline use.
                    ErrorLogger?.LogWarning(
                        "Startup license validation was rate limited; keeping the stored license.",
                        category: ErrorCategory.License, code: "LicenseRateLimited");
                    return;

                case LicenseValidationStatus.InvalidKey:
                    await LicenseService.ClearLicenseAsync();
                    _appShellViewModel.SetPlanStatus(false);
                    await ShowErrorDialogAsync(
                        "License Issue".Translate(),
                        "Your license key is no longer valid. Please contact support or enter a new key.".Translate());
                    break;

                case LicenseValidationStatus.ExpiredSubscription:
                    var freeMonthsEnded = ReferFriendMonths.HoldsFreeMonthsKey(LicenseService.GetLicenseKey());
                    await LicenseService.ClearLicenseAsync();
                    _appShellViewModel.SetPlanStatus(false);
                    if (freeMonthsEnded)
                    {
                        await ReferFriendMonths.EndedAsync();
                        break;
                    }
                    await ShowErrorDialogAsync(
                        "Subscription Expired".Translate(),
                        "Your premium subscription has expired. Please renew your subscription to continue using premium features.".Translate());
                    break;

                case LicenseValidationStatus.WrongDevice:
                    var deactivatedTier = LicenseService.LoadPlanTier();
                    await LicenseService.ClearLicenseAsync();
                    _appShellViewModel.SetPlanStatus(false);
                    await ShowErrorDialogAsync("License Deactivated".Translate(), AccountantText.WrongComputerMessage(deactivatedTier, result.ComputersInUse, result.ComputerLimit));
                    break;
            }
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.License, "Error during startup license validation");
        }
    }

    /// <summary>
    /// Saves the open company and records the update just before the installer closes the app, or cancels the update if saving fails.
    /// </summary>
    private static void SaveBeforeUpdate(object? sender, ApplyingUpdateEventArgs applying)
    {
        try
        {
            if (CompanyManager?.IsCompanyOpen == true)
            {
                // Use synchronous wait since we must complete before the process exits
                Task.Run(async () => await CompanyManager.SaveCompanyAsync(kind: "update"))
                    .GetAwaiter().GetResult();
            }

            if (SettingsService != null)
            {
                // Flag that we're updating so we can auto-reopen the company after restart
                SettingsService.GlobalSettings.Updates.AutoOpenRecentAfterUpdate = true;
                SettingsService.GlobalSettings.Updates.FileToOpenAfterUpdate = _fileToOpenAfterUpdate;
                SettingsService.GlobalSettings.Updates.PendingUpdateVersion = UpdateService?.AvailableUpdate?.Version;
                SettingsService.GlobalSettings.Updates.PendingUpdateFromVersion = AppInfo.VersionNumber;
                Task.Run(async () => await SettingsService.SaveGlobalSettingsAsync())
                    .GetAwaiter().GetResult();
            }

            // Recorded only once the work is saved, since a failed save cancels the update, and waited for, since the installer ends the process next.
            if (TelemetryManager is { } telemetry)
            {
                var context = UpdateOutcome.Context(AppInfo.VersionNumber, UpdateService?.AvailableUpdate?.Version ?? "unknown");
                Task.Run(() => telemetry.TrackFeatureAsync(FeatureName.UpdateApplied, context)).GetAwaiter().GetResult();
            }
        }
        catch (Exception ex)
        {
            if (SettingsService != null)
                ClearUpdateInProgress(SettingsService.GlobalSettings.Updates);
            // The installer restarts the app, so going ahead would throw away whatever did not
            // get written. Refuse, the same as the close, auto-lock and tutorial-restart paths.
            applying.Cancel = true;
            ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to save data before update");
            _appShellViewModel?.AddNotification(
                "Update postponed".Translate(),
                "Your changes could not be saved, so the update was not installed. Save manually, then update again.".Translate(),
                NotificationType.Warning);
        }
    }

    /// <summary>
    /// Performs a background check for updates on startup. If a newer version is
    /// available, shows the update banner at the top of the app shell ("A new
    /// version is available" with a Download now button) and primes the
    /// CheckForUpdate modal so the banner's button can start the download right away.
    /// </summary>
    private static async Task CheckForUpdatesInBackgroundAsync()
    {
        if (UpdateService == null || _appShellViewModel == null)
            return;

        await ReportLastUpdateOutcomeAsync();
        // Not awaited, because it waits for the user to answer the Windows permission prompt and the update check should not.
        _ = RemoveOldWindowsInstallAsync();

        // A copy from the old Windows installer finishes its update in the window opened when the main window appeared, so it shows no banner as well.
        if (UpdateService.IsMoveToNewInstall)
            return;

        try
        {
            var update = await UpdateService.CheckForUpdateAsync();
            if (update != null)
            {
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.UpdateOffered, update.Version);
                _appShellViewModel.CheckForUpdateModalViewModel.NotifyUpdateAvailable(update);
                _appShellViewModel.ShowUpdateBanner($"V.{update.Version}");
            }
        }
        catch (Exception ex)
        {
            // The update service reports its own failures and never throws, so whatever lands here came from showing the result.
            ErrorLogger?.LogError(ex, ErrorCategory.UI, "Showing the update check result failed");
        }
    }

    /// <summary>
    /// Forgets an update that did not start, so the next launch neither reopens the company as if after an update nor reports it as failed.
    /// </summary>
    internal static void ClearUpdateInProgress(UpdateSettings updates)
    {
        updates.AutoOpenRecentAfterUpdate = false;
        updates.FileToOpenAfterUpdate = null;
        updates.PendingUpdateVersion = null;
        updates.PendingUpdateFromVersion = null;
    }

    /// <summary>
    /// On the launch after an accepted update, reports once whether it installed.
    /// </summary>
    private static async Task ReportLastUpdateOutcomeAsync()
    {
        var settings = SettingsService;
        if (settings?.GlobalSettings.Updates is not { PendingUpdateVersion: { } target } updates)
            return;

        try
        {
            var installed = UpdateOutcome.IsInstalled(AppInfo.VersionNumber, target);
            var from = updates.PendingUpdateFromVersion ?? "unknown";
            updates.PendingUpdateVersion = null;
            updates.PendingUpdateFromVersion = null;
            await settings.SaveGlobalSettingsAsync();

            if (installed)
            {
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.UpdateInstalled, UpdateOutcome.Context(from, target));
            }
            else
            {
                ErrorLogger?.LogWarning($"Update to {target} did not install.", "AutoUpdate");
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.UpdateFailed, UpdateOutcome.Context(from, target));
            }
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogWarning($"Could not report the last update: {ex.Message}", "AutoUpdate");
        }
    }

    /// <summary>The first launches after moving to the Velopack install try this many times to remove the old copy, so a user who keeps saying no is not asked forever.</summary>
    private const int MaxOldInstallRemovalAttempts = 3;

    /// <summary>
    /// On Windows, removes the copy the old installer put in Program Files once the Velopack copy is running, which Windows asks the user to allow.
    /// </summary>
    private static async Task RemoveOldWindowsInstallAsync()
    {
        var settings = SettingsService;
        if (UpdateService is not { HasOldInstallToRemove: true } updateService || settings == null)
            return;

        var updates = settings.GlobalSettings.Updates;
        if (updates.OldInstallRemovalAttempts >= MaxOldInstallRemovalAttempts)
            return;

        try
        {
            if (await updateService.RemoveOldInstallAsync())
            {
                updates.OldInstallRemovalAttempts = 0;
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.OldInstallRemoved, AppInfo.VersionNumber);
            }
            else
            {
                updates.OldInstallRemovalAttempts++;
            }
            await settings.SaveGlobalSettingsAsync();
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogWarning($"Could not remove the old install: {ex.Message}", "AutoUpdate");
        }
    }


    /// <summary>
    /// Gives macOS the menu bar it expects: Settings in the menu under the app's name, and a File menu
    /// beside it, using the same commands as the in-app file menu.
    /// </summary>
    private async Task InstallMacApplicationMenuAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (!OperatingSystem.IsMacOS())
            return;

        // The window and the view models the items call are built across several async startup steps.
        for (var attempt = 0; attempt < 100 && (desktop.MainWindow == null || _appShellViewModel == null); attempt++)
            await Task.Delay(100);

        if (desktop.MainWindow is not { } window || _appShellViewModel is not { } shell)
            return;

        NativeMenuItem Item(string header, string? gesture, Action action)
        {
            var item = new NativeMenuItem(header.Translate());
            if (gesture != null)
                item.Gesture = KeyGesture.Parse(gesture);
            item.Click += (_, _) => action();
            return item;
        }

        var file = shell.FileMenuPanelViewModel;

        // macOS lists the application's menu under the app's name, and only a window's menu as menus in the bar itself.
        var settings = Item("Settings...", "Cmd+,", () => shell.SettingsModalViewModel.OpenCommand.Execute(null));
        if (NativeMenu.GetMenu(this) is { } appMenu)
            appMenu.Items.Add(settings);
        else
            NativeMenu.SetMenu(this, [settings]);

        NativeMenu.SetMenu(window,
        [
            new NativeMenuItem("File".Translate())
            {
                Menu =
                [
                    Item("New Company...", null, () => file.NewCompanyCommand.Execute(null)),
                    Item("Open Company...", "Cmd+O", () => file.OpenCompanyCommand.Execute(null)),
                    new NativeMenuItemSeparator(),
                    Item("Save", "Cmd+S", () => shell.HeaderViewModel.SaveCommand.Execute(null)),
                    Item("Save As...", "Cmd+Shift+S", () => file.SaveAsCommand.Execute(null)),
                    new NativeMenuItemSeparator(),
                    Item("Close Company", null, () => file.CloseCompanyCommand.Execute(null)),
                ],
            },
        ]);
    }

    /// <summary>
    /// Routes a .argo file double-clicked in Finder to the same open path the file menu uses.
    ///
    /// Windows and Linux pass the path in argv, which StartupFileArgs already reads. macOS
    /// does not: Launch Services sends an Apple Event instead, both for a cold launch and for
    /// a file opened while the app is already running, so without this the app came up on the
    /// welcome screen and the CFBundleDocumentTypes entry in Info.plist advertised a handler
    /// that did nothing.
    /// </summary>
    private void WireMacFileActivation()
    {
        if (!OperatingSystem.IsMacOS())
            return;

        // Not a cast on ApplicationLifetime, because none of the interfaces it implements is IActivatableLifetime.
        if (TryGetFeature(typeof(IActivatableLifetime)) is not IActivatableLifetime activatable)
            return;

        activatable.Activated += (_, e) =>
        {
            if (e is ProtocolActivatedEventArgs protocol)
            {
                if (AppLink.Parse(protocol.Uri.ToString()) is { } macLink)
                    HandleAppLink(macLink);
                return;
            }

            if (e is not FileActivatedEventArgs fileArgs)
                return;

            string? path = null;
            foreach (var file in fileArgs.Files)
            {
                // Reuse the argv validation: extension, full path, and existence.
                path = StartupFileArgs.GetCompanyFilePath([file.Path.LocalPath]);
                if (path != null)
                    break;
            }

            if (path == null)
                return;

            // A cold launch fires this before the shell exists, and OpenCompanyWithRetryAsync
            // silently no-ops until then, so hold the path for TryOpenStartupCompanyAsync.
            if (!_startupCompanyHandled)
            {
                _macActivationFile = path;
                return;
            }

            Avalonia.Threading.Dispatcher.UIThread.Post(() => { _ = OpenFromFinderAsync(path); });
        };
    }

    private static async Task OpenFromFinderAsync(string path)
    {
        try
        {
            // A file double-clicked while another is still opening waits for that open to finish,
            // then replaces it the way opening any file over an open company does.
            while (CompanyManager?.IsOpening == true)
                await Task.Delay(100);

            await OpenCompanyWithRetryAsync(path, "shell");
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogWarning($"Failed to open company from Finder: {ex.Message}", "Startup");
        }
    }

    /// <summary>
    /// Opens a company at startup instead of landing on the welcome screen, from either
    /// source: a file path the Windows shell passed for a double-clicked .argo file, or the
    /// AutoOpenRecentAfterUpdate flag set before an update restart. The command-line file
    /// wins; the flag is consumed either way so it can't fire on a later launch.
    /// </summary>
    private static async Task TryOpenStartupCompanyAsync()
    {
        var requestedFile = StartupFileArgs.GetCompanyFilePath(_startupArgs) ?? _macActivationFile;
        var source = "shell";

        // Past this point the shell is up, so an Apple Event that lands later opens directly
        // instead of being parked in _macActivationFile where nothing would read it.
        _startupCompanyHandled = true;

        var reopenAfterUpdate = false;
        string? fileFromUpdatePrompt = null;
        if (SettingsService != null)
        {
            var updateSettings = SettingsService.GlobalSettings.Updates;
            reopenAfterUpdate = updateSettings.AutoOpenRecentAfterUpdate;
            fileFromUpdatePrompt = updateSettings.FileToOpenAfterUpdate;
            if (reopenAfterUpdate || fileFromUpdatePrompt != null)
            {
                updateSettings.AutoOpenRecentAfterUpdate = false;
                updateSettings.FileToOpenAfterUpdate = null;
                await SettingsService.SaveGlobalSettingsAsync();
            }
        }

        try
        {
            if (requestedFile == null && reopenAfterUpdate)
            {
                source = "update";
                // The file that needed the update comes first: it is the one the user was
                // trying to open, and a failed open never added it to the recent list.
                requestedFile = fileFromUpdatePrompt is { } pending && File.Exists(pending)
                    ? pending
                    : SettingsService?.GetValidRecentCompanies().FirstOrDefault(File.Exists);
            }

            if (requestedFile == null)
                return;

            await OpenCompanyWithRetryAsync(requestedFile, source);
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogWarning($"Failed to open company at startup: {ex.Message}", "Startup");
        }
    }

    /// <summary>
    /// Initializes the exchange rate service for currency conversion.
    /// </summary>
    private static async Task InitializeExchangeRateServiceAsync()
    {
        try
        {
            // Pass the logger/telemetry so the rate-fetch diagnostics (batch outcome, per-date
            // fallback, unpriced dates) are actually recorded when an import can't get rates.
            var exchangeService = new ExchangeRateService(ErrorLogger, TelemetryManager);
            await exchangeService.InitializeAsync();

            // The ECB's data service often takes more than half a minute to answer.
            var centralBanks = new CentralBankRateService(PlatformServiceFactory.GetPlatformService(), new HttpClient { Timeout = TimeSpan.FromSeconds(60) }, ErrorLogger);
            await centralBanks.LoadAsync();
            CentralBankRateService.Instance = centralBanks;
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.Unknown, "Failed to initialize exchange rate service");
        }
    }

    private static void InitializeOperationTimingService()
    {
        try
        {
            var timing = new OperationTimingService(ErrorLogger);
            _ = timing.InitializeAsync();
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.Unknown, "Failed to initialize operation timing service");
        }
    }

    /// <summary>
    /// Starts a periodic timer that checks for pending conversions and processes them
    /// when connectivity is restored. Runs every 15 seconds.
    /// </summary>

    /// <summary>
    /// Fetches the exact-date rate for every date given, before any rows are written, behind a
    /// cancelable progress overlay, and offers to retry when the rates cannot be reached.
    ///
    /// Every record stores a USD equivalent, so a company whose currency is not USD needs a rate
    /// for each transaction's own date. A row written without one lands pending and its amounts
    /// fill in on a later pass, which reads as though something went wrong. Both importers come
    /// through here so they wait the same way and give up the same way.
    ///
    /// Returns false when the user backed out, in which case nothing should be imported.
    /// </summary>
    public static async Task<bool> EnsureImportRatesAsync(List<DateTime> dates, string abandonContext)
    {
        if (dates.Count == 0 || ExchangeRateService.Instance is not { } exchangeRates)
            return true;

        var readinessSvc = new RateReadinessService(exchangeRates, new ConnectivityService(), ErrorLogger);

        // Fetching the exact-date rate for every transaction date can take seconds to minutes, and it runs before any rows are inserted.
        using var rateCts = new CancellationTokenSource();
        _mainWindowViewModel?.ShowLoading("Fetching exchange rates...".Translate(), null, 0, rateCts, ConfirmCancelAsync);
        var rateProgress = new Progress<int>(pct => _mainWindowViewModel?.UpdateLoadingProgress(pct));

        while (true)
        {
            RateReadiness readiness;
            try
            {
                readiness = await readinessSvc.EnsureRatesAsync(dates, rateProgress, rateCts.Token);
            }
            catch (OperationCanceledException)
            {
                _mainWindowViewModel?.HideLoading();
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, abandonContext + ":rate-fetch");
                return false; // user canceled while fetching rates
            }
            catch (Exception ex)
            {
                ErrorLogger?.LogError(ex, ErrorCategory.Import, "Rate readiness check failed");
                readiness = new RateReadiness(RateReadinessStatus.Unavailable, RateUnavailableReason.Unknown, []);
            }

            if (readiness.Status == RateReadinessStatus.Ready)
            {
                if (readiness.FutureDatesDeferred.Count > 0)
                    ErrorLogger?.LogWarning(
                        $"{readiness.FutureDatesDeferred.Count} future-dated rows will import as pending (no rate yet).",
                        "Import");
                break;
            }

            // Pause the progress overlay while the connect-and-retry prompt is up, then restore it.
            _mainWindowViewModel?.HideLoading();
            if (_appShellViewModel is not { } shell)
            {
                // No shell means nothing can ask whether to retry, and importing without the rates
                // is the outcome this exists to prevent.
                ErrorLogger?.LogWarning("Rates unavailable with no shell to offer a retry.", "Import");
                return false;
            }
            var choice = await shell.RateUnavailableDialogViewModel.ShowAsync(readiness.Reason);
            if (choice == RateRetryResult.Cancel)
            {
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, abandonContext + ":rates-unavailable");
                return false; // abort: nothing imported
            }
            _mainWindowViewModel?.ShowLoading("Fetching exchange rates...".Translate(), null, 0, rateCts, ConfirmCancelAsync);
        }

        _mainWindowViewModel?.HideLoading();
        return true;
    }

    /// <summary>True once a pending sweep has been turned away for having no connection.</summary>
    private static bool _pendingConversionsWaitedForNetwork;

    private static void StartPendingConversionTimer()
    {
        // Dispose any existing timer
        _pendingConversionTimer?.Dispose();

        // Processed on the UI thread, because it mutates CompanyData.PendingConversions, which the save paths mutate there too.
        _pendingConversionTimer = new Timer(
            state => Avalonia.Threading.Dispatcher.UIThread.Post(() => { _ = TryProcessPendingConversionsAsync(); }),
            null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
    }

    /// <summary>
    /// Attempts to process pending conversions if online and there are pending items.
    /// Called by the timer and on window activation for faster reconnect detection.
    /// </summary>
    private static async Task TryProcessPendingConversionsAsync()
    {
        try
        {
            if (PendingConversionService == null || !PendingConversionService.HasPendingConversions)
                return;

            if (CompanyManager?.CompanyData == null)
                return;

            // Check if we're online before attempting to process
            var connectivityService = new ConnectivityService();
            var isOnline = await connectivityService.IsInternetAvailableAsync();
            if (!isOnline)
            {
                // Remembered so the sweep that finally succeeds knows it followed an outage and can
                // say so. Cleared by that sweep.
                _pendingConversionsWaitedForNetwork = true;
                return;
            }

            await PendingConversionService.ProcessPendingConversionsAsync(CompanyManager.CompanyData);
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogWarning($"Pending conversion processing error: {ex.Message}", "App");
        }
    }

    /// <summary>
    /// Stops the pending conversion timer.
    /// </summary>
    private static void StopPendingConversionTimer()
    {
        _pendingConversionTimer?.Dispose();
        _pendingConversionTimer = null;
    }

    /// <summary>
    /// Removes the per-user .argo registrations written by 2.0.13 and earlier. They take
    /// precedence over the installer's per-machine association, so until they are gone the
    /// extension keeps pointing at whichever build last ran.
    /// </summary>
    private static async Task ClearLegacyFileAssociationsAsync()
    {
        if (SettingsService == null || SettingsService.GlobalSettings.LegacyFileAssociationsCleared)
            return;

        try
        {
            if (OperatingSystem.IsWindows())
            {
                ArgoFiles.RemoveLegacyRegistrations();
            }

            SettingsService.GlobalSettings.LegacyFileAssociationsCleared = true;
            await SettingsService.SaveGlobalSettingsAsync();
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogWarning($"Failed to clear legacy file associations: {ex.Message}", "FileAssociation");
        }
    }

    /// <summary>
    /// Syncs the event log to CompanyData before saving. Call this before any SaveCompanyAsync().
    /// </summary>
    private static void SyncEventLogBeforeSave()
    {
        if (EventLogService != null && CompanyManager?.CompanyData != null)
        {
            // Commit pending events: remove events for actions that were undone,
            // and mark remaining unsaved events as saved
            EventLogService.CommitPendingEvents(UndoRedoManager.UndoHistory);

            EventLogService.SyncToCompanyData(CompanyManager.CompanyData);
        }
    }

    /// <summary>
    /// Gives a renamed company's backup copies its new name, so they are still listed, pruned and timed from.
    /// </summary>
    private static void RenameBackupCopies(string oldFilePath, string newFilePath)
    {
        if (SettingsService?.GlobalSettings.Backups is not { } settings || CompanyManager?.CurrentCompanyName is not { } newName)
            return;

        // A name ending in a dot is saved with the dot left off the file name but kept on its copies.
        var oldName = Path.GetFileNameWithoutExtension(oldFilePath);
        var backups = new BackupService(ErrorLogger);
        backups.RenameCopies(settings, newFilePath, oldName, newName);
        backups.RenameCopies(settings, newFilePath, oldName + ".", newName);
    }

    /// <summary>
    /// Moves or copies the password fingerprint unlock uses to a company's new file path, since it is stored under the path.
    /// </summary>
    private static void MoveBiometricPassword(string oldFilePath, string newFilePath, bool keepOld = false)
    {
        try
        {
            var oldId = GetBiometricFileId(oldFilePath);
            var newId = GetBiometricFileId(newFilePath);

            // A rename that only changes capital letters keeps the same id, so clearing the old one would delete the password just stored.
            if (oldId == newId)
                return;

            var platformService = PlatformServiceFactory.GetPlatformService();
            var password = platformService.GetPasswordForBiometric(oldId);
            if (string.IsNullOrEmpty(password))
                return;

            platformService.StorePasswordForBiometric(newId, password);
            if (!keepOld)
                platformService.ClearPasswordForBiometric(oldId);
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.Authentication, "Failed to carry the biometric password to the company's new file");
        }
    }

    /// <summary>
    /// Generates a stable file ID for biometric password storage from a file path.
    /// </summary>
    private static string GetBiometricFileId(string filePath)
    {
        // Use a hash of the normalized file path as the ID
        var normalizedPath = Path.GetFullPath(filePath).ToLowerInvariant();
        var bytes = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(normalizedPath));
        return Convert.ToHexString(bytes)[..32]; // First 32 hex chars (16 bytes)
    }

    /// <summary>
    /// Swaps a passed fingerprint or face check for the password stored for the file, asking for
    /// the password by hand while none is stored. Any other answer comes back unchanged.
    /// </summary>
    private static async Task<string?> PasswordFromPromptAnswerAsync(string? answer, string filePath)
    {
        var passwordModal = _appShellViewModel!.PasswordPromptModalViewModel;
        while (passwordModal.IsBiometricAnswer(answer))
        {
            var stored = PlatformServiceFactory.GetPlatformService().GetPasswordForBiometric(GetBiometricFileId(filePath));
            if (!string.IsNullOrEmpty(stored))
            {
                return stored;
            }

            passwordModal.ShowError("Stored password not found. Please enter the password manually.".Translate());
            answer = await passwordModal.WaitForPasswordAsync();
        }

        return answer;
    }

    /// <summary>
    /// Shows the OS image picker, decodes the result into a Bitmap, and hands the pair to the
    /// caller. Every avatar and logo picker goes through here, so they accept the same formats
    /// and explain an unreadable file the same way.
    /// </summary>
    private static async Task PickPictureAsync(string title, string notSupportedTitle, Action<string, Bitmap> onPicked, string errorTag)
    {
        if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return;

        var files = await desktop.MainWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [Utilities.FilePickerTypes.PictureFileType]
        });

        if (files.Count == 0) return;

        var path = files[0].Path.LocalPath;
        var prepared = await Task.Run(() => Helpers.ImageFileLoader.TryPrepare(path));
        if (prepared == null)
        {
            ErrorLogger?.LogWarning($"Could not read picked image: {path}", errorTag);
            await ShowErrorDialogAsync(
                notSupportedTitle,
                "That image could not be read. Try a PNG or JPEG.".Translate());
            return;
        }

        onPicked(prepared.Path, prepared.Bitmap);
    }

    /// <summary>Moves the sample's dates to today, shows its whole year, fetches the moved dates' rates and files its past sales tax before the dashboard is built, so the dashboard loads once.</summary>
    /// <returns>True if the dates moved or returns were filed, so the file should be saved.</returns>
    private static async Task<bool> PrepareSampleCompanyAsync()
    {
        if (CompanyManager?.CompanyData is not { } data || _mainWindowViewModel == null || _appShellViewModel == null)
            return false;

        var shifted = SampleCompanyService.TimeShiftSampleData(data);

        // The shift is automatic, so it is not a change of the user's.
        data.MarkAsSaved();
        _mainWindowViewModel.HasUnsavedChanges = false;
        _appShellViewModel.HeaderViewModel.HasUnsavedChanges = false;
        SyncSampleCompanyState();

        ChartSettingsService.Instance.SelectedDateRange = "Last 365 Days";

        try
        {
            await CurrencyService.WarmCompanyRatesAsync(data);
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogWarning($"Could not fetch the sample company's rates: {ex.Message}", "ExchangeRate");
        }

        if (shifted)
            SampleCompanyService.ConvertAtShiftedDates(data);

        // Filed again whenever the dates move, because a return covers whole calendar months that a moved one would no longer line up with.
        var filed = (shifted || data.SalesTaxFilings.Count == 0) && SampleCompanyService.FileSampleReturns(
            data, DateTime.Today, CurrencyService.CurrentCurrencyCode,
            (usd, date) => CurrencyService.TryDisplayFromUSD(usd, date, out var amount) ? amount : null);

        return shifted || filed;
    }

    /// <summary>
    /// The sample company's steps once its dashboard is showing: saves the moved dates, then takes
    /// the insights snapshot.
    /// </summary>
    private static async Task FinishOpeningSampleCompanyAsync(bool shifted)
    {
        if (shifted && CompanyManager != null)
        {
            // Suppress the "Saved" indicator for this internal save
            _suppressSavedFeedback = true;
            try
            {
                // The receipts print their dates, so they are drawn again from the moved purchases once the deferred receipts are loaded.
                await CompanyManager.EnsureReceiptsLoadedAsync();
                if (CompanyManager.CompanyData is { } data)
                    SampleReceipts.Attach(data);

                await CompanyManager.SaveCompanyAsync(kind: "sample");
            }
            catch (Exception ex)
            {
                _suppressSavedFeedback = false;
                ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Could not save the sample company's moved dates");
            }
        }

        await CaptureSampleInsightsAsync();
    }

    /// <summary>
    /// Freezes the sample's insights for a free user, straight after it opens and before anything
    /// in it can change. Never fails the open: the page falls back to its teaser.
    /// </summary>
    private static async Task CaptureSampleInsightsAsync()
    {
        if (CompanyManager?.CompanyData is not { } data || _appShellViewModel?.SidebarViewModel.HasPremium == true)
            return;

        // The overlay stays up until the snapshot is taken, so nothing can go into the sample first.
        _mainWindowViewModel?.ShowLoading("Opening sample company...".Translate());
        try
        {
            // A row still waiting for its rate counts as zero in the insights, and the forecast cards
            // convert at today's rate, so both are settled before anything is frozen.
            if (PendingConversionService != null && data.PendingConversions.Count > 0)
            {
                PendingConversionService.ReconcileWithCompanyData(data);
                await PendingConversionService.ProcessPendingConversionsAsync(data);
                data.MarkAsSaved();
                if (_mainWindowViewModel != null)
                    _mainWindowViewModel.HasUnsavedChanges = false;
                if (_appShellViewModel != null)
                    _appShellViewModel.HeaderViewModel.HasUnsavedChanges = false;
            }
            await CurrencyService.TryWarmTodayRateAsync();

            // Offline the figures would be wrong rather than pending, so the page keeps its teaser.
            if (data.PendingConversions.Count > 0)
                return;

            await InsightsPageViewModel.CaptureSampleSnapshotAsync(data);
            _insightsPageViewModel?.OnSampleSnapshotChanged();
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogWarning($"Could not work out the sample company's insights: {ex.Message}", "Insights");
        }
        finally
        {
            _mainWindowViewModel?.HideLoading();
        }
    }

    /// <summary>
    /// Creates and opens a sample company with pre-populated demo data.
    /// </summary>
    private static async Task OpenSampleCompanyAsync()
    {
        if (CompanyManager == null || _mainWindowViewModel == null || _appShellViewModel == null || _fileService == null)
            return;

        var opened = false;
        try
        {
            var sampleFilePath = SampleCompanyService.GetSampleCompanyPath();
            var needsCreation = true;

            if (File.Exists(sampleFilePath))
            {
                var footer = await CompanyManager.GetFileInfoAsync(sampleFilePath);
                if (footer != null && IsVersionUpToDate(footer.Version))
                    needsCreation = false;
                else
                    SampleCompanyService.CleanupSampleCompanyFiles();
            }

            _mainWindowViewModel.ShowLoading("Opening sample company...".Translate());
            StartCompanyOpenTiming(needsCreation ? "sample-new" : "sample", sampleFilePath);

            if (needsCreation)
            {
                await using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ArgoBooks.Resources.SampleCompany.argo");
                if (stream == null)
                {
                    _mainWindowViewModel.HideLoading();
                    await ShowErrorDialogAsync("Error".Translate(), "Sample company data not found.".Translate());
                    return;
                }

                sampleFilePath = await SampleCompanyService.InstallAsync(stream);
            }

            // The time shift, date range, rates and insights snapshot are done by the CompanyOpened
            // handler, around building the dashboard. See PrepareSampleCompanyAsync.
            var success = await CompanyManager.OpenCompanyAsync(sampleFilePath);
            opened = success;

            if (success)
            {
                // Exploring the sample otherwise looks like real use: CustomerCreated and ProductCreated arrive with no CompanyCreated, which reads as lost telemetry.
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.SampleCompanyOpened);

                await LoadRecentCompaniesAsync();
            }
            else
            {
                _mainWindowViewModel.HideLoading();
                await ShowErrorDialogAsync("Error".Translate(), "Failed to open sample company.".Translate());
            }
        }
        catch (CompanyAlreadyOpenException)
        {
            _mainWindowViewModel.HideLoading();
            await ShowCompanyAlreadyOpenAsync();
        }
        catch (Exception ex)
        {
            _mainWindowViewModel.HideLoading();
            ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to open sample company");
            await ShowErrorDialogAsync("Error".Translate(), "Failed to open sample company: {0}".TranslateFormat(ErrorText.For(ex)));
        }
        finally
        {
            if (!opened)
                CancelCompanyOpenTiming();
        }
    }

    /// <summary>
    /// Checks if the sample company version is up to date with the current app version.
    /// </summary>
    private static bool IsVersionUpToDate(string sampleVersion)
    {
        if (!Version.TryParse(sampleVersion, out var sampleVer))
            return false;

        var appVersion = AppInfo.AssemblyVersion;
        if (appVersion == null)
            return false;

        // Sample is up to date if major.minor.build matches
        return sampleVer.Major == appVersion.Major &&
               sampleVer.Minor == appVersion.Minor &&
               sampleVer.Build == appVersion.Build;
    }

    /// <summary>
    /// Opens the edit company modal with the current company information.
    /// </summary>
    public static void OpenEditCompanyModal(string? contextMessage = null)
    {
        if (CompanyManager?.IsCompanyOpen != true || _appShellViewModel == null) return;

        var settings = CompanyManager.CurrentCompanySettings;
        var logoPath = CompanyManager.CurrentCompanyLogoPath;
        var logo = LoadBitmapFromPath(logoPath);
        _appShellViewModel.EditCompanyModalViewModel.Open(
            settings?.Company.Name ?? "",
            settings?.Company.BusinessType,
            settings?.Company.Industry,
            logo,
            settings?.Company.Phone,
            settings?.Company.Country,
            settings?.Company.City,
            settings?.Company.Address,
            settings?.Company.ProvinceState,
            settings?.Company.Email,
            CompanyManager.CompanyData!.Settings.Localization.Currency,
            contextMessage,
            CompanyManager.CompanyData.Settings.OpeningBalance,
            CompanyManager.CompanyData.Settings.Company.SalesTaxRegistrations,
            CompanyManager.CompanyData.SalesTaxFilings.SelectMany(f => f.RegistrationIds),
            FinancialYear.Stored(CompanyManager.CompanyData.Settings.Company),
            CompanyManager.CompanyData.Settings.Company.CorporationFromBefore,
            CompanyManager.CompanyData.Settings.Company.India,
            Core.Services.India.IndiaCompany.BooksTurnover(CompanyManager.CompanyData,
                Core.Services.DocumentNumbering.FinancialYearOf(DateTime.Today) - 1),
            CompanyManager.CompanyData.Settings.Company.Czech,
            CompanyManager.CompanyData.Settings.Company.Spain);
    }

    /// <summary>
    /// Refreshes company-related UI elements (sidebar, company switcher, main window title).
    /// Used by undo/redo to update the UI after restoring company data.
    /// </summary>
    private static void RefreshCompanyUi(string companyName)
    {
        if (_appShellViewModel == null) return;
        _mainWindowViewModel?.OpenCompany(companyName);
        var logo = LoadBitmapFromPath(CompanyManager?.CurrentCompanyLogoPath);
        _appShellViewModel.SetCompanyInfo(companyName, logo);
        _appShellViewModel.ApplyFeatureVisibility(CompanyManager?.CompanyData?.Settings);
        _appShellViewModel.CompanySwitcherPanelViewModel.SetCurrentCompany(
            companyName,
            CompanyManager?.CurrentFilePath,
            logo);
        _reportsPageViewModel?.RefreshCanvas();
    }

    private static async Task<bool> ConfirmCancelAsync()
    {
        var dialog = ConfirmationDialog;
        if (dialog == null) return true;
        var result = await dialog.ShowAsync(new ConfirmationDialogOptions
        {
            Title = "Cancel Operation?".Translate(),
            Message = "Are you sure you want to cancel?".Translate(),
            PrimaryButtonText = "Yes".Translate(),
            CancelButtonText = "No".Translate()
        });
        return result == ConfirmationResult.Primary;
    }

    /// <summary>
    /// Performs the AI-powered import flow: analyze → review → validate → import. A .xls or .ods
    /// is read from a converted copy, which is deleted once the import has finished with it.
    /// </summary>
    /// <summary>Imports the sample spreadsheet through the normal import with its reading supplied, so the AI is never asked.</summary>
    private static async Task ImportSampleSpreadsheetAsync(CompanyData companyData)
    {
        var dir = Path.Combine(AppPaths.Temp, "SampleSpreadsheet-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, SampleSpreadsheet.FileName);
            var analysis = SampleSpreadsheet.Write(companyData, DateTime.Today, path);
            await RunAiImportAsync(path, companyData, isCsv: false, convertedFiles: [], sample: analysis);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* a temp file we could not remove is not worth failing an import over */ }
        }
    }

    private static async Task PerformAiImportAsync(string filePath, CompanyData companyData, bool isCsv)
    {
        var convertedFiles = new List<string>();
        try
        {
            await RunAiImportAsync(filePath, companyData, isCsv, convertedFiles);
        }
        finally
        {
            foreach (var file in convertedFiles)
            {
                try { File.Delete(file); } catch { /* a temp file we could not remove is not worth failing an import over */ }
            }
        }
    }

    /// <summary>Asks whether an import may leave out its rows dated in a filed sales tax return; false means the import is called off.</summary>
    private static Task<bool> ConfirmFiledRowsAsync(int rows) =>
        ConfirmDialogAsync(
            "Filed sales tax return".Translate(),
            rows == 1
                ? "1 row is dated in a filed sales tax return.".Translate()
                : "{0} rows are dated in a filed sales tax return.".TranslateFormat(rows),
            "Skip them".Translate(),
            "Cancel import".Translate());

    /// <param name="sample">How the sample spreadsheet reads, which stands in for the AI's analysis.</param>
    private static async Task RunAiImportAsync(string filePath, CompanyData companyData, bool isCsv, List<string> convertedFiles, SpreadsheetAnalysisResult? sample = null)
    {
        if (_appShellViewModel == null) return;

        // The company as it was before the import began writing to it, until the import has
        // finished. A cancel or a failure part way puts it back.
        string? rollbackSnapshot = null;

        // The display name is captured up front, because filePath may later be swapped for a temp file during conversion or normalisation.
        var originalFileName = Path.GetFileName(filePath);

        var analysisCts = new CancellationTokenSource();
        _mainWindowViewModel?.ShowLoading("Analyzing spreadsheet structure...".Translate(), "Reading file...", 0, analysisCts, ConfirmCancelAsync);
        await Task.Yield(); // Allow UI to render the loading overlay before heavy work begins

        // A legacy .xls or an .ods is not read by the pipeline directly. It is converted to a temp .xlsx up front so the rest of the flow only ever sees .xlsx/.csv.
        if (!isCsv && SpreadsheetFiles.NeedsConversion(filePath))
        {
            var isOds = filePath.EndsWith(".ods", StringComparison.OrdinalIgnoreCase);
            try
            {
                filePath = await Task.Run(() => SpreadsheetFiles.ConvertToTempXlsx(filePath));
                convertedFiles.Add(filePath);
            }
            catch (Exception ex)
            {
                _mainWindowViewModel?.HideLoading();
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, "xls-convert");
                UserFileFailure.Report(ErrorLogger, ex, "Failed to convert a .xls or .ods file for import", ErrorCategory.Import, "ImportFileUnreadable");
                await ShowImportFailureAsync(
                    DialogIcon.Error,
                    "Import Failed".Translate(),
                    isOds
                        ? "This .ods file could not be read. Try re-saving it as .xlsx and importing that instead.".Translate()
                        : "This .xls file could not be read. Try re-saving it as .xlsx and importing that instead.".Translate());
                return;
            }
        }
        // Some programs write workbooks that Excel opens but ClosedXML refuses, such as one whose cell formats name a font that is not in the file.
        else if (!isCsv && await Task.Run(() => SpreadsheetFiles.RewriteIfUnopenable(filePath)) is { } rewritten)
        {
            filePath = rewritten;
            convertedFiles.Add(rewritten);
        }

        // A workbook laid out the way Argo Books exports one needs no AI to read it, so it imports straight away and doesn't count as an AI import.
        SpreadsheetAnalysisResult? exactLayout = null;
        if (!isCsv && sample == null)
        {
            try
            {
                exactLayout = await Task.Run(() => ExportLayoutMatcher.Match(filePath, CompanyManager?.CurrentCompanySettings?.Company.Country));
            }
            catch (Exception)
            {
                // A file that will not open is reported by the AI import, which reads it next.
            }
        }

        var needsAi = exactLayout == null && sample == null;

        // Check rate limit via server-side API
        using var usageService = needsAi ? new UsageLimitService(UsageLimit.AiImports(), LicenseService, ErrorLogger) : null;
        var usageCheck = usageService == null ? null : await usageService.CheckUsageAsync();

        if (usageCheck is { Allowed: false })
        {
            _mainWindowViewModel?.HideLoading();

            // A populated ErrorMessage means the usage check could not complete, so the connection error shows rather than a misleading "0/0" limit prompt.
            _ = TelemetryManager?.TrackFeatureAsync(
                FeatureName.ImportFailed,
                string.IsNullOrEmpty(usageCheck.ErrorMessage) ? "quota" : "usage-check");

            if (!string.IsNullOrEmpty(usageCheck.ErrorMessage))
            {
                await UpgradePromptHelper.ShowUsageCheckFailedAsync(usageCheck.ErrorMessage);
            }
            else
            {
                await UpgradePromptHelper.ShowAiImportLimitPromptAsync(
                    usageCheck.Used,
                    usageCheck.MonthlyLimit,
                    usageCheck.ResetsAt);
            }
            return;
        }

        var geminiService = new GeminiService(ErrorLogger, TelemetryManager);
        if (needsAi && !geminiService.IsConfigured)
        {
            _mainWindowViewModel?.HideLoading();
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, "not-configured");
            await ShowErrorDialogAsync(
                "AI Not Configured".Translate(),
                "AI-powered import requires portal access. Please register your company first.".Translate());
            return;
        }

        // The rescue below needs the report's own headings and subtotals, which the layout step takes out.
        var unflattenedPath = filePath;

        // AI layout interpretation rewrites a messy sheet into clean single-header tables before analysis, where the local LayoutGate decides whether it is needed.
        if (!isCsv && needsAi)
        {
            try
            {
                // Run off the UI thread, because NormalizeAsync opens the workbook synchronously and would stop the loading overlay painting.
                var normalizer = new LayoutNormalizationService(geminiService, ErrorLogger);
                filePath = await Task.Run(() => normalizer.NormalizeAsync(filePath, analysisCts.Token), analysisCts.Token);
            }
            catch (Exception ex)
            {
                ErrorLogger?.LogError(ex, ErrorCategory.Import,
                    "AI layout interpretation failed; importing the original file unchanged");
                // filePath is left as the original path: the import proceeds normally.
            }
        }

        var analysisService = new SpreadsheetAnalysisService(geminiService, ErrorLogger, CompanyManager!.CurrentCompanySettings?.Company.Country);
        var importService = new SpreadsheetImportService(ErrorLogger, TelemetryManager, needsAi ? geminiService : null);

        // Drive the analysis bar from the learned duration estimate (smooth easing toward the pooled p50/p90, asymptoting near the ceiling and completing when the call returns).
        var analysisDetail = "Reading file...".Translate();
        using var analysisTicker = new EstimatedProgressTicker(
            OperationKind.SpreadsheetAnalysis,
            pct => _mainWindowViewModel?.ShowLoading("Analyzing spreadsheet structure...".Translate(), analysisDetail, pct, analysisCts, ConfirmCancelAsync));
        var analysisProgress = new Progress<(string detail, double percent)>(p => analysisDetail = p.detail);

        try
        {
            // Step 1: AI Analysis. Run off the UI thread: the analyzer opens the workbook synchronously before its network calls, which would otherwise freeze the loading overlay.
            var analysis = exactLayout ?? sample;
            if (analysis == null)
            {
                analysisTicker.Start();
                analysis = isCsv
                    ? await Task.Run(() => analysisService.AnalyzeCsvAsync(filePath, analysisCts.Token, analysisProgress), analysisCts.Token)
                    : await Task.Run(() => analysisService.AnalyzeAsync(filePath, analysisCts.Token, analysisProgress), analysisCts.Token);
                analysisTicker.Stop();
            }

            await Task.Yield();
            _mainWindowViewModel?.HideLoading();

            // Falls back to the whole-file AI rescue when normal analysis found nothing importable, whether no sheets at all or every sheet unsupported.
            if (analysis == null || analysis.Sheets.Count == 0 || analysis.Sheets.All(s => !s.IsIncluded))
            {
                await TryRescueImportAsync(
                    unflattenedPath, isCsv, companyData, analysisService, importService, originalFileName, usageService!);
                return;
            }

            // Show the file the user actually selected, not the temp file we may have analyzed.
            analysis.FileName = originalFileName;

            // Step 2: Show mapping review dialog. An exported layout has nothing to review, and keeps the dialog's default of leaving existing records alone.
            SpreadsheetAnalysisResult? updatedAnalysis = analysis;
            var skipExistingRecords = true;
            if (exactLayout == null)
            {
                var mappingDialog = _appShellViewModel.ImportMappingDialogViewModel;

                _ = TelemetryManager?.TrackFeatureAsync(
                    FeatureName.ImportPreviewShown, sample != null ? "sample" : $"sheets:{analysis.Sheets.Count(sh => sh.IsIncluded)}");

                var dialogResult = await mappingDialog.ShowAsync(analysis, usageCheck?.Remaining ?? -1, usageCheck?.MonthlyLimit ?? -1);

                if (dialogResult == ImportMappingDialogResult.Cancel)
                {
                    _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, "mapping");
                    return;
                }

                // Get user-updated analysis (they may have changed entity types or excluded sheets)
                updatedAnalysis = mappingDialog.GetUpdatedAnalysis();
                if (updatedAnalysis == null) return;
                skipExistingRecords = mappingDialog.SkipExistingRecords;
            }

            // Filter to only included sheets
            var includedSheets = updatedAnalysis.Sheets.Where(s => s.IsIncluded).ToList();
            if (includedSheets.Count == 0)
            {
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, "no-sheets");
                await ShowInfoDialogAsync("Info".Translate(), "No sheets were selected for import.".Translate());
                return;
            }

            // Start timing after user approval, excludes UI wait time
            var importStopwatch = System.Diagnostics.Stopwatch.StartNew();

            // Create snapshot for undo
            var snapshot = CreateCompanyDataSnapshot(companyData);
            rollbackSnapshot = snapshot;

            // Step 3: Split sheets by processing tier Respect the AI's tier recommendation for both Excel and CSV files.
            var tier1Sheets = includedSheets.Where(s => s.Tier == ProcessingTier.Tier1_Mapping).ToList();
            var tier2Sheets = includedSheets.Where(s => s.Tier == ProcessingTier.Tier2_LlmProcessing).ToList();

            var importOptions = new ImportOptions
            {
                SkipExistingRecords = skipExistingRecords,
                // A file in Argo Books' own export layout is the user's own data coming back, not something read.
                ImportSource = needsAi ? ImportTracking.Spreadsheet : null
            };

            // Set once the user has answered the filed-rows question, so a second sheet type is not asked again.
            var skipChosen = false;

            // Detect currency written into the amount cells (symbols/codes).
            try
            {
                var currencyScan = CurrencyImportPreparer.ScanWorkbook(filePath, updatedAnalysis, companyData.Settings.Localization.Currency);
                if (currencyScan.Ambiguities.Count > 0)
                {
                    var companyCurrency = companyData.Settings.Localization.Currency;
                    var currencyDialog = _appShellViewModel.CurrencyAmbiguityDialogViewModel;
                    var currencyResult = await currencyDialog.ShowAsync(currencyScan.Ambiguities, companyCurrency);
                    if (currencyResult == CurrencyAmbiguityDialogResult.Cancel)
                    {
                        _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, "currency-prompt");
                        return;
                    }

                    CurrencyImportPreparer.ApplyResolution(currencyScan, currencyDialog.Resolution);
                    importOptions.SymbolResolution = currencyDialog.Resolution
                        .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
                }
                importOptions.RowCurrencyBySheet = currencyScan.Resolved;

                // An exact-date rate is fetched for every transaction date before importing, so money never converts at the wrong date (docs/Calculations.md).
                var hasNonUsd =
                    currencyScan.Resolved.Values.SelectMany(m => m.Values)
                        .Concat(importOptions.SymbolResolution.Values)
                        .Append(companyData.Settings.Localization.Currency)
                        .Any(c => !UsdConversion.IsUsd(c));
                if (hasNonUsd)
                {
                    var importDates = importService.CollectTransactionDates(filePath, updatedAnalysis);
                    if (!await EnsureImportRatesAsync(importDates, "spreadsheet"))
                        return;
                }
            }
            catch (Exception ex)
            {
                ErrorLogger?.LogError(ex, ErrorCategory.Import,
                    "In-cell currency detection failed; importing without per-row currency");
            }

            // Tier 1: Validate with mappings
            SpreadsheetImportResult? tier1Result = null;
            if (tier1Sheets.Count > 0)
            {
                using var validationCts = new CancellationTokenSource();
                _mainWindowViewModel?.ShowLoading("Validating mapped data...".Translate(), cts: validationCts, cancelConfirmation: ConfirmCancelAsync);

                var validationResult = await importService.ValidateWithMappingsAsync(filePath, companyData, updatedAnalysis);

                _mainWindowViewModel?.HideLoading();

                if (validationResult.HasIssues)
                {
                    // Auto-create any missing references (suppliers, customers, categories, etc.) silently. The user shouldn't have to approve creating placeholder records, it should "just work".
                    if (validationResult.HasMissingReferences)
                        importOptions.AutoCreateMissingReferences = true;

                    // The issues dialog interrupts only when something needs the user, so a wholly auto-fixable file goes straight to import. everything is auto-fixable, proceed straight to import.
                    if (validationResult.Errors.Count > 0 || validationResult.HasNonAutoFixableIssues)
                    {
                        var validationDialog = _appShellViewModel.ImportValidationDialogViewModel;
                        var valResult = await validationDialog.ShowAsync(validationResult);

                        if (valResult == ImportValidationDialogResult.Cancel)
                        {
                            // Only the fixed issue kinds and their counts are sent, never values from the user's file.
                            var blocking = validationResult.Issues
                                .Where(i => !i.IsAutoFixable)
                                .GroupBy(i => i.ReferenceType)
                                .OrderByDescending(g => g.Count())
                                .Take(3)
                                .Select(g => $"{g.Key}={g.Count()}")
                                .Append($"errors={validationResult.Errors.Count}");
                            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, "validation-prompt:" + string.Join(",", blocking));
                            return;
                        }

                        if (valResult == ImportValidationDialogResult.CreateMissingAndImport)
                            importOptions.AutoCreateMissingReferences = true;

                        if (validationResult.Errors.Count > 0)
                        {
                            _ = TelemetryManager?.TrackFeatureAsync(
                                FeatureName.ImportFailed, $"validation-errors:{validationResult.Errors.Count}");
                            return;
                        }
                    }
                }

                // Rows dated in a filed sales tax return are left out or the import is called off, before anything is written.
                var filedRows = await Task.Run(() => importService.CountFiledPeriodRows(companyData, filePath, updatedAnalysis));
                if (filedRows > 0)
                {
                    if (!await ConfirmFiledRowsAsync(filedRows))
                    {
                        _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, $"filed:{filedRows}");
                        return;
                    }
                    skipChosen = true;
                }

                // A row the count missed is left out here rather than put back by the guard along with the whole import.
                importOptions.SkipFiledPeriods = true;

                // Import Tier 1 data
                await BackUpBeforeRiskyChangeAsync();
                var importCts = new CancellationTokenSource();
                _mainWindowViewModel?.ShowLoading("Importing data...".Translate(), cts: importCts, cancelConfirmation: ConfirmCancelAsync);

                var importProgress = new Progress<(string detail, double percent)>(p =>
                {
                    _mainWindowViewModel?.ShowLoading("Importing data...".Translate(), p.detail, p.percent, importCts, ConfirmCancelAsync);
                });

                // It runs off the UI thread, where the conversion pass changes the same records and queue.
                using (PendingConversionService is { } conversions ? await conversions.SuspendAsync() : null)
                {
                    tier1Result = isCsv
                        ? await importService.ImportCsvWithMappingsAsync(filePath, companyData, updatedAnalysis, importOptions, importCts.Token, importProgress)
                        : await importService.ImportWithMappingsAsync(filePath, companyData, updatedAnalysis, importOptions, importCts.Token, importProgress);
                }

                // AI-categorize any products that ended up without a category
                // (skip if Tier 2 sheets will handle it after their processing)
                if (tier2Sheets.Count == 0 && needsAi)
                {
                    _mainWindowViewModel?.ShowLoading("Categorizing products...".Translate(), progress: 95, cts: importCts, cancelConfirmation: ConfirmCancelAsync);
                    await importService.AiCategorizeMissingProductsAsync(companyData, importCts.Token);
                }

                // Yields so a pending Progress<T> callback runs before the overlay hides, since a late one would re-show it. overlay, otherwise the last callback can re-show it after HideLoading.
                await Task.Yield();
                _mainWindowViewModel?.HideLoading();
            }

            // Tier 2: LLM row processing
            var totalImported = 0;
            var totalSkipped = 0;
            var allSheetResults = new List<SheetImportResult>();
            if (tier2Sheets.Count > 0)
            {
                var tier2Cts = new CancellationTokenSource();

                _mainWindowViewModel?.ShowLoading(
                    "AI processing...".Translate(),
                    $"Processing {tier2Sheets.Count} sheet(s)...",
                    progress: 0,
                    cts: tier2Cts,
                    cancelConfirmation: ConfirmCancelAsync);

                // Pre-read all Tier 2 sheet data from the file once to avoid
                // re-parsing the workbook for each sheet.
                var sheetDataMap = await SpreadsheetAnalysisService.ReadSheetDataAsync(
                    filePath, tier2Sheets, tier2Cts.Token);

                // Compute total rows across all Tier 2 sheets for aggregate progress
                var totalRowsAllSheets = sheetDataMap.Values.Sum(d => d.Rows.Count);
                var processedRowCounts = new int[tier2Sheets.Count];

                // Use a timer to show estimated progress while waiting for the LLM to finish.
                var estimatedProgress = 0.0;
                var chunkProgressReceived = false;
                var estimateTimerCts = new CancellationTokenSource();

                var timerTask = Task.Run(async () =>
                {
                    using var estimateTimer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
                    while (await estimateTimer.WaitForNextTickAsync(estimateTimerCts.Token))
                    {
                        if (chunkProgressReceived) break;
                        estimatedProgress = Math.Min(estimatedProgress + 1, 90);
                        _mainWindowViewModel?.ShowLoading(
                            "AI processing...".Translate(),
                            "Processing rows...",
                            estimatedProgress,
                            tier2Cts,
                            ConfirmCancelAsync);
                    }
                }, tier2Cts.Token);

                // Phase A: Process all Tier 2 sheets in parallel (LLM calls are stateless)
                var sheetTasks = tier2Sheets.Select((sheet, idx) =>
                {
                    if (!sheetDataMap.TryGetValue(sheet.SourceSheetName, out var data))
                        return Task.FromResult(new List<LlmProcessedData>());

                    return analysisService.ProcessAllChunksAsync(
                        data.Headers, data.Rows, sheet,
                        new Progress<(int processed, int total)>(p =>
                        {
                            chunkProgressReceived = true;
                            Interlocked.Exchange(ref processedRowCounts[idx], p.processed);
                            var totalProcessed = processedRowCounts.Sum();
                            var pct = totalRowsAllSheets > 0
                                ? (double)totalProcessed / totalRowsAllSheets * 100
                                : -1;
                            _mainWindowViewModel?.ShowLoading(
                                "AI processing...".Translate(),
                                $"{totalProcessed}/{totalRowsAllSheets} rows",
                                pct,
                                tier2Cts,
                                ConfirmCancelAsync);
                        }),
                        tier2Cts.Token);
                }).ToArray();

                var allProcessedChunks = await Task.WhenAll(sheetTasks);

                // Stop the estimate timer and wait for it to exit cleanly
                estimateTimerCts.Cancel();
                try { await timerTask; } catch (OperationCanceledException) { }

                // Sheets the AI read are counted only now, so those rows are asked about unless the user already chose to skip them.
                var aiFiledRows = skipChosen
                    ? 0
                    : allProcessedChunks.Sum(chunks => importService.CountFiledPeriodRows(companyData, chunks));
                if (aiFiledRows > 0)
                {
                    _mainWindowViewModel?.HideLoading();
                    if (!await ConfirmFiledRowsAsync(aiFiledRows))
                    {
                        RollBackUnfinishedImport(companyData, rollbackSnapshot);
                        _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, $"filed:{aiFiledRows}");
                        return;
                    }
                    skipChosen = true;
                }

                importOptions.SkipFiledPeriods = true;

                // Phase B: Import sequentially (CompanyData mutation is not thread-safe).
                // With mapped sheets too, the copy was taken before those went in.
                if (tier1Sheets.Count == 0)
                    await BackUpBeforeRiskyChangeAsync();
                _mainWindowViewModel?.ShowLoading(
                    "Importing data...".Translate(),
                    progress: 90,
                    cts: tier2Cts,
                    cancelConfirmation: ConfirmCancelAsync);
                for (int i = 0; i < tier2Sheets.Count; i++)
                {
                    var tier2Result = importService.ImportProcessedEntities(
                        companyData, allProcessedChunks[i], tier2Sheets[i].SourceSheetName, importOptions);
                    totalImported += tier2Result.Inserted;
                    totalSkipped += tier2Result.Skipped;
                    allSheetResults.Add(tier2Result);
                }

                // AI-categorize any products that ended up without a category (single call for all sheets)
                _mainWindowViewModel?.ShowLoading(
                    "AI processing...".Translate(),
                    "Categorizing products...",
                    95,
                    tier2Cts,
                    ConfirmCancelAsync);
                await importService.AiCategorizeMissingProductsAsync(companyData, tier2Cts.Token);

                // Yields so a pending Progress<T> callback runs before the overlay hides, since a late one would re-show it. overlay, otherwise the last callback can re-show it after HideLoading.
                await Task.Yield();
                _mainWindowViewModel?.HideLoading();
            }

            // Track import duration telemetry (covers analysis, validation, all tiers, and categorization)
            importStopwatch.Stop();
            var importContext = isCsv ? "ai-csv" : "ai-xlsx";
            if (sample != null)
                importContext = "sample-xlsx";
            else if (exactLayout != null)
                importContext = "exported-xlsx";
            else if (tier2Sheets.Count > 0 && tier1Sheets.Count == 0)
                importContext = isCsv ? "ai-csv-tier2" : "ai-xlsx-tier2";
            else if (tier2Sheets.Count > 0)
                importContext = isCsv ? "ai-csv-mixed" : "ai-xlsx-mixed";
            _ = TelemetryManager?.TrackFeatureAsync(
                FeatureName.DataImported, importContext, importStopwatch.ElapsedMilliseconds);

            FinishImport(companyData, snapshot);
            rollbackSnapshot = null;

            // Combine Tier 1 and Tier 2 counts
            var totalUpdated = 0;
            if (tier1Result != null)
            {
                totalImported += tier1Result.TotalImported;
                totalUpdated += tier1Result.TotalUpdated;
                totalSkipped += tier1Result.TotalSkipped;
                allSheetResults.AddRange(tier1Result.SheetResults);
            }

            var totalProcessed = totalImported + totalUpdated;

            // Collects the top-level warnings and every per-sheet one, such as a created customer or a re-import notice, which would otherwise never reach the user.
            var allWarnings = (tier1Result?.Warnings ?? [])
                .Concat(allSheetResults.SelectMany(sr => sr.Warnings))
                .Distinct()
                .ToList();

            // Report any sheets that were out of scope (detected type Unknown or confidence too low)
            var unsupportedSheets = updatedAnalysis.Sheets.Where(s => s.UnsupportedReason != null).ToList();
            foreach (var unsupported in unsupportedSheets)
                allWarnings.Add($"Sheet \"{unsupported.SourceSheetName}\" was skipped: {unsupported.UnsupportedReason}");

            // If part of the AI analysis failed, tell the user their import is partial.
            if (!string.IsNullOrEmpty(updatedAnalysis.PartialAnalysisWarning))
                allWarnings.Add(updatedAnalysis.PartialAnalysisWarning);

            // Collect skip reasons from all sheets
            var allSkipReasons = allSheetResults
                .SelectMany(sr => sr.SkipReasons)
                .GroupBy(r => r)
                .Select(g => g.Count() > 1 ? $"{g.Key} (\u00d7{g.Count()})" : g.Key)
                .ToList();

            // Collect unimported rows from every sheet
            var allUnimported = allSheetResults.SelectMany(r => r.UnimportedRows).ToList();

            // Bank statement rows are routed to the Bank Matching page (their own session), not
            // counted as new/updated book records, so factor them into "needs save" separately.
            var totalBankRouted = allSheetResults.Sum(sr => sr.BankMatchingImported);

            // Only a run that brought something in uses up an import.
            if (totalProcessed > 0 || totalBankRouted > 0)
            {
                if (usageService != null)
                    await usageService.IncrementUsageAsync();
                if (sample == null)
                    TutorialService.Instance.CompleteChecklistItem(TutorialService.ChecklistItems.ImportData);
            }

            // Show import result dialog
            var resultDialog = _appShellViewModel.ImportResultDialogViewModel;
            await resultDialog.ShowAsync(
                originalFileName,
                allSheetResults,
                totalImported, totalUpdated, totalSkipped,
                allSkipReasons, allWarnings, totalProcessed > 0 || totalBankRouted > 0,
                allUnimported);

            // Rebuild the current page so its charts/widgets show the freshly imported data.
            Avalonia.Threading.Dispatcher.UIThread.Post(
                () => NavigationService?.RefreshCurrentPage(),
                Avalonia.Threading.DispatcherPriority.Background);
        }
        catch (OperationCanceledException)
        {
            _mainWindowViewModel?.HideLoading();
            RollBackUnfinishedImport(companyData, rollbackSnapshot);
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, "cancelled");
        }
        catch (Exception ex)
        {
            _mainWindowViewModel?.HideLoading();
            RollBackUnfinishedImport(companyData, rollbackSnapshot);
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, "exception");
            ErrorLogger?.LogError(ex, ErrorCategory.Import, "Failed to perform AI import");
            await ShowImportFailureAsync(
                DialogIcon.Error,
                "Import Failed".Translate(),
                "Failed to import data:\n\n{0}".TranslateFormat(ErrorText.For(ex)));
        }
    }

    /// <summary>
    /// Handles restoring from a .argobk backup file.
    /// Copies the backup to a new .argo file chosen by the user, then opens it as a new company.
    /// The original company file is left untouched.
    /// </summary>
    private static async Task RestoreFromBackupAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (CompanyManager == null || _appShellViewModel == null) return;

        // Show open file dialog for backup files
        var files = await desktop.MainWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Restore from Backup".Translate(),
            AllowMultiple = false,
            FileTypeFilter =
            [
                Utilities.FilePickerTypes.BackupFileType
            ]
        });

        if (files.Count == 0) return;

        await RestoreFromBackupFileAsync(files[0].Path.LocalPath);
    }

    /// <summary>
    /// Restores a known backup file, asking only where to put the restored company. Shared by the
    /// File menu, which picks the file first, and the Backups tab, which already knows which copy
    /// the user chose.
    /// </summary>
    public static async Task RestoreFromBackupFileAsync(string backupPath)
    {
        if (CompanyManager == null || _appShellViewModel == null) return;
        if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;

        // The company's own name, not the copy's file name: the company is named after its file when it opens, so restoring as "Acme--backup-20260930-143200" would put that on its invoices.
        var suggestedName = $"{BackupService.CompanyNameOf(backupPath)} (restored)";

        // Show save dialog to choose where to restore the company file
        var saveFile = await desktop.MainWindow!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Restored Company As".Translate(),
            SuggestedFileName = suggestedName + FileFormatConstants.CompanyFileExtension,
            DefaultExtension = FileFormatConstants.CompanyFileExtension.TrimStart('.'),
            FileTypeChoices =
            [
                Utilities.FilePickerTypes.CompanyFileType
            ]
        });

        if (saveFile == null) return;

        var destPath = saveFile.Path.LocalPath;

        // Both come before the copy. After it, saving the open company's changes, or another
        // window's save, would write over the file just restored.
        if (CompanyManager.IsOpenInAnotherInstance(destPath))
        {
            await ShowCompanyAlreadyOpenAsync();
            return;
        }
        if (!await ConfirmLeavingCompanyAsync()) return;

        try
        {
            // A company left open on the file the backup replaces would save its own data over the restored copy.
            if (CompanyManager.CurrentFilePath is { } currentPath
                && PlatformServiceFactory.GetPlatformService().PathComparer.Equals(Path.GetFullPath(currentPath), Path.GetFullPath(destPath)))
            {
                await CompanyManager.CloseCompanyAsync();
            }

            // Copy the backup file to the new .argo path
            File.Copy(backupPath, destPath, overwrite: true);
            PlatformServiceFactory.GetPlatformService().ClearPasswordForBiometric(GetBiometricFileId(destPath));

            // Open it as a new company (this closes the current one)
            _restoringCompanyPath = destPath;
            var opened = await OpenCompanyWithRetryAsync(destPath, "backup", leavingConfirmed: true);
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.BackupRestored);

            // No password is stored for fingerprint unlock under the restored copy's path, so its biometric login starts off.
            if (opened && CompanyManager.CurrentCompanySettings?.Security is { BiometricEnabled: true } security)
            {
                security.BiometricEnabled = false;
                _appShellViewModel.SettingsModalViewModel.SetBiometricLoginWithoutAuth(false);
                await SaveSettingChangeAsync("the biometric login setting");
            }
        }
        catch (Exception ex)
        {
            _mainWindowViewModel?.HideLoading();
            ErrorLogger?.LogError(ex, ErrorCategory.Import, "Failed to restore from backup");
            await ShowErrorDialogAsync("Restore Failed".Translate(), "Failed to restore from backup: {0}".TranslateFormat(ErrorText.For(ex)));
        }
        finally
        {
            _restoringCompanyPath = null;
        }
    }

    /// <summary>The company file a restore from backup is opening, whose password prompt leaves out fingerprint unlock.</summary>
    private static string? _restoringCompanyPath;

    private static bool IsSameBiometricFile(string filePath, string? otherPath) =>
        otherPath != null && GetBiometricFileId(filePath) == GetBiometricFileId(otherPath);

    /// <summary>
    /// Set while several files are imported as one job, after the copy for the whole job is taken.
    /// A copy per file would prune away the one from before the job started.
    /// </summary>
    private static bool _importBatchBackedUp;

    /// <summary>Set while the QuickBooks window's files are being imported, so a failure can offer to move the books over by email.</summary>
    private static bool _quickBooksImportRunning;

    /// <summary>Shows a notice for an import that did not work, and during a QuickBooks import adds the offer to move the books over.</summary>
    private static async Task ShowImportFailureAsync(DialogIcon icon, string title, string message)
    {
        if (!_quickBooksImportRunning || ConfirmationDialog is not { } dialog)
        {
            await ShowNoticeAsync(icon, title, message);
            return;
        }

        var result = await dialog.ShowAsync(new ConfirmationDialogOptions
        {
            Icon = icon,
            Title = title,
            Message = message + "\n\n" + QuickBooksImportModalViewModel.HelpOffer,
            PrimaryButtonText = "OK".Translate(),
            SecondaryButtonText = "Email us".Translate(),
            CancelButtonText = null,
            CloseOnBackdropClick = false
        });

        if (result == ConfirmationResult.Secondary)
            QuickBooksImportModalViewModel.EmailForHelp();
    }

    /// <summary>
    /// A copy taken before a change the user may want to reverse, if they asked for one. Awaited
    /// rather than fired off, because the point is to capture the state before the change lands.
    /// Never throws: a backup that fails must not stop the import it was protecting.
    /// </summary>
    internal static async Task BackUpBeforeRiskyChangeAsync()
    {
        if (_importBatchBackedUp) return;
        if (SettingsService?.GlobalSettings.Backups is not { Enabled: true, BeforeImports: true } settings) return;
        if (CompanyManager is not { IsCompanyOpen: true } manager || manager.IsSampleCompany) return;

        await new BackupService(ErrorLogger).CreateAsync(manager, settings);
    }

    /// <summary>
    /// Asks where backups should be kept. Returns null if the picker was dismissed.
    /// </summary>
    public static async Task<string?> PickBackupFolderAsync()
    {
        if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return null;

        var folders = await desktop.MainWindow!.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Where to keep backups".Translate(),
            AllowMultiple = false
        });

        return folders.Count == 0 ? null : folders[0].Path.LocalPath;
    }

    /// <summary>
    /// Writes a backup after a save when one is due, if the user turned backups on. Fire and forget
    /// on purpose: it runs off the CompanySaved handler, which still holds the save lock that
    /// ExportBackupAsync waits on, and a copy that fails is not lost work. CreateAsync logs its own
    /// failures rather than throwing.
    ///
    /// Posted to the UI thread rather than run on the pool: the copy serializes the open company,
    /// which is only safe on the thread that edits it.
    /// </summary>
    internal static void BackUpAfterSaveIfDue()
    {
        if (SettingsService?.GlobalSettings.Backups is not { Enabled: true } settings) return;
        if (CompanyManager is not { IsCompanyOpen: true } manager || manager.IsSampleCompany) return;

        Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
        {
            var backups = new BackupService(ErrorLogger);
            if (!manager.IsCompanyOpen
                || !backups.IsDue(settings, manager.CurrentFilePath, manager.CurrentCompanyName, DateTime.UtcNow))
                return;

            await backups.CreateAsync(manager, settings);
        });
    }

    /// <summary>Shows the import prompt and returns what the person picked, going straight to the file picker when the prompt is unavailable so an import is never blocked.</summary>
    internal static async Task<ImportFileChoice> ChooseImportFileAsync(ImportFilePromptOptions options)
    {
        var prompt = _appShellViewModel?.ImportFilePromptModalViewModel;
        return prompt == null ? ImportFileChoice.ChooseFile : await prompt.ShowAsync(options);
    }

    /// <summary>Opens a file picker for a bank statement from the Expenses and Revenue menus and hands the file to the import window without going to Bank Matching first.</summary>
    public static async Task OpenBankStatementImportAsync()
    {
        if (BankStatementImportModalViewModel == null) return;
        if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;

        _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportOpened, "bank");

        var choice = await ChooseImportFileAsync(new ImportFilePromptOptions
        {
            Key = "bank-statement",
            Title = "Import a bank statement".Translate(),
            Description = "Argo Books reads the statement and creates the expenses and revenue from it.".Translate(),
            Points =
            [
                "Download a statement from your bank's website, covering the period you want to bring in.".Translate(),
                "CSV or Excel reads best. A PDF statement works too.".Translate(),
                "There is no bank login, and nothing is connected to your account.".Translate()
            ],
            ChooseButtonText = "Choose statement".Translate(),
            SampleButtonText = CompanyManager?.IsSampleCompany == true ? "Use a sample statement".Translate() : ""
        });
        if (choice == ImportFileChoice.Cancel)
        {
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, "bank:prompt");
            return;
        }

        if (choice == ImportFileChoice.UseSample && CompanyManager?.CompanyData is { } companyData)
        {
            await BankStatementImportModalViewModel.OpenSampleAsync(SampleBankStatement.BuildUnrecorded(companyData, DateTime.Today));
            return;
        }

        var file = await desktop.MainWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Bank Statement".Translate(),
            AllowMultiple = false,
            FileTypeFilter =
            [
                Utilities.FilePickerTypes.BankStatementFileType
            ]
        });
        if (file.Count == 0)
        {
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, "bank:file-picker");
            return;
        }

        await BankStatementImportModalViewModel.OpenAsync(file[0].Path.LocalPath);
    }

    /// <summary>
    /// Imports a bank statement via the smart importer (parse only, no commit) and shows it on the
    /// Bank Matching page. Triggered by the page's Import button.
    /// </summary>
    private static async Task PerformBankImportAsync()
    {
        if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        if (CompanyManager?.CompanyData is not { } companyData)
        {
            await ShowErrorDialogAsync("Error".Translate(), "No company is currently open.".Translate());
            return;
        }

        _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportOpened, "bank-matching");

        var choice = await ChooseImportFileAsync(new ImportFilePromptOptions
        {
            Key = "bank-statement-check",
            Title = "Check a statement against your books".Translate(),
            Description = "Argo Books compares the statement to what you have already recorded, so you can see what is missing or recorded twice.".Translate(),
            Points =
            [
                "Get the statement for the period you want to check from your bank's website.".Translate(),
                "CSV or Excel reads best. A PDF statement works too.".Translate(),
                "Nothing is created or changed until you decide what to do with each line.".Translate()
            ],
            ChooseButtonText = "Choose statement".Translate(),
            SampleButtonText = CompanyManager.IsSampleCompany ? "Use a sample statement".Translate() : ""
        });
        if (choice == ImportFileChoice.Cancel)
        {
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, "bank-matching:prompt");
            return;
        }

        if (choice == ImportFileChoice.UseSample)
        {
            var statement = SampleBankStatement.Build(companyData, DateTime.Today);
            await AddToBankMatchingAsync(companyData, statement.Lines, "Sample statement".Translate(),
                added => SampleBankStatement.PairTwins(added, statement, companyData));
            return;
        }

        var file = await desktop.MainWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Bank Statement".Translate(),
            AllowMultiple = false,
            FileTypeFilter =
            [
                Utilities.FilePickerTypes.BankStatementFileType
            ]
        });
        if (file.Count == 0)
        {
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, "bank-matching:file-picker");
            return;
        }

        var filePath = file[0].Path.LocalPath;
        var ext = Path.GetExtension(filePath).ToLowerInvariant();

        _mainWindowViewModel?.ShowLoading("Scanning bank statement...".Translate());
        await Task.Yield();

        try
        {
            List<Core.Models.BankMatching.BankStatementLine> lines;
            if (ext == ".pdf" || StatementImages.IsImage(filePath))
            {
                _mainWindowViewModel?.HideLoading();
                lines = await ImportPdfStatementAsync(filePath);
                if (lines.Count == 0) return; // gated out, cancelled, or extraction failed
            }
            else
            {
                // Null: the user is out of bank imports and has just been told so.
                if (await ReadStatementFileAsync(filePath) is not { } read) return;
                lines = read;
            }

            _mainWindowViewModel?.HideLoading();

            if (lines.Count == 0)
            {
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, $"bank-matching:no-rows:{ext.TrimStart('.')}");
                _ = ImportDiagnosticOffer.SendAsync(filePath, $"bank-matching:no-rows:{ext.TrimStart('.')}");
                await ShowInfoDialogAsync("Info".Translate(),
                    "No transactions were found. Make sure the file has Date, Description and Amount (or Debit/Credit) columns.".Translate());
                return;
            }

            await AddToBankMatchingAsync(companyData, lines, Path.GetFileName(filePath));
        }
        catch (OperationCanceledException)
        {
            _mainWindowViewModel?.HideLoading();
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, "bank-matching:cancelled");
        }
        catch (UnreadableStatementFileException ex)
        {
            _mainWindowViewModel?.HideLoading();
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, $"bank-matching:unreadable:{ext.TrimStart('.')}");
            _ = ImportDiagnosticOffer.SendAsync(filePath, $"bank-matching:unreadable:{ext.TrimStart('.')}");
            await ShowInfoDialogAsync("Import Bank Statement".Translate(), ImportRescueMessages.UnreadableStatement(ex));
        }
        catch (Exception ex)
        {
            _mainWindowViewModel?.HideLoading();
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, "bank-matching:exception");
            ErrorLogger?.LogError(ex, ErrorCategory.Import, "Bank statement import failed");
            await ShowErrorDialogAsync("Import Failed".Translate(), "Failed to import bank statement:\n\n{0}".TranslateFormat(ErrorText.For(ex)));
        }
    }

    /// <summary>Adds a statement's lines to the Bank Matching page, whether read from a file or made for the sample company.</summary>
    /// <param name="sampleAdded">Set only for the sample statement, and given the lines that were added, before they are matched.</param>
    private static async Task AddToBankMatchingAsync(
        CompanyData companyData, List<Core.Models.BankMatching.BankStatementLine> lines, string sourceName,
        Action<List<Core.Models.BankMatching.BankStatementLine>>? sampleAdded = null)
    {
        var isSample = sampleAdded != null;

        // Lines go straight onto the page with no review, so a card statement that lists purchases as positive amounts is turned around here, before it is checked against statements already imported.
        if (!isSample && BankStatementImportService.IsMostlyMoneyIn(lines) &&
            await ConfirmDialogAsync(
                "Bank Matching".Translate(),
                "Most of the {0} transactions in this statement are money in. Card statements often list purchases as positive amounts. Should they be money out instead?"
                    .TranslateFormat(lines.Count),
                "Make them money out".Translate(),
                "Keep as money in".Translate()))
        {
            BankStatementImportService.SwapMoneyInAndOut(lines);
        }

        // A statement overlapping one already imported would double those lines, so it is asked about rather than assumed.
        var readCount = lines.Count;
        var fresh = BankStatementImportService.WithoutAlreadyImported(lines, companyData.BankImportSessions);
        if (fresh.Count < readCount)
        {
            // Skipping is the answer to dismissing the dialog, since importing a repeat doubles it.
            var importAll = await ConfirmDialogAsync(
                "Bank Matching".Translate(),
                "{0} of the {1} transactions in this statement match ones already imported (same date, amount and description). They will be skipped unless this statement is for a different account."
                    .TranslateFormat(readCount - fresh.Count, readCount),
                "Import all".Translate(),
                "Skip them".Translate());
            if (!importAll)
                lines = fresh;
        }

        if (lines.Count == 0)
        {
            await ShowInfoDialogAsync("Bank Matching".Translate(),
                "Every transaction in this statement has already been imported.".Translate());
            return;
        }

        var session = new Core.Models.BankMatching.BankImportSession
        {
            Id = Guid.NewGuid().ToString("N"),
            ImportedAt = DateTime.UtcNow,
            SourceFileName = sourceName,
            Lines = lines
        };
        companyData.BankImportSessions.Add(session);
        companyData.MarkAsModified();
        sampleAdded?.Invoke(lines);

        // Undo takes this statement back out and nothing else.
        UndoRedoManager.RecordAction(new DelegateAction(
            "Import bank statement".Translate(),
            () =>
            {
                var matcher = new BankMatchingService();
                foreach (var line in session.Lines)
                    matcher.UnlinkMatch(line, companyData);
                companyData.BankImportSessions.Remove(session);
                companyData.MarkAsModified();
                CompanyManager?.MarkAsChanged();
                _bankMatchingPageViewModel?.Reload();
            },
            () =>
            {
                companyData.BankImportSessions.Add(session);
                companyData.MarkAsModified();
                CompanyManager?.MarkAsChanged();
                _bankMatchingPageViewModel?.Reload();
            }
        ));

        CompanyManager?.MarkAsChanged();

        _bankMatchingPageViewModel?.Reload();
        NavigationService?.NavigateTo(PageNames.BankMatching);

        // The sample statement is counted apart from real imports, and doesn't tick off the user's own import step.
        _ = TelemetryManager?.TrackFeatureAsync(FeatureName.DataImported, $"{(isSample ? "bank-matching-sample" : "bank-matching")}:{lines.Count}");
        if (!isSample)
            TutorialService.Instance.CompleteChecklistItem(TutorialService.ChecklistItems.ImportData);

        await ShowInfoDialogAsync(
            "Bank Matching".Translate(),
            readCount == lines.Count
                ? "Imported {0} transactions from {1}.".TranslateFormat(lines.Count, sourceName)
                : "Imported {0} transactions from {1}. {2} were already imported and were left out."
                    .TranslateFormat(lines.Count, sourceName, readCount - lines.Count));
    }

    /// <summary>
    /// Reads a CSV, Excel, OFX, QIF or Czech bank statement. For CSV and Excel that is local column detection first,
    /// which is instant, then the AI column mapping when the headers are not recognised, as in a
    /// statement in another language. Null when the user is out of bank imports and has just been told so.
    /// </summary>
    /// <param name="recognized">Given the Czech bank statement the file turned out to be, which names its bank and account.</param>
    internal static async Task<List<Core.Models.BankMatching.BankStatementLine>?> ReadStatementFileAsync(string filePath,
        Action<Core.Services.Czech.CzechStatement>? recognized = null, Action<Core.Services.Spain.Norma43Statement>? norma43 = null)
    {
        if (Core.Services.Spain.Norma43Reader.IsNorma43File(filePath))
        {
            var statements = await Task.Run(() => Core.Services.Spain.Norma43Reader.Read(filePath));
            if (statements.Count > 0) norma43?.Invoke(statements[0]);
            return statements.SelectMany(s => s.Lines).ToList();
        }
        if (OfxStatementReader.IsOfxFile(filePath))
            return await Task.Run(() => OfxStatementReader.Read(filePath));
        if (QifStatementReader.IsQifFile(filePath))
            return await Task.Run(() => QifStatementReader.Read(filePath));
        if (Core.Services.Czech.CzechBankStatements.IsStatementFile(filePath))
        {
            var ownAccount = CompanyManager?.CompanyData?.Settings.Company.Czech?.BankAccount;
            var statement = await Task.Run(() => Core.Services.Czech.CzechBankStatements.Read(filePath, ownAccount));
            if (statement != null) recognized?.Invoke(statement);
            return statement?.Lines ?? [];
        }

        var parser = new BankStatementImportService(ErrorLogger, LanguageServiceTranslationProvider.Instance);
        var isCsv = SpreadsheetFiles.IsDelimitedText(filePath);
        var lines = isCsv
            ? await parser.ParseCsvAsync(filePath)
            : await parser.ParseExcelAsync(filePath);
        if (parser.RecognizedCzechStatement is { } czech)
        {
            recognized?.Invoke(czech);
            return lines;
        }

        return lines.Count > 0 ? lines : await TryAiParseBankStatementAsync(filePath, isCsv, parser);
    }

    /// <summary>
    /// Backup parser: uses the smart importer's AI column mapping when local header detection
    /// couldn't recognize the statement's columns. Consumes one bank AI import on success. Returns
    /// null when the user is out of bank imports (the limit prompt has been shown), or an empty list
    /// if AI isn't available or finds nothing.
    /// </summary>
    internal static async Task<List<Core.Models.BankMatching.BankStatementLine>?> TryAiParseBankStatementAsync(
        string filePath, bool isCsv, BankStatementImportService parser)
    {
        var gemini = new GeminiService(ErrorLogger, TelemetryManager);
        if (!gemini.IsConfigured) return [];

        // The gate may show the limit prompt, which the loading overlay would cover.
        _mainWindowViewModel?.HideLoading();
        using var usage = await TryBeginBankPdfImportAsync();
        if (usage == null) return null;
        _mainWindowViewModel?.ShowLoading("Scanning bank statement...".Translate());

        // The analysis opens the workbook itself, so a .xls or .ods is converted for it first.
        var converted = !isCsv && SpreadsheetFiles.NeedsConversion(filePath)
            ? await Task.Run(() => SpreadsheetFiles.ConvertToTempXlsx(filePath))
            : null;
        var readPath = converted ?? filePath;
        try
        {
            var analysisService = new SpreadsheetAnalysisService(gemini, ErrorLogger, CompanyManager?.CurrentCompanySettings?.Company.Country);
            var analysis = isCsv
                ? await analysisService.AnalyzeCsvAsync(readPath)
                : await analysisService.AnalyzeAsync(readPath);

            var sheet = analysis?.Sheets.FirstOrDefault();
            if (sheet == null) return [];

            var lines = isCsv
                ? await parser.ParseCsvWithAnalysisAsync(readPath, sheet)
                : await parser.ParseExcelWithAnalysisAsync(readPath, sheet);

            if (lines.Count > 0)
                await usage.IncrementUsageAsync();

            return lines;
        }
        finally
        {
            if (converted != null)
            {
                try { File.Delete(converted); } catch { /* a temp file we could not remove is not worth failing an import over */ }
            }
        }
    }

    /// <summary>
    /// Shared usage gate for a bank statement AI import (one "bank" import): a PDF statement, or the AI
    /// column fallback for a CSV/Excel statement whose columns weren't recognized. Available on the
    /// free tier within the monthly limit, like the other AI imports. Shows the usage-limit prompt and
    /// returns null when the user is out of imports. On success returns a live bank-import usage
    /// service the CALLER owns: dispose it (with <c>using</c>) and call IncrementUsageAsync once
    /// extraction succeeds. Shared by the Bank Matching page import and the review-modal import so the
    /// gate lives in one place.
    /// </summary>
    internal static async Task<UsageLimitService?> TryBeginBankPdfImportAsync()
    {
        var usage = new UsageLimitService(UsageLimit.AiImports("bank"), LicenseService, ErrorLogger);
        var check = await usage.CheckUsageAsync();
        if (check.Allowed) return usage;

        usage.Dispose();
        // Out of imports is a paywall; a check that failed is our problem. Both end with no rows,
        // so the context is what tells the two apart.
        _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, 
            check.ErrorMessage != null ? "bank-pdf:check-failed" : "bank-pdf:limit");
        if (check.ErrorMessage != null)
            await UpgradePromptHelper.ShowUsageCheckFailedAsync(check.ErrorMessage);
        else
            await UpgradePromptHelper.ShowAiImportLimitPromptAsync(check.Used, check.MonthlyLimit, check.ResetsAt);
        return null;
    }

    /// <summary>How a screen shows a PDF statement being read. See <see cref="ReadBankPdfStatementAsync"/>.</summary>
    /// <param name="Begin">Reading starts; given the file's size, for a progress estimate.</param>
    /// <param name="End">Reading is over; true when rows came back.</param>
    /// <param name="StillWanted">False once the user has closed the screen, so no message is shown.</param>
    internal sealed record BankPdfReadProgress(Action<long> Begin, Action<bool> End, Func<bool> StillWanted);

    /// <summary>
    /// The one way a PDF bank statement, or a photo or scan of a paper one, is read, for the Bank
    /// Matching page and the import modal: checks the bank-import limit, sends the PDF to the AI
    /// extractor, and charges the single bank-import credit once rows come back. A picture goes on
    /// a PDF page first, since the extractor reads only PDFs. Returns the rows, or an empty list when
    /// the user is out of imports, the server is busy, or nothing could be read (each told to the user).
    /// </summary>
    internal static async Task<List<Core.Models.BankMatching.BankStatementLine>> ReadBankPdfStatementAsync(
        string filePath, BankPdfReadProgress progress)
    {
        using var usage = await TryBeginBankPdfImportAsync();
        if (usage == null) return [];   // already reported, with which refusal it was
        if (PdfStatementExtractor == null)
        {
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, "bank-pdf:no-extractor");
            return [];
        }

        var isPicture = StatementImages.IsImage(filePath);
        progress.Begin(new FileInfo(filePath).Length);
        List<Core.Models.BankMatching.BankStatementLine> extracted;
        StatementCheck? check;
        try
        {
            var bytes = isPicture
                ? await Task.Run(() => StatementImages.ToPdf(filePath))
                : await SharedFileReader.ReadAllBytesAsync(filePath);
            (extracted, check) = await PdfStatementExtractor.ExtractAsync(bytes, Path.ChangeExtension(Path.GetFileName(filePath), ".pdf"));
        }
        catch (InvalidDataException) when (isPicture)
        {
            // Nothing was sent, so nothing is charged.
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, "bank-photo:unreadable");
            if (EndRead(progress, false))
                await ShowInfoDialogAsync("Import Bank Statement".Translate(), "This picture could not be read. Try saving it as a JPEG or PNG.".Translate());
            return [];
        }
        catch (ServerRateLimitedException ex)
        {
            // Nothing was read, so nothing is charged; the file itself may be fine.
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, "bank-pdf:server-busy");
            if (EndRead(progress, false))
                await ShowInfoDialogAsync("Import Bank Statement".Translate(), ex.Message);
            return [];
        }
        catch (StatementExtractionException ex)
        {
            // The server refused or failed. Nothing was read, so nothing is charged, and the
            // file is not offered for diagnosis: there is nothing wrong with it to look at.
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, "bank-pdf:server-error");
            if (EndRead(progress, false))
                await ShowInfoDialogAsync("Import Bank Statement".Translate(), ex.Message);
            return [];
        }
        catch
        {
            progress.End(false);
            throw;
        }

        var stillWanted = EndRead(progress, extracted.Count > 0);
        if (extracted.Count == 0)
        {
            // Don't fail silently: the extractor returns nothing both when the PDF has no
            // recognizable transactions and when the server couldn't process it. Nothing is charged.
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, "bank-pdf:extract-empty");
            // Sent whether or not the screen is still open: the extraction failed either way,
            // and the file is the open question either way.
            _ = ImportDiagnosticOffer.SendAsync(filePath, "bank-pdf:extract-empty");
            if (stillWanted)
                await ShowInfoDialogAsync(
                    "Import Bank Statement".Translate(),
                    isPicture
                        ? "We couldn't read any transactions from that picture. Make sure the whole statement is in it and the text is sharp, then try again, or import a CSV or Excel export instead.".Translate()
                        : "We couldn't read any transactions from that PDF. It may not be a recognizable bank statement, or the server couldn't process it. Try again, or import a CSV or Excel export instead.".Translate());
            return [];
        }

        if (check != null)
            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportChecked,
                $"{(isPicture ? ImportTracking.BankPhoto : ImportTracking.BankPdf)}:{check.Status}");

        // Charged even if the user has since closed the screen, or a start-and-cancel loop could
        // read PDFs without ever using up the limit.
        await usage.IncrementUsageAsync();

        if (stillWanted && check is { Status: "off", Gap: { } gap })
            await ShowInfoDialogAsync(
                "Import Bank Statement".Translate(),
                "The transactions read from this statement don't add up to its closing balance. They're {0} off, so some may be missing or wrong. Check them against your statement.".TranslateFormat(CurrencyService.Format(Math.Abs(gap))));
        return extracted;
    }

    /// <summary>Ends the read and says whether the screen was still open beforehand.</summary>
    /// <remarks>Asked before End, because ending a failed read closes the import screen.</remarks>
    internal static bool EndRead(BankPdfReadProgress progress, bool succeeded)
    {
        var stillWanted = progress.StillWanted();
        progress.End(succeeded);
        return stillWanted;
    }

    /// <summary>
    /// PDF bank statement import for the Bank Matching page, behind the loading overlay. The rows go
    /// straight to the page with no follow-up categorization, so the read is the single charge.
    /// </summary>
    private static Task<List<Core.Models.BankMatching.BankStatementLine>> ImportPdfStatementAsync(string filePath) =>
        ReadBankPdfStatementAsync(filePath, new BankPdfReadProgress(
            _ => ShowBusyOverlay(StatementImages.IsImage(filePath) ? "Reading statement photo...".Translate() : "Reading PDF statement...".Translate()),
            _ => HideBusyOverlay(),
            () => true));

    internal static string CreateCompanyDataSnapshot(CompanyData data)
    {
        var snapshot = new
        {
            data.IdCounters,
            data.Customers,
            data.Products,
            data.Suppliers,
            data.Categories,
            data.Locations,
            data.Revenues,
            data.Expenses,
            data.Invoices,
            data.Quotes,
            data.Payments,
            data.RecurringInvoices,
            data.RecurringTransactions,
            data.Inventory,
            data.StockAdjustments,
            data.StockTransfers,
            data.PurchaseOrders,
            data.RentalInventory,
            data.Rentals,
            data.Returns,
            data.LostDamaged,
            data.Receipts,
            data.EventLog,
            data.BankImportSessions,
            data.Employees,
            data.Assets,
            data.OwnerMoney,
            data.CorrectionNotes,
            data.TaxCodes,
            data.PendingConversions,
            data.Settings.DocumentSeries,
            data.Settings.OpeningBalance
        };
        return System.Text.Json.JsonSerializer.Serialize(snapshot);
    }

    /// <summary>
    /// Takes back whatever an import wrote before it was cancelled or failed. Without this the
    /// sheets that had already gone in stayed in the company with no undo step, and the next save
    /// wrote the half import to disk.
    /// </summary>
    private static void RollBackUnfinishedImport(CompanyData companyData, string? snapshotJson)
    {
        if (snapshotJson == null) return;

        try
        {
            RestoreCompanyDataFromSnapshot(companyData, snapshotJson);
            _bankMatchingPageViewModel?.Reload();
            Avalonia.Threading.Dispatcher.UIThread.Post(
                () => NavigationService?.RefreshCurrentPage(),
                Avalonia.Threading.DispatcherPriority.Background);
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.Import, "Could not roll back an unfinished import");
        }
    }

    /// <summary>
    /// Ends an import that ran to completion: records its undo step, marks the company changed and
    /// shows all dates on the charts, since imported data may be from any period. An import that
    /// changed nothing, as when every row was skipped, does none of these, so it leaves no undo step
    /// that would undo nothing and no unsaved change.
    /// </summary>
    internal static void FinishImport(CompanyData companyData, string beforeImport)
    {
        var afterImport = CreateCompanyDataSnapshot(companyData);
        if (afterImport == beforeImport)
            return;

        RecordImportUndoStep(companyData, beforeImport, afterImport);
        CompanyManager?.MarkAsChanged();
        ChartSettingsService.Instance.SelectedDateRange = "All Time";
    }

    /// <summary>
    /// Records the undo step for an import. Undo and redo put the whole company back to how it was
    /// before or after the import, so they only run while nothing has been added since. A record
    /// added afterwards with no undo step of its own (an invoice sent, a payment synced, a receipt
    /// from the phone) would be wiped by the restore, and its number given out again.
    ///
    /// Each direction also refreshes the UI the way the import does: the Bank Matching page (a
    /// workbook may have routed bank rows into a session) and the current page, whose charts
    /// otherwise stay stale until the user navigates away and back.
    /// </summary>
    private static void RecordImportUndoStep(CompanyData companyData, string beforeImport, string afterImport)
    {
        bool Restore(string target, string current)
        {
            if (HasRecordsAddedSince(companyData, current))
            {
                AddNotification(
                    "Import".Translate(),
                    "This import can no longer be undone, because records were added after it. Undoing it would remove them too. Restore a backup to go back.".Translate(),
                    NotificationType.Warning);
                return false;
            }

            RestoreCompanyDataFromSnapshot(companyData, target, current);
            CompanyManager?.MarkAsChanged();
            _bankMatchingPageViewModel?.Reload();
            Avalonia.Threading.Dispatcher.UIThread.Post(
                () => NavigationService?.RefreshCurrentPage(),
                Avalonia.Threading.DispatcherPriority.Background);
            return true;
        }

        UndoRedoManager?.RecordAction(new GuardedDelegateAction(
            "AI import spreadsheet data".Translate(),
            () => Restore(beforeImport, afterImport),
            () => Restore(afterImport, beforeImport)));
    }

    /// <summary>
    /// Whether the company holds any record the snapshot does not. The event log is left out: a
    /// save adds to it, and that is not a record anyone made.
    /// </summary>
    internal static bool HasRecordsAddedSince(CompanyData data, string snapshotJson)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(snapshotJson);
        var root = doc.RootElement;

        bool AnyNew(string propertyName, IEnumerable<string> currentIds)
        {
            var known = new HashSet<string>(StringComparer.Ordinal);
            if (root.TryGetProperty(propertyName, out var list) && list.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var item in list.EnumerateArray())
                {
                    if (item.ValueKind == System.Text.Json.JsonValueKind.Object
                        && (item.TryGetProperty("id", out var id) || item.TryGetProperty("Id", out id))
                        && id.GetString() is { } value)
                        known.Add(value);
                }
            }

            return currentIds.Any(i => !known.Contains(i));
        }

        return AnyNew("Customers", data.Customers.Select(r => r.Id))
               || AnyNew("Products", data.Products.Select(r => r.Id))
               || AnyNew("Suppliers", data.Suppliers.Select(r => r.Id))
               || AnyNew("Categories", data.Categories.Select(r => r.Id))
               || AnyNew("Locations", data.Locations.Select(r => r.Id))
               || AnyNew("Revenues", data.Revenues.Select(r => r.Id))
               || AnyNew("Expenses", data.Expenses.Select(r => r.Id))
               || AnyNew("Invoices", data.Invoices.Select(r => r.Id))
               || AnyNew("Quotes", data.Quotes.Select(r => r.Id))
               || AnyNew("Payments", data.Payments.Select(r => r.Id))
               || AnyNew("RecurringInvoices", data.RecurringInvoices.Select(r => r.Id))
               || AnyNew("RecurringTransactions", data.RecurringTransactions.Select(r => r.Id))
               || AnyNew("Inventory", data.Inventory.Select(r => r.Id))
               || AnyNew("StockAdjustments", data.StockAdjustments.Select(r => r.Id))
               || AnyNew("StockTransfers", data.StockTransfers.Select(r => r.Id))
               || AnyNew("PurchaseOrders", data.PurchaseOrders.Select(r => r.Id))
               || AnyNew("RentalInventory", data.RentalInventory.Select(r => r.Id))
               || AnyNew("Rentals", data.Rentals.Select(r => r.Id))
               || AnyNew("Returns", data.Returns.Select(r => r.Id))
               || AnyNew("LostDamaged", data.LostDamaged.Select(r => r.Id))
               || AnyNew("Receipts", data.Receipts.Select(r => r.Id))
               || AnyNew("BankImportSessions", data.BankImportSessions.Select(r => r.Id))
               || AnyNew("Employees", data.Employees.Select(r => r.Id))
               || AnyNew("Assets", data.Assets.Select(r => r.Id))
               || AnyNew("OwnerMoney", data.OwnerMoney.Select(r => r.Id))
               || AnyNew("GstNotes", (data.CorrectionNotes ?? []).Select(r => r.Id));
    }

    /// <summary>The ids of the tax codes a snapshot holds, or null when there is no snapshot or it holds none.</summary>
    private static HashSet<string>? TaxCodeIdsIn(string? snapshotJson)
    {
        if (snapshotJson == null)
            return null;

        using var doc = System.Text.Json.JsonDocument.Parse(snapshotJson);
        if (!doc.RootElement.TryGetProperty("TaxCodes", out var codes) || codes.ValueKind != System.Text.Json.JsonValueKind.Array)
            return null;

        return codes.EnumerateArray()
            .Select(c => c.TryGetProperty("id", out var id) ? id.GetString() : null)
            .OfType<string>()
            .ToHashSet();
    }

    /// <summary>
    /// Restores company data collections from a JSON snapshot. Given the snapshot the company is
    /// being taken from, only the tax codes that differ between the two change.
    /// </summary>
    internal static void RestoreCompanyDataFromSnapshot(CompanyData data, string snapshotJson, string? currentJson = null)
    {
        var options = new System.Text.Json.JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        using var doc = System.Text.Json.JsonDocument.Parse(snapshotJson);
        var root = doc.RootElement;
        var queuedBefore = data.PendingConversions.Select(p => p.Key).ToList();

        List<T> Read<T>(string propertyName) =>
            root.TryGetProperty(propertyName, out var prop)
                ? System.Text.Json.JsonSerializer.Deserialize<List<T>>(prop.GetRawText(), options) ?? []
                : [];

        // Undo steps hold records and change them later, so each record stays the object it was.
        void RestoreList<T>(List<T> list, string propertyName) where T : class, Core.Models.Common.IRecord =>
            list.RestoreInPlace(Read<T>(propertyName));

        if (root.TryGetProperty("IdCounters", out var counters)
            && System.Text.Json.JsonSerializer.Deserialize<IdCounters>(counters.GetRawText(), options) is { } restoredCounters)
            data.IdCounters.CopyFrom(restoredCounters);

        // Restore all collections
        RestoreList(data.Customers, "Customers");
        RestoreList(data.Products, "Products");
        RestoreList(data.Suppliers, "Suppliers");
        RestoreList(data.Categories, "Categories");
        RestoreList(data.Locations, "Locations");
        RestoreList(data.Revenues, "Revenues");
        RestoreList(data.Expenses, "Expenses");
        RestoreList(data.Invoices, "Invoices");
        RestoreList(data.Quotes, "Quotes");
        RestoreList(data.Payments, "Payments");
        RestoreList(data.RecurringInvoices, "RecurringInvoices");
        RestoreList(data.RecurringTransactions, "RecurringTransactions");
        RestoreList(data.Inventory, "Inventory");
        RestoreList(data.StockAdjustments, "StockAdjustments");
        RestoreList(data.StockTransfers, "StockTransfers");
        RestoreList(data.PurchaseOrders, "PurchaseOrders");
        RestoreList(data.RentalInventory, "RentalInventory");
        RestoreList(data.Rentals, "Rentals");
        RestoreList(data.Returns, "Returns");
        RestoreList(data.LostDamaged, "LostDamaged");
        RestoreList(data.Receipts, "Receipts");
        RestoreList(data.EventLog, "EventLog");
        RestoreList(data.BankImportSessions, "BankImportSessions");
        RestoreList(data.Employees, "Employees");
        RestoreList(data.Assets, "Assets");
        RestoreList(data.OwnerMoney, "OwnerMoney");
        if (root.TryGetProperty("GstNotes", out _))
            RestoreList(data.CorrectionNotes ??= [], "GstNotes");
        // Numbering an imported invoice moves its series on, so the series goes back with the invoices or the next one skips their numbers.
        if (root.TryGetProperty("DocumentSeries", out var series))
            data.Settings.DocumentSeries = System.Text.Json.JsonSerializer.Deserialize<Core.Models.Invoices.DocumentSeriesSettings?>(series.GetRawText(), options);
        // A move from Xero or MYOB can start the company's opening balance, which goes back with the rest of the import.
        if (root.TryGetProperty("OpeningBalance", out var opening))
            data.Settings.OpeningBalance = System.Text.Json.JsonSerializer.Deserialize<Core.Models.OpeningBalance?>(opening.GetRawText(), options);
        // Codes are made and deleted without undo steps, so only the codes the import itself made or took away change.
        if (root.TryGetProperty("TaxCodes", out _))
        {
            var codes = Read<Core.Models.SalesTax.TaxCode>("TaxCodes");
            var wanted = codes.Select(c => c.Id).ToHashSet();
            var had = TaxCodeIdsIn(currentJson) ?? data.TaxCodes.Select(c => c.Id).ToHashSet();
            data.TaxCodes.RemoveAll(c => had.Contains(c.Id) && !wanted.Contains(c.Id));
            data.TaxCodes.AddRange(codes.Where(c => !had.Contains(c.Id) && data.TaxCodes.All(live => live.Id != c.Id)).ToList());
        }
        // An entry the restore leaves as it was stays the same object too: a stock undo reads the
        // rate the queue converted its entry at off the entry it holds (StockChange.OldPendingCost).
        var liveEntries = data.PendingConversions
            .GroupBy(p => p.Key)
            .ToDictionary(g => g.Key, g => g.First());
        var restoredEntries = Read<Core.Models.Common.PendingConversion>("PendingConversions")
            .Select(e => liveEntries.TryGetValue(e.Key, out var live)
                         && System.Text.Json.JsonSerializer.Serialize(live) == System.Text.Json.JsonSerializer.Serialize(e)
                ? live
                : e)
            .ToList();
        data.PendingConversions.Clear();
        data.PendingConversions.AddRange(restoredEntries);
        data.InvalidateLookupCaches();

        // An undo takes away rows whose conversions were queued, and a redo brings them back pending.
        UsdConversion.Mirror(data, queuedBefore.Concat(data.PendingConversions.Select(p => p.Key)));
    }

    /// <summary>
    /// Opens the file dialog to select a company file.
    /// </summary>
    private static async Task OpenCompanyFileDialogAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var files = await desktop.MainWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Company".Translate(),
            AllowMultiple = false,
            FileTypeFilter = [Utilities.FilePickerTypes.CompanyFileType]
        });

        if (files.Count > 0)
        {
            var filePath = files[0].Path.LocalPath;
            await OpenCompanyWithRetryAsync(filePath, "browse");
        }
    }

    /// <summary>
    /// Handles a "New Company" request from the file menu or company switcher. If a company is
    /// open with unsaved changes, prompts to save (mirroring Close Company) before opening the
    /// create-company wizard, so making a new company can't silently discard pending edits.
    /// The welcome screen's "Create New Company" path skips this (no company is open there).
    /// </summary>
    /// <summary>
    /// Points the sample-company banner at whichever company is now open.
    ///
    /// Every open of the demo starts a fresh visit: the scan count restarts and an earlier
    /// dismissal does not carry over. Dismiss means "not now", not "never again", and
    /// someone opening the demo for a third time is likelier to be ready to make something
    /// real, not less. Keying this on the open rather than on leaving also avoids the trap
    /// the first version fell into, where closing and reopening the demo was not a
    /// transition away from it and so reset nothing.
    /// </summary>
    private static void SyncSampleCompanyState()
    {
        if (_mainWindowViewModel == null || CompanyManager == null)
        {
            return;
        }

        var isSample = CompanyManager.IsSampleCompany;

        if (isSample)
        {
            _mainWindowViewModel.SampleReceiptScans = 0;
            _mainWindowViewModel.SampleBannerDismissed = false;
        }

        _mainWindowViewModel.IsSampleCompany = isSample;

        // The settings modal keeps its own copy, set only on company open and close.
        if (_appShellViewModel?.SettingsModalViewModel != null)
        {
            _appShellViewModel.SettingsModalViewModel.IsSampleCompany = isSample;
        }

        // These two read the flag live but raise nothing on their own, and a page control is rebuilt only when navigated to.
        _dashboardPageViewModel?.RefreshSampleCompanyState();
        _invoicesPageViewModel?.RefreshSampleCompanyState();
        _quotesPageViewModel?.RefreshSampleCompanyState();
    }

    internal static async Task RequestCreateNewCompanyAsync()
    {
        if (_appShellViewModel == null) return;
        if (!await ConfirmLeavingCompanyAsync()) return;

        _mainWindowViewModel?.HideLoading();
        _appShellViewModel.CreateCompanyViewModel.OpenCommand.Execute(null);
    }

    /// <summary>
    /// Offers to save unsaved changes before the open company is closed or replaced. Shared by
    /// Close Company, New Company and every way of opening a company: opening one closes the
    /// current company without saving it, so any path that skips this loses the changes.
    /// </summary>
    /// <returns>False when the user chose to stay where they are.</returns>
    /// <remarks>
    /// After a save this returns true with the loading overlay still up, so nothing can be edited
    /// between the save and the close. The caller hides it once the company has closed, or shows its
    /// own in its place. Every other result leaves no overlay.
    /// </remarks>
    private static async Task<bool> ConfirmLeavingCompanyAsync()
    {
        if (CompanyManager?.IsCompanyOpen != true)
            return true;

        // The report designer is saved as a template, apart from the company, so it is asked about first, as closing the window does.
        if (!await ConfirmReportsUnsavedChangesAsync())
            return false;

        // Undoing back to the last save counts as nothing to save, but a change with no undo entry still does.
        if (!HasUnsavedCompanyChanges)
            return true;

        switch (await ShowUnsavedChangesDialogAsync())
        {
            case UnsavedChangesResult.Save:
                _mainWindowViewModel?.ShowLoading("Saving...".Translate());
                var saved = false;
                try
                {
                    // Sample company cannot be saved directly - redirect to Save As.
                    saved = CompanyManager.IsSampleCompany
                        ? Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
                          && await SaveCompanyAsDialogAsync(desktop)
                        : await SaveCompanyWithSecurityGuidanceAsync();
                    return saved;
                }
                catch (Exception ex)
                {
                    // What the security guidance does not cover, such as a drive that has gone.
                    // Staying on the open company keeps the changes; carrying on would discard them.
                    _mainWindowViewModel?.HideLoading();
                    ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Save before leaving the company failed");
                    await ShowWarningDialogAsync(
                        "Could Not Save".Translate(),
                        KnownSaveErrorMessage(ex) ?? "Your changes could not be saved, so the company is still open with them. {0}".TranslateFormat(ErrorText.For(ex)));
                    return false;
                }
                finally
                {
                    if (!saved)
                        _mainWindowViewModel?.HideLoading();
                }
            case UnsavedChangesResult.DontSave:
                return true;
            default:
                return false;
        }
    }

    /// <summary>Asks what closing the window asks before an update closes the app, and returns false when the user stays so the update waits.</summary>
    internal static async Task<bool> ConfirmBeforeUpdateAsync()
    {
        if (CompanyManager?.IsSampleCompany != true || !HasUnsavedCompanyChanges)
            return await ConfirmReportsUnsavedChangesAsync();

        var confirmed = await ConfirmLeavingCompanyAsync();
        // A save leaves its overlay up for the caller, and the update would leave it covering the app if it is called off.
        _mainWindowViewModel?.HideLoading();
        return confirmed;
    }

    /// <summary>
    /// Opens a company file with password retry support.
    /// Shows password modal on encrypted files and retries on wrong password.
    /// </summary>
    /// <param name="filePath">The company file to open.</param>
    /// <param name="source">How the file was reached, reported with the open's timing.</param>
    /// <param name="leavingConfirmed">True when the caller has already asked about unsaved changes.</param>
    /// <returns>True when the company opened.</returns>
    private static async Task<bool> OpenCompanyWithRetryAsync(string filePath, string source, bool leavingConfirmed = false)
    {
        if (CompanyManager == null || _mainWindowViewModel == null || _appShellViewModel == null) return false;
        // A recent company clicked twice asks again while the first open is still loading.
        if (CompanyManager.IsOpening) return false;
        if (!leavingConfirmed && !await ConfirmLeavingCompanyAsync()) return false;

        var passwordModal = _appShellViewModel.PasswordPromptModalViewModel;

        _isOpeningCompany = true;
        _mainWindowViewModel.ShowLoading("Opening company...".Translate());
        StartFileOpenTiming(filePath, source);

        try
        {
            // The sample company, opened from the recent list, is prepared by the CompanyOpened
            // handler as it is when opened from the welcome screen.
            var success = await CompanyManager.OpenCompanyAsync(filePath);
            _isOpeningCompany = false;
            if (success)
            {
                // Close the password modal if it was open
                passwordModal.Close();

                await LoadRecentCompaniesAsync();
                return true;
            }

            // User cancelled password prompt
            _mainWindowViewModel.HideLoading();
            CancelCompanyOpenTiming();
            return false;
        }
        catch (CompanyPasswordException)
        {
            // Wrong password - show error and retry
            _isOpeningCompany = false;
            _mainWindowViewModel.HideLoading();
            CancelCompanyOpenTiming();

            passwordModal.ShowError("Invalid password. Please try again.".Translate());

            // Wait for the user to retry
            var newPassword = await WaitForRetryPasswordAsync(filePath);

            if (string.IsNullOrEmpty(newPassword))
            {
                // User cancelled
                passwordModal.Close();
                return false;
            }

            // Close the modal and retry with the new password
            passwordModal.Close();
            return await OpenCompanyWithPasswordRetryAsync(filePath, newPassword, source);
        }
        catch (FileNotFoundException)
        {
            _isOpeningCompany = false;
            _mainWindowViewModel.HideLoading();
            CancelCompanyOpenTiming();
            passwordModal.Close();
            await ShowWarningDialogAsync(
                "Company File Not Found".Translate(),
                "The company file no longer exists.".Translate());
            SettingsService?.RemoveRecentCompany(filePath);
            await LoadRecentCompaniesAsync();
        }
        catch (CompanyFileTooNewException ex)
        {
            // File was saved by a newer Argo Books build.
            _isOpeningCompany = false;
            _mainWindowViewModel.HideLoading();
            CancelCompanyOpenTiming();
            passwordModal.Close();
            // Not logged as an error: this is an expected, handled condition (the file was saved by a
            // newer build) that already shows the user the "Update Argo Books" dialog below.
            if (ConfirmationDialog != null)
            {
                var result = await ConfirmationDialog.ShowAsync(new ConfirmationDialogOptions
                {
                    Title = "Update Argo Books".Translate(),
                    Message = "This company file was created by Argo Books {0}. You are running Argo Books {1}. Please update to Argo Books {0} or later to open it.".TranslateFormat(ex.FileVersion, ex.AppVersion),
                    PrimaryButtonText = "Update Now".Translate(),
                    SecondaryButtonText = null,
                    CancelButtonText = "Not Now".Translate()
                });

                if (result == ConfirmationResult.Primary && _appShellViewModel != null)
                {
                    // Reopened by TryOpenStartupCompanyAsync once the updated app restarts.
                    _fileToOpenAfterUpdate = filePath;
                    _appShellViewModel.CheckForUpdateModalViewModel.OpenAndUpdateCommand.Execute(null);
                }
            }
        }
        catch (CompanyAlreadyOpenException)
        {
            // Expected, recoverable: the company is open in another running instance. Show a
            // friendly notice (neutral dialog, not the red error box) and leave it in recents.
            _isOpeningCompany = false;
            _mainWindowViewModel.HideLoading();
            CancelCompanyOpenTiming();
            passwordModal.Close();
            await ShowCompanyAlreadyOpenAsync();
        }
        catch (Exception ex)
        {
            _isOpeningCompany = false;
            _mainWindowViewModel.HideLoading();
            CancelCompanyOpenTiming();
            passwordModal.Close();
            ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to open company file");
            await ShowErrorDialogAsync("Error".Translate(), "Failed to open file: {0}".TranslateFormat(ErrorText.For(ex)));
        }
        return false;
    }

    /// <summary>
    /// Waits for the user to answer the password prompt again after a wrong password.
    /// </summary>
    private static async Task<string?> WaitForRetryPasswordAsync(string filePath)
    {
        _awaitingOpenPassword = true;
        try
        {
            return await PasswordFromPromptAnswerAsync(await _appShellViewModel!.PasswordPromptModalViewModel.WaitForPasswordAsync(), filePath);
        }
        finally
        {
            _awaitingOpenPassword = false;
        }
    }

    /// <summary>
    /// Shows the friendly "this company is already open in another window" notice, as information
    /// rather than an error since it's an expected, recoverable situation.
    /// </summary>
    private static Task ShowCompanyAlreadyOpenAsync() =>
        ShowInfoDialogAsync(
            "Already Open".Translate(),
            "This company is already open in another window. Close it there first, then try again.".Translate());

    /// <summary>
    /// Retries opening a company file with a specific password.
    /// </summary>
    private static async Task<bool> OpenCompanyWithPasswordRetryAsync(string filePath, string password, string source)
    {
        if (CompanyManager == null || _mainWindowViewModel == null || _appShellViewModel == null)
            return false;

        var passwordModal = _appShellViewModel.PasswordPromptModalViewModel;

        _isOpeningCompany = true;
        _mainWindowViewModel.ShowLoading("Opening company...".Translate());
        StartFileOpenTiming(filePath, source);

        try
        {
            var success = await CompanyManager.OpenCompanyAsync(filePath, password);
            _isOpeningCompany = false;
            if (success)
            {
                passwordModal.Close();
                await LoadRecentCompaniesAsync();
                return true;
            }
            else
            {
                _mainWindowViewModel.HideLoading();
                CancelCompanyOpenTiming();
                return false;
            }
        }
        catch (CompanyPasswordException)
        {
            // Wrong password again - show error and retry
            _isOpeningCompany = false;
            _mainWindowViewModel.HideLoading();
            CancelCompanyOpenTiming();

            passwordModal.ShowError("Invalid password. Please try again.".Translate());

            // Wait for the user to retry
            var newPassword = await WaitForRetryPasswordAsync(filePath);

            if (string.IsNullOrEmpty(newPassword))
            {
                // User cancelled
                passwordModal.Close();
                return false;
            }

            // Close the modal and retry recursively
            passwordModal.Close();
            return await OpenCompanyWithPasswordRetryAsync(filePath, newPassword, source);
        }
        catch (CompanyAlreadyOpenException)
        {
            _isOpeningCompany = false;
            _mainWindowViewModel.HideLoading();
            CancelCompanyOpenTiming();
            passwordModal.Close();
            await ShowCompanyAlreadyOpenAsync();
            return false;
        }
        catch (Exception ex)
        {
            _isOpeningCompany = false;
            _mainWindowViewModel.HideLoading();
            CancelCompanyOpenTiming();
            passwordModal.Close();
            ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to open company file with password");
            await ShowErrorDialogAsync("Error".Translate(), "Failed to open file: {0}".TranslateFormat(ErrorText.For(ex)));
            return false;
        }
    }

    /// <summary>
    /// Opens the save dialog for Save As.
    /// </summary>
    /// <returns>True if the file was saved successfully, false if cancelled or failed.</returns>
    private static async Task<bool> SaveCompanyAsDialogAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var suggestedName = CompanyManager?.CurrentCompanyName ?? "Company";

        // For sample company, suggest a copy name but don't show warning
        // (user already chose Save As, so they intend to create a copy)
        if (CompanyManager?.IsSampleCompany == true)
        {
            suggestedName += " (copy)";
        }

        var file = await ShowSaveFileDialogAsync(desktop, suggestedName);
        if (file == null) return false;

        var filePath = file.Path.LocalPath;

        while (true)
        {
            try
            {
                // Suppress the default CompanySaved feedback, we show our own with forceSaved
                _suppressSavedFeedback = true;
                var oldFilePath = CompanyManager!.CurrentFilePath;
                await CompanyManager.SaveCompanyAsAsync(filePath);
                if (oldFilePath != null && CompanyManager.CurrentFilePath is { } newFilePath)
                {
                    MoveBiometricPassword(oldFilePath, newFilePath, keepOld: true);
                    if (SettingsService != null)
                    {
                        SettingsService.CarryCompanySettings(oldFilePath, newFilePath, keepOld: true);
                        _ = SettingsService.SaveGlobalSettingsAsync();
                    }
                }
                ChartSettingsService.Instance.FollowCompanyTo(CompanyManager.CurrentFilePath);

                // Refresh UI with the (possibly updated) company name
                var newName = CompanyManager.CurrentCompanyName ?? "Company";
                RefreshCompanyUi(newName);

                // Not in RefreshCompanyUi: its other callers are renames, where this would
                // bring a dismissed banner back.
                SyncSampleCompanyState();

                _appShellViewModel!.HeaderViewModel.ShowSavedFeedback(forceSaved: true);

                await LoadRecentCompaniesAsync();
                return true;
            }
            catch (Exception ex) when (FileAccessHelper.IsLikelySecurityBlock(ex))
            {
                _suppressSavedFeedback = false;
                ErrorLogger?.LogWarning("Save As blocked, offered retry or another folder",
                    "SaveAs", ErrorCategory.FileSystem, ex.GetType().Name);
                switch (await ShowSaveBlockedDialogAsync(filePath))
                {
                    case SaveBlockedChoice.Retry:
                        continue;
                    case SaveBlockedChoice.SaveElsewhere:
                        var newFile = await ShowSaveFileDialogAsync(desktop, suggestedName);
                        if (newFile == null) return false;
                        filePath = newFile.Path.LocalPath;
                        continue;
                    default:
                        return false;
                }
            }
            catch (Exception ex)
            {
                _suppressSavedFeedback = false;
                ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to save company as new file");
                await ShowErrorDialogAsync("Error".Translate(), GetFriendlySaveErrorMessage(ex));
                return false;
            }
        }
    }

    /// <summary>
    /// Turns a save/file exception into a message a non-technical user can act on.
    /// Windows surfaces cryptic text like "A device which does not exist was specified"
    /// when the company file's drive is unplugged (USB/external) or a mapped/network
    /// drive disconnects; this explains what happened and how to recover instead of
    /// showing the raw OS error. Unknown failures fall back to the original message.
    /// </summary>
    private static string GetFriendlySaveErrorMessage(Exception ex) =>
        KnownSaveErrorMessage(ex) ?? "Failed to save: {0}".TranslateFormat(ErrorText.For(ex));

    /// <summary>The plain explanation of a save that failed for a reason on the user's computer, or null for any other failure.</summary>
    internal static string? KnownSaveErrorMessage(Exception ex)
    {
        // Win32 errors wrapped as HRESULTs: 0x80070015 means the drive is present but not ready, and 0x80070037 means the volume is gone.
        const int errorNotReady = unchecked((int)0x80070015);
        const int errorDevNotExist = unchecked((int)0x80070037);

        var driveUnavailable =
            ex is DriveNotFoundException ||
            ex is DirectoryNotFoundException ||
            (ex is IOException && (ex.HResult == errorNotReady || ex.HResult == errorDevNotExist));

        if (driveUnavailable)
        {
            return ("The drive where this company file is stored is no longer available. "
                + "This usually happens when a USB or external drive is unplugged, or a network drive disconnects. "
                + "Reconnect the drive and try again, or use \"Save As\" to save the file somewhere else "
                + "(such as your main drive). Your work is still open, so nothing has been lost yet.").Translate();
        }

        if (EnvironmentFailure.Classify(ex) is { Code: "DiskFull" })
        {
            return ("Your computer's drive is full, so the company file couldn't be saved. "
                + "Your work is still open. Free up some space, then save again, "
                + "or use \"Save As\" to save the file to another drive.").Translate();
        }

        if (ex is UnauthorizedAccessException)
        {
            return ("Argo Books does not have permission to save to this location. "
                + "Use \"Save As\" to save the file to a folder you own, such as your Documents folder.").Translate();
        }

        return null;
    }

    /// <summary>
    /// Public entry point for SaveAs dialog, callable from MainWindow.
    /// </summary>
    /// <returns>True if the file was saved successfully, false if cancelled or failed.</returns>
    public static async Task<bool> SaveCompanyAsFromWindowAsync()
    {
        if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return false;

        return await SaveCompanyAsDialogAsync(desktop);
    }

    private enum SaveBlockedChoice { Retry, SaveElsewhere, Cancel }

    /// <summary>
    /// Saves the open company, and if the save is blocked by antivirus / Windows
    /// ransomware protection (or a file lock), shows a clear message offering Retry,
    /// Save to a different folder, or Cancel, instead of a raw "access denied".
    /// Non-security failures propagate to the caller's existing handling.
    /// </summary>
    /// <returns>True if the company was saved, false if the user cancelled.</returns>
    public static async Task<bool> SaveCompanyWithSecurityGuidanceAsync()
    {
        if (CompanyManager == null)
            return false;

        while (true)
        {
            try
            {
                await CompanyManager.SaveCompanyAsync(kind: "manual");
                return true;
            }
            catch (Exception ex) when (FileAccessHelper.IsLikelySecurityBlock(ex))
            {
                ErrorLogger?.LogWarning("Company save blocked, offered retry or another folder",
                    "Save", ErrorCategory.FileSystem, ex.GetType().Name);
                switch (await ShowSaveBlockedDialogAsync(CompanyManager.CurrentFilePath))
                {
                    case SaveBlockedChoice.Retry:
                        continue;
                    case SaveBlockedChoice.SaveElsewhere:
                        return await SaveCompanyAsFromWindowAsync();
                    default:
                        return false;
                }
            }
        }
    }

    /// <summary>
    /// Shows the "save blocked by security software" dialog and maps the button choice.
    /// </summary>
    private static async Task<SaveBlockedChoice> ShowSaveBlockedDialogAsync(string? targetPath)
    {
        if (ConfirmationDialog is { } dialog)
        {
            var folder = string.IsNullOrEmpty(targetPath)
                ? "the selected folder".Translate()
                : (Path.GetDirectoryName(targetPath) ?? targetPath);

            var message = ("Your antivirus or Windows ransomware protection may have blocked saving to:\n\n{0}\n\n" +
                           "You can retry, save to a different folder, or allow Argo Books in your security software " +
                           "(for example: Windows Security → Virus & threat protection → Ransomware protection → Allow an app).")
                .TranslateFormat(folder);

            var result = await dialog.ShowAsync(new ConfirmationDialogOptions
            {
                Icon = DialogIcon.Warning,
                Title = "Couldn't save your company file".Translate(),
                Message = message,
                PrimaryButtonText = "Retry".Translate(),
                SecondaryButtonText = "Save to a different folder…".Translate(),
                CancelButtonText = "Cancel".Translate(),
                CloseOnBackdropClick = false
            });

            return result switch
            {
                ConfirmationResult.Primary => SaveBlockedChoice.Retry,
                ConfirmationResult.Secondary => SaveBlockedChoice.SaveElsewhere,
                _ => SaveBlockedChoice.Cancel
            };
        }

        return SaveBlockedChoice.Cancel;
    }

    /// <summary>
    /// Shows a save file dialog.
    /// </summary>
    private static async Task<IStorageFile?> ShowSaveFileDialogAsync(IClassicDesktopStyleApplicationLifetime desktop, string suggestedFileName)
    {
        return await desktop.MainWindow!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Company".Translate(),
            SuggestedFileName = CompanyManager.ToCompanyFileNameWithExtension(suggestedFileName),
            DefaultExtension = FileFormatConstants.CompanyFileExtension.TrimStart('.'),
            FileTypeChoices =
            [
                Utilities.FilePickerTypes.CompanyFileType
            ]
        });
    }

    /// <summary>
    /// Loads recent companies into the UI.
    /// </summary>
    private static async Task LoadRecentCompaniesAsync()
    {
        if (CompanyManager == null || _appShellViewModel == null || SettingsService == null)
            return;

        try
        {
            var recentCompanies = await CompanyManager.GetRecentCompaniesAsync();

            // Use logo thumbnail from footer (instant, no decompression needed)
            var logos = recentCompanies.Take(10).ToDictionary(c => c.FilePath, c =>
            {
                byte[]? logoBytes = null;
                if (c.LogoThumbnail != null)
                {
                    try { logoBytes = Convert.FromBase64String(c.LogoThumbnail); }
                    catch { /* corrupted thumbnail, skip */ }
                }
                return LoadBitmapFromBytes(logoBytes);
            });

            // Update file menu
            _appShellViewModel.FileMenuPanelViewModel.RecentCompanies.Clear();
            foreach (var company in recentCompanies.Take(10))
            {
                _appShellViewModel.FileMenuPanelViewModel.RecentCompanies.Add(new RecentCompanyItem
                {
                    Name = company.CompanyName,
                    FilePath = company.FilePath,
                    LastOpened = company.LastSavedLocal,
                    Icon = company.IsEncrypted ? "Lock" : "Building",
                    Logo = logos[company.FilePath]
                });
            }

            // Update company switcher
            _appShellViewModel.CompanySwitcherPanelViewModel.SetRecentCompanies(recentCompanies.Take(5).Select(company => new CompanyItem
            {
                Name = company.CompanyName,
                FilePath = company.FilePath,
                LastOpened = company.LastSavedLocal,
                Logo = logos[company.FilePath]
            }));

            // Update welcome screen
            if (_welcomeScreenViewModel != null)
            {
                _welcomeScreenViewModel.RecentCompanies.Clear();

                var companiesForWelcome = recentCompanies.Take(10).ToList();

                foreach (var company in companiesForWelcome)
                {
                    _welcomeScreenViewModel.RecentCompanies.Add(new RecentCompanyItem
                    {
                        Name = company.CompanyName,
                        FilePath = company.FilePath,
                        LastOpened = company.LastSavedLocal,
                        Icon = company.IsEncrypted ? "Lock" : "Building",
                        Logo = logos[company.FilePath]
                    });
                }
                _welcomeScreenViewModel.HasRecentCompanies = _welcomeScreenViewModel.RecentCompanies.Count > 0;
                _welcomeScreenViewModel.IsRecentCompaniesLoaded = true;
            }

            // Set up file watchers to detect when recent company files are deleted
            SetupRecentCompanyFileWatchers(recentCompanies.Select(c => c.FilePath).ToList());
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogWarning($"Failed to load recent companies: {ex.Message}", "RecentCompanies");
            // Mark as loaded even on error to prevent indefinite hidden state
            if (_welcomeScreenViewModel != null)
                _welcomeScreenViewModel.IsRecentCompaniesLoaded = true;
        }
    }

    /// <summary>
    /// Sets up file system watchers to detect when recent company files are deleted.
    /// </summary>
    private static void SetupRecentCompanyFileWatchers(List<string> filePaths)
    {
        // Dispose existing watchers
        foreach (var watcher in RecentCompanyWatchers.Values)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
        RecentCompanyWatchers.Clear();

        // Group files by directory to minimize number of watchers
        var directories = filePaths
            .Select(Path.GetDirectoryName)
            .Where(d => !string.IsNullOrEmpty(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var directory in directories)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                continue;

            try
            {
                var watcher = new FileSystemWatcher(directory)
                {
                    Filter = "*" + FileFormatConstants.CompanyFileExtension,
                    NotifyFilter = NotifyFilters.FileName,
                    EnableRaisingEvents = true
                };

                watcher.Deleted += OnRecentCompanyFileDeleted;
                watcher.Renamed += OnRecentCompanyFileRenamed;

                RecentCompanyWatchers[directory] = watcher;
            }
            catch (Exception ex)
            {
                ErrorLogger?.LogWarning($"Failed to create file watcher for {directory}: {ex.Message}", "FileWatcher");
            }
        }
    }

    /// <summary>
    /// Handles when a recent company file is deleted from the file system.
    /// </summary>
    private static void OnRecentCompanyFileDeleted(object sender, FileSystemEventArgs e) =>
        _ = RemoveRecentCompanyIfGoneAsync(e.FullPath);

    /// <summary>
    /// Handles when a recent company file is renamed (which also removes it from our tracked list).
    /// </summary>
    private static void OnRecentCompanyFileRenamed(object sender, RenamedEventArgs e) =>
        _ = RemoveRecentCompanyIfGoneAsync(e.OldFullPath);

    // Every save swaps a new file onto the company's path, which the watcher reports as the file being renamed or deleted.
    private static async Task RemoveRecentCompanyIfGoneAsync(string filePath)
    {
        try
        {
            if (await AtomicFile.StaysGoneAsync(filePath))
                Avalonia.Threading.Dispatcher.UIThread.Post(() => RemoveRecentCompanyFromUi(filePath));
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogWarning($"Failed to check a recent company file: {ex.Message}", "FileWatcher");
        }
    }

    /// <summary>
    /// Removes a company from all recent company UI lists and persists the change.
    /// </summary>
    private static void RemoveRecentCompanyFromUi(string filePath)
    {
        if (_appShellViewModel == null || SettingsService == null)
            return;

        // Remove from file menu
        var fileMenuItem = _appShellViewModel.FileMenuPanelViewModel.RecentCompanies
            .FirstOrDefault(c => string.Equals(c.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
        if (fileMenuItem != null)
            _appShellViewModel.FileMenuPanelViewModel.RecentCompanies.Remove(fileMenuItem);

        // Remove from company switcher
        var switcherItem = _appShellViewModel.CompanySwitcherPanelViewModel.RecentCompanies
            .FirstOrDefault(c => string.Equals(c.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
        if (switcherItem != null)
            _appShellViewModel.CompanySwitcherPanelViewModel.RecentCompanies.Remove(switcherItem);

        // Remove from welcome screen
        if (_welcomeScreenViewModel != null)
        {
            var welcomeItem = _welcomeScreenViewModel.RecentCompanies
                .FirstOrDefault(c => string.Equals(c.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
            if (welcomeItem != null)
            {
                _welcomeScreenViewModel.RecentCompanies.Remove(welcomeItem);
                _welcomeScreenViewModel.HasRecentCompanies = _welcomeScreenViewModel.RecentCompanies.Count > 0;
            }
        }

        // Persist the removal to settings
        SettingsService.RemoveRecentCompany(filePath);
        _ = SettingsService.SaveGlobalSettingsAsync();
    }

    /// <summary>
    /// Asks whether to save unsaved changes.
    /// </summary>
    /// <returns>The user's choice.</returns>
    private static Task<UnsavedChangesResult> ShowUnsavedChangesDialogAsync() =>
        UnsavedChangesDialog?.ShowAsync(
            "Unsaved Changes".Translate(),
            "You have unsaved changes. Would you like to save them before closing?".Translate())
        ?? Task.FromResult(UnsavedChangesResult.Cancel);

    /// <summary>
    /// Registers all available pages with the navigation service.
    /// </summary>
    private static void RegisterPages(NavigationService navigationService)
    {
        _welcomeScreenViewModel = new WelcomeScreenViewModel();
        navigationService.RegisterPage("Welcome", _ => new WelcomeScreen { DataContext = _welcomeScreenViewModel });

        // Main Section
        navigationService.RegisterPage("Dashboard", _ =>
        {
            if (_dashboardPageViewModel == null)
            {
                _dashboardPageViewModel = new DashboardPageViewModel();
                _dashboardPageViewModel.GoogleSheetsExportStatusChanged += async (_, args) =>
                {
                    if (args.IsExporting)
                    {
                        _mainWindowViewModel?.ShowLoading(
                            "Exporting to Google Sheets...".Translate(),
                            cts: args.CancellationTokenSource);
                    }
                    else if (args.IsSuccess)
                    {
                        _mainWindowViewModel?.HideLoading();
                        // No notification - the browser opens automatically
                    }
                    else if (!string.IsNullOrEmpty(args.ErrorMessage))
                    {
                        _mainWindowViewModel?.HideLoading();
                        if (ConnectivityMessage.IsConnectivityMessage(args.ErrorMessage))
                            await ShowConnectivityErrorAsync(args.ErrorMessage);
                        else
                            await ShowErrorDialogAsync("Export Failed".Translate(), args.ErrorMessage);
                    }
                    else
                    {
                        // Cancelled or no error message
                        _mainWindowViewModel?.HideLoading();
                    }
                };
            }
            _dashboardPageViewModel.HasPremium = _appShellViewModel?.SidebarViewModel.HasPremium ?? false;
            if (CompanyManager?.IsCompanyOpen == true)
            {
                _dashboardPageViewModel.Initialize(CompanyManager);
            }
            return new DashboardPage { DataContext = _dashboardPageViewModel };
        });
        navigationService.RegisterPage("Analytics", _ =>
        {
            _analyticsPageViewModel ??= new AnalyticsPageViewModel();
            if (CompanyManager?.IsCompanyOpen == true)
            {
                _analyticsPageViewModel.Initialize(CompanyManager);
            }
            return new AnalyticsPage { DataContext = _analyticsPageViewModel };
        });
        navigationService.RegisterPage("Insights", _ =>
        {
            _insightsPageViewModel ??= new InsightsPageViewModel();
            _insightsPageViewModel.HasPremium = _appShellViewModel?.SidebarViewModel.HasTrialFeatures ?? false;
            return new InsightsPage { DataContext = _insightsPageViewModel };
        });
        navigationService.RegisterPage("Reports", param =>
        {
            _reportsPageViewModel ??= new ReportsPageViewModel();
            if (param is ReportTemplateRequest request)
                _reportsPageViewModel.SelectTemplateCommand.Execute(request.TemplateName);
            return new ReportsPage { DataContext = _reportsPageViewModel };
        });

        // Transactions Section
        navigationService.RegisterPage("Revenue", param =>
        {
            _revenuePageViewModel ??= new RevenuePageViewModel();
            _revenuePageViewModel.HasPremium = _appShellViewModel?.SidebarViewModel.HasPremium ?? false;
            _revenuePageViewModel.HighlightTransactionId = null;
            if (param is TransactionNavigationParameter navParam)
            {
                _revenuePageViewModel.HighlightTransactionId = navParam.TransactionId;
                _revenuePageViewModel.ApplyHighlight();
            }
            return new RevenuePage { DataContext = _revenuePageViewModel };
        });
        navigationService.RegisterPage("Expenses", param =>
        {
            _expensesPageViewModel ??= new ExpensesPageViewModel();
            _expensesPageViewModel.HasPremium = _appShellViewModel?.SidebarViewModel.HasPremium ?? false;
            _expensesPageViewModel.HighlightTransactionId = null;
            if (param is TransactionNavigationParameter navParam)
            {
                _expensesPageViewModel.HighlightTransactionId = navParam.TransactionId;
                _expensesPageViewModel.ApplyHighlight();
            }
            return new ExpensesPage { DataContext = _expensesPageViewModel };
        });
        navigationService.RegisterPage("OwnerMoney", param =>
        {
            _ownerMoneyPageViewModel ??= new OwnerMoneyPageViewModel(_appShellViewModel?.OwnerMoneyModalsViewModel);
            _ownerMoneyPageViewModel.HighlightTransactionId = null;
            if (param is TransactionNavigationParameter navParam)
            {
                _ownerMoneyPageViewModel.HighlightTransactionId = navParam.TransactionId;
                _ownerMoneyPageViewModel.ApplyHighlight();
            }
            return new OwnerMoneyPage { DataContext = _ownerMoneyPageViewModel };
        });
        navigationService.RegisterPage("Loans", param =>
        {
            _loansPageViewModel ??= new LoansPageViewModel(_appShellViewModel?.LoanModalsViewModel);
            _loansPageViewModel.HighlightTransactionId = null;
            if (param is TransactionNavigationParameter navParam)
            {
                _loansPageViewModel.HighlightTransactionId = navParam.TransactionId;
                _loansPageViewModel.ApplyHighlight();
            }
            return new LoansPage { DataContext = _loansPageViewModel };
        });
        navigationService.RegisterPage("Mileage", param =>
        {
            _mileagePageViewModel ??= new MileagePageViewModel(_appShellViewModel?.MileageModalsViewModel, _appShellViewModel?.CarModalsViewModel,
                _appShellViewModel?.MileagePayBackViewModel);
            _mileagePageViewModel.Open(param as int?);
            return new MileagePage { DataContext = _mileagePageViewModel };
        });
        navigationService.RegisterPage(PageNames.RoyaltyRollUp, _ =>
        {
            _royaltyRollUpPageViewModel ??= new RoyaltyRollUpPageViewModel(_appShellViewModel?.FranchiseHub);
            _royaltyRollUpPageViewModel.Open();
            return new RoyaltyRollUpPage { DataContext = _royaltyRollUpPageViewModel };
        });
        navigationService.RegisterPage(PageNames.Franchisees, _ =>
        {
            _franchiseesPageViewModel ??= new FranchiseesPageViewModel(_appShellViewModel?.FranchiseHub);
            _franchiseesPageViewModel.Load();
            return new FranchiseesPage { DataContext = _franchiseesPageViewModel };
        });
        navigationService.RegisterPage(PageNames.Royalties, _ =>
        {
            _royaltiesPageViewModel ??= new RoyaltiesPageViewModel(_appShellViewModel?.FranchiseHub);
            _royaltiesPageViewModel.Load();
            return new RoyaltiesPage { DataContext = _royaltiesPageViewModel };
        });
        navigationService.RegisterPage(PageNames.Funds, _ =>
        {
            _fundsPageViewModel ??= new FundsPageViewModel(_appShellViewModel?.NonprofitHub);
            _fundsPageViewModel.Load();
            return new FundsPage { DataContext = _fundsPageViewModel };
        });
        navigationService.RegisterPage(PageNames.Grants, _ =>
        {
            _grantsPageViewModel ??= new GrantsPageViewModel(_appShellViewModel?.NonprofitHub);
            _grantsPageViewModel.Load();
            return new GrantsPage { DataContext = _grantsPageViewModel };
        });
        navigationService.RegisterPage(PageNames.DonationReceipts, _ =>
        {
            _donationReceiptsPageViewModel ??= new DonationReceiptsPageViewModel(_appShellViewModel?.NonprofitHub);
            _donationReceiptsPageViewModel.Load();
            return new DonationReceiptsPage { DataContext = _donationReceiptsPageViewModel };
        });
        navigationService.RegisterPage(PageNames.GiftAid, _ =>
        {
            _giftAidPageViewModel ??= new GiftAidPageViewModel(_appShellViewModel?.NonprofitHub);
            _giftAidPageViewModel.Load();
            return new GiftAidPage { DataContext = _giftAidPageViewModel };
        });
        navigationService.RegisterPage("Quotes", param =>
        {
            _quotesPageViewModel ??= new QuotesPageViewModel();
            _quotesPageViewModel.HighlightTransactionId = null;
            // Cached across navigations, so re-read CompanyData on arrival.
            _quotesPageViewModel.RefreshQuotesCommand.Execute(null);
            if (param is TransactionNavigationParameter navParam)
            {
                _quotesPageViewModel.HighlightTransactionId = navParam.TransactionId;
                _quotesPageViewModel.ApplyHighlight();
            }

            // Pull the answers customers gave while the app was elsewhere.
            _ = AutoSyncPortalPaymentsAsync();
            return new QuotesPage { DataContext = _quotesPageViewModel };
        });
        navigationService.RegisterPage("Invoices", param =>
        {
            if (_invoicesPageViewModel == null)
            {
                _invoicesPageViewModel = new InvoicesPageViewModel();
                _invoicesPageViewModel.UpgradeRequested += (_, _) => _appShellViewModel!.UpgradeModalViewModel.OpenCommand.Execute(null);
            }
            _invoicesPageViewModel.HasPremium = _appShellViewModel!.SidebarViewModel.HasPremium;
            _invoicesPageViewModel.HighlightTransactionId = null;
            if (param is Dictionary<string, object?> dict
                && dict.TryGetValue("selectedTabIndex", out var tabIndex) && tabIndex is int index)
            {
                _invoicesPageViewModel.SelectedTabIndex = index;
            }

            // Cached across navigations, so re-read CompanyData on arrival.
            _invoicesPageViewModel.RefreshInvoicesCommand.Execute(null);

            // After the refresh: ApplyHighlight clears the id as it re-filters, so refreshing
            // afterwards would drop the highlight.
            if (param is TransactionNavigationParameter navParam)
            {
                _invoicesPageViewModel.HighlightTransactionId = navParam.TransactionId;
                _invoicesPageViewModel.ApplyHighlight();
            }

            _ = AutoSyncPortalPaymentsAsync();
            return new InvoicesPage { DataContext = _invoicesPageViewModel };
        });
        // Inventory Section
        navigationService.RegisterPage("Products", param =>
        {
            if (_productsPageViewModel == null)
            {
                _productsPageViewModel = new ProductsPageViewModel();
            }
            _productsPageViewModel.HighlightTransactionId = null;
            if (param is TransactionNavigationParameter navParam)
            {
                _productsPageViewModel.HighlightTransactionId = navParam.TransactionId;
                _productsPageViewModel.ApplyHighlight();
            }
            else if (param is Dictionary<string, object?> dict)
            {
                if (dict.TryGetValue("selectedTabIndex", out var tabIndex) && tabIndex is int index)
                {
                    _productsPageViewModel.SelectedTabIndex = index;
                }
            }
            return new ProductsPage { DataContext = _productsPageViewModel };
        });
        navigationService.RegisterPage("StockLevels", param =>
        {
            _stockLevelsPageViewModel ??= new StockLevelsPageViewModel();
            _stockLevelsPageViewModel.HighlightTransactionId = null;
            if (param is TransactionNavigationParameter navParam)
            {
                _stockLevelsPageViewModel.HighlightTransactionId = navParam.TransactionId;
                _stockLevelsPageViewModel.ApplyHighlight();
            }
            return new StockLevelsPage { DataContext = _stockLevelsPageViewModel };
        });
        navigationService.RegisterPage("Locations", param =>
        {
            _locationsPageViewModel ??= new LocationsPageViewModel();
            if (param is Dictionary<string, object?> dict && dict.TryGetValue("openAddModal", out var openAdd) && openAdd is true)
            {
                LocationsModalsViewModel?.OpenAddModal();
            }
            return new LocationsPage { DataContext = _locationsPageViewModel };
        });
        navigationService.RegisterPage("StockAdjustments", _ => new StockAdjustmentsPage { DataContext = _stockAdjustmentsPageViewModel ??= new StockAdjustmentsPageViewModel() });
        navigationService.RegisterPage("BankMatching", _ =>
        {
            if (_bankMatchingPageViewModel == null)
            {
                _bankMatchingPageViewModel = new BankMatchingPageViewModel();
                _bankMatchingPageViewModel.ImportRequested += async (_, _) => await PerformBankImportAsync();
            }
            return new BankMatchingPage { DataContext = _bankMatchingPageViewModel };
        });
        navigationService.RegisterPage("PurchaseOrders", param =>
        {
            _purchaseOrdersPageViewModel ??= new PurchaseOrdersPageViewModel();
            _purchaseOrdersPageViewModel.HighlightTransactionId = null;
            if (param is TransactionNavigationParameter navParam)
            {
                _purchaseOrdersPageViewModel.HighlightTransactionId = navParam.TransactionId;
                _purchaseOrdersPageViewModel.ApplyHighlight();
            }
            return new PurchaseOrdersPage { DataContext = _purchaseOrdersPageViewModel };
        });
        navigationService.RegisterPage("Categories", param =>
        {
            _categoriesPageViewModel ??= new CategoriesPageViewModel();
            if (param is Dictionary<string, object?> dict)
            {
                if (dict.TryGetValue("selectedTabIndex", out var tabIndex) && tabIndex is int index)
                {
                    _categoriesPageViewModel.SelectedTabIndex = index;
                }
            }
            return new CategoriesPage { DataContext = _categoriesPageViewModel };
        });

        // The sidebar lists each side separately, but both are one page and one view model,
        // so these registrations only preset the tab.
        navigationService.RegisterPage("ExpenseCategories", _ => CategoriesPageForTab(0));
        navigationService.RegisterPage("RevenueCategories", _ => CategoriesPageForTab(1));
        navigationService.RegisterPage("ExpenseProducts", _ => ProductsPageForTab(0));
        navigationService.RegisterPage("RevenueProducts", _ => ProductsPageForTab(1));

        CategoriesPage CategoriesPageForTab(int tabIndex)
        {
            _categoriesPageViewModel ??= new CategoriesPageViewModel();
            _categoriesPageViewModel.SelectedTabIndex = tabIndex;
            return new CategoriesPage { DataContext = _categoriesPageViewModel };
        }

        ProductsPage ProductsPageForTab(int tabIndex)
        {
            _productsPageViewModel ??= new ProductsPageViewModel();
            _productsPageViewModel.HighlightTransactionId = null;
            _productsPageViewModel.SelectedTabIndex = tabIndex;
            return new ProductsPage { DataContext = _productsPageViewModel };
        }

        // Payroll Section
        navigationService.RegisterPage("Employees", _ =>
        {
            if (_employeesPageViewModel == null)
            {
                _employeesPageViewModel = new EmployeesPageViewModel();
                _employeesPageViewModel.UpgradeRequested += (_, _) => OpenPayrollUpgrade();
            }
            _employeesPageViewModel.HasPayroll = HasPayrollFeatures;
            _employeesPageViewModel.PlanCoversCanadaOnly = PayrollCoversCanadaOnly;
            _employeesPageViewModel.Load();
            return _employeesPageViewModel.Region switch
            {
                Core.Services.Payroll.PayrollRegion.India => new IndiaEmployeesPage { DataContext = _employeesPageViewModel },
                Core.Services.Payroll.PayrollRegion.SouthAfrica => new ZaEmployeesPage { DataContext = _employeesPageViewModel },
                Core.Services.Payroll.PayrollRegion.Singapore => new SgEmployeesPage { DataContext = _employeesPageViewModel },
                Core.Services.Payroll.PayrollRegion.Ireland => new IeEmployeesPage { DataContext = _employeesPageViewModel },
                Core.Services.Payroll.PayrollRegion.Colombia => new CoEmployeesPage { DataContext = _employeesPageViewModel },
                _ => new EmployeesPage { DataContext = _employeesPageViewModel },
            };
        });

        navigationService.RegisterPage("PayRuns", _ =>
        {
            if (_payRunsPageViewModel == null)
            {
                _payRunsPageViewModel = new PayRunsPageViewModel();
                _payRunsPageViewModel.UpgradeRequested += (_, _) => OpenPayrollUpgrade();
            }
            _payRunsPageViewModel.HasPayroll = HasPayrollFeatures;
            _payRunsPageViewModel.PlanCoversCanadaOnly = PayrollCoversCanadaOnly;
            _payRunsPageViewModel.Load();
            return _payRunsPageViewModel.Region switch
            {
                Core.Services.Payroll.PayrollRegion.India => new IndiaPayRunsPage { DataContext = _payRunsPageViewModel },
                Core.Services.Payroll.PayrollRegion.SouthAfrica => new ZaPayRunsPage { DataContext = _payRunsPageViewModel },
                Core.Services.Payroll.PayrollRegion.Singapore => new SgPayRunsPage { DataContext = _payRunsPageViewModel },
                Core.Services.Payroll.PayrollRegion.Ireland => new IePayRunsPage { DataContext = _payRunsPageViewModel },
                Core.Services.Payroll.PayrollRegion.Colombia => new CoPayRunsPage { DataContext = _payRunsPageViewModel },
                _ => new PayRunsPage { DataContext = _payRunsPageViewModel },
            };
        });

        // Contacts Section
        navigationService.RegisterPage("Customers", param =>
        {
            _customersPageViewModel ??= new CustomersPageViewModel();
            _customersPageViewModel.HighlightTransactionId = null;
            if (param is TransactionNavigationParameter navParam)
            {
                _customersPageViewModel.HighlightTransactionId = navParam.TransactionId;
                _customersPageViewModel.ApplyHighlight();
            }
            return new CustomersPage { DataContext = _customersPageViewModel };
        });
        navigationService.RegisterPage("Suppliers", param =>
        {
            _suppliersPageViewModel ??= new SuppliersPageViewModel();
            _suppliersPageViewModel.HighlightTransactionId = null;
            if (param is TransactionNavigationParameter navParam)
            {
                _suppliersPageViewModel.HighlightTransactionId = navParam.TransactionId;
                _suppliersPageViewModel.ApplyHighlight();
            }
            return new SuppliersPage { DataContext = _suppliersPageViewModel };
        });
        navigationService.RegisterPage("Assets", _ => new AssetsPage { DataContext = _assetsPageViewModel ??= new AssetsPageViewModel() });
        navigationService.RegisterPage("SalesTax", _ => GstReturnsPageViewModel.AppliesTo(CompanyManager?.CompanyData)
            ? new GstReturnsPage { DataContext = _gstReturnsPageViewModel ??= new GstReturnsPageViewModel() }
            : SpainReturnsPageViewModel.AppliesTo(CompanyManager?.CompanyData)
                ? new SpainReturnsPage { DataContext = _spainReturnsPageViewModel ??= new SpainReturnsPageViewModel() }
            : SimplesNacionalPageViewModel.AppliesTo(CompanyManager?.CompanyData)
                ? new SimplesNacionalPage { DataContext = _simplesNacionalPageViewModel ??= new SimplesNacionalPageViewModel() }
                : new SalesTaxPage { DataContext = _salesTaxPageViewModel ??= new SalesTaxPageViewModel() });

        // Rentals Section
        navigationService.RegisterPage("RentalInventory", _ => new RentalInventoryPage { DataContext = _rentalInventoryPageViewModel ??= new RentalInventoryPageViewModel() });
        navigationService.RegisterPage("RentalRecords", param =>
        {
            _rentalRecordsPageViewModel ??= new RentalRecordsPageViewModel();

            // An invoice paid elsewhere raises no rental-side event, so the Paid column
            // would otherwise keep the answer it had when the page was built.
            _rentalRecordsPageViewModel.RefreshRecordsCommand.Execute(null);

            _rentalRecordsPageViewModel.HighlightTransactionId = null;
            if (param is TransactionNavigationParameter navParam)
            {
                _rentalRecordsPageViewModel.HighlightTransactionId = navParam.TransactionId;
                _rentalRecordsPageViewModel.ApplyHighlight();
            }
            return new RentalRecordsPage { DataContext = _rentalRecordsPageViewModel };
        });

        // Tracking Section
        navigationService.RegisterPage("Returns", _ => new ReturnsPage { DataContext = _returnsPageViewModel ??= new ReturnsPageViewModel() });
        navigationService.RegisterPage("LostDamaged", _ => new LostDamagedPage { DataContext = _lostDamagedPageViewModel ??= new LostDamagedPageViewModel() });
        navigationService.RegisterPage("Receipts", param =>
        {
            _receiptsPageViewModel ??= new ReceiptsPageViewModel();
            _receiptsPageViewModel.HasPremium = _appShellViewModel?.SidebarViewModel.HasPremium ?? false;
            _ = AutoMobileSyncAsync();
            return new ReceiptsPage { DataContext = _receiptsPageViewModel };
        });

    }

    /// <summary>
    /// Loads a Bitmap from a file path.
    /// </summary>
    private static Bitmap? LoadBitmapFromPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return null;

        try
        {
            return new Bitmap(path);
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogWarning($"Failed to load bitmap from path: {ex.Message}", "BitmapLoader");
            return null;
        }
    }

    private static Bitmap? LoadBitmapFromBytes(byte[]? data)
    {
        if (data == null || data.Length == 0)
            return null;

        try
        {
            using var ms = new MemoryStream(data);
            return new Bitmap(ms);
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogWarning($"Failed to load bitmap from bytes: {ex.Message}", "BitmapLoader");
            return null;
        }
    }

}

/// <summary>
/// Event arguments for plan status changes.
/// </summary>
public class PlanStatusChangedEventArgs(bool hasPremium, bool hasTrialFeatures, bool hasPayrollFeatures, bool canadianPayrollOnly = false) : EventArgs
{
    /// <summary>A Canadian payroll plan in a company whose country it doesn't cover.</summary>
    public bool CanadianPayrollOnly { get; } = canadianPayrollOnly;

    public bool HasPremium { get; } = hasPremium;

    /// <summary>Premium or a running trial: what Insights, payroll, biometric sign-in and the API check. Limits check HasPremium.</summary>
    public bool HasTrialFeatures { get; } = hasTrialFeatures;

    /// <summary>A payroll plan that covers the open company's country, or a running trial.</summary>
    public bool HasPayrollFeatures { get; } = hasPayrollFeatures;
}
