using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A label and its value, shown side by side.</summary>
public sealed record AccountantFact(string Label, string Value);

/// <summary>Join Argo accountants: the sign-up form, sent to the website, which answers with the accountant licence.</summary>
public partial class AccountantSignUpModalViewModel : ViewModelBase
{
    /// <summary>The professional bodies each country's accountants and bookkeepers belong to; proper names, so they are not translated.</summary>
    internal static readonly IReadOnlyDictionary<string, string[]> BodiesByCountry = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["Canada"] = ["CPA", "Institute of Professional Bookkeepers of Canada", "Canadian Bookkeepers Association"],
        ["United States"] = ["CPA", "IRS Enrolled Agent", "AIPB Certified Bookkeeper", "NACPB"],
        ["United Kingdom"] = ["ICAEW", "ACCA", "CIMA", "ICAS", "AAT", "ICB", "IAB", "ATT", "CIOT"],
        ["Ireland"] = ["Chartered Accountants Ireland", "CPA Ireland", "ACCA"],
        ["India"] = ["ICAI", "ICMAI", "GST Practitioner"],
        ["Australia"] = ["CPA Australia", "CA ANZ", "IPA", "ICB Australia", "Tax Practitioners Board"],
        ["New Zealand"] = ["CA ANZ", "CPA Australia", "ICNZB"],
        ["South Africa"] = ["SAICA", "SAIPA", "SAIT", "ICB South Africa"],
        ["Singapore"] = ["ISCA", "ACCA"],
    };

    private static string BookkeepingBusiness => "I run a bookkeeping business".Translate();

    private static string OtherBody => "Another professional body".Translate();

    public AccountantSignUpModalViewModel()
    {
        foreach (var country in Countries.AllWithPriorityFirst)
            CountryNames.Add(country.Name);
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _fullName = string.Empty;

    [ObservableProperty]
    private string _firm = string.Empty;

    [ObservableProperty]
    private string _email = string.Empty;

    [ObservableProperty]
    private string _phone = string.Empty;

    [ObservableProperty]
    private string? _country;

    [ObservableProperty]
    private string? _region;

    [ObservableProperty]
    private string _city = string.Empty;

    [ObservableProperty]
    private string? _body;

    [ObservableProperty]
    private string _otherBodyName = string.Empty;

    [ObservableProperty]
    private string _membershipNumber = string.Empty;

    [ObservableProperty]
    private string _website = string.Empty;

    [ObservableProperty]
    private bool _listInDirectory = true;

    [ObservableProperty]
    private bool _agreesToTerms;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private bool _isSubmitting;

    /// <summary>The code from a client's invitation, which links that client once the accountant joins.</summary>
    public string? InviteCode { get; set; }

    public ObservableCollection<string> Benefits { get; } = [];

    public ObservableCollection<AccountantFact> Steps { get; } = [];

    public ObservableCollection<string> CountryNames { get; } = [];

    public ObservableCollection<string> Regions { get; } = [];

    public ObservableCollection<string> Bodies { get; } = [];

    /// <summary>Countries with a list of provinces or states pick from it, and the rest type it in.</summary>
    public bool HasRegionList => Regions.Count > 0;

    public bool TypesRegion => !HasRegionList;

    public string RegionLabel => global::ArgoBooks.Data.Regions.LabelFor(Country).Translate();

    public bool IsBookkeepingBusiness => Body == BookkeepingBusiness;

    public bool TypesBodyName => Body == OtherBody;

    /// <summary>A bookkeeping business with no body proves itself with its registration number instead.</summary>
    public string NumberLabel => IsBookkeepingBusiness ? "Business registration number".Translate()
        : Body == "GST Practitioner" ? "Enrolment ID".Translate()
        : Body == "Tax Practitioners Board" ? "BAS or tax agent number".Translate()
        : "Membership number".Translate();

    public string WebsiteLabel => IsBookkeepingBusiness ? "Website".Translate() : "Website or LinkedIn (optional)".Translate();

    partial void OnCountryChanged(string? value)
    {
        Regions.Clear();
        foreach (var region in global::ArgoBooks.Data.Regions.For(value) ?? [])
            Regions.Add(region.Name);
        Region = null;

        Bodies.Clear();
        foreach (var body in BodiesByCountry.GetValueOrDefault(value ?? string.Empty) ?? [OtherBody])
            Bodies.Add(body);
        Bodies.Add(BookkeepingBusiness);
        Body = Bodies[0];

        OnPropertyChanged(nameof(HasRegionList));
        OnPropertyChanged(nameof(TypesRegion));
        OnPropertyChanged(nameof(RegionLabel));
    }

    partial void OnBodyChanged(string? value)
    {
        OnPropertyChanged(nameof(IsBookkeepingBusiness));
        OnPropertyChanged(nameof(TypesBodyName));
        OnPropertyChanged(nameof(NumberLabel));
        OnPropertyChanged(nameof(WebsiteLabel));
    }

    public void Open(string? inviteCode = null)
    {
        InviteCode = inviteCode;
        Error = null;
        Benefits.Clear();
        Benefits.Add("A list of every client, with what is due next and who has the books".Translate());
        Benefits.Add("Work on a client's books from a copy they send, then send your changes back".Translate());
        Benefits.Add("Premium for your practice's own books once we check your membership".Translate());
        Benefits.Add("A reward for each client who subscribes through your link".Translate());
        Benefits.Add("A listing in Find an Argo accountant".Translate());

        Steps.Clear();
        Steps.Add(new AccountantFact("1", "Join here. Accountant mode works straight away.".Translate()));
        Steps.Add(new AccountantFact("2", "We check your membership, usually within 2 working days.".Translate()));
        Steps.Add(new AccountantFact("3", "We email you a link to set the password for your accountant dashboard.".Translate()));

        if (Country == null)
        {
            var companyCountry = App.CompanyManager?.CompanyData?.Settings.Company.Country;
            Country = CountryNames.FirstOrDefault(c => string.Equals(c, companyCountry, StringComparison.OrdinalIgnoreCase)) ?? CountryNames.FirstOrDefault();
        }

        IsOpen = true;
    }

    [RelayCommand]
    private void Close()
    {
        if (!IsSubmitting)
            IsOpen = false;
    }

    [RelayCommand]
    private static void OpenTerms() => UrlHelper.SafeOpenUrl(AccountantUrls.Terms);

    /// <summary>The first thing missing from the form, or null when it can be sent.</summary>
    internal string? Problem()
    {
        if (string.IsNullOrWhiteSpace(FullName)) return "Enter your full name.".Translate();
        if (string.IsNullOrWhiteSpace(Firm)) return "Enter your firm's name.".Translate();
        if (!DataValidator.IsValidEmail(Email.Trim())) return "Enter a valid work email.".Translate();
        if (string.IsNullOrWhiteSpace(Country)) return "Choose your country.".Translate();
        if (TypesBodyName && string.IsNullOrWhiteSpace(OtherBodyName)) return "Enter your professional body.".Translate();
        if (string.IsNullOrWhiteSpace(MembershipNumber))
            return IsBookkeepingBusiness ? "Enter your business registration number.".Translate() : "Enter your membership number.".Translate();
        if (IsBookkeepingBusiness && string.IsNullOrWhiteSpace(Website)) return "Enter your business's website.".Translate();
        if (!AgreesToTerms) return "Agree to the Argo accountants terms to join.".Translate();
        return null;
    }

    [RelayCommand]
    private async Task Join()
    {
        if (IsSubmitting || App.AccountantMode is not { } mode || App.LicenseService is not { } licence)
            return;

        Error = Problem();
        if (Error != null)
            return;

        // Joining puts the accountant licence on this computer in place of a Premium key, so the owner of a paid key is asked first.
        if (licence.LoadPlanTier() is not (PlanTier.Free or PlanTier.Accountant)
            && !await App.ConfirmDialogAsync("Join Argo accountants".Translate(),
                "This computer's Premium key is replaced by your accountant licence. Your practice's books get Premium again once we check your membership.".Translate(),
                "Join".Translate(), "Cancel".Translate()))
            return;

        var application = new AccountantApplication
        {
            FullName = FullName.Trim(),
            Firm = Firm.Trim(),
            Email = Email.Trim(),
            Phone = string.IsNullOrWhiteSpace(Phone) ? null : Phone.Trim(),
            Country = Country!,
            Region = string.IsNullOrWhiteSpace(Region) ? null : Region.Trim(),
            City = string.IsNullOrWhiteSpace(City) ? null : City.Trim(),
            Body = IsBookkeepingBusiness ? null : TypesBodyName ? OtherBodyName.Trim() : Body,
            MembershipNumber = MembershipNumber.Trim(),
            Website = string.IsNullOrWhiteSpace(Website) ? null : Website.Trim(),
            ListInDirectory = ListInDirectory,
            AgreesToTerms = AgreesToTerms,
            InviteCode = InviteCode
        };

        IsSubmitting = true;
        try
        {
            var result = await mode.Server.ApplyAsync(application, licence.GetDeviceId());
            if (!result.Success || string.IsNullOrEmpty(result.LicenceKey))
            {
                Error = string.IsNullOrWhiteSpace(result.Message)
                    ? "We could not send your details. Check your connection and try again.".Translate()
                    : result.Message;
                return;
            }

            await licence.SaveLicenseAsync(true, result.LicenceKey, PlanTiers.ToServer(PlanTier.Accountant));
            await mode.LoadAsync();
            await mode.RecordApplicationAsync(application, result.Standing);
            App.SetPlanStatus(PlanTier.Accountant);

            IsSubmitting = false;
            IsOpen = false;
            App.OpenAccountantClients();
            await App.ShowInfoDialogAsync("Welcome to Argo accountants".Translate(),
                "Accountant mode is on. We will email you once we have checked your membership, and a link to set the password for your accountant dashboard.".Translate());
        }
        finally
        {
            IsSubmitting = false;
        }
    }
}
