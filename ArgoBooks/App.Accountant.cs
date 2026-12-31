using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace ArgoBooks;

/// <summary>Accountant mode: the accountant licence's plan for each company, the client list and the accountant's windows.</summary>
public partial class App
{
    /// <summary>Accountant mode on this computer, which does nothing until the accountant licence is applied.</summary>
    public static AccountantMode? AccountantMode { get; private set; }

    private static void WireAccountantMode()
    {
        var path = Path.Combine(PlatformServiceFactory.GetPlatformService().GetAppDataPath(), AccountantStore.FileName);
        var store = new AccountantStore(new EncryptionService(), () => LicenseService?.GetDeviceId() ?? string.Empty, path, ErrorLogger);
        var mode = new AccountantMode(store, new AccountantServerClient(SharedHttpClient, ErrorLogger),
            () => LicenseService?.GetLicenseKey(), () => LicenseService?.GetDeviceId() ?? string.Empty);
        AccountantMode = mode;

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
