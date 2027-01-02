using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A label and its value, shown side by side at the top of a franchise window.</summary>
public sealed record FranchiseFact(string Label, string Value);

/// <summary>A fee from the agreement and how it is worked out.</summary>
public sealed record FranchiseFeeFact(string Name, string Text);

/// <summary>What a franchisee fills in to start their company from head office's template.</summary>
public sealed class StartFromTemplateEventArgs(TemplateHandOut handOut) : EventArgs
{
    public TemplateHandOut HandOut { get; } = handOut;

    public required string LegalName { get; init; }

    public required string OperatingAs { get; init; }

    public string? Phone { get; init; }

    public string? Address { get; init; }

    public string? City { get; init; }

    public string? PostalCode { get; init; }

    public string? Email { get; init; }

    public DateTime BooksStart { get; init; }

    public string? Password { get; init; }
}

/// <summary>Starts a franchisee's company from the template file head office handed out: first what it sets up, then the company's own details.</summary>
public partial class StartFromTemplateModalViewModel : ViewModelBase
{
    private TemplateHandOut? _handOut;

    public event EventHandler<StartFromTemplateEventArgs>? StartRequested;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStepOne), nameof(IsStepTwo), nameof(StepText))]
    private int _step = 1;

    public bool IsStepOne => Step == 1;

    public bool IsStepTwo => Step == 2;

    public string StepText => Step == 1
        ? "Step 1 of 2 · what the template sets up".Translate()
        : "Step 2 of 2 · your company".Translate();

    [ObservableProperty] private string _systemName = string.Empty;
    [ObservableProperty] private string _fromText = string.Empty;
    [ObservableProperty] private string _fileText = string.Empty;
    [ObservableProperty] private string _initial = string.Empty;
    [ObservableProperty] private string _lockedText = string.Empty;
    [ObservableProperty] private string _provinceNote = string.Empty;

    [ObservableProperty] private string _legalName = string.Empty;
    [ObservableProperty] private string _operatingAs = string.Empty;
    [ObservableProperty] private string _province = string.Empty;
    [ObservableProperty] private string _phone = string.Empty;
    [ObservableProperty] private string _address = string.Empty;
    [ObservableProperty] private string _city = string.Empty;
    [ObservableProperty] private string _postalCode = string.Empty;
    [ObservableProperty] private string _email = string.Empty;
    [ObservableProperty] private DateTimeOffset? _booksStart;
    [ObservableProperty] private bool _enablePassword;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _confirmPassword = string.Empty;
    [ObservableProperty] private string? _error;

    public List<FranchiseFact> Facts { get; private set; } = [];

    public List<string> SetsUp { get; private set; } = [];

    public List<FranchiseFeeFact> Fees { get; private set; } = [];

    public void Open(TemplateHandOut handOut, string fileName, DateTime today)
    {
        _handOut = handOut;
        var template = handOut.Template;
        var location = handOut.Location;
        var office = template.HeadOffice;
        SystemName = template.SystemName;
        Initial = template.SystemName.Length > 0 ? template.SystemName[..1] : "?";
        FromText = "From {0}, {1}".TranslateFormat(office.LegalName, office.Address.Count > 1 ? office.Address[^1].Split(' ')[0] : string.Empty);
        FileText = "{0} · handed out {1}".TranslateFormat(fileName, Services.DateFormatService.Format(handOut.HandedOut));

        Facts =
        [
            new FranchiseFact("Your location".Translate(), location.Title),
            new FranchiseFact("Province".Translate(), FranchiseText.ProvinceName(location.Province)),
            new FranchiseFact("Template".Translate(), "Version {0}".TranslateFormat(template.Version))
        ];

        var sales = template.Accounts.Count(a => a.Kind == FranchiseAccountKind.Sales);
        var cost = template.Accounts.Count(a => a.Kind == FranchiseAccountKind.CostOfSales);
        var expenses = template.Accounts.Count(a => a.Kind == FranchiseAccountKind.Expense);
        var taxName = RoyaltyCalculator.TaxNameFor(location.Province);
        var salesRate = template.TaxCodes.FirstOrDefault(c => c.Key == FranchiseTaxCodes.Sales)?.Rates.GetValueOrDefault(location.Province) ?? 0m;
        SetsUp =
        [
            "{0} categories for head office's accounts: {1} for sales, {2} for cost of sales and {3} for expenses".TranslateFormat(
                template.Accounts.Count, sales, cost, expenses),
            "{0} menu items as products, at head office's starting prices".TranslateFormat(template.Menu.Count),
            "Tax codes for {0}: {1} {2} on sales, and none on gift cards until they are spent".TranslateFormat(
                FranchiseText.ProvinceName(location.Province), taxName, FranchiseText.Percent(salesRate)),
            "A Royalties page with each month's statement, sent to head office by the {0}".TranslateFormat(
                HandOutTemplateModalViewModel.Ordinal(template.ReportDueDay))
        ];

        Fees = template.Fees.Select(fee =>
        {
            var own = location.Agreement.FeeFor(fee);
            return new FranchiseFeeFact(own.Name, own.Basis == FeeBasis.PercentOfGrossSales
                ? "{0} of gross sales".TranslateFormat(FranchiseText.Percent(own.Rate))
                : "{0} a month".TranslateFormat(FranchiseText.Money(own.Rate)));
        }).Append(new FranchiseFeeFact(taxName, "{0} on the fees".TranslateFormat(FranchiseText.Percent(RoyaltyCalculator.FeeTaxRate(location.Province, FranchisePack.Today)))))
            .ToList();

        LockedText = template.LocationsMayAddBelow
            ? "Head office's categories, tax codes and report stay as the template sets them. You can add your own categories beneath them and set your own menu prices.".Translate()
            : "Head office's categories, tax codes and report stay as the template sets them.".Translate();

        LegalName = location.LegalName;
        OperatingAs = $"{template.SystemName} {location.Name}";
        Province = FranchiseText.ProvinceName(location.Province);
        ProvinceNote = "From your agreement, since it sets the tax on your fees".Translate();
        Phone = location.Phone ?? string.Empty;
        Address = location.Address;
        City = location.City;
        PostalCode = string.Empty;
        Email = location.Email;
        // The month under way is reported like any other, so the books start at its first day.
        BooksStart = new DateTime(today.Year, today.Month, 1);
        EnablePassword = false;
        Password = ConfirmPassword = string.Empty;
        Error = null;
        Step = 1;
        OnPropertyChanged(nameof(Facts));
        OnPropertyChanged(nameof(SetsUp));
        OnPropertyChanged(nameof(Fees));
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void Next() => Step = 2;

    [RelayCommand]
    private void Back() => Step = 1;

    [RelayCommand]
    private void Start()
    {
        if (_handOut == null)
            return;
        if (string.IsNullOrWhiteSpace(LegalName))
        {
            Error = "Enter the company's legal name, as it appears in your agreement.".Translate();
            return;
        }
        if (EnablePassword && Password != ConfirmPassword)
        {
            Error = "The passwords do not match.".Translate();
            return;
        }
        Error = null;
        StartRequested?.Invoke(this, new StartFromTemplateEventArgs(_handOut)
        {
            LegalName = LegalName.Trim(),
            OperatingAs = OperatingAs.Trim(),
            Phone = string.IsNullOrWhiteSpace(Phone) ? null : Phone.Trim(),
            Address = Address.Trim(),
            City = City.Trim(),
            PostalCode = PostalCode.Trim(),
            Email = Email.Trim(),
            BooksStart = BooksStart?.Date ?? DateTime.Today,
            Password = EnablePassword ? Password : null
        });
    }
}
