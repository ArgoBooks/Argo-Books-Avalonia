using ArgoBooks.Core.Models;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>An accountant's copy the client has given out, as Settings shows it.</summary>
public sealed record AccountantBooksOut(string AccountantName, DateTime DividingDate, DateTime Since);

/// <summary>The Accountant tab in Settings: the client's accountant and the books they hold, or on an accountant's computer the licence.</summary>
public sealed partial class AccountantSettingsViewModel : ViewModelBase
{
    /// <summary>The copy the open company has out with its accountant; set by the copy-file feature, and the section stays hidden until then.</summary>
    public static Func<AccountantBooksOut?>? BooksOut { get; set; }

    /// <summary>Takes the books back from the accountant; set by the copy-file feature.</summary>
    public static Func<Task>? TakeBooksBack { get; set; }

    private bool _loading;

    [ObservableProperty]
    private bool _isAccountant;

    public bool IsClient => !IsAccountant;

    partial void OnIsAccountantChanged(bool value) => OnPropertyChanged(nameof(IsClient));

    [ObservableProperty]
    private bool _hasAccountant;

    public bool HasNoAccountant => !HasAccountant;

    partial void OnHasAccountantChanged(bool value) => OnPropertyChanged(nameof(HasNoAccountant));

    [ObservableProperty]
    private string _accountantName = string.Empty;

    [ObservableProperty]
    private string _accountantDetail = string.Empty;

    public string AccountantInitial => AccountantName.Length > 0 ? AccountantName[..1].ToUpperInvariant() : "?";

    partial void OnAccountantNameChanged(string value) => OnPropertyChanged(nameof(AccountantInitial));

    [ObservableProperty]
    private bool _accountantVerified;

    [ObservableProperty]
    private bool _hasBooksOut;

    [ObservableProperty]
    private string _copyTitle = string.Empty;

    [ObservableProperty]
    private string _copyDetail = string.Empty;

    [ObservableProperty]
    private string _licenceTitle = string.Empty;

    [ObservableProperty]
    private string _licenceDetail = string.Empty;

    [ObservableProperty]
    private bool _licenceVerified;

    [ObservableProperty]
    private bool _openClientListAtStart = true;

    [ObservableProperty]
    private string _practiceBooks = string.Empty;

    [ObservableProperty]
    private bool _canMarkPractice;

    [ObservableProperty]
    private string _referralLink = string.Empty;

    [ObservableProperty]
    private bool _hasReferralLink;

    [ObservableProperty]
    private string _clientCount = string.Empty;

    /// <summary>Reads the tab's contents from the open company and accountant mode, each time Settings opens.</summary>
    public void Refresh()
    {
        _loading = true;
        var mode = App.AccountantMode;
        IsAccountant = mode?.IsActive == true;
        var data = App.CompanyManager?.CompanyData;

        if (IsAccountant && mode != null)
        {
            var state = mode.State;
            LicenceTitle = AccountantText.Standing(state.Standing);
            LicenceVerified = state.Standing == AccountantStanding.Verified;
            var who = AccountantText.Who(state.Profile);
            LicenceDetail = LicenceVerified
                ? "{0}. {1} level.".TranslateFormat(who, AccountantText.Level(AccountantStandings.LevelFor(state.Profile.ClientsOnPremium)))
                : who;
            OpenClientListAtStart = state.OpenClientListAtStart;
            ClientCount = state.Clients.Count == 1
                ? "1 client, shown when no company is open".Translate()
                : "{0} clients, shown when no company is open".TranslateFormat(state.Clients.Count);
            PracticeBooks = state.PracticeName is { Length: > 0 } practice ? practice : "Not chosen yet".Translate();
            CanMarkPractice = data != null && !mode.IsPracticeBooks(data, App.CompanyManager?.CurrentFilePath);
            HasReferralLink = LicenceVerified && !string.IsNullOrEmpty(state.Profile.Code);
            ReferralLink = HasReferralLink
                ? AccountantUrls.ReferralLink(state.Profile.Code!)
                : "Ready once we have checked your membership".Translate();
        }
        else if (data != null)
        {
            LoadAccountant();
            if (BooksOut?.Invoke() is { } books)
            {
                HasBooksOut = true;
                CopyTitle = "{0} has your books up to {1}".TranslateFormat(books.AccountantName, DateFormatService.Format(books.DividingDate));
                CopyDetail = "Since {0}. You can keep working on anything after that date.".TranslateFormat(DateFormatService.Format(books.Since));
            }
            else
            {
                HasBooksOut = false;
            }

            _ = RefreshLinkedAccountantAsync(data);
        }
        _loading = false;
    }

