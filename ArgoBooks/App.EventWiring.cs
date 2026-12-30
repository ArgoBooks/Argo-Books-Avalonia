using System.Globalization;
using System.Text.Json;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using ArgoBooks.Helpers;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using ArgoBooks.ViewModels;

namespace ArgoBooks;

/// <summary>
/// Event-wiring for the application, split out of App.axaml.cs to keep that file focused.
/// These are members of the same partial App class; behavior is unchanged.
/// </summary>
public partial class App
{
    // The undo state the running save writes, taken as it starts. Edits made while it is
    // writing come after this point, so they stay unsaved.
    private static IUndoableAction? _saveUndoPoint;

    /// <summary>
    /// Wires up CompanyManager events to update UI.
    /// </summary>
    private static void WireCompanyManagerEvents()
    {
        if (CompanyManager == null || _mainWindowViewModel == null || _appShellViewModel == null)
            return;

        // Sync event log to CompanyData before every save (centralized handler)
        CompanyManager.CompanySaving += (_, e) =>
        {
            if (e.IsBackup)
            {
                // A backup is not a save, so edits undone since the last save must still drop from the history at the next one.
                if (EventLogService != null && CompanyManager.CompanyData != null)
                    EventLogService.SyncToCompanyDataForBackup(CompanyManager.CompanyData, UndoRedoManager.UndoHistory);
                return;
            }

            _saveUndoPoint = UndoRedoManager.SavePoint;
            SyncEventLogBeforeSave();
        };

        CompanyManager.CompanyOpened += async (_, args) =>
        {
            // Don't hide the welcome screen yet, keep it visible behind the loading
            // overlay so the user doesn't see the half-initialized dashboard.
            _mainWindowViewModel.CurrentCompanyName = args.CompanyName;
            var logo = LoadBitmapFromPath(CompanyManager.CurrentCompanyLogoPath);
            _appShellViewModel.SetCompanyInfo(args.CompanyName, logo);
            _appShellViewModel.CompanySwitcherPanelViewModel.SetCurrentCompany(args.CompanyName, args.FilePath, logo);
            _appShellViewModel.FileMenuPanelViewModel.SetCurrentCompany(args.FilePath);

            if (args.IsEncrypted)
                ReceiptTempCleanup.MarkProtected();

            // Clear undo/redo history for fresh start with new company
            UndoRedoManager.Clear();

            // Initialize the event log service with persisted events from the company file
            if (EventLogService == null)
            {
                EventLogService = new EventLogService();

                // Wire bidirectional sync between UndoRedoManager and EventLogService
                EventLogService.SetUndoRedoManager(UndoRedoManager);

                // Wire UndoRedoManager to automatically record audit events
                // when any CRUD operation records an undoable action
                UndoRedoManager.ActionRecorded += (_, e) =>
                {
                    EventLogService.RecordFromAction(e.Action);
                };
            }
            if (CompanyManager.CompanyData != null)
            {
                EventLogService.Initialize(CompanyManager.CompanyData.EventLog);

                _appShellViewModel.VersionHistoryModalViewModel.SetEventLogService(EventLogService);
            }

            // Reset unsaved changes state - opening a company starts with no unsaved changes
            _mainWindowViewModel.HasUnsavedChanges = false;
            _appShellViewModel.HeaderViewModel.HasUnsavedChanges = false;

            // Load and apply language setting from company settings
            var companySettings = CompanyManager.CompanyData?.Settings;
            _appShellViewModel.ApplyFeatureVisibility(companySettings);
            if (companySettings != null)
            {
                // Hooked here rather than at the create-company screen so it also covers existing companies, and companies opened on a second machine.
                if (!CompanyManager.IsSampleCompany)
                {
                    _ = TelemetryManager?.TrackCompanyProfileAsync(
                        companySettings.Company.Name,
                        companySettings.Company.BusinessType,
                        companySettings.Company.Industry,
                        companySettings.Company.Country,
                        companySettings.Localization.Currency,
                        companySettings.Localization.Language);

                    var data = CompanyManager.CompanyData;
                    if (data != null)
                    {
                        _ = TelemetryManager?.TrackCompanyScaleAsync(new CompanyScaleCounts(
                            data.Expenses.Count,
                            data.Revenues.Count,
                            data.Invoices.Count,
                            data.Payments.Count,
                            data.Customers.Count,
                            data.Suppliers.Count,
                            data.Products.Count,
                            data.Categories.Count,
                            data.Receipts.Count,
                            data.Employees.Count,
                            data.BankImportSessions.Sum(session => session.Lines.Count)));
                    }
                }

                // The sample is the same file for everyone, so it takes the language the app is already in.
                if (CompanyManager.IsSampleCompany && !string.IsNullOrEmpty(SettingsService?.GlobalSettings.Ui.Language))
                    companySettings.Localization.Language = SettingsService.GlobalSettings.Ui.Language;

                var language = companySettings.Localization.Language;
                if (!string.IsNullOrEmpty(language) && await LanguageService.Instance.SetLanguageAsync(language))
                {
                    // Also update global setting so WelcomeScreen uses same language
                    if (SettingsService != null)
                    {
                        SettingsService.GlobalSettings.Ui.Language = language;
                        await SettingsService.SaveGlobalSettingsAsync();
                    }
                }
            }

            // Load company-specific chart settings (date range, chart type, etc.)
            // before navigating so the dashboard renders with the right range.
            ChartSettingsService.Instance.LoadForCompany(args.FilePath, CompanyManager.IsSampleCompany);

            // This handler is async void, so nothing above it would catch a failure here; it would leave the loading overlay up.
            var sampleShifted = false;
            Exception? samplePrepareError = null;
            if (CompanyManager.IsSampleCompany)
            {
                try
                {
                    sampleShifted = await PrepareSampleCompanyAsync();
                }
                catch (Exception ex)
                {
                    samplePrepareError = ex;
                    ErrorLogger?.LogError(ex, ErrorCategory.Unknown, "Failed to prepare sample company");
                }
            }
            else
            {
                // A company opened after the sample would otherwise keep the sample's banner.
                SyncSampleCompanyState();
            }

            // Load this company's portal API key into the process-level cache (cheap, so any
            // portal-dependent UI has it on first paint; the actual sync is deferred below).
            PortalSettings.ActivateApiKey(CompanyManager.CompanyData?.Settings.PaymentPortal);

            // Navigate to Dashboard when company is opened
            NavigationService?.NavigateTo("Dashboard");

            // Now that the dashboard is ready, hide the welcome screen and loading
            // overlay together so the user never sees a half-initialized dashboard.
            _mainWindowViewModel.OpenCompany(args.CompanyName);
            _mainWindowViewModel.HideLoading();
            ReportCompanyOpenTiming(args);

            // Defer non-visual and network work until after the dashboard has painted, so the company opens as fast as possible.
            Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    // Merge the deferred receipts on the UI thread now that the dashboard has painted, so the rest of the app sees them and any auto-save below writes them back.
                    await CompanyManager.EnsureReceiptsLoadedAsync();

                    // Generate any recurring invoices that came due while the app was closed.
                    // Draft-first and idempotent: each schedule is keyed on its next date, so this
                    // only produces the occurrences actually missed since the last open.
                    // Not for the sample company. Its recurring schedules are time-shifted to look
                    // current on every open, so this generated fresh drafts and announced them
                    // every single time, and worse, called SaveCompanyAsync on a file the app
                    // treats as read-only everywhere else. This is the second notification path;
                    // CheckAndSendNotifications below is gated separately.
                    if (CompanyManager.CompanyData != null && !CompanyManager.IsSampleCompany)
                    {
                        var generatedRecurring = RecurringInvoiceService
                            .GenerateDueInvoices(CompanyManager.CompanyData, DateTime.Today);
                        if (generatedRecurring.Count > 0)
                        {
                            await CompanyManager.SaveCompanyAsync(kind: "recurring");
                            RecurringInvoiceService.RaiseGenerated(generatedRecurring.Count);
                            var recurringCount = generatedRecurring.Count;
                            AddNotification(
                                "Recurring invoices",
                                recurringCount == 1
                                    ? "1 recurring invoice was generated and needs to be sent (Recurring tab)."
                                    : $"{recurringCount} recurring invoices were generated and need to be sent (Recurring tab).",
                                NotificationType.Info,
                                OpenRecurringInvoicesTab);
                        }

                        var generatedTxns = RecurringTransactionService
                            .GenerateDue(CompanyManager.CompanyData, DateTime.Today);
                        if (generatedTxns.Count > 0)
                        {
                            await CompanyManager.SaveCompanyAsync(kind: "recurring");
                            var txnExpenses = generatedTxns.Count(t => t is Core.Models.Transactions.Expense);
                            var txnRevenues = generatedTxns.Count - txnExpenses;
                            RecurringTransactionService.RaiseGenerated(txnExpenses, txnRevenues);
                            _ = TelemetryManager?.TrackFeatureAsync(
                                FeatureName.RecurringTransactionsGenerated, $"{generatedTxns.Count}");
                            AddNotification(
                                "Recurring transactions",
                                generatedTxns.Count == 1
                                    ? "1 recurring transaction was generated and needs review."
                                    : $"{generatedTxns.Count} recurring transactions were generated and need review.",
                                NotificationType.Info);
                        }

                        // Remind about recurring drafts still waiting to be sent: ones generated on an earlier open that the user hasn't sent yet.
                        var pendingRecurringDrafts = CompanyManager.CompanyData.Invoices.Count(
                            i => i.Status == InvoiceStatus.Draft && !string.IsNullOrEmpty(i.RecurringInvoiceId));
                        var awaitingSend = pendingRecurringDrafts - generatedRecurring.Count;
                        if (awaitingSend > 0)
                        {
                            AddNotification(
                                "Recurring invoices",
                                awaitingSend == 1
                                    ? "1 recurring invoice is waiting to be sent."
                                    : $"{awaitingSend} recurring invoices are waiting to be sent.",
                                NotificationType.Warning,
                                OpenRecurringInvoicesTab);
                        }

                        if (BankImportReminder.Coverage(CompanyManager.CompanyData) is { } coverage
                            && BankImportReminder.IsOverdue(coverage, DateTime.Today))
                        {
                            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.BannerShown, "bank_import_reminder");
                            AddNotification(
                                "Bank statements".Translate(),
                                "Imported up to {0}. Time to import the next one.".TranslateFormat(DateFormatService.Format(coverage.UpTo)),
                                NotificationType.Info,
                                () =>
                                {
                                    _ = TelemetryManager?.TrackFeatureAsync(FeatureName.BannerOpened, "bank_import_reminder");
                                    // The same import they used last, since one creates records from the statement and the other checks it against the books.
                                    _ = coverage.FromMatching ? PerformBankImportAsync() : OpenBankStatementImportAsync();
                                });
                        }
                    }

                    // Reconcile and process any pending currency conversions
                    if (PendingConversionService != null && CompanyManager.CompanyData != null)
                    {
                        PendingConversionService.ReconcileWithCompanyData(CompanyManager.CompanyData);
                        await PendingConversionService.ProcessPendingConversionsAsync(CompanyManager.CompanyData);
                    }

                    if (CompanyManager.CompanyData != null)
                        await CurrencyService.WarmCompanyRatesAsync(CompanyManager.CompanyData);

                    // Start periodic timer to process pending conversions when connectivity returns
                    StartPendingConversionTimer();

                    // Check for low stock and overdue invoice notifications
                    CheckAndSendNotifications();

                    // Auto-sync online payments from the portal on company open
                    await AutoSyncPortalPaymentsAsync();

                    ApplyPortalSyncInterval();

                    // Here as well as on the Revenue page, so data a connected app sent while the app was closed is announced without visiting it.
                    await ArgoApiPendingNotice.CheckAsync(CompanyManager.CompanyData, SharedHttpClient);
                    await ShopifyPendingNotice.CheckAsync(CompanyManager.CompanyData, SharedHttpClient);
                }
                catch (Exception ex)
                {
                    ErrorLogger?.LogError(ex, ErrorCategory.Unknown, "Deferred post-open initialization failed");
                }

