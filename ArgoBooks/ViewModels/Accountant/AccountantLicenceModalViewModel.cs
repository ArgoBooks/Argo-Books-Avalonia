using System.Collections.ObjectModel;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The accountant's licence: verification, computers, the practice's books, the referral link and what it has earned.</summary>
public partial class AccountantLicenceModalViewModel : ViewModelBase
{
    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _who = string.Empty;

    [ObservableProperty]
    private string _standingTitle = string.Empty;

    [ObservableProperty]
    private string _standingDetail = string.Empty;

    [ObservableProperty]
    private bool _isVerified;

    [ObservableProperty]
    private bool _isPending;

    [ObservableProperty]
    private string _level = string.Empty;

    [ObservableProperty]
    private string _computers = string.Empty;

    [ObservableProperty]
    private string _practiceBooks = string.Empty;

    [ObservableProperty]
    private bool _canMarkPractice;

    [ObservableProperty]
    private string _referralLink = string.Empty;

    [ObservableProperty]
    private string _referralCode = string.Empty;

    [ObservableProperty]
    private bool _hasReferralCode;

    [ObservableProperty]
    private bool _givesToClients;

    [ObservableProperty]
    private bool _paysAccountant = true;

    [ObservableProperty]
    private string _earnedDetail = string.Empty;

    [ObservableProperty]
    private string _levelProgressText = string.Empty;

    [ObservableProperty]
    private double _levelProgress;

    [ObservableProperty]
    private double _levelTarget = AccountantStandings.SilverClients;

    [ObservableProperty]
    private string _listing = string.Empty;

    [ObservableProperty]
    private string? _rewardError;

    public ObservableCollection<AccountantCount> Counts { get; } = [];

    private bool _loading;

    private static AccountantMode? Mode => App.AccountantMode;

    public void Open()
    {
        if (Mode is not { } mode)
            return;

        RewardError = null;
        Load(mode);
        IsOpen = true;
        _ = RefreshAsync(mode);
    }

    private async Task RefreshAsync(AccountantMode mode)
    {
        if (await mode.RefreshFromServerAsync() && IsOpen)
            Load(mode);
    }

    private void Load(AccountantMode mode)
    {
        _loading = true;
        var state = mode.State;
        var profile = state.Profile;

        Who = AccountantText.Who(profile);
        StandingTitle = AccountantText.Standing(state.Standing);
        StandingDetail = AccountantText.StandingDetail(profile, state.Standing);
        IsVerified = state.Standing == AccountantStanding.Verified;
        IsPending = state.Standing == AccountantStanding.Pending;

        var paying = profile.ClientsOnPremium;
        var level = AccountantStandings.LevelFor(paying);
        Level = AccountantText.Level(level);
        LevelTarget = AccountantStandings.NextLevelClients(level) ?? AccountantStandings.GoldClients;
        LevelProgress = Math.Min(paying, LevelTarget);
        LevelProgressText = AccountantText.LevelProgress(paying);

        Counts.Clear();
        Counts.Add(new AccountantCount(profile.ClientsLinked.ToString(), "Clients linked".Translate()));
        Counts.Add(new AccountantCount(profile.ClientsOnPremium.ToString(), "Clients on Premium".Translate()));
        Counts.Add(new AccountantCount(profile.ReferredCustomers.ToString(), "Referred customers".Translate()));
        Counts.Add(profile.RewardMode == AccountantRewardMode.GiveToClients
            ? new AccountantCount(AccountantText.Cad(profile.SavedByClients), "Saved by your clients".Translate())
            : new AccountantCount(AccountantText.Cad(profile.Earned), "Earned".Translate()));

        EarnedDetail = profile.RewardMode == AccountantRewardMode.GiveToClients
            ? "Your clients pay half price for their first year, and you are paid nothing.".Translate()
            : profile.NextPayout is { } payout
                ? "{0} paid so far. Next payout {1}, to {2}.".TranslateFormat(AccountantText.Cad(profile.Paid), DateFormatService.Format(payout),
                    string.IsNullOrWhiteSpace(profile.PayoutEmail) ? "PayPal".Translate() : profile.PayoutEmail)
                : "{0} paid so far.".TranslateFormat(AccountantText.Cad(profile.Paid));

        HasReferralCode = IsVerified && !string.IsNullOrEmpty(profile.Code);
        ReferralCode = profile.Code?.ToUpperInvariant() ?? string.Empty;
        ReferralLink = HasReferralCode ? AccountantUrls.ReferralLink(profile.Code!) : "Your link is ready once we have checked your membership.".Translate();

        GivesToClients = profile.RewardMode == AccountantRewardMode.GiveToClients;
        PaysAccountant = !GivesToClients;

        Computers = AccountantText.Computers(profile.ComputersInUse, PlanTiers.ComputerLimit(PlanTier.Accountant));

        var openName = App.CompanyManager?.CompanyData?.Settings.Company.Name;
        var openIsPractice = mode.IsPracticeBooks(App.CompanyManager?.CompanyData, App.CompanyManager?.CurrentFilePath);
        PracticeBooks = state.PracticeName is { Length: > 0 } practice
            ? IsVerified
                ? "{0}, with every Premium feature".TranslateFormat(practice)
                : "{0}, with Premium once we have checked your membership".TranslateFormat(practice)
            : "Open your practice's own company file, then mark it here.".Translate();
        CanMarkPractice = openName != null && !openIsPractice;

        Listing = profile.Listed
            ? string.IsNullOrWhiteSpace(profile.Listing) ? "Listed".Translate() : profile.Listing
            : "Not listed".Translate();
        _loading = false;
    }

    partial void OnGivesToClientsChanged(bool value)
    {
        PaysAccountant = !value;
        if (!_loading)
            _ = SetRewardModeAsync(value ? AccountantRewardMode.GiveToClients : AccountantRewardMode.PayMe);
    }

    partial void OnPaysAccountantChanged(bool value)
    {
        if (!_loading && value == GivesToClients)
            GivesToClients = !value;
    }

    private async Task SetRewardModeAsync(AccountantRewardMode mode)
    {
        if (Mode is not { } accountant)
            return;

        RewardError = null;
        if (await accountant.SetRewardModeAsync(mode))
        {
            Load(accountant);
            return;
        }

        RewardError = "Could not reach Argo to change this. Try again in a moment.".Translate();
        Load(accountant);
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private async Task CopyLink()
    {
        if (Mode?.State.Profile.Code is { } code && HasReferralCode && await App.CopyToClipboardAsync(AccountantUrls.ReferralUrl(code)))
            App.AddNotification("Copied".Translate(), "Your referral link is on the clipboard.".Translate());
    }

    [RelayCommand]
    private async Task CopyCode()
    {
        if (HasReferralCode && await App.CopyToClipboardAsync(ReferralCode))
            App.AddNotification("Copied".Translate(), "Your accountant's code is on the clipboard.".Translate());
    }

    [RelayCommand]
    private async Task MarkPractice()
    {
        if (Mode is not { } mode || App.CompanyManager is not { CompanyData: { } data, CurrentFilePath: { } path })
            return;

        if (!await App.ConfirmDialogAsync("Your practice's books".Translate(),
                "Mark {0} as your practice's own books? It gets every Premium feature while your licence is verified.".TranslateFormat(data.Settings.Company.Name),
                "Mark as my practice".Translate(), "Cancel".Translate()))
            return;

        await mode.MarkPracticeAsync(data, path);
        App.SetPlanStatus(PlanTier.Accountant);
        Load(mode);
    }

    [RelayCommand]
    private static void OpenDashboard() => UrlHelper.SafeOpenUrl(AccountantUrls.Dashboard);
}