    private void LoadAccountant()
    {
        var company = App.CompanyManager?.CompanyData?.Settings.Company;
        HasAccountant = !string.IsNullOrWhiteSpace(company?.AccountantName) || !string.IsNullOrWhiteSpace(company?.AccountantEmail);
        AccountantName = company?.AccountantName is { Length: > 0 } name ? name : company?.AccountantEmail ?? string.Empty;
        AccountantVerified = company?.AccountantVerified == true;

        var parts = new[] { company?.AccountantFirm, company?.AccountantEmail }.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        AccountantDetail = company?.AccountantInvitedAt is { } invited && !AccountantVerified && string.IsNullOrEmpty(company.AccountantCode)
            ? "Invited {0}, not joined yet".TranslateFormat(DateFormatService.Format(invited.ToLocalTime()))
            : string.Join(" · ", parts);
    }

    /// <summary>Asks the website whether the accountant has joined, and keeps their firm, code and verified badge in the company.</summary>
    private async Task RefreshLinkedAccountantAsync(Core.Data.CompanyData data)
    {
        if (App.AccountantMode is not { } mode || string.IsNullOrEmpty(data.Settings.CompanyId))
            return;

        var linked = await mode.Server.GetLinkedAccountantAsync(CompanyIdentity.Hash(data.Settings.CompanyId));
        if (linked == null || App.CompanyManager?.CompanyData != data)
            return;

        var company = data.Settings.Company;
        if (company.AccountantName == linked.Name && company.AccountantFirm == linked.Firm && company.AccountantVerified == linked.Verified
            && company.AccountantCode == linked.Code && (linked.Email == null || company.AccountantEmail == linked.Email))
            return;

        company.AccountantName = linked.Name;
        company.AccountantFirm = linked.Firm;
        company.AccountantEmail = linked.Email ?? company.AccountantEmail;
        company.AccountantVerified = linked.Verified;
        company.AccountantCode = linked.Code;
        await App.SaveSettingChangeAsync("the accountant's details");
        LoadAccountant();
    }

    partial void OnOpenClientListAtStartChanged(bool value)
    {
        if (!_loading && App.AccountantMode is { } mode)
            _ = mode.SetOpenClientListAtStartAsync(value);
    }

    [RelayCommand]
    private static void InviteAccountant() => App.OpenInviteAccountant();

    [RelayCommand]
    private static void FindAccountant() => UrlHelper.SafeOpenUrl(AccountantUrls.Find);

    [RelayCommand]
    private static void SendBooks() => App.OpenSendToAccountant();

    [RelayCommand]
    private async Task RemoveAccountant()
    {
        if (App.CompanyManager?.CompanyData is not { } data)
            return;

        if (!await App.ConfirmDialogAsync("Remove this accountant".Translate(),
                "Remove {0} as your accountant? They keep anything you have already sent them.".TranslateFormat(AccountantName),
                "Remove".Translate(), "Cancel".Translate()))
            return;

        var company = data.Settings.Company;
        company.AccountantName = null;
        company.AccountantEmail = null;
        company.AccountantFirm = null;
        company.AccountantCode = null;
        company.AccountantVerified = false;
        company.AccountantInvitedAt = null;
        await App.SaveSettingChangeAsync("the accountant's details");
        LoadAccountant();
    }

    [RelayCommand]
    private async Task TakeBack()
    {
        if (TakeBooksBack is { } takeBack)
            await takeBack();
        Refresh();
    }

    [RelayCommand]
    private static void Join() => App.OpenAccountantSignUp();

    [RelayCommand]
    private static void ManageLicence() => App.OpenAccountantLicence();

    [RelayCommand]
    private static void OpenClients() => App.OpenAccountantClients();

    [RelayCommand]
    private async Task MarkPractice()
    {
        if (App.AccountantMode is not { } mode || App.CompanyManager is not { CompanyData: { } data, CurrentFilePath: { } path })
            return;

        if (!await App.ConfirmDialogAsync("Your practice's books".Translate(),
                "Mark {0} as your practice's own books? It gets every Premium feature while your licence is verified.".TranslateFormat(data.Settings.Company.Name),
                "Mark as my practice".Translate(), "Cancel".Translate()))
            return;

        await mode.MarkPracticeAsync(data, path);
        App.SetPlanStatus(PlanTier.Accountant);
        Refresh();
    }

    [RelayCommand]
    private async Task CopyLink()
    {
        if (App.AccountantMode?.State.Profile.Code is { } code && HasReferralLink && await App.CopyToClipboardAsync(AccountantUrls.ReferralUrl(code)))
            App.AddNotification("Copied".Translate(), "Your referral link is on the clipboard.".Translate());
    }
}
