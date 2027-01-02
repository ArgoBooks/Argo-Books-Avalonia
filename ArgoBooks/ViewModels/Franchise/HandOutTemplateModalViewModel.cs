using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A location the template can be handed to.</summary>
public sealed record HandOutChoice(FranchiseLocation Location, string Label);

/// <summary>Writes the template file for one location, with its agreement's fees and the key its reports are locked with, and sends it to the franchisee.</summary>
public partial class HandOutTemplateModalViewModel : ViewModelBase
{
    private FranchiseTemplate? _template;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private HandOutChoice? _selectedLocation;

    partial void OnSelectedLocationChanged(HandOutChoice? value) => Describe();

    [ObservableProperty]
    private string _franchiseeName = string.Empty;

    [ObservableProperty]
    private string _franchiseeDetail = string.Empty;

    [ObservableProperty]
    private string _franchiseeInitial = string.Empty;

    [ObservableProperty]
    private bool _throughArgo = true;

    [ObservableProperty]
    private bool _saveTheFile;

    [ObservableProperty]
    private string _throughArgoDetail = string.Empty;

    [ObservableProperty]
    private string _nextText = string.Empty;

    [ObservableProperty]
    private List<string> _holds = [];

    public List<HandOutChoice> Locations { get; private set; } = [];

    public void Open(FranchiseLocation? location)
    {
        var books = FranchiseHubViewModel.BooksOf(App.CompanyManager?.CompanyData);
        if (books == null)
            return;
        _template = books.Template;
        Subtitle = "{0}, version {1}".TranslateFormat(_template.SystemName, _template.Version);
        Locations = books.Locations.Select(l => new HandOutChoice(l, "{0}, {1}".TranslateFormat(l.Title, l.City))).ToList();
        OnPropertyChanged(nameof(Locations));
        SelectedLocation = Locations.FirstOrDefault(l => l.Location == location) ?? Locations.FirstOrDefault();
        ThroughArgo = true;
        SaveTheFile = false;
        Describe();
        IsOpen = true;
    }

    private void Describe()
    {
        if (_template is not { } template || SelectedLocation?.Location is not { } location)
            return;
        FranchiseeName = location.Owner;
        FranchiseeDetail = "{0} · {1}".TranslateFormat(location.LegalName, location.Email);
        FranchiseeInitial = location.Owner.Length > 0 ? location.Owner[..1] : "?";
        var fees = template.Fees.Select(location.Agreement.FeeFor).Select(f => f.Basis == FeeBasis.PercentOfGrossSales
            ? "{0} {1}".TranslateFormat(f.Name.ToLowerInvariant(), FranchiseText.Percent(f.Rate))
            : "{0} {1} a month".TranslateFormat(f.Name.ToLowerInvariant(), FranchiseText.Money(f.Rate)));
        var provinceName = FranchiseText.ProvinceName(location.Province);
        Holds =
        [
            "{0} accounts as the company's categories, with their numbers".TranslateFormat(template.Accounts.Count),
            "{0} menu items at the suggested prices".TranslateFormat(template.Menu.Count),
            "{0} tax codes at {1}'s rates".TranslateFormat(template.TaxCodes.Count, provinceName),
            "The monthly report's {0} lines".TranslateFormat(template.ReportLayout.Count),
            "This location's fees: {0}, with {1} {2}".TranslateFormat(string.Join(", ", fees), RoyaltyCalculator.TaxNameFor(location.Province),
                FranchiseText.Percent(RoyaltyCalculator.FeeTaxRate(location.Province, FranchiseHubViewModel.Today))),
            "Reports due by the {0} of each month, to {1}".TranslateFormat(Ordinal(template.ReportDueDay), template.HeadOffice.ReportsEmail),
            "The key only this location's reports are locked with".Translate()
        ];
        ThroughArgoDetail = "Argo emails {0} a link to the file that lasts 14 days.".TranslateFormat(location.Email);
        NextText = "{0} opens the file in Argo Books and starts the company from it. Its books begin with your accounts, menu and tax codes, and every monthly report it sends comes to you.".TranslateFormat(
            location.Owner.Split(' ')[0]);
    }

    public static string Ordinal(int day) => day switch
    {
        1 or 21 or 31 => $"{day}st",
        2 or 22 => $"{day}nd",
        3 or 23 => $"{day}rd",
        _ => $"{day}th"
    };

    [RelayCommand]
    private void Close() => IsOpen = false;

    /// <summary>Raised to write the location's file and send or save it; the app closes the window once it has gone.</summary>
    public event EventHandler<HandOutRequest>? SendRequested;

    [RelayCommand]
    private void Send()
    {
        if (_template != null && SelectedLocation?.Location is { } location)
            SendRequested?.Invoke(this, new HandOutRequest(location, ThroughArgo));
    }
}

/// <summary>A location to hand the template to, and whether Argo sends it or it is saved.</summary>
public sealed record HandOutRequest(FranchiseLocation Location, bool ThroughArgo);