                // Outside the try above, so a failed step there still brings in what the phone sent; the sync reports its own failures.
                StartMobileSyncTimer();
                await AutoMobileSyncAsync();
            }, Avalonia.Threading.DispatcherPriority.Background);

            if (samplePrepareError != null)
                await ShowErrorDialogAsync("Error".Translate(), "Failed to open sample company: {0}".TranslateFormat(samplePrepareError.Message));
            else if (CompanyManager.IsSampleCompany)
                await FinishOpeningSampleCompanyAsync(sampleShifted);
        };

        CompanyManager.CompanyClosed += async (_, _) =>
        {
            // A window left open would show this company's records over the next one and save its work there.
            _appShellViewModel.CloseCompanyWindows();
            CompanyWindows.Close(ReceiptViewerModal);
            CompanyWindows.Close(ShopifyImportPreview);

            ReceiptTempCleanup.ClearProtected();

            // Clear the portal API key so a new company starts fresh
            PortalSettings.DeactivateApiKey();

            StopPortalSyncTimer();

            _mainWindowViewModel.CloseCompany();
            _appShellViewModel.SetCompanyInfo(null);
            _appShellViewModel.CompanySwitcherPanelViewModel.SetCurrentCompany("");
            _appShellViewModel.FileMenuPanelViewModel.SetCurrentCompany(null);
            if (!_isOpeningCompany && !_isCreatingCompany)
                _mainWindowViewModel.HideLoading();
            _mainWindowViewModel.HasUnsavedChanges = false;
            _appShellViewModel.HeaderViewModel.HasUnsavedChanges = false;

            UndoRedoManager.Clear();
            EventLogService?.Clear();
            _appShellViewModel.HeaderViewModel.ClearNotifications();

            // Stop pending conversion timer when company is closed
            StopPendingConversionTimer();

            // Clear cached page ViewModels to ensure fresh state when opening a new company
            ClearPageCaches();
            InsightsPageViewModel.ClearSampleSnapshot();

            NavigationService?.NavigateTo("Welcome");
            _welcomeScreenViewModel?.InitializeTutorialMode();

            // The global language resets last, because this handler is async void and the close and open handlers interleave when a company is created.
            var globalLanguage = SettingsService?.GlobalSettings.Ui.Language ?? "English";
            await LanguageService.Instance.SetLanguageAsync(globalLanguage);
        };

        CompanyManager.CompanySaved += (_, e) =>
        {
            _ = TelemetryManager?.TrackFeatureAsync(
                FeatureName.CompanySaved, TimingContext(e.Kind, e.IsEncrypted, e.FileSizeBytes), e.ElapsedMs);

            // A password added part way through a session protects the previews from then on.
            if (e.IsEncrypted)
                ReceiptTempCleanup.MarkProtected();

            Action showSaved = () =>
            {
                // The loading overlay is left to whoever showed it. A save before closing keeps it up
                // until the company has closed, and a background save must not drop another flow's.
                if (_suppressSavedFeedback)
                    _suppressSavedFeedback = false;
                else
                    _appShellViewModel.HeaderViewModel.ShowSavedFeedback();

                _mainWindowViewModel.HasUnsavedChanges = false;

                // Mark undo/redo state as saved so IsAtSavedState returns true
                UndoRedoManager.MarkSaved(_saveUndoPoint);

                BackUpAfterSaveIfDue();

                ScheduleShopifySummary();

                ScheduleMobileSyncAfterSave();

                // The UI stays usable while a save writes, and an edit made meanwhile that has no undo
                // entry is not in the file either.
                if (CompanyManager.HasUnsavedChanges)
                {
                    _mainWindowViewModel.HasUnsavedChanges = true;
                    _appShellViewModel.HeaderViewModel.HasUnsavedChanges = true;
                }
            };

            // The save before an update finishes on a background thread while the UI thread waits for it, so the screen is updated by posting to the UI thread.
            if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
                showSaved();
            else
                Avalonia.Threading.Dispatcher.UIThread.Post(showSaved);
        };

        CompanyManager.CompanyDataChanged += (_, _) =>
        {
            _mainWindowViewModel.HasUnsavedChanges = true;
            _appShellViewModel.HeaderViewModel.HasUnsavedChanges = true;
        };

        // A save that renames the file strips the old path from the recent-companies caches but adds the new one only to settings.json, so the caches refresh from disk.
        CompanyManager.CompanyRenamed += async (_, e) =>
        {
            _ = FollowRenamedCompanyFileAsync();
            MoveBiometricPassword(e.OldFilePath, e.NewFilePath);
            RenameBackupCopies(e.OldFilePath, e.NewFilePath);
            if (SettingsService != null)
            {
                SettingsService.CarryCompanySettings(e.OldFilePath, e.NewFilePath, keepOld: false);
                _ = SettingsService.SaveGlobalSettingsAsync();
            }
            ChartSettingsService.Instance.FollowCompanyTo(e.NewFilePath);

            // The menus leave the open company out of their recent lists by its path, which the rename has just changed.
            _appShellViewModel.FileMenuPanelViewModel.SetCurrentCompany(CompanyManager.CurrentFilePath);
            _appShellViewModel.CompanySwitcherPanelViewModel.CurrentCompanyPath = CompanyManager.CurrentFilePath;
            await LoadRecentCompaniesAsync();
        };

        // Use async callback for password requests (allows proper awaiting)
        CompanyManager.PasswordRequestCallback = async (filePath) =>
        {
            // Hide the loading modal before showing password prompt
            _mainWindowViewModel.HideLoading();

            // Get company name and settings from footer if possible
            var footer = await CompanyManager.GetFileInfoAsync(filePath);
            var companyName = footer?.CompanyName ?? Path.GetFileNameWithoutExtension(filePath);

            // Check if biometric login is enabled for this file and available on the system
            var biometricEnabled = footer?.BiometricEnabled == true && !IsSameBiometricFile(filePath, _restoringCompanyPath)
                && await PlanIncludesBiometricLoginAsync();
            var biometricAvailable = false;
            var platformService = PlatformServiceFactory.GetPlatformService();

            if (biometricEnabled)
            {
                biometricAvailable = await platformService.IsBiometricAvailableAsync();
            }

            var password = await PasswordFromPromptAnswerAsync(
                await _appShellViewModel.PasswordPromptModalViewModel.ShowAsync(companyName, filePath, biometricAvailable),
                filePath);

            // Close the password modal and show loading before returning
            if (!string.IsNullOrEmpty(password))
            {
                _appShellViewModel.PasswordPromptModalViewModel.Close();
                _mainWindowViewModel.ShowLoading("Opening company...".Translate());

                // Time spent typing the password is not part of opening the file.
                _companyOpenTiming?.Timer.Restart();
            }

            return password;
        };

        // Wire up biometric login authentication request from password modal
        _appShellViewModel.PasswordPromptModalViewModel.BiometricAuthRequested += async (_, _) =>
        {
            var passwordModal = _appShellViewModel.PasswordPromptModalViewModel;
            var platformService = PlatformServiceFactory.GetPlatformService();

            try
            {
                var success = await platformService.AuthenticateWithBiometricAsync(
                    "Verify your identity to open {0}".TranslateFormat(passwordModal.CompanyName));

                if (success)
                {
                    passwordModal.OnBiometricSuccess();
                }
                else
                {
                    passwordModal.OnBiometricFailed();
                }
            }
            catch
            {
                passwordModal.OnBiometricFailed();
            }
        };
    }

    /// <summary>
    /// Wires up modal save/delete events to update HasUnsavedChanges.
    /// This is separate from WireCompanyManagerEvents because it doesn't depend on CompanyManager.
    /// </summary>
    private static void WireModalChangeEvents()
    {
        if (_mainWindowViewModel == null || _appShellViewModel == null)
            return;

        var mainWindowVm = _mainWindowViewModel;
        var appShellVm = _appShellViewModel;

        void MarkUnsavedChanges(object? sender, EventArgs e)
        {
            mainWindowVm.HasUnsavedChanges = true;
            appShellVm.HeaderViewModel.HasUnsavedChanges = true;
        }

        // Central handler for all modal save/delete events (wired lazily in each getter)
        _appShellViewModel.UnsavedChangesMade += MarkUnsavedChanges;

        // Invoice template designer: BrowseLogoRequested needs desktop file picker access
        // Note: TemplateSaved is already wired to RaiseUnsavedChanges in the lazy getter
        _appShellViewModel.InvoiceTemplateDesignerViewModel.BrowseLogoRequested += async (_, _) =>
            await PickPictureAsync(
                "Select Logo".Translate(),
                "Logo Not Supported".Translate(),
                (path, _) => _appShellViewModel.InvoiceTemplateDesignerViewModel.SetLogoFromFile(path),
                "TemplateLogo");
        _appShellViewModel.InvoiceTemplateDesignerViewModel.BrowseSignatureRequested += async (_, _) =>
            await PickPictureAsync(
                "Select Signature".Translate(),
                "Image Not Supported".Translate(),
                (path, _) => _appShellViewModel.InvoiceTemplateDesignerViewModel.SetSignatureFromFile(path),
                "TemplateSignature");

        // Customer modals: let the user pick an avatar image.
        _appShellViewModel.CustomerModalsViewModel.BrowseAvatarRequested += async (_, _) =>
        {
            await PickPictureAsync(
                "Select Customer Avatar".Translate(),
                "Image Not Supported".Translate(),
                (path, bmp) => _appShellViewModel.CustomerModalsViewModel.SetPendingAvatar(path, bmp),
                "CustomerAvatar");
        };

        // Supplier modals: same pattern as customer.
        _appShellViewModel.SupplierModalsViewModel.BrowseAvatarRequested += async (_, _) =>
        {
            await PickPictureAsync(
                "Select Supplier Avatar".Translate(),
                "Image Not Supported".Translate(),
                (path, bmp) => _appShellViewModel.SupplierModalsViewModel.SetPendingAvatar(path, bmp),
                "SupplierAvatar");
        };
    }

    /// <summary>
    /// Wires up file menu events.
    /// </summary>
    private static void WireFileMenuEvents(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_appShellViewModel == null)
            return;

        var fileMenu = _appShellViewModel.FileMenuPanelViewModel;

        fileMenu.OpenCompanyRequested += async (_, _) =>
        {
            await OpenCompanyFileDialogAsync(desktop);
        };

        fileMenu.SaveRequested += async (_, _) =>
        {
            if (CompanyManager?.IsCompanyOpen == true)
            {
                // Sample company cannot be saved directly - redirect to Save As
                if (CompanyManager.IsSampleCompany)
                {
                    await SaveCompanyAsDialogAsync(desktop);
                    return;
                }

                _appShellViewModel.HeaderViewModel.ShowSavingIndicator = true;
                try
                {
                    // The same path as the header's Save button, so a save blocked by antivirus offers Retry or another folder here too.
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

        fileMenu.SaveAsRequested += async (_, _) =>
        {
            if (CompanyManager?.IsCompanyOpen == true)
            {
                await SaveCompanyAsDialogAsync(desktop);
            }
        };

        fileMenu.CloseCompanyRequested += async (_, _) =>
        {
            if (CompanyManager?.IsCompanyOpen == true && await ConfirmLeavingCompanyAsync())
            {
                try
                {
                    await CompanyManager.CloseCompanyAsync();
                }
                finally
                {
                    _mainWindowViewModel?.HideLoading();
                }
            }
        };

        fileMenu.ShowInFolderRequested += (_, _) =>
        {
            CompanyManager?.ShowInFolder();
        };

        fileMenu.OpenRecentCompanyRequested += async (_, company) =>
        {
            if (string.IsNullOrEmpty(company.FilePath)) return;
            await OpenCompanyWithRetryAsync(company.FilePath, "menu-recent");
        };

        fileMenu.ClearRecentRequested += async (_, _) => await ClearRecentCompaniesAsync();
    }

    // The File menu, the company switcher and the welcome screen each show a copy of the saved list, so all three load it again.
    private static async Task ClearRecentCompaniesAsync()
    {
        if (SettingsService == null) return;
        SettingsService.ClearRecentCompanies();
        await SettingsService.SaveGlobalSettingsAsync();
        await LoadRecentCompaniesAsync();
    }

    /// <summary>
    /// Wires up create company wizard events.
    /// </summary>
    private static void WireCreateCompanyEvents(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_appShellViewModel == null)
            return;

        var createCompany = _appShellViewModel.CreateCompanyViewModel;

        createCompany.CompanyCreated += async (_, args) =>
        {
            var file = await ShowSaveFileDialogAsync(desktop, args.CompanyName);
            // A cancel here leaves the wizard open with everything still typed into it.
            if (file == null) return;
            createCompany.CompleteCreation();

            var filePath = file.Path.LocalPath;

            var companyInfo = new CompanyInfo
            {
                Name = args.CompanyName,
                Industry = args.Industry,
                BusinessType = args.BusinessType,
                Country = args.Country,
                ProvinceState = args.ProvinceState,
                SalesTaxRegistrations = args.SalesTaxRegistrations
            };

            // Keep the loading overlay up across the close-then-open transition inside
            // CreateCompanyAsync so the welcome screen doesn't flash; reset on every exit path.
            _isCreatingCompany = true;
            try
            {
            // Retry loop so a save blocked by security software (antivirus / ransomware
            // protection) can offer Retry / Save to a different folder instead of failing.
            while (true)
            {
                _mainWindowViewModel?.ShowLoading("Creating company...".Translate());
                try
                {
                    await CompanyManager!.CreateCompanyAsync(
                        filePath,
                        args.CompanyName,
                        args.Password,
                        companyInfo,
                        args.DefaultCurrency,
                        args.OpeningBalance,
                        SettingsService?.GlobalSettings.Ui.Language);

                    // The company exists by now, so a logo that can't be added is reported once it is saved rather than failing the whole creation.
                    var logoFailed = false;
                    if (!string.IsNullOrEmpty(args.LogoPath))
                    {
                        try
                        {
                            await CompanyManager.SetCompanyLogoAsync(args.LogoPath);

                            // Refresh sidebar/UI with the newly set logo
                            var logo = LoadBitmapFromPath(CompanyManager.CurrentCompanyLogoPath);
                            _appShellViewModel.SetCompanyInfo(args.CompanyName, logo);
                            _appShellViewModel.CompanySwitcherPanelViewModel.SetCurrentCompany(
                                args.CompanyName, filePath, logo);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            ErrorLogger?.LogWarning($"Could not add the logo to a new company: {ex.GetType().Name}",
                                "CompanyCreate", ErrorCategory.FileSystem, ex.GetType().Name);
                            logoFailed = true;
                        }
                    }

                    _suppressSavedFeedback = true;
                    await CompanyManager.SaveCompanyAsync(kind: "created");

                    await LoadRecentCompaniesAsync();
                    // Here, not on the wizard's button: a cancelled save dialog creates nothing.
                    _ = TelemetryManager?.TrackFeatureAsync(FeatureName.CompanyCreated);
                    _ = OnboardingEmailService.SendAsync(args.Email, args.Country, LanguageService.Instance.CurrentIsoCode, ErrorLogger);

                    if (logoFailed)
                    {
                        await ShowWarningDialogAsync(
                            "Logo Not Added".Translate(),
                            "Your company was created, but the logo couldn't be added. You can add it in Edit Company.".Translate());
                    }
                    return;
                }
                catch (Exception ex) when (FileAccessHelper.IsLikelySecurityBlock(ex))
                {
                    _mainWindowViewModel?.HideLoading();
                    ErrorLogger?.LogWarning("Company create blocked, offered retry or another folder",
                        "CompanyCreate", ErrorCategory.FileSystem, ex.GetType().Name);
                    switch (await ShowSaveBlockedDialogAsync(filePath))
                    {
                        case SaveBlockedChoice.Retry:
                            continue;
                        case SaveBlockedChoice.SaveElsewhere:
                            var newFile = await ShowSaveFileDialogAsync(desktop, args.CompanyName);
                            if (newFile == null) return;
                            filePath = newFile.Path.LocalPath;
                            continue;
                        default:
                            return;
                    }
                }
                catch (Exception ex)
                {
                    _mainWindowViewModel?.HideLoading();
                    ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to create company");
                    await ShowErrorDialogAsync("Error".Translate(), "Failed to create company: {0}".TranslateFormat(ErrorText.For(ex)));
                    return;
                }
            }
            }
            finally
            {
                _isCreatingCompany = false;
            }
        };

        createCompany.BrowseLogoRequested += async (_, _) =>
            await PickPictureAsync(
                "Select Company Logo".Translate(),
                "Logo Not Supported".Translate(),
                createCompany.SetLogo,
                "CompanyLogo");
    }

    /// <summary>
    /// Wires up welcome screen events.
    /// </summary>
    private static void WireWelcomeScreenEvents(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_welcomeScreenViewModel == null)
            return;

        // Create new company - show create company wizard
        _welcomeScreenViewModel.CreateNewCompanyRequested += (_, _) =>
        {
            _appShellViewModel?.CreateCompanyViewModel.OpenCommand.Execute(null);
        };

        // Open company - show file picker
        _welcomeScreenViewModel.OpenCompanyRequested += async (_, _) =>
        {
            await OpenCompanyFileDialogAsync(desktop);
        };

        _welcomeScreenViewModel.OpenRecentCompanyRequested += async (_, company) =>
        {
            if (string.IsNullOrEmpty(company.FilePath)) return;
            await OpenCompanyWithRetryAsync(company.FilePath, "recent");
        };

        // Remove from recent companies
        _welcomeScreenViewModel.RemoveFromRecentRequested += async (_, company) =>
        {
            if (string.IsNullOrEmpty(company.FilePath)) return;
            SettingsService?.RemoveRecentCompany(company.FilePath);
            if (SettingsService != null)
            {
                await SettingsService.SaveGlobalSettingsAsync();
            }
        };

        // Clear all recent companies
        _welcomeScreenViewModel.ClearRecentRequested += async (_, _) => await ClearRecentCompaniesAsync();

        _welcomeScreenViewModel.OpenSampleCompanyRequested += async (_, _) =>
        {
            await OpenSampleCompanyAsync();
        };
    }

    /// <summary>
    /// Wires up company switcher panel events.
    /// </summary>
    private static void WireCompanySwitcherEvents(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_appShellViewModel == null)
            return;

        var companySwitcher = _appShellViewModel.CompanySwitcherPanelViewModel;

        // Switch to a recent company
        companySwitcher.SwitchCompanyRequested += async (_, company) =>
        {
            if (string.IsNullOrEmpty(company.FilePath)) return;
            await OpenCompanyWithRetryAsync(company.FilePath, "switcher");
        };

        // Open company from file dialog
        companySwitcher.OpenCompanyRequested += async (_, _) =>
        {
            await OpenCompanyFileDialogAsync(desktop);
        };

        // Edit current company
        companySwitcher.EditCompanyRequested += (_, _) =>
        {
            OpenEditCompanyModal();
        };

        // Edit company from quick action
        _appShellViewModel.EditCompanyRequested += (_, _) =>
        {
            OpenEditCompanyModal();
        };

        // Restart tutorial from help panel
        _appShellViewModel.RestartTutorialRequested += async (_, _) =>
        {
            if (_welcomeScreenViewModel != null)
                _welcomeScreenViewModel.IsTutorialMode = true;

            if (CompanyManager?.IsCompanyOpen == true)
            {
                // Up until the company has closed, so nothing can be edited after the save.
                var saving = !CompanyManager.IsSampleCompany;
                if (saving)
                    _mainWindowViewModel?.ShowLoading("Saving...".Translate());
                try
                {
                    if (saving)
                    {
                        try
                        {
                            await CompanyManager.SaveCompanyAsync(kind: "tutorial");
                        }
                        catch (Exception ex)
                        {
                            // Don't close on a failed save: CloseCompanyAsync discards unsaved edits.
                            // Abort the restart and keep the company open to protect the user's data.
                            ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Save before tutorial restart failed");
                            if (_welcomeScreenViewModel != null)
                                _welcomeScreenViewModel.IsTutorialMode = false;
                            _appShellViewModel.AddNotification(
                                "Could not restart tutorial",
                                "Your company could not be saved, so it was left open to protect unsaved changes. Please save manually and try again.",
                                NotificationType.Warning);
                            return;
                        }
                    }
                    await CompanyManager.CloseCompanyAsync();
                }
                finally
                {
                    if (saving)
                        _mainWindowViewModel?.HideLoading();
                }
            }
        };

        WireEditCompanyEvents(desktop);
    }

    /// <summary>
    /// Wires up edit company modal events.
    /// </summary>
    private static void WireEditCompanyEvents(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_appShellViewModel == null)
            return;

        var editCompany = _appShellViewModel.EditCompanyModalViewModel;

        // Save company changes
        editCompany.CompanySaved += async (_, args) =>
        {
            if (CompanyManager?.IsCompanyOpen != true) return;

            try
            {
                var settings = CompanyManager.CurrentCompanySettings;
                if (settings != null)
                {
                    // Capture old values for undo
                    var oldName = settings.Company.Name;
                    var oldBusinessType = settings.Company.BusinessType;
                    var oldCorporationFromBefore = settings.Company.CorporationFromBefore;
                    var oldYearStart = FinancialYear.Stored(settings.Company);
                    var oldIndustry = settings.Company.Industry;
                    var oldPhone = settings.Company.Phone;
                    var oldEmail = settings.Company.Email;
                    var oldCountry = settings.Company.Country;
                    var oldCity = settings.Company.City;
                    var oldAddress = settings.Company.Address;
                    var oldProvinceState = settings.Company.ProvinceState;
                    var oldLogoFileName = settings.Company.LogoFileName;
                    var oldOpeningBalance = settings.OpeningBalance;
                    var oldRegistrations = settings.Company.SalesTaxRegistrations.Select(EditCompanyModalViewModel.Copy).ToList();
                    var oldIndia = settings.Company.India is { } savedIndia ? savedIndia with { } : null;

                    // Save old logo bytes for potential undo restore
                    byte[]? oldLogoBytes = null;
                    var oldLogoFilePath = CompanyManager.CurrentCompanyLogoPath;
                    if (!string.IsNullOrEmpty(oldLogoFilePath) && File.Exists(oldLogoFilePath))
                    {
                        oldLogoBytes = await Task.Run(() => SharedFileReader.ReadAllBytes(oldLogoFilePath));
                    }

                    var nameChanged = oldName != args.CompanyName;

                    void SetYearStart(YearStart? start)
                    {
                        settings.Company.FinancialYearStartMonth = start?.Month;
                        settings.Company.FinancialYearStartDay = start?.Day;
                    }

                    // The history names a start the company didn't set as following the country.
                    string YearStartText(YearStart? start) => start is { } set
                        ? $"{set.Month:00}-{set.Day:00}"
                        : "Country's usual";

                    // Apply new values
                    settings.Company.Name = args.CompanyName;
                    settings.Company.BusinessType = args.BusinessType;
                    if (oldBusinessType != args.BusinessType)
                        settings.Company.CorporationFromBefore = false;
                    var newCorporationFromBefore = settings.Company.CorporationFromBefore;
                    SetYearStart(args.FinancialYearStart);
                    settings.Company.Industry = args.Industry;
                    settings.Company.Phone = args.Phone;
                    settings.Company.Email = args.Email;
                    if (CompanyManager.CompanyData is { } companyData)
                        MileageLog.KeepUnitAcrossCountryChange(companyData, oldCountry, args.Country);
                    settings.Company.Country = args.Country;
                    settings.Company.City = args.City;
                    settings.Company.Address = args.Address;
                    settings.Company.ProvinceState = args.ProvinceState;
                    settings.OpeningBalance = args.OpeningBalance;
                    var newIndia = args.India is { } typedIndia ? typedIndia with { } : null;
                    settings.Company.India = newIndia is null ? null : newIndia with { };
                    var newRegistrations = args.SalesTaxRegistrations.Select(EditCompanyModalViewModel.Copy).ToList();
                    var registrationsChanged = JsonSerializer.Serialize(oldRegistrations) != JsonSerializer.Serialize(newRegistrations);
                    settings.Company.SalesTaxRegistrations = newRegistrations.Select(EditCompanyModalViewModel.Copy).ToList();

                    // Handle logo update if a new one was uploaded
                    if (!string.IsNullOrEmpty(args.LogoPath))
                    {
                        await CompanyManager.SetCompanyLogoAsync(args.LogoPath);
                    }
                    else if (args.LogoSource == null && CompanyManager.CurrentCompanyLogoPath != null)
                    {
                        // Logo was removed
                        await CompanyManager.RemoveCompanyLogoAsync();
                    }

                    // Capture new logo state after changes
                    var newLogoFileName = settings.Company.LogoFileName;
                    byte[]? newLogoBytes = null;
                    var newLogoFilePath = CompanyManager.CurrentCompanyLogoPath;
                    if (!string.IsNullOrEmpty(newLogoFilePath) && File.Exists(newLogoFilePath))
                    {
                        newLogoBytes = await Task.Run(() => SharedFileReader.ReadAllBytes(newLogoFilePath));
                    }

                    // Mark settings as changed
                    settings.ChangesMade = true;

                    // If company name changed, schedule a file rename (skip for sample company). The rename is deferred to save time so that closing without saving leaves the original file untouched.
                    var renameBefore = CompanyManager.PendingRenamePath;
                    if (nameChanged && CompanyManager.CurrentFilePath != null && !CompanyManager.IsSampleCompany)
                    {
                        var currentPath = CompanyManager.CurrentFilePath;
                        var directory = Path.GetDirectoryName(currentPath);
                        var newFileName = CompanyManager.ToCompanyFileNameWithExtension(args.CompanyName);
                        var newPath = Path.Combine(directory!, newFileName);

                        if (CompanyManager.CanRenameTo(newPath))
                        {
                            CompanyManager.SetPendingRename(newPath);
                        }
                    }
                    var renameAfter = CompanyManager.PendingRenamePath;

                    // Update UI
                    _mainWindowViewModel?.OpenCompany(args.CompanyName);
                    var logo = LoadBitmapFromPath(CompanyManager.CurrentCompanyLogoPath);
                    _appShellViewModel.SetCompanyInfo(args.CompanyName, logo);
                    // The industry may have just changed, and anyone who has not set the
                    // toggles themselves should follow the new industry's starting point.
                    _appShellViewModel.ApplyFeatureVisibility(settings);
                    _appShellViewModel.InvoiceModalsViewModel.RefreshCompanyDetailsPrompt();
                    // The file keeps its old name until the next save, which may still fail to rename it.
                    _appShellViewModel.CompanySwitcherPanelViewModel.SetCurrentCompany(
                        args.CompanyName,
                        CompanyManager.CurrentFilePath,
                        logo);
                    _reportsPageViewModel?.RefreshCanvas();

                    // Record undo/redo action only if non-currency fields changed
                    var newName = args.CompanyName;
                    var newBusinessType = args.BusinessType;
                    var newYearStart = args.FinancialYearStart;
                    var newIndustry = args.Industry;
                    var newPhone = args.Phone;
                    var newEmail = args.Email;
                    var newCountry = args.Country;
                    var newCity = args.City;
                    var newAddress = args.Address;
                    var newProvinceState = args.ProvinceState;
                    var newOpeningBalance = args.OpeningBalance;

                    var hasNonCurrencyChanges = oldName != newName
                        || oldBusinessType != newBusinessType
                        || oldYearStart != newYearStart
                        || oldIndustry != newIndustry
                        || oldPhone != newPhone
                        || oldEmail != args.Email
                        || oldCountry != newCountry
                        || oldCity != newCity
                        || oldAddress != newAddress
                        || oldProvinceState != newProvinceState
                        || oldOpeningBalance != newOpeningBalance
                        || registrationsChanged
                        || oldIndia != newIndia
                        || oldLogoFileName != newLogoFileName
                        || !(oldLogoBytes ?? []).AsSpan().SequenceEqual(newLogoBytes ?? []);

                    if (!hasNonCurrencyChanges) return;

                    // The history lists each changed field, as it does for a customer or supplier edit.
                    var changes = new Dictionary<string, FieldChange>();
                    void Track(string field, string? oldValue, string? newValue)
                    {
                        if (!string.Equals(oldValue ?? "", newValue ?? "", StringComparison.Ordinal))
                            changes[field] = new FieldChange { OldValue = oldValue ?? "", NewValue = newValue ?? "" };
                    }
                    Track("Name", oldName, newName);
                    Track("Business type", oldBusinessType, newBusinessType);
                    if (oldYearStart != newYearStart)
                        Track("Financial year starts", YearStartText(oldYearStart), YearStartText(newYearStart));
                    Track("Industry", oldIndustry, newIndustry);
                    Track("Phone", oldPhone, newPhone);
                    Track("Email", oldEmail, newEmail);
                    Track("Country", oldCountry, newCountry);
                    Track("Province / State", oldProvinceState, newProvinceState);
                    Track("City", oldCity, newCity);
                    Track("Address", oldAddress, newAddress);
                    if (oldOpeningBalance != newOpeningBalance)
                        Track("Opening bank balance", OpeningBalanceInput.Describe(oldOpeningBalance), OpeningBalanceInput.Describe(newOpeningBalance));
                    Track("PAN", oldIndia?.Pan, newIndia?.Pan);
                    Track("TAN", oldIndia?.Tan, newIndia?.Tan);
                    if (oldIndia?.IsProfession != newIndia?.IsProfession)
                        Track("Business is a profession", (oldIndia?.IsProfession == true).ToString(), (newIndia?.IsProfession == true).ToString());
                    Track("Turnover last year", oldIndia?.TurnoverLastYear?.ToString(CultureInfo.InvariantCulture), newIndia?.TurnoverLastYear?.ToString(CultureInfo.InvariantCulture));
                    Track("UPI ID", oldIndia?.UpiId, newIndia?.UpiId);
                    if (oldIndia?.SellsTcsGoods != newIndia?.SellsTcsGoods)
                        Track("Sells goods with TCS", (oldIndia?.SellsTcsGoods == true).ToString(), (newIndia?.SellsTcsGoods == true).ToString());
                    if (registrationsChanged)
                        Track("Sales tax registrations", string.Join(", ", oldRegistrations.Select(r => r.AgencyId)), string.Join(", ", newRegistrations.Select(r => r.AgencyId)));
                    if (changes.Count > 0) EventLogService?.SetPendingChanges(changes);

                    void UndoEdit()
                    {
                        // Restore old values
                        settings.Company.Name = oldName;
                        settings.Company.BusinessType = oldBusinessType;
                        settings.Company.CorporationFromBefore = oldCorporationFromBefore;
                        SetYearStart(oldYearStart);
                        settings.Company.Industry = oldIndustry;
                        settings.Company.Phone = oldPhone;
                        settings.Company.Email = oldEmail;
                        settings.Company.Country = oldCountry;
                        settings.Company.City = oldCity;
                        settings.Company.Address = oldAddress;
                        settings.Company.ProvinceState = oldProvinceState;
                        settings.OpeningBalance = oldOpeningBalance;
                        settings.Company.SalesTaxRegistrations = oldRegistrations.Select(EditCompanyModalViewModel.Copy).ToList();
                        settings.Company.India = oldIndia is null ? null : oldIndia with { };

                        // An earlier edit may have queued a rename of its own, which stays queued.
                        CompanyManager?.RestorePendingRename(renameBefore);

                        settings.ChangesMade = true;
                        CompanyManager?.RestoreCompanyLogo(oldLogoFileName, oldLogoBytes, () => RefreshCompanyUi(oldName));
                    }

                    void RedoEdit()
                    {
                        // Re-apply new values
                        settings.Company.Name = newName;
                        settings.Company.BusinessType = newBusinessType;
                        settings.Company.CorporationFromBefore = newCorporationFromBefore;
                        SetYearStart(newYearStart);
                        settings.Company.Industry = newIndustry;
                        settings.Company.Phone = newPhone;
                        settings.Company.Email = newEmail;
                        settings.Company.Country = newCountry;
                        settings.Company.City = newCity;
                        settings.Company.Address = newAddress;
                        settings.Company.ProvinceState = newProvinceState;
                        settings.OpeningBalance = newOpeningBalance;
                        settings.Company.SalesTaxRegistrations = newRegistrations.Select(EditCompanyModalViewModel.Copy).ToList();
                        settings.Company.India = newIndia is null ? null : newIndia with { };

                        CompanyManager?.RestorePendingRename(renameAfter);

                        settings.ChangesMade = true;
                        CompanyManager?.RestoreCompanyLogo(newLogoFileName, newLogoBytes, () => RefreshCompanyUi(newName));
                    }

                    var description = $"Edit company '{newName}'";
                    UndoRedoManager.RecordAction(registrationsChanged
                        ? new RegistrationChangeAction(description, UndoEdit, RedoEdit)
                        : new DelegateAction(description, UndoEdit, RedoEdit));
                }
            }
            catch (Exception ex)
            {
                ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to update company");
                await ShowErrorDialogAsync("Error".Translate(), "Failed to update company: {0}".TranslateFormat(ErrorText.For(ex)));
            }
        };

        editCompany.BrowseLogoRequested += async (_, _) =>
            await PickPictureAsync(
                "Select Company Logo".Translate(),
                "Logo Not Supported".Translate(),
                editCompany.SetLogo,
                "CompanyLogo");
    }

    /// <summary>
    /// Wires up settings modal events for password management.
    /// </summary>
    private static void WireSettingsModalEvents()
    {
        if (_appShellViewModel == null)
            return;

        var settings = _appShellViewModel.SettingsModalViewModel;

        // Initialize HasPassword based on current company
        if (CompanyManager != null)
        {
            CompanyManager.CompanyOpened += (_, args) =>
            {
                settings.CloseForCompanyChange();
                settings.HasPassword = args.IsEncrypted;
                settings.IsSampleCompany = CompanyManager.IsSampleCompany;
            };

            CompanyManager.CompanyClosed += (_, _) =>
            {
                settings.CloseForCompanyChange();
                settings.HasPassword = false;
                settings.IsSampleCompany = false;
            };
        }

        // Biometric unlock keeps the password in the operating system's protected store, so a password change has to update that copy or fingerprint unlock breaks.
        void SyncBiometricEnrolment(string? newPassword, bool keepEnrolment)
        {
            if (CompanyManager?.CurrentFilePath == null)
                return;

            var fileId = GetBiometricFileId(CompanyManager.CurrentFilePath);
            var platformService = PlatformServiceFactory.GetPlatformService();
            var security = CompanyManager.CurrentCompanySettings?.Security;

            // Keep an existing enrolment working across a password change by re-storing the
            // new password. Anything else clears it, so the user opts in again deliberately
            // rather than inheriting an enrolment they never made for this password.
            if (keepEnrolment && !string.IsNullOrEmpty(newPassword) && security?.BiometricEnabled == true)
            {
                platformService.StorePasswordForBiometric(fileId, newPassword);
                return;
            }

            platformService.ClearPasswordForBiometric(fileId);
            if (security != null)
                security.BiometricEnabled = false;
            settings.SetBiometricLoginWithoutAuth(false);
        }

        // Copies taken before the password was set or changed would otherwise still open without it.
        async Task ReencryptBackupsAsync(string? oldPassword, string newPassword)
        {
            if (CompanyManager is not { } manager || SettingsService?.GlobalSettings.Backups is not { } backupSettings)
                return;

            _mainWindowViewModel?.ShowLoading("Updating backups...".Translate());
            try
            {
                await new BackupService(ErrorLogger).ReencryptAsync(manager, backupSettings, oldPassword, newPassword);
            }
            finally
            {
                _mainWindowViewModel?.HideLoading();
            }
        }

        settings.AddPasswordRequested += async (_, args) =>
        {
            if (CompanyManager?.IsCompanyOpen != true || args.NewPassword == null) return;

            try
            {
                await CompanyManager.ChangePasswordAsync(args.NewPassword);
                await ReencryptBackupsAsync(oldPassword: null, args.NewPassword);

                // The file had no password until now, so any enrolment still on disk belongs
                // to an older password. Start clean and let the user re-enable biometrics.
                SyncBiometricEnrolment(args.NewPassword, keepEnrolment: false);
                ConfigureAutoLock();

                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.CompanyPasswordSet, "set");
                _appShellViewModel.AddNotification("Success".Translate(), "Password has been set.".Translate(), NotificationType.Success);
            }
            catch (Exception ex)
            {
                settings.HasPassword = false;
                ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to set password");
                await ShowErrorDialogAsync("Error".Translate(), "Failed to set password: {0}".TranslateFormat(ErrorText.For(ex)));
            }
        };

        settings.ChangePasswordRequested += async (_, args) =>
        {
            if (CompanyManager?.IsCompanyOpen != true || args.NewPassword == null) return;

            // Verify the current password before changing
            if (!CompanyManager.VerifyCurrentPassword(args.CurrentPassword))
            {
                settings.OnPasswordVerificationFailed();
                return;
            }

            try
            {
                var oldPassword = CompanyManager.GetCurrentPassword();
                await CompanyManager.ChangePasswordAsync(args.NewPassword);
                await ReencryptBackupsAsync(oldPassword, args.NewPassword);

                // Re-store so fingerprint or face unlock keeps working with the new password
                // instead of quietly failing on the next open.
                SyncBiometricEnrolment(args.NewPassword, keepEnrolment: true);

                settings.OnPasswordChanged();
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.CompanyPasswordSet, "changed");
                _appShellViewModel.AddNotification("Success".Translate(), "Password has been changed.".Translate(), NotificationType.Success);
            }
            catch (Exception ex)
            {
                settings.OnPasswordVerificationFailed();
                ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to change password");
                await ShowErrorDialogAsync("Error".Translate(), "Failed to change password: {0}".TranslateFormat(ErrorText.For(ex)));
            }
        };

        settings.RemovePasswordRequested += async (_, args) =>
        {
            if (CompanyManager?.IsCompanyOpen != true) return;

            // Verify the current password before removing
            if (!CompanyManager.VerifyCurrentPassword(args.CurrentPassword))
            {
                settings.OnPasswordVerificationFailed();
                return;
            }

            try
            {
                await CompanyManager.ChangePasswordAsync(null);

                // With no password there is nothing for biometrics to unlock, so drop the
                // stored credential rather than leaving the old password on disk.
                SyncBiometricEnrolment(null, keepEnrolment: false);
                ConfigureAutoLock();

                settings.OnPasswordRemoved();
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.CompanyPasswordSet, "removed");
                _appShellViewModel.AddNotification("Success".Translate(), "Password has been removed.".Translate(), NotificationType.Success);
            }
            catch (Exception ex)
            {
                settings.OnPasswordVerificationFailed();
                ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to remove password");
                await ShowErrorDialogAsync("Error".Translate(), "Failed to remove password: {0}".TranslateFormat(ErrorText.For(ex)));
            }
        };

        settings.AutoLockSettingsChanged += async (_, args) =>
        {
            if (_idleDetectionService != null)
            {
                var enabled = args.TimeoutMinutes > 0;
                _idleDetectionService.Configure(enabled, args.TimeoutMinutes);
            }

            if (CompanyManager?.CurrentCompanySettings != null)
            {
                CompanyManager.CurrentCompanySettings.Security.AutoLockEnabled = args.TimeoutMinutes > 0;
                CompanyManager.CurrentCompanySettings.Security.AutoLockMinutes = args.TimeoutMinutes;
                await SaveSettingChangeAsync("the auto-lock setting");
            }
        };

        // biometric login authentication requested (before enabling)
        settings.BiometricAuthRequested += async (_, _) =>
        {
            var platformService = PlatformServiceFactory.GetPlatformService();

            try
            {
                // Check if biometric login is available
                var available = await platformService.IsBiometricAvailableAsync();
                if (!available)
                {
                    // Get detailed reason why biometric login is not available
                    var details = await platformService.GetBiometricAvailabilityDetailsAsync();

                    await ShowWarningDialogAsync(
                        "Biometric Login Not Available".Translate(),
                        "Biometric login cannot be enabled on this device.\n\nReason: {0}".TranslateFormat(details));
                    settings.OnBiometricAuthResult(false);
                    return;
                }

                // Request authentication
                var success = await platformService.AuthenticateWithBiometricAsync("Verify your identity to enable biometric login".Translate());
                settings.OnBiometricAuthResult(success);

                if (!success)
                {
                    await ShowWarningDialogAsync(
                        "Biometric Login".Translate(),
                        "Authentication was cancelled or failed. Biometric login has not been enabled.".Translate());
                }
            }
            catch (Exception ex)
            {
                ErrorLogger?.LogError(ex, ErrorCategory.Authentication, "Biometric authentication failed");
                await ShowErrorDialogAsync(
                    "Biometric Login Error".Translate(),
                    "Failed to authenticate:\n\n{0}".TranslateFormat(ErrorText.For(ex)));
                settings.OnBiometricAuthResult(false);
            }
        };

        // biometric login setting changed (after successful authentication)
        settings.BiometricLoginChanged += async (_, args) =>
        {
            if (CompanyManager?.CurrentCompanySettings != null)
            {
                CompanyManager.CurrentCompanySettings.Security.BiometricEnabled = args.Enabled;
                if (args.Enabled)
                    RecordPremiumTrialUse(PremiumTrialUse.BiometricSignInTurnedOn);

                // Store or clear password for biometric unlock
                if (CompanyManager.CurrentFilePath != null)
                {
                    var fileId = GetBiometricFileId(CompanyManager.CurrentFilePath);
                    var platformService = PlatformServiceFactory.GetPlatformService();

                    if (args.Enabled && CompanyManager.IsEncrypted)
                    {
                        // Store the current password for biometric unlock
                        var password = CompanyManager.GetCurrentPassword();
                        if (!string.IsNullOrEmpty(password))
                        {
                            platformService.StorePasswordForBiometric(fileId, password);
                        }
                    }
                    else
                    {
                        // Clear stored password
                        platformService.ClearPasswordForBiometric(fileId);
                    }
                }

                await SaveSettingChangeAsync("the biometric login setting");
            }
        };

        // Load biometric login setting when company opens
        if (CompanyManager != null)
        {
            CompanyManager.CompanyOpened += (_, _) =>
            {
                var securitySettings = CompanyManager.CurrentCompanySettings?.Security;
                if (securitySettings != null)
                {
                    // Use SetBiometricLoginWithoutAuth to avoid triggering authentication on load
                    settings.SetBiometricLoginWithoutAuth(securitySettings.BiometricEnabled);
                }
            };
        }

        // Portal logo file picker
        settings.BrowsePortalLogoRequested += async (_, _) =>
        {
            if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
                return;

            var files = await desktop.MainWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select Portal Logo".Translate(),
                AllowMultiple = false,
                FileTypeFilter = [Utilities.FilePickerTypes.ImageFileType]
            });

            if (files.Count > 0)
            {
                await settings.UploadPortalLogoFromFileAsync(files[0].Path.LocalPath);
            }
        };

        // Portal authentication: prompt for password/biometric before allowing portal changes
        settings.PortalAuthenticationRequested += async () =>
        {
            if (CompanyManager?.IsCompanyOpen != true || !CompanyManager.IsEncrypted)
                return true; // No password set, allow access

            var passwordModal = _appShellViewModel.PasswordPromptModalViewModel;
            var companyName = CompanyManager.CompanyData!.Settings.Company.Name;
            var filePath = CompanyManager.CurrentFilePath ?? "";

            // Check if biometric login is available for this file
            var biometricAvailable = false;
            var platformService = PlatformServiceFactory.GetPlatformService();
            var securitySettings = CompanyManager.CurrentCompanySettings?.Security;
            if (securitySettings?.BiometricEnabled == true && await PlanIncludesBiometricLoginAsync())
            {
                biometricAvailable = await platformService.IsBiometricAvailableAsync();
            }

            // An auto-lock closes the company under the prompt, after which its password can no longer be checked.
            void DismissOnClose(object? sender, EventArgs e) => passwordModal.Dismiss();
            CompanyManager.CompanyClosed += DismissOnClose;
            try
            {
                var password = await passwordModal.ShowAsync(companyName, filePath, biometricAvailable,
                    "Password is required to make changes to the payment portal.".Translate());

                if (password == null)
                {
                    // User cancelled
                    return false;
                }

                if (passwordModal.IsBiometricAnswer(password))
                {
                    // biometric login succeeded, retrieve stored password and verify
                    var fileId = GetBiometricFileId(filePath);
                    var storedPassword = platformService.GetPasswordForBiometric(fileId);
                    if (!string.IsNullOrEmpty(storedPassword) && CompanyManager.VerifyCurrentPassword(storedPassword))
                    {
                        passwordModal.Close();
                        return true;
                    }

                    // Stored password didn't match, fall back to manual entry
                    passwordModal.ShowError("Stored password not found. Please enter the password manually.".Translate());
                    password = await passwordModal.WaitForPasswordAsync();
                    if (password == null)
                        return false;
                }

                // Verify the entered password
                while (true)
                {
                    if (CompanyManager.VerifyCurrentPassword(password))
                    {
                        passwordModal.Close();
                        return true;
                    }

                    passwordModal.ShowError("Incorrect password. Please try again.".Translate());
                    password = await passwordModal.WaitForPasswordAsync();
                    if (password == null)
                        return false;

                    // Handle biometric login retry
                    if (passwordModal.IsBiometricAnswer(password))
                    {
                        var fileId = GetBiometricFileId(filePath);
                        var storedPassword = platformService.GetPasswordForBiometric(fileId);
                        if (!string.IsNullOrEmpty(storedPassword) && CompanyManager.VerifyCurrentPassword(storedPassword))
                        {
                            passwordModal.Close();
                            return true;
                        }
                        passwordModal.ShowError("Stored password not found. Please enter the password manually.".Translate());
                        password = await passwordModal.WaitForPasswordAsync();
                        if (password == null)
                            return false;
                    }
                }
            }
            finally
            {
                CompanyManager.CompanyClosed -= DismissOnClose;
            }
        };

    }

    /// <summary>
    /// Wires up export as modal events for spreadsheet export.
    /// </summary>
    private static void WireExportEvents(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_appShellViewModel == null)
            return;

        var exportModal = _appShellViewModel.ExportAsModalViewModel;

        exportModal.RefreshRecordCountsRequested += (_, _) =>
        {
            exportModal.RefreshRecordCounts(CompanyManager?.CompanyData);
        };

        // Handle export request
        exportModal.ExportRequested += async (_, args) =>
        {
            if (args.Format == "backup")
            {
                if (CompanyManager?.IsCompanyOpen != true)
                {
                    await ShowErrorDialogAsync("Error".Translate(), "No company is currently open.".Translate());
                    return;
                }

                // Show save file dialog for backup
                var backupFile = await desktop.MainWindow!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Export Backup".Translate(),
                    SuggestedFileName = $"{CompanyManager.ToCompanyFileName(CompanyManager.CurrentCompanyName ?? "Backup")}-{DateTime.Now:yyyy-MM-dd}{FileFormatConstants.BackupFileExtension}",
                    DefaultExtension = FileFormatConstants.BackupFileExtension.TrimStart('.'),
                    FileTypeChoices =
                    [
                        Utilities.FilePickerTypes.BackupFileType
                    ]
                });

                if (backupFile == null) return;

                var backupPath = backupFile.Path.LocalPath;
                _mainWindowViewModel?.ShowLoading("Exporting backup...".Translate());

                var backupStopwatch = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    await CompanyManager.ExportBackupAsync(backupPath);

                    backupStopwatch.Stop();
                    _mainWindowViewModel?.HideLoading();

                    // Track telemetry
                    var fileSize = new FileInfo(backupPath).Length;
                    if (TelemetryManager != null)
                    {
                        await TelemetryManager.TrackExportAsync(ExportType.Backup, backupStopwatch.ElapsedMilliseconds, fileSize);
                        _ = TelemetryManager.TrackFeatureAsync(FeatureName.BackupCreated);
                    }

                    _appShellViewModel.AddNotification(
                        "Backup Complete".Translate(),
                        "Company backup exported successfully.".Translate(),
                        NotificationType.Success);
                }
                catch (Exception ex)
                {
                    backupStopwatch.Stop();
                    _mainWindowViewModel?.HideLoading();
                    ErrorLogger?.LogError(ex, ErrorCategory.Export, "Failed to export backup");
                    await ShowErrorDialogAsync("Export Failed".Translate(), "Failed to export backup: {0}".TranslateFormat(ErrorText.For(ex)));
                }

                return;
            }

            // Spreadsheet export
            if (args.SelectedDataItems.Count == 0)
            {
                _appShellViewModel.AddNotification("Warning".Translate(), "Please select at least one data type to export.".Translate(), NotificationType.Warning);
                return;
            }

            if (CompanyManager?.CompanyData == null)
            {
                await ShowErrorDialogAsync("Error".Translate(), "No company is currently open.".Translate());
                return;
            }

            // Show save file dialog
            var extension = args.Format;
            var filterName = args.Format.ToUpperInvariant() switch
            {
                "XLSX" => "Excel Workbook",
                "CSV" => "CSV File",
                "PDF" => "PDF Document",
                _ => "File"
            };

            var file = await desktop.MainWindow!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export Data".Translate(),
                SuggestedFileName = $"{CompanyManager.ToCompanyFileName(CompanyManager.CurrentCompanyName ?? "Export")}-{DateTime.Now:yyyy-MM-dd}.{extension}",
                DefaultExtension = extension,
                FileTypeChoices =
                [
                    new FilePickerFileType(filterName)
                    {
                        Patterns = [$"*.{extension}"]
                    }
                ]
            });

            if (file == null) return;

            var filePath = file.Path.LocalPath;
            _mainWindowViewModel?.ShowLoading("Exporting data...".Translate());

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var exportService = new SpreadsheetExportService();

                switch (args.Format.ToLowerInvariant())
                {
                    case "xlsx":
                        await exportService.ExportToExcelAsync(
                            filePath,
                            CompanyManager.CompanyData,
                            args.SelectedDataItems,
                            args.StartDate,
                            args.EndDate);
                        break;

                    case "csv":
                        await exportService.ExportToCsvAsync(
                            filePath,
                            CompanyManager.CompanyData,
                            args.SelectedDataItems,
                            args.StartDate,
                            args.EndDate);
                        break;

                    case "pdf":
                        await exportService.ExportToPdfAsync(
                            filePath,
                            CompanyManager.CompanyData,
                            args.SelectedDataItems,
                            args.StartDate,
                            args.EndDate);
                        break;
                }

                stopwatch.Stop();
                _mainWindowViewModel?.HideLoading();

                // Track export telemetry
                var fileSize = new FileInfo(filePath).Length;
                var exportType = args.Format.ToLowerInvariant() switch
                {
                    "xlsx" => ExportType.Excel,
                    "csv" => ExportType.Csv,
                    "pdf" => ExportType.Pdf,
                    _ => ExportType.Excel
                };
                if (TelemetryManager != null)
                    await TelemetryManager.TrackExportAsync(exportType, stopwatch.ElapsedMilliseconds, fileSize);
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                _mainWindowViewModel?.HideLoading();
                ErrorLogger?.LogError(ex, ErrorCategory.Export, $"Failed to export {args.Format}");
                await ShowErrorDialogAsync("Export Failed".Translate(), "Failed to export data: {0}".TranslateFormat(ErrorText.For(ex)));
            }
        };
    }

    /// <summary>
    /// Wires up import modal events for spreadsheet import.
    /// </summary>
    private static void WireImportEvents(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_appShellViewModel == null)
            return;

        var importModal = _appShellViewModel.ImportModalViewModel;

        // Handle format selection
        importModal.FormatSelected += async (_, format) =>
        {
            if (CompanyManager?.CompanyData == null)
            {
                await ShowErrorDialogAsync("Error".Translate(), "No company is currently open.".Translate());
                return;
            }

            if (format.ToUpperInvariant() == "BACKUP")
            {
                await RestoreFromBackupAsync(desktop);
                return;
            }

            if (format.ToUpperInvariant() == "BANKSTATEMENT")
            {
                await OpenBankStatementImportAsync();
                return;
            }

            if (format.ToUpperInvariant() == "QUICKBOOKS")
            {
                _appShellViewModel.QuickBooksImportModalViewModel.OpenCommand.Execute(null);
                return;
            }

            // Excel and CSV import supported
            if (format.ToUpperInvariant() != "EXCEL")
            {
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, $"format-unavailable:{format}");
                await ShowInfoDialogAsync("Info".Translate(), "{0} import will be available in a future update.".TranslateFormat(format));
                return;
            }

            var choice = await ChooseImportFileAsync(new ImportFilePromptOptions
            {
                Key = "spreadsheet",
                Title = "Import a spreadsheet".Translate(),
                Description = "Argo Books reads the file and works out what each column means, so it does not need tidying up first.".Translate(),
                Points =
                [
                    "Excel or CSV, in almost any layout.".Translate(),
                    "Customers, suppliers, products, invoices, expenses and revenue can all come in this way.".Translate(),
                    "Nothing is saved until you have looked over what was found.".Translate()
                ],
                ChooseButtonText = "Choose spreadsheet".Translate(),
                SampleButtonText = CompanyManager.IsSampleCompany ? "Use a sample spreadsheet".Translate() : ""
            });
            if (choice == ImportFileChoice.Cancel)
            {
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, "spreadsheet:prompt");
                return;
            }

            if (choice == ImportFileChoice.UseSample)
            {
                await ImportSampleSpreadsheetAsync(CompanyManager.CompanyData);
                return;
            }

            // Show open file dialog: every workbook and delimited text format the importer reads
            var file = await desktop.MainWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import Spreadsheet".Translate(),
                AllowMultiple = false,
                FileTypeFilter =
                [
                    Utilities.FilePickerTypes.SpreadsheetFileType,
                    Utilities.FilePickerTypes.ExcelFileType,
                    Utilities.FilePickerTypes.CsvFileType
                ]
            });

            if (file.Count == 0)
            {
                _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, "file-picker");
                return;
            }

            var filePath = file[0].Path.LocalPath;
            var companyData = CompanyManager.CompanyData;
            var isCsv = SpreadsheetFiles.IsDelimitedText(filePath);

            // Use AI import flow
            await PerformAiImportAsync(filePath, companyData, isCsv);
        };

        WireQuickBooksImportEvents(desktop);
    }

    /// <summary>
    /// Wires the QuickBooks import modal. A QuickBooks migration is several exported
    /// reports rather than one file, so the modal collects them and then hands each to
    /// the spreadsheet import flow in turn.
    /// </summary>
    private static void WireQuickBooksImportEvents(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_appShellViewModel == null)
            return;

        var quickBooks = _appShellViewModel.QuickBooksImportModalViewModel;

        quickBooks.FilesRequested += async (_, _) =>
        {
            var files = await desktop.MainWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Add QuickBooks exports".Translate(),
                AllowMultiple = true,
                FileTypeFilter =
                [
                    new FilePickerFileType("QuickBooks exports")
                    {
                        Patterns = ["*.xlsx", "*.xls", "*.csv", "*.zip", .. QuickBooksImportModalViewModel.UnreadableExtensions.Select(e => "*" + e)]
                    }
                ]
            });

            quickBooks.AddFiles(files.Select(file => file.Path.LocalPath));
        };

        quickBooks.ImportRequested += async (_, _) =>
        {
            if (CompanyManager?.CompanyData == null)
            {
                await ShowErrorDialogAsync("Error".Translate(), "No company is currently open.".Translate());
                return;
            }

            var paths = QuickBooksImportModalViewModel.ImportOrder(quickBooks.Files.Select(f => f.Path));
            quickBooks.CloseCommand.Execute(null);

            if (paths.Count == 0)
                return;

            _ = TelemetryManager?.TrackFeatureAsync(FeatureName.ImportOpened, $"quickbooks:{paths.Count}");

            // One at a time. Each export is a different report with its own columns, so
            // they are analysed and reviewed separately rather than merged beforehand.
            await BackUpBeforeRiskyChangeAsync();
            _importBatchBackedUp = true;
            _quickBooksImportRunning = true;
            var flattened = Path.Combine(Path.GetTempPath(), "ArgoBooks-quickbooks-" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (var path in paths)
                {
                    var report = QuickBooksReportFlattener.FlattenOpenInvoices(path, flattened) ?? path;
                    await PerformAiImportAsync(report, CompanyManager.CompanyData, SpreadsheetFiles.IsDelimitedText(report));
                }
            }
            finally
            {
                _importBatchBackedUp = false;
                _quickBooksImportRunning = false;
                quickBooks.DiscardUnpacked();
                if (Directory.Exists(flattened))
                    Directory.Delete(flattened, recursive: true);
            }
        };
    }

    /// <summary>
    /// Wires up idle detection for auto-logout functionality.
    /// </summary>
    private static void WireIdleDetection(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_idleDetectionService == null || CompanyManager == null || _appShellViewModel == null)
            return;

        // Handle idle timeout - close the company
        _idleDetectionService.IdleTimeoutReached += async (_, _) =>
        {
            // Must run on UI thread
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(async () =>
            {
                if (CompanyManager.IsCompanyOpen != true) return;

                // While another company opens, the user may already have chosen not to save this one's changes.
                if (CompanyManager.IsOpening || _awaitingOpenPassword)
                {
                    _idleDetectionService.RecordActivity();
                    return;
                }

                // Check for unsaved changes (skip auto-save for sample company)
                var saving = CompanyManager.HasUnsavedChanges && !CompanyManager.IsSampleCompany;
                if (saving)
                {
                    // Auto-save before locking. The overlay stays up until the company has closed,
                    // so nothing can be edited after the save.
                    try
                    {
                        _mainWindowViewModel?.ShowLoading("Auto-saving before lock...".Translate());
                        await CompanyManager.SaveCompanyAsync(kind: "auto-lock");
                    }
                    catch (Exception ex)
                    {
                        _mainWindowViewModel?.HideLoading();
                        ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Auto-save before lock failed");
                        // Do NOT close on a failed save: CloseCompanyAsync discards the working copy and every unsaved edit.
                        _appShellViewModel.AddNotification(
                            "Auto-lock postponed",
                            "Could not auto-save before locking, so your session stays open to protect unsaved changes. Please save manually.",
                            NotificationType.Warning);
                        _idleDetectionService.RecordActivity();
                        return;
                    }
                }

                // Close the company - this will trigger navigation back to welcome screen
                try
                {
                    await CompanyManager.CloseCompanyAsync();
                }
                finally
                {
                    if (saving)
                        _mainWindowViewModel?.HideLoading();
                }

                // Re-enable idle detection for next session
                _idleDetectionService.RecordActivity();
            });
        };

        // Configure based on current company settings when company opens
        CompanyManager.CompanyOpened += (_, _) =>
        {
            var companySettings = CompanyManager.CurrentCompanySettings;
            if (companySettings != null)
            {
                var security = companySettings.Security;
                ConfigureAutoLock();

                // Sync the UI with company settings
                var timeoutString = security.AutoLockMinutes switch
                {
                    0 => "Never",
                    60 => "1 hour",
                    _ => $"{security.AutoLockMinutes} minutes"
                };
                
                // Use SetAutoLockWithoutNotify to avoid triggering MarkAsChanged during load
                _appShellViewModel.SettingsModalViewModel.SetAutoLockWithoutNotify(timeoutString);
            }
        };

        // Disable idle detection when company closes
        CompanyManager.CompanyClosed += (_, _) =>
        {
            _idleDetectionService.Configure(false, 0);
        };

        // Record activity on main window pointer/key events
        if (desktop.MainWindow != null)
        {
            desktop.MainWindow.PointerMoved += (_, _) => _idleDetectionService.RecordActivity();
            desktop.MainWindow.KeyDown += (_, _) => _idleDetectionService.RecordActivity();
            desktop.MainWindow.PointerPressed += (_, _) => _idleDetectionService.RecordActivity();
        }
    }

    /// <summary>
    /// Arms or disarms auto-lock for the open company. Called on open and whenever a password is
    /// added or removed, since whether the company has one decides it.
    /// </summary>
    private static void ConfigureAutoLock()
    {
        var security = CompanyManager?.CurrentCompanySettings?.Security;
        if (_idleDetectionService == null || security == null) return;

        // The timeout is authoritative: "Never" (0) is off, any positive value is on, and it requires a password.
        var autoLockOn = security.AutoLockMinutes > 0 && CompanyManager!.IsEncrypted;
        _idleDetectionService.Configure(autoLockOn, security.AutoLockMinutes);
    }

    /// <summary>
    /// Set when the "Where did you hear about Argo Books?" survey is waiting on a completion
    /// guidance card, which the step that triggered it raises in the same call-stack, to be
    /// dismissed before the survey opens on top of it.
    /// </summary>
    private static bool _surveyPendingAfterGuidance;

    private static void WireSourceSurveyEvents()
    {
        // Asked once the second step lands rather than on a finished checklist.
        TutorialService.Instance.ChecklistItemCompleted += (_, itemId) =>
        {
            if (itemId == TutorialService.ChecklistItems.RecordExpense)
                ShowSourceSurveyWhenGuidanceClears();
        };

        TutorialService.Instance.AllChecklistItemsCompleted += (_, _) => ShowSourceSurveyWhenGuidanceClears();

        void ShowSourceSurveyWhenGuidanceClears()
        {
            if (!TutorialService.Instance.ShouldShowSourceSurvey())
                return;

            // The step that triggered this raised its own guidance card in the same
            // call-stack. Wait for it to be dismissed rather than stacking the survey on top.
            if (TutorialService.Instance.ShowCompletionGuidance)
            {
                _surveyPendingAfterGuidance = true;
            }
            else
            {
                TutorialService.Instance.RequestShowSourceSurvey();
            }
        }

        TutorialService.Instance.CompletionGuidanceChanged += (_, show) =>
        {
            if (show || !_surveyPendingAfterGuidance) return;
            _surveyPendingAfterGuidance = false;
            TutorialService.Instance.RequestShowSourceSurvey();
        };
    }

}
