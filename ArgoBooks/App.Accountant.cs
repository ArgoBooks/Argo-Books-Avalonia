using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountant;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace ArgoBooks;

/// <summary>Accountant mode and accountant's copies: the accountant licence's plan for each company, the client list and windows, the client's lock while a copy is out, and the accountant's session while one is open.</summary>
public partial class App
{
    /// <summary>The client's side: making a copy, opening the changes that come back, accepting them and taking the books back.</summary>
    public static AccountantCopyService? AccountantCopies { get; private set; }

    /// <summary>The accountant's side, while the open company is an accountant's copy; null otherwise.</summary>
    public static AccountantCopySession? AccountantSession { get; private set; }

    /// <summary>Accepts an accountant's changes with the app's backup settings, and shows their history entries in version history.</summary>
    /// <exception cref="AccountantFileException">See <see cref="AccountantCopyService.AcceptChangesAsync"/>.</exception>
    public static Task<AppliedChanges> AcceptAccountantChangesAsync(ChangesReview review, IReadOnlyDictionary<string, ClashChoice> choices,
        CancellationToken cancellationToken = default) =>
        AccountantCopies!.AcceptChangesAsync(review, choices, SettingsService?.GlobalSettings.Backups ?? new Core.Models.BackupSettings(),
            events => EventLogService?.AddExternalEvents(events), cancellationToken);

    private static AccountantLockGuard? _accountantLockGuard;
    private static AccountantCopyGuard? _accountantCopyGuard;

    private static void WireAccountantBooks(Action rebaselineFiledPeriod)
    {
        var manager = CompanyManager!;
        void Log(Exception ex) => ErrorLogger?.LogError(ex, ErrorCategory.Unknown, "Accountant's copy");

        AccountantCopies = new AccountantCopyService(manager, new BackupService(ErrorLogger));
        _accountantLockGuard = new AccountantLockGuard(UndoRedoManager, () => manager.CompanyData,
            message => _ = ShowInfoDialogAsync("Books with your accountant".Translate(), message), Log);
        _accountantCopyGuard = new AccountantCopyGuard(UndoRedoManager, () => manager.CompanyData, () => AccountantSession,
            message => _ = ShowInfoDialogAsync("Accountant's copy".Translate(), message), Log);

        AccountantSettingsViewModel.BooksOut = AccountantBooksOutNow;
        AccountantSettingsViewModel.TakeBooksBack = TakeAccountantBooksBackAsync;

        manager.CompanyOpened += async (_, _) =>
        {
            AccountantSession = AccountantCopySession.Start(manager);
            AccountantCopyMode.IsActive = AccountantSession != null;
            _accountantLockGuard.Rebaseline();
            _accountantCopyGuard.Rebaseline();
            if (AccountantSession == null)
                RunAccountantStep(RefreshPlanPassAsync(), "Refreshing the plan pass");
            if (AccountantSession == null && AccountantLock.CopyOut(manager.CompanyData) == null)
                return;
            try
            {
                // Receipts load after the dashboard paints, and the guards would read their arrival as an edit.
                await manager.EnsureReceiptsLoadedAsync();
                _accountantLockGuard.Rebaseline();
                _accountantCopyGuard.Rebaseline();
            }
            catch (Exception ex)
            {
                Log(ex);
            }
        };
        manager.CompanyClosed += (_, _) =>
        {
            AccountantSession = null;
            AccountantCopyMode.IsActive = false;
        };
        AccountantCopies.ChangesAccepted += (_, _) =>
        {
            // Undo steps hold the records as they were before the changes, so undoing one would put an accepted change back out.
            UndoRedoManager.Clear();
            rebaselineFiledPeriod();
            _accountantLockGuard.Rebaseline();
            manager.NotifyDataChanged();
        };
    }

