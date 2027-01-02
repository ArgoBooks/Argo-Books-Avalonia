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

    public List<string> Provinces { get; } = [.. FranchiseTax.Provinces.Select(FranchiseText.ProvinceName)];

    [ObservableProperty]
    private string _errorText = string.Empty;

    [ObservableProperty]
    private bool _hasError;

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
        ErrorText = string.Empty;
        HasError = false;
        Opened = location.Opened;
        Signed = location.Agreement.Signed;
        TermEnds = location.Agreement.TermEnds;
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

        var rate = RoyaltyCalculator.FeeTaxRate(location.Province, FranchiseHubViewModel.Today);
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

    /// <summary>Why the location can't be saved as it is, or null when it can.</summary>
    private string? Problem(FranchiseBooks books, Dictionary<string, decimal> rates)
    {
        if (string.IsNullOrWhiteSpace(Name))
            return "Give the location a name.".Translate();
        if (string.IsNullOrWhiteSpace(LegalName))
            return "Enter the franchisee's company.".Translate();
        if (string.IsNullOrWhiteSpace(Email) || !System.Text.RegularExpressions.Regex.IsMatch(Email.Trim(), @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            return "Enter the email the franchisee's reports and template go to.".Translate();
        if (Provinces.IndexOf(Province) < 0)
            return "Choose the province the location is in.".Translate();
        if (Signed is { } signed && TermEnds is { } ends && ends.Date <= signed.Date)
            return "The agreement has to end after it is signed.".Translate();
        if (ByDebit && !string.IsNullOrWhiteSpace(AccountEnding) && !System.Text.RegularExpressions.Regex.IsMatch(AccountEnding.Trim(), "^[0-9]{3,4}$"))
            return "The account ending is the last three or four digits of the bank account.".Translate();
        foreach (var (fee, row) in books.Template.Fees.Zip(Fees))
        {
            if (!decimal.TryParse(row.Rate, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.CurrentCulture, out var rate) || rate < 0m
                || fee.Basis == FeeBasis.PercentOfGrossSales && rate > 100m)
                return "Enter {0} as a number.".TranslateFormat(fee.Name.ToLowerInvariant());
            if (rate != fee.Rate)
                rates[fee.Key] = rate;
        }
        return null;
    }

    [RelayCommand]
    private void Save()
    {
        var data = App.CompanyManager?.CompanyData;
        var books = FranchiseHubViewModel.BooksOf(data);
        if (_location == null || books == null || data == null)
            return;
        var rates = new Dictionary<string, decimal>();
        if (Problem(books, rates) is { } problem)
        {
            ErrorText = problem;
            HasError = true;
            return;
        }
        var number = _location.Number;
        var isNew = !books.Locations.Contains(_location);
        var draft = _location;
        Services.FranchiseSteps.Run(data, isNew ? "Add location {0}".TranslateFormat(number) : "Edit location {0}".TranslateFormat(number), d =>
        {
            var held = isNew ? draft : d.Franchise!.Locations.First(l => l.Number == number);
            held.Name = Name.Trim();
            held.Address = Address.Trim();
            held.City = City.Trim();
            held.Province = FranchiseTax.Provinces[Provinces.IndexOf(Province)];
            held.LegalName = LegalName.Trim();
            held.Owner = Owner.Trim();
            held.Email = Email.Trim();
            held.Phone = string.IsNullOrWhiteSpace(Phone) ? null : Phone.Trim();
            if (Opened is { } opened)
                held.Opened = opened.Date;
            if (Signed is { } signed)
                held.Agreement.Signed = signed.Date;
            if (TermEnds is { } ends)
                held.Agreement.TermEnds = ends.Date;
            held.Agreement.Collection = ByDebit ? FeeCollection.PreAuthorizedDebit : FeeCollection.Transfer;
            held.Agreement.AccountEnding = ByDebit && !string.IsNullOrWhiteSpace(AccountEnding) ? AccountEnding.Trim() : null;
            held.Agreement.Rates = rates;
            if (isNew)
                d.Franchise!.Locations.Add(held);
        });
        IsOpen = false;
        Saved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void HandOut() => HandOutRequested?.Invoke(this, _location);
}
