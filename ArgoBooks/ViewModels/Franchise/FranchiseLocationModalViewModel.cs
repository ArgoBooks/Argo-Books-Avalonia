using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One fee in a location's agreement: the system's rate beside the location's own.</summary>
public partial class LocationFeeRow(string name, string basis, string systemRate, string rate, bool isPercent) : ObservableObject
{
    public string Name { get; } = name;

    public string Basis { get; } = basis;

    public string SystemRate { get; } = systemRate;

    public bool IsPercent { get; } = isPercent;

    [ObservableProperty]
    private string _rate = rate;
}

/// <summary>A franchised location as head office keeps it: where it is, who owns it, and the terms of its agreement that the statement uses.</summary>
public partial class FranchiseLocationModalViewModel : ViewModelBase
{
    private FranchiseLocation? _location;

    public event EventHandler<FranchiseLocation?>? HandOutRequested;

    public event EventHandler? Saved;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _number = string.Empty;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _address = string.Empty;

    [ObservableProperty]
    private string _city = string.Empty;

    [ObservableProperty]
    private string _province = string.Empty;

    [ObservableProperty]
    private string _legalName = string.Empty;

    [ObservableProperty]
    private string _owner = string.Empty;

    [ObservableProperty]
    private string _email = string.Empty;

    [ObservableProperty]
    private string _phone = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _opened;

    [ObservableProperty]
    private DateTimeOffset? _signed;

    [ObservableProperty]
    private DateTimeOffset? _termEnds;

    [ObservableProperty]
    private string _taxText = string.Empty;

    [ObservableProperty]
    private string _accountEnding = string.Empty;

    [ObservableProperty]
    private bool _byDebit;

    [ObservableProperty]
    private bool _byTransfer;

    [ObservableProperty]
    private string _templateText = string.Empty;

    [ObservableProperty]
    private string _customerText = string.Empty;

    public List<string> Provinces { get; } = ["Alberta", "British Columbia", "Manitoba", "Ontario", "Saskatchewan"];

    public List<LocationFeeRow> Fees { get; private set; } = [];

    public void Open(FranchiseLocation? location)
    {
        var books = FranchiseHubViewModel.BooksOf(App.CompanyManager?.CompanyData);
        if (books == null)
            return;
        var today = FranchiseHubViewModel.Today;
        location ??= new FranchiseLocation
        {
            Number = books.Locations.Select(l => l.Number).DefaultIfEmpty(100).Max() + 1,
            Province = "ON",
            Opened = today,
            Agreement = new FranchiseAgreement { Signed = today, TermEnds = today.AddYears(10) },
            ReportKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
        };
        _location = location;
        var template = books.Template;
        Title = books.Locations.Contains(location) ? "Location {0}".TranslateFormat(location.Title) : "New location".Translate();
        Number = location.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Name = location.Name;
        Address = location.Address;
        City = location.City;
        Province = FranchiseText.ProvinceName(location.Province);
        LegalName = location.LegalName;
        Owner = location.Owner;
        Email = location.Email;
        Phone = location.Phone ?? string.Empty;
        Opened = new DateTimeOffset(location.Opened);
        Signed = new DateTimeOffset(location.Agreement.Signed);
        TermEnds = new DateTimeOffset(location.Agreement.TermEnds);
        AccountEnding = location.Agreement.AccountEnding ?? string.Empty;
        ByDebit = location.Agreement.Collection == FeeCollection.PreAuthorizedDebit;
        ByTransfer = !ByDebit;

        Fees = template.Fees.Select(fee =>
        {
            var own = location.Agreement.FeeFor(fee);
            var percent = fee.Basis == FeeBasis.PercentOfGrossSales;
            string Text(decimal rate) => percent ? rate.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) : rate.ToString("0.00", System.Globalization.CultureInfo.CurrentCulture);
            return new LocationFeeRow(fee.Name, percent ? "% of gross sales".Translate() : "a month".Translate(),
                percent ? FranchiseText.Percent(fee.Rate) : FranchiseText.Money(fee.Rate), Text(own.Rate), percent);
        }).ToList();
        OnPropertyChanged(nameof(Fees));

        var rate = RoyaltyCalculator.TaxRateFor(template, location.Province);
        TaxText = "{0} {1}, since the location is in {2}".TranslateFormat(RoyaltyCalculator.TaxNameFor(location.Province),
            FranchiseText.Percent(rate), FranchiseText.ProvinceName(location.Province));
        TemplateText = location.TemplateHandedOut is { } handed
            ? "Version {0}, handed out {1}. The file holds this location's key, so only you can open its reports.".TranslateFormat(
                location.TemplateVersion ?? template.Version, Services.DateFormatService.Format(handed))
            : "Not handed out yet.".Translate();
        var customer = location.CustomerId == null ? null : App.CompanyManager?.CompanyData?.GetCustomer(location.CustomerId);
        CustomerText = customer == null
            ? "Fees are invoiced to a customer made for the location.".Translate()
            : "Fees are invoiced to {0}, a customer in your books.".TranslateFormat(customer.CompanyName ?? customer.Name);
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void Save()
    {
        var books = FranchiseHubViewModel.BooksOf(App.CompanyManager?.CompanyData);
        if (_location != null && books != null)
        {
            _location.Name = Name.Trim();
            _location.Address = Address.Trim();
            _location.City = City.Trim();
            _location.LegalName = LegalName.Trim();
            _location.Owner = Owner.Trim();
            _location.Email = Email.Trim();
            _location.Phone = string.IsNullOrWhiteSpace(Phone) ? null : Phone.Trim();
            if (Opened is { } opened)
                _location.Opened = opened.Date;
            if (Signed is { } signed)
                _location.Agreement.Signed = signed.Date;
            if (TermEnds is { } ends)
                _location.Agreement.TermEnds = ends.Date;
            _location.Agreement.Collection = ByDebit ? FeeCollection.PreAuthorizedDebit : FeeCollection.Transfer;
            _location.Agreement.AccountEnding = string.IsNullOrWhiteSpace(AccountEnding) ? null : AccountEnding.Trim();
            _location.Agreement.Rates.Clear();
            foreach (var (fee, row) in books.Template.Fees.Zip(Fees))
            {
                if (decimal.TryParse(row.Rate, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.CurrentCulture, out var rate) && rate != fee.Rate)
                    _location.Agreement.Rates[fee.Key] = rate;
            }
            if (!books.Locations.Contains(_location))
                books.Locations.Add(_location);
        }
        IsOpen = false;
        Saved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void HandOut() => HandOutRequested?.Invoke(this, _location);
}