    /// <summary>Asks the licence check for the open company's signed plan pass, so an accountant's copy made from it carries the client's plan.</summary>
    internal static async Task RefreshPlanPassAsync()
    {
        if (LicenseService is not { } licence || CompanyManager?.CompanyData is not { } data || AccountantLock.IsCopy(data)
            || data.Settings.CompanyId is not { Length: > 0 } companyId || licence.LoadPlanTier() is PlanTier.Free or PlanTier.Accountant)
            return;

        var result = await licence.ValidateLicenseOnlineAsync(companyId: companyId, companyName: data.Settings.Company.Name);
        // The pass is saved with the company's next save, and making a copy saves the company.
        if (result is { Status: LicenseValidationStatus.Valid, PlanPass: { } pass } && CompanyManager?.CompanyData == data)
            data.Settings.PlanPass = pass;
    }

    /// <summary>The copy the open company has out with its accountant, for Settings.</summary>
    private static AccountantBooksOut? AccountantBooksOutNow() =>
        AccountantLock.CopyOut(CompanyManager?.CompanyData) is { } copy
            ? new AccountantBooksOut(ContactName(copy.Accountant), copy.DividingDate, copy.SentAt.ToLocalTime())
            : null;

    private static string ContactName(AccountantContact contact) =>
        new[] { contact.Name, contact.Firm, contact.Email }.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? "Your accountant".Translate();

    /// <summary>Takes the books back from the accountant once the owner agrees, after which that copy's changes are refused.</summary>
    private static async Task TakeAccountantBooksBackAsync()
    {
        if (AccountantCopies is not { CopyOut: { } copy } copies)
            return;

        var name = ContactName(copy.Accountant);
        if (!await ConfirmDialogAsync("Take the books back".Translate(),
                "Take your books back from {0}? Changes they make in the copy they have can no longer come back to your books.".TranslateFormat(name),
                "Take the books back".Translate(), "Cancel".Translate()))
            return;

        try
        {
            await copies.TakeBooksBackAsync();
            _accountantLockGuard?.Rebaseline();
        }
        catch (AccountantFileException ex) when (ex.Error == AccountantFileError.NoSuchCopy)
        {
            // Another window answered the copy first, so there is nothing left to take back.
        }
    }

    /// <summary>Asks for an accountant's copy a client sent, and opens it.</summary>
    private static async Task OpenAccountantCopyAsync()
    {
        if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
            return;

        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Accountant's copy".Translate(),
            AllowMultiple = false,
            FileTypeFilter = [Utilities.FilePickerTypes.AccountantCopyFileType]
        });
        if (files.Count > 0)
            await OpenAccountantCopyFileAsync(files[0].Path.LocalPath);
    }

    /// <summary>Opens an accountant's copy through the usual password prompt, checks its inside against its header, and puts it on the client list.</summary>
    private static async Task OpenAccountantCopyFileAsync(string path)
    {
        CopyHeader? header = null;
        try
        {
            header = await AccountantCopyService.ReadCopyHeaderAsync(path);
        }
        catch (AccountantFileException ex)
        {
            // The usual open still runs: it opens a company file picked by mistake, and offers the update for a copy from a newer Argo Books.
            ErrorLogger?.LogWarning($"Not read as an accountant's copy: {ex.Message}", category: ErrorCategory.FileSystem);
        }

        if (!await OpenCompanyWithRetryAsync(path, "accountant-copy") || header == null || CompanyManager is not { CompanyData: { } data } manager)
            return;

        try
        {
            var manifest = await AccountantCopyService.CheckOpenedCopyAsync(manager, header);
            if (AccountantMode is { IsActive: true } mode)
                await mode.RecordCopyOpenedAsync(data, path, manifest.CopyId, manifest.DividingDate, manager.CurrentCompanyLogoPath);
        }
        catch (AccountantFileException ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Accountant's copy did not match its header");
            await ShowErrorDialogAsync("Accountant's copy".Translate(), "Failed to open file: {0}".TranslateFormat(ex.Message));
        }
    }

    /// <summary>Accountant mode on this computer, which does nothing until the accountant licence is applied.</summary>
    public static AccountantMode? AccountantMode { get; private set; }

    private static void WireAccountantMode()
    {
        var path = Path.Combine(PlatformServiceFactory.GetPlatformService().GetAppDataPath(), AccountantStore.FileName);
        var store = new AccountantStore(new EncryptionService(), () => LicenseService?.GetDeviceId() ?? string.Empty, path, ErrorLogger);
        var mode = new AccountantMode(store, new AccountantServerClient(SharedHttpClient, ErrorLogger),
            () => LicenseService?.GetLicenseKey(), () => LicenseService?.GetDeviceId() ?? string.Empty);
        AccountantMode = mode;
        PlanPasses.Reader = new SignedPlanPassReader();
        mode.OpenCopy = OpenAccountantCopyAsync;
        mode.OpenCopyFile = OpenAccountantCopyFileAsync;

        if (CompanyManager is not { } manager || _appShellViewModel is not { } shell)
            return;

        manager.CompanyOpened += (_, e) => RunAccountantStep(OnAccountantCompanyOpenedAsync(e.FilePath), "Updating the client list");
        manager.CompanyClosed += (_, _) =>
        {
            if (mode.IsActive)
                SetPlanStatus(PlanTier.Accountant);
        };
        manager.CompanySaved += (_, _) =>
        {
            if (mode.IsActive && manager.CompanyData is { } data && manager.CurrentFilePath is { } file)
                RunAccountantStep(mode.OnCompanySavedAsync(data, file), "Recording a change to a client's books");
        };

        shell.FileMenuPanelViewModel.ClientsRequested += (_, _) => OpenAccountantClients();
        shell.CompanySwitcherPanelViewModel.AllClientsRequested += (_, _) => OpenAccountantClients();
        if (_mainWindowViewModel is { } main)
            main.InviteAccountant.Sent += (_, _) => SettingsModalViewModel?.Accountant.Refresh();
    }

    private static async void RunAccountantStep(Task step, string what)
    {
        try
        {
            await step;
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.Unknown, what);
        }
    }

    /// <summary>The tier a company's features go by: under the free accountant licence, the plan accountant mode works out for that company.</summary>
    internal static PlanTier ApplyAccountantPlan(AppShellViewModel shell, PlanTier licenceTier)
    {
        var active = licenceTier == PlanTier.Accountant;
        shell.FileMenuPanelViewModel.IsAccountant = active;
        shell.CompanySwitcherPanelViewModel.ShowAllClients = active;
        if (AccountantMode is not { } mode)
            return active ? PlanTier.Free : licenceTier;

        mode.IsActive = active;
        if (!active)
            return licenceTier;

        if (!mode.IsLoaded)
            RunAccountantStep(ReapplyAfterLoadAsync(mode), "Loading the client list");
        return mode.PlanFor(CompanyManager?.CompanyData, CompanyManager?.CurrentFilePath);
    }

    private static async Task ReapplyAfterLoadAsync(AccountantMode mode)
    {
        await mode.LoadAsync();
        if (mode.IsActive)
            SetPlanStatus(PlanTier.Accountant);
    }

    /// <summary>Reads the client list before the plan is first applied, so the practice's books open with Premium.</summary>
    private static async Task PrepareAccountantModeAsync(PlanTier tier)
    {
        if (tier == PlanTier.Accountant && AccountantMode is { } mode)
            await mode.LoadAsync();
    }

    /// <summary>Shows the client list in place of the welcome screen, and checks the website for the standing and each client's status.</summary>
    private static void StartAccountantMode()
    {
        if (AccountantMode is not { IsActive: true } mode)
            return;

        if (CompanyManager is { CompanyData: { } data, CurrentFilePath: { } path })
            RunAccountantStep(mode.OnCompanyOpenedAsync(data, path, CompanyManager.CurrentCompanyLogoPath), "Updating the client list");
        else if (mode.State.OpenClientListAtStart)
        {
            OpenAccountantClients();
            return;
        }

        RunAccountantStep(RefreshAccountantAsync(mode), "Checking the accountant licence");
    }

    /// <summary>Brings the standing and client plans up to date, and applies them to the open company.</summary>
    private static async Task RefreshAccountantAsync(AccountantMode mode)
    {
        if (await mode.RefreshFromServerAsync() && mode.IsActive)
            SetPlanStatus(PlanTier.Accountant);
    }

    /// <summary>Keeps the standing and computers in use from the startup licence check, and applies a standing that changed.</summary>
    private static async Task RecordAccountantCheckAsync(LicenseValidationResult result)
    {
        if (AccountantMode is not { IsActive: true } mode)
            return;

        await mode.LoadAsync();
        var standing = result.AccountantStatus is { } status ? AccountantStandings.FromServer(status) : mode.State.Standing;
        var inUse = result.ComputersInUse ?? mode.State.Profile.ComputersInUse;
        if (standing == mode.State.Standing && inUse == mode.State.Profile.ComputersInUse)
            return;

        mode.State.Standing = standing;
        mode.State.Profile.ComputersInUse = inUse;
        await mode.SaveAsync();
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => SetPlanStatus(PlanTier.Accountant));
    }

    private static async Task OnAccountantCompanyOpenedAsync(string filePath)
    {
        if (AccountantMode is not { IsActive: true } mode || CompanyManager?.CompanyData is not { } data)
            return;

        SetPlanStatus(PlanTier.Accountant);
        await mode.OnCompanyOpenedAsync(data, filePath, CompanyManager.CurrentCompanyLogoPath);
    }

    internal static void OpenAccountantClients()
    {
        if (AccountantMode?.IsActive == true)
            _mainWindowViewModel?.AccountantClients.Open();
    }

    internal static void OpenAccountantLicence()
    {
        if (AccountantMode?.IsActive == true)
            _mainWindowViewModel?.AccountantLicence.Open();
    }

    /// <summary>Opens the sign-up, carrying the invite code from a client's invitation when there is one.</summary>
    public static void OpenAccountantSignUp(string? inviteCode = null) => _mainWindowViewModel?.AccountantSignUp.Open(inviteCode);

    internal static void OpenInviteAccountant() => _mainWindowViewModel?.InviteAccountant.Open();

    internal static void OpenSendToAccountant() => _appShellViewModel?.SendToAccountantModalViewModel.Open();

    /// <summary>Opens the upgrade window for a client who needs Premium to give their accountant the books, with the accountant's code filled in.</summary>
    public static void OpenUpgradeModalForAccountant(string? accountantCode)
    {
        OpenUpgradeModal(AccountantCodes.UpgradeSource);
        if (accountantCode != null && _appShellViewModel?.UpgradeModalViewModel is { } upgrade)
            RunAccountantStep(upgrade.PrefillAccountantCodeAsync(accountantCode), "Applying the accountant's code");
    }

    /// <summary>Opens a client's books from the client list: the accountant's copy through the copy-file feature, or the company file itself.</summary>
    internal static async Task OpenAccountantClientAsync(AccountantClient client)
    {
        if (client.FilePath is not { } path || !File.Exists(path))
        {
            await ShowErrorDialogAsync("File not found".Translate(),
                "{0}'s books are not where they were. Use Add a client file to find them again.".TranslateFormat(client.Name));
            return;
        }

        if (client is { KeptBy: ClientBooksKeeper.Client, CopyId: not null } && AccountantMode?.OpenCopyFile is { } openCopy)
            await openCopy(path);
        else
            await OpenCompanyWithRetryAsync(path, "accountant-clients");
    }

    /// <summary>Opens a company file the accountant keeps for a client and adds it to the client list.</summary>
    internal static async Task AddAccountantClientFileAsync()
    {
        if (AccountantMode is not { } mode
            || Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
            return;

        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a client's company file".Translate(),
            AllowMultiple = false,
            FileTypeFilter = [Utilities.FilePickerTypes.CompanyFileType]
        });
        if (files.Count == 0)
            return;

        var path = files[0].Path.LocalPath;
        if (!await OpenCompanyWithRetryAsync(path, "accountant-add-client") || CompanyManager?.CompanyData is not { } data)
            return;

        if (mode.IsPracticeBooks(data, path))
        {
            await ShowInfoDialogAsync("Your practice's books".Translate(),
                "This is your practice's own company, so it is not added as a client.".Translate());
            return;
        }

        await mode.AddKeptFileAsync(data, path, CompanyManager.CurrentCompanyLogoPath);
        SetPlanStatus(PlanTier.Accountant);
        AddNotification("Client added".Translate(), "{0} is on your client list.".TranslateFormat(data.Settings.Company.Name));
    }
}
