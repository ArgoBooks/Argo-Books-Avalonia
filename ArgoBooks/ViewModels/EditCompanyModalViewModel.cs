using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Controls;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Edit Company modal.
/// </summary>
public partial class EditCompanyModalViewModel : ViewModelBase
{
    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _companyName = "";

    [ObservableProperty]
    private string? _businessType;

    [ObservableProperty]
    private string? _industry;

    [ObservableProperty]
    private Bitmap? _logoSource;

    [ObservableProperty]
    private bool _hasLogo;

    [ObservableProperty]
    private string? _logoPath;

    [ObservableProperty]
    private string _phoneNumber = "";

    [ObservableProperty]
    private string? _phoneNumberError;

    [ObservableProperty]
    private CountryDialCode? _selectedPhoneCountry;

    [ObservableProperty]
    private string? _country;

    [ObservableProperty]
    private string? _city;

    [ObservableProperty]
    private string? _address;

    [ObservableProperty]
    private string? _provinceState;

    [ObservableProperty]
    private string _email = "";

    [ObservableProperty]
    private string _selectedCurrency = "USD - US Dollar ($)";

    /// <summary>The business bank balance at the start of today, as typed. Empty for none.</summary>
    [ObservableProperty]
    private string _openingBalanceText = "";

    [ObservableProperty]
    private string? _openingBalanceError;

    /// <summary>
    /// Whether the opening balance boxes are showing. They matter once, when the company starts
    /// recording, so the modal shows a one-line summary until the person chooses to set or change it.
    /// </summary>
    [ObservableProperty]
    private bool _isEditingOpeningBalance;

    /// <summary>The saved opening balance in a line, such as "$5,000.00 on Mar 1, 2026".</summary>
    public string OpeningBalanceSummary => OpeningBalanceInput.Describe(_originalOpeningBalance);

    public string OpeningBalanceActionText => _originalOpeningBalance == null ? "Set".Translate() : "Change".Translate();

    [RelayCommand]
    private void EditOpeningBalance() => IsEditingOpeningBalance = true;

    /// <summary>
    /// Whether a saved balance is being corrected. A correction keeps the balance's own day, so every
    /// Balance Sheet since then still starts from it; a first balance is today's.
    /// </summary>
    private bool IsCorrectingSavedBalance => _originalOpeningBalance != null;

    public string OpeningBalanceLabel => _originalOpeningBalance is { } saved
        ? "Bank balance at the start of {0}".TranslateFormat(
            saved.Date.ToString(Core.Data.DateFormats.Short, CultureInfo.CurrentCulture))
        : "Bank balance today".Translate();

    public string OpeningBalanceHint => IsCorrectingSavedBalance
        ? "The Balance Sheet starts its cash from this balance. Correct it if it was entered wrongly, or clear it to remove it.".Translate()
        : "Your business bank balance at the start of today. The Balance Sheet starts its cash from it. Leave it empty if you are not sure.".Translate();

    // Currency change error state
    [ObservableProperty]
    private bool _hasCurrencyError;

    [ObservableProperty]
    private string _currencyErrorMessage = string.Empty;

    [ObservableProperty]
    private bool _isSavingCurrency;

    [ObservableProperty]
    private int _currencyLoadingProgress;

    /// <summary>
    /// True when loading exchange rates for the first time (not during retry).
    /// </summary>
    public bool ShowCurrencyLoading => IsSavingCurrency && !HasCurrencyError;

    private CancellationTokenSource? _currencyLoadingCts;

    /// <summary>
    /// Priority/common currencies shown at the top of the dropdown.
    /// </summary>
    public IReadOnlyList<string> PriorityCurrencies => Data.Currencies.Priority;

    /// <summary>
    /// All available currencies.
    /// </summary>
    public IReadOnlyList<string> Currencies => Data.Currencies.All;

    /// <summary>The business types the country offers, plus the saved one if the country doesn't offer it.</summary>
    [ObservableProperty]
    private IReadOnlyList<BusinessTypeOption> _businessTypeOptions = [];

    [ObservableProperty]
    private BusinessTypeOption? _selectedBusinessTypeOption;

    private bool _showingBusinessTypes;

    /// <summary>The name the country uses for a stored business type, such as "Sole trader" in the United Kingdom, with its local legal forms after it.</summary>
    public static string BusinessTypeLabel(string value, string? country, bool corporationFromBefore = false)
    {
        var label = value switch
        {
            CompanyInfo.SoleProprietorship => BusinessTypes.SaysSoleTrader(country) ? "Sole trader".Translate() : "Sole proprietorship".Translate(),
            CompanyInfo.Partnership => "Partnership".Translate(),
            CompanyInfo.Corporation => "Corporation".Translate(),
            CompanyInfo.Llc => "LLC".Translate(),
            CompanyInfo.SCorporation => "S corporation".Translate(),
            CompanyInfo.CCorporation => "C corporation".Translate(),
            CompanyInfo.CoOperative => "Co-operative".Translate(),
            CompanyInfo.LimitedCompany => "Limited company".Translate(),
            CompanyInfo.Llp => "LLP".Translate(),
            CompanyInfo.Charity => "Charity".Translate(),
            CompanyInfo.NonProfit => "Non-profit".Translate(),
            CompanyInfo.Trust => "Trust".Translate(),
            CompanyInfo.LookThroughCompany => "Look-through company".Translate(),
            CompanyInfo.HinduUndividedFamily => "Hindu undivided family".Translate(),
            CompanyInfo.OtherBusinessType => "Other".Translate(),
            _ => value.Translate()
        };
        if (corporationFromBefore && value == CompanyInfo.Corporation)
            return label;
        return BusinessTypes.LocalForms(country, value) is { } forms ? $"{label} ({forms})" : label;
    }

    /// <summary>The days a financial year can start on.</summary>
    [ObservableProperty]
    private IReadOnlyList<FinancialYearOption> _financialYearOptions = [];

    [ObservableProperty]
    private FinancialYearOption? _selectedFinancialYearOption;

    // Set once the person picks a start other than the country's, after which a change of country or business type leaves it alone.
    private bool _financialYearChosen;

    private bool _showingFinancialYear;

    // A company saved as a corporation before limited companies were listed apart may be either, so its type shows without a legal form.
    private bool _corporationFromBefore;

    private YearStart? _originalFinancialYearStart;

    /// <summary>The start to save, or null when it is the country's usual one, so the company follows its country.</summary>
    public YearStart? FinancialYearStartToSave =>
        SelectedFinancialYearOption is { } option && option.Value != FinancialYear.DefaultFor(Country, BusinessType) ? option.Value : null;

    /// <summary>Whether the company's country is India, which shows the India section and the GST registration window.</summary>
    public bool IsIndia => CraFormat.IsIndia(Country);

    /// <summary>India's financial year always runs from April, so the choice is greyed.</summary>
    public bool IsFinancialYearFixed => IsIndia;

    /// <summary>Edit Company's India section.</summary>
    public IndiaCompanyFieldsViewModel India { get; } = new();

    /// <summary>Whether the company is in Czechia with the Czech pack on, which shows the Czechia section.</summary>
    public bool IsCzech => CzechPack.IsOn(Country);

    /// <summary>Edit Company's Czechia section.</summary>
    public CzechCompanyFieldsViewModel Czech { get; } = new();

    private CompanyCzech? _originalCzech;

    /// <summary>Whether the company is in Spain, which shows the Spain section.</summary>
    public bool IsSpain => Core.Services.Spain.SpainRelease.IsOn(Country);

    /// <summary>Edit Company's Spain section.</summary>
    public SpainCompanyFieldsViewModel Spain { get; } = new();

    private Core.Models.Spain.CompanySpain? _originalSpain;

    /// <summary>The GST registration window, opened in place of the general one for an Indian company's GST registration.</summary>
    public GstRegistrationModalViewModel GstRegistrationModal { get; } = new();

    private CompanyIndia? _originalIndia;

    public static string FinancialYearLabel(YearStart start) =>
        start.Day == 1 ? TaxRegistrationText.Month(start.Month) : "6 April".Translate();

    private void ShowFinancialYear(YearStart? stored = null)
    {
        if (FinancialYearOptions.Count == 0)
            return;
        var wanted = IsFinancialYearFixed
            ? FinancialYear.DefaultFor(Country, BusinessType)
            : stored ?? (_financialYearChosen && SelectedFinancialYearOption is { } kept
                ? kept.Value
                : FinancialYear.DefaultFor(Country, BusinessType));
        _showingFinancialYear = true;
        SelectedFinancialYearOption = FinancialYearOptions.FirstOrDefault(o => o.Value == wanted);
        _showingFinancialYear = false;
        OnPropertyChanged(nameof(HasChanges));
    }

    partial void OnSelectedFinancialYearOptionChanged(FinancialYearOption? value)
    {
        if (!_showingFinancialYear && value != null)
            _financialYearChosen = value.Value != FinancialYear.DefaultFor(Country, BusinessType);
        OnPropertyChanged(nameof(HasChanges));
    }

    private void ShowBusinessTypes()
    {
        _showingBusinessTypes = true;
        BusinessTypeOptions = BusinessTypes.OptionsFor(Country, BusinessType, _originalBusinessType)
            .Select(v => new BusinessTypeOption(v, BusinessTypeLabel(v, Country, _corporationFromBefore)))
            .ToList();
        SelectedBusinessTypeOption = BusinessTypeOptions.FirstOrDefault(o => o.Value == BusinessType);
        _showingBusinessTypes = false;
    }

    partial void OnSelectedBusinessTypeOptionChanged(BusinessTypeOption? value)
    {
        // The list reports no choice while it is being refilled, which is not the person clearing the type.
        if (!_showingBusinessTypes && value != null)
            BusinessType = value.Value;
    }

    /// <summary>
    /// Available industries (shared data source).
    /// </summary>
    public static string[] Industries { get; } = Core.Models.IndustryNames.All;

    /// <summary>
    /// Why the modal was opened, when something other than the menu opened it. Null for a plain
    /// edit, so the banner only appears where there is a reason to explain.
    /// </summary>
    [ObservableProperty]
    private string? _contextMessage;

    // Store original values for detecting changes
    private string _originalCompanyName = "";
    private string? _originalBusinessType;
    private string? _originalIndustry;
    private Bitmap? _originalLogo;
    private string _originalPhoneNumber = "";
    private CountryDialCode? _originalSelectedPhoneCountry;
    private string? _originalCountry;
    private string? _originalCity;
    private string? _originalAddress;
    private string? _originalProvinceState;
    private string _originalEmail = "";
    private string _originalCurrency = "USD - US Dollar ($)";
    private string? _pendingCurrencyCode;
    private OpeningBalance? _originalOpeningBalance;
    private string _originalOpeningBalanceText = "";

    /// <summary>
    /// Whether any changes have been made.
    /// </summary>
    public bool HasChanges =>
        !StrEq(CompanyName, _originalCompanyName) ||
        !StrEq(BusinessType, _originalBusinessType) ||
        !StrEq(Industry, _originalIndustry) ||
        FinancialYearStartToSave != _originalFinancialYearStart ||
        LogoSource != _originalLogo ||
        !StrEq(PhoneNumber, _originalPhoneNumber) ||
        SelectedPhoneCountry != _originalSelectedPhoneCountry ||
        !StrEq(Country, _originalCountry) ||
        !StrEq(City, _originalCity) ||
        !StrEq(Address, _originalAddress) ||
        !StrEq(ProvinceState, _originalProvinceState) ||
        !StrEq(Email, _originalEmail) ||
        !StrEq(SelectedCurrency, _originalCurrency) ||
        !StrEq(OpeningBalanceText, _originalOpeningBalanceText) ||
        _registrationsEdited ||
        SuggestedRegistrations.Any(r => r.IsIncluded) ||
        (IsIndia && India.HasChanges) ||
        (IsCzech && Czech.HasChanges) ||
        (IsSpain && Spain.HasChanges);

    // Treats null and empty as equal: clearing a field that was originally empty (null) leaves a "" behind, which must NOT count as a change.
    private static bool StrEq(string? a, string? b) =>
        string.IsNullOrEmpty(a) ? string.IsNullOrEmpty(b) : string.Equals(a, b, StringComparison.Ordinal);

    /// <summary>
    /// Whether the form is valid for saving.
    /// </summary>
    public bool CanSave => !string.IsNullOrWhiteSpace(CompanyName) && !string.IsNullOrWhiteSpace(Country)
                           && !string.IsNullOrWhiteSpace(BusinessType)
                           && (!IsProvinceRequired || !string.IsNullOrWhiteSpace(ProvinceState));

    /// <summary>True while no business type is chosen, which keeps the company from saving.</summary>
    public bool IsBusinessTypeMissing => string.IsNullOrWhiteSpace(BusinessType);

    /// <summary>Whether the country needs a province or state: Canada's decides the claim on purchases, and a country whose rules tax by state needs it for every sale.</summary>
    public bool IsProvinceRequired => PurchaseTax.NeedsProvince(Country) || RegistrationSuggestions.NeedsRegion(Country, _rules);

    /// <summary>
    /// Default constructor.
    /// </summary>
    public EditCompanyModalViewModel() : this(null)
    {
    }

    public EditCompanyModalViewModel(SalesTaxRulesService? rules)
    {
        _rules = rules ?? SalesTaxRulesService.Shared;
        RegistrationModal = new TaxRegistrationModalViewModel(_rules);
        RegistrationModal.Saved += OnRegistrationSaved;
        GstRegistrationModal.Saved += OnRegistrationSaved;
        India.PropertyChanged += (_, _) => OnPropertyChanged(nameof(HasChanges));
        Czech.PropertyChanged += (_, _) => OnPropertyChanged(nameof(HasChanges));
        Spain.PropertyChanged += (_, _) => OnPropertyChanged(nameof(HasChanges));
    }

    #region Sales Tax Registrations

    private readonly SalesTaxRulesService _rules;
    private HashSet<string> _filedRegistrationIds = [];
    private bool _registrationsEdited;
    private TaxRegistrationRow? _editingRow;
    private bool _opening;

    /// <summary>The agencies the business is registered with, as they will be saved.</summary>
    public ObservableCollection<TaxRegistrationRow> Registrations { get; } = [];

    /// <summary>Registrations the new country or province most likely needs, ticked for the owner to confirm.</summary>
    public ObservableCollection<TaxRegistrationRow> SuggestedRegistrations { get; } = [];

    public bool HasRegistrations => Registrations.Count > 0;

    public bool HasSuggestedRegistrations => SuggestedRegistrations.Count > 0;

    public TaxRegistrationModalViewModel RegistrationModal { get; }

    [ObservableProperty]
    private string? _registrationError;

    [RelayCommand]
    private void AddRegistration()
    {
        RegistrationError = null;
        _editingRow = null;
        // One company file holds one GSTIN, so a second registration in India is one abroad and uses the general window.
        if (IsIndia && Registrations.All(r => r.Registration.AgencyId != IndiaCompany.GstAgencyId))
        {
            GstRegistrationModal.OpenAdd(India.Pan, CompanyName, India.TurnoverLastYear);
            return;
        }
        RegistrationModal.OpenAdd(Country, ProvinceState, Registrations.Select(r => r.Registration.AgencyId));
    }

    [RelayCommand]
    private void EditRegistration(TaxRegistrationRow? row)
    {
        if (row == null) return;
        RegistrationError = null;
        _editingRow = row;
        if (row.Registration.AgencyId == IndiaCompany.GstAgencyId)
        {
            GstRegistrationModal.OpenEdit(row.Registration, India.Pan, CompanyName, India.TurnoverLastYear);
            return;
        }
        RegistrationModal.OpenEdit(row.Registration, Country, ProvinceState, _filedRegistrationIds.Contains(row.Registration.Id),
            Registrations.Where(r => r != row).Select(r => r.Registration.AgencyId));
    }

    [RelayCommand]
    private void RemoveRegistration(TaxRegistrationRow? row)
    {
        if (row == null) return;
        // Filed returns are listed under their registration, so removing it would leave them with nowhere to show.
        if (_filedRegistrationIds.Contains(row.Registration.Id))
        {
            RegistrationError = "This registration has filed returns. Keep it so they stay on the Sales Tax page.".Translate();
            return;
        }

        RegistrationError = null;
        Registrations.Remove(row);
        RegistrationsChanged(edited: true);
    }

    private void OnRegistrationSaved(object? sender, TaxRegistration registration)
    {
        if (registration.AgencyId == IndiaCompany.GstAgencyId)
            India.FillPanFrom(IndianIds.CheckGstin(registration.Number).Pan);
        var row = new TaxRegistrationRow(registration, _rules);
        var index = _editingRow == null ? -1 : Registrations.IndexOf(_editingRow);
        if (index >= 0)
            Registrations[index] = row;
        else
            Registrations.Add(row);
        _editingRow = null;
        foreach (var suggestion in SuggestedRegistrations.Where(r => r.Registration.AgencyId == registration.AgencyId).ToList())
        {
            suggestion.PropertyChanged -= OnSuggestionChanged;
            SuggestedRegistrations.Remove(suggestion);
        }
        RegistrationsChanged(edited: true);
    }

    private void RegistrationsChanged(bool edited)
    {
        _registrationsEdited |= edited;
        OnPropertyChanged(nameof(HasRegistrations));
        OnPropertyChanged(nameof(HasSuggestedRegistrations));
        OnPropertyChanged(nameof(HasChanges));
    }

    /// <summary>Offers the registrations the country and province suggest that the business doesn't already hold, once either differs from what was saved.</summary>
    private void SuggestRegistrations()
    {
        if (_opening) return;
        foreach (var old in SuggestedRegistrations)
            old.PropertyChanged -= OnSuggestionChanged;
        SuggestedRegistrations.Clear();

        string? Code(string? country) => _rules.For(country)?.Country ?? Countries.Find(country)?.Code;
        var moved = !string.Equals(Code(Country), Code(_originalCountry), StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(RegionCodes.Normalize(Country, ProvinceState), RegionCodes.Normalize(_originalCountry, _originalProvinceState),
                        StringComparison.OrdinalIgnoreCase);
        if (moved)
        {
            foreach (var suggestion in RegistrationSuggestions.For(Country, ProvinceState, _rules)
                         .Where(s => Registrations.All(r => r.Registration.AgencyId != s.AgencyId)))
            {
                var row = new TaxRegistrationRow(suggestion, _rules);
                row.PropertyChanged += OnSuggestionChanged;
                SuggestedRegistrations.Add(row);
            }
        }

        RegistrationsChanged(edited: false);
    }

    private void OnSuggestionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) =>
        OnPropertyChanged(nameof(HasChanges));

    /// <summary>The registrations to save, each marked home when it is in the company's country as saved now.</summary>
    private List<TaxRegistration> RegistrationsToSave()
    {
        var home = _rules.For(Country)?.Country ?? Countries.Find(Country)?.Code;
        return Registrations.Select(r => r.Registration)
            .Concat(SuggestedRegistrations.Where(r => r.IsIncluded).Select(r => r.Registration))
            .Select(r =>
            {
                var copy = Copy(r);
                copy.IsHome = string.Equals(copy.Country, home, StringComparison.OrdinalIgnoreCase);
                return copy;
            })
            .ToList();
    }

    #endregion

    /// <summary>
    /// Opens the modal with the current company info.
    /// </summary>
    public void Open(
        string companyName,
        string? businessType = null,
        string? industry = null,
        Bitmap? logo = null,
        string? phone = null,
        string? country = null,
        string? city = null,
        string? address = null,
        string? provinceState = null,
        string? email = null,
        string? currencyCode = null,
        string? contextMessage = null,
        OpeningBalance? openingBalance = null,
        IEnumerable<TaxRegistration>? registrations = null,
        IEnumerable<string>? filedRegistrationIds = null,
        YearStart? financialYearStart = null,
        bool corporationFromBefore = false,
        CompanyIndia? india = null,
        decimal? booksTurnoverLastYear = null,
        CompanyCzech? czech = null,
        Core.Models.Spain.CompanySpain? spain = null)
    {
        _opening = true;
        _corporationFromBefore = corporationFromBefore;
        ContextMessage = contextMessage;
        _originalOpeningBalance = openingBalance;
        OpeningBalanceText = openingBalance?.Amount.ToString("0.00", CultureInfo.InvariantCulture) ?? "";
        OpeningBalanceError = null;
        _originalOpeningBalanceText = OpeningBalanceText;
        IsEditingOpeningBalance = false;
        OnPropertyChanged(nameof(OpeningBalanceSummary));
        OnPropertyChanged(nameof(OpeningBalanceActionText));
        OnPropertyChanged(nameof(OpeningBalanceHint));
        OnPropertyChanged(nameof(OpeningBalanceLabel));
        ShowDocumentNumbers();
        _originalCompanyName = companyName;
        _originalBusinessType = businessType;
        _originalIndustry = industry;
        _originalLogo = logo;

        CompanyName = companyName;
        BusinessType = businessType;
        Industry = industry;
        LogoSource = logo;
        HasLogo = logo != null;
        LogoPath = null;

        // Load currency
        var currencyDisplayString = CurrencyInfo.GetByCode(currencyCode ?? "CAD").DisplayString;
        _originalCurrency = currencyDisplayString;
        SelectedCurrency = currencyDisplayString;
        HasCurrencyError = false;
        CurrencyErrorMessage = string.Empty;

        // Parse the phone number to extract country code and local number
        _originalPhoneNumber = "";
        _originalSelectedPhoneCountry = null;
        PhoneNumber = "";
        PhoneNumberError = null;
        SelectedPhoneCountry = null;

        if (!string.IsNullOrWhiteSpace(phone))
        {
            // Try to parse the phone number - format is typically "+1 5551000000"
            var dialCodes = PhoneInput.AllDialCodes;
            CountryDialCode? matchedDialCode;

            // Find all dial codes that match the phone prefix
            var matchingCodes = dialCodes
                .Where(d => phone.StartsWith(d.DialCode))
                .OrderByDescending(d => d.DialCode.Length)
                .ToList();

            if (matchingCodes.Count > 0)
            {
                // If the company country is set and multiple codes share the same dial code,
                // prefer the one matching the company country
                matchedDialCode = matchingCodes.FirstOrDefault(d =>
                    !string.IsNullOrEmpty(country) &&
                    d.Name.Equals(country, StringComparison.OrdinalIgnoreCase))
                    ?? matchingCodes[0];

                var remaining = phone[matchedDialCode.DialCode.Length..].Trim();
                var remainingDigits = new string(remaining.Where(char.IsDigit).ToArray());
                var national = Countries.WithoutTrunkZero(matchedDialCode.PhoneFormat, remainingDigits);
                if (national != remainingDigits)
                    remaining = national;
                _originalSelectedPhoneCountry = matchedDialCode;
                _originalPhoneNumber = remaining;
                SelectedPhoneCountry = matchedDialCode;
                PhoneNumber = remaining;
            }
            else
            {
                // No dial code prefix found, extract raw digits and default to US
                var digits = new string(phone.Where(char.IsDigit).ToArray());
                _originalPhoneNumber = digits;
                PhoneNumber = digits;
                var usDialCode = dialCodes.FirstOrDefault(c => c.Code == "US");
                _originalSelectedPhoneCountry = usDialCode;
                SelectedPhoneCountry = usDialCode;
            }
        }

        _originalCountry = country;
        _originalCity = city;
        _originalAddress = address;
        _originalProvinceState = provinceState;
        _originalEmail = email ?? "";
        Country = country;
        City = city;
        Address = address;
        ProvinceState = provinceState;
        Email = email ?? "";
        ShowBusinessTypes();
        FinancialYearOptions = FinancialYear.Choices.Select(y => new FinancialYearOption(y, FinancialYearLabel(y))).ToList();
        _originalFinancialYearStart = financialYearStart;
        _financialYearChosen = financialYearStart != null;
        ShowFinancialYear(financialYearStart);

        _originalIndia = india;
        India.Load(india, booksTurnoverLastYear);
        _originalCzech = czech;
        Czech.Load(czech);
        _originalSpain = spain;
        Spain.Load(spain);

        RegistrationError = null;
        _registrationsEdited = false;
        _filedRegistrationIds = filedRegistrationIds?.ToHashSet() ?? [];
        Registrations.Clear();
        foreach (var registration in registrations ?? [])
            Registrations.Add(new TaxRegistrationRow(Copy(registration), _rules));
        _opening = false;
        SuggestRegistrations();

        IsOpen = true;

        // Some TwoWay-bound controls (e.g., ComboBox, CountryInput, PhoneInput) may write back a normalised or coerced value after the binding settles.
        Dispatcher.UIThread.Post(SnapshotOriginals, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Re-captures the current field values as the baseline for change detection.
    /// Called once after Open() via a deferred Dispatcher post so that any
    /// TwoWay binding write-backs from controls (ComboBox normalisation, CountryInput,
    /// PhoneInput) have already settled before we take the snapshot.
    /// </summary>
    private void SnapshotOriginals()
    {
        _originalCompanyName = CompanyName;
        _originalBusinessType = BusinessType;
        _originalIndustry = Industry;
        _originalFinancialYearStart = FinancialYearStartToSave;
        _originalLogo = LogoSource;
        _originalPhoneNumber = PhoneNumber;
        _originalSelectedPhoneCountry = SelectedPhoneCountry;
        _originalCountry = Country;
        _originalCity = City;
        _originalAddress = Address;
        _originalProvinceState = ProvinceState;
        _originalEmail = Email;
        _originalCurrency = SelectedCurrency;
        _originalOpeningBalanceText = OpeningBalanceText;
        OnPropertyChanged(nameof(HasChanges));
    }

    /// <summary>
    /// Opens the modal.
    /// </summary>
    [RelayCommand]
    private void OpenModal()
    {
        IsOpen = true;
    }

    /// <summary>
    /// Closes the modal without saving.
    /// </summary>
    [RelayCommand]
    private async Task CloseAsync()
    {
        await RequestCloseAsync();
    }

    /// <summary>
    /// Requests to close the modal, showing unsaved changes dialog if needed.
    /// </summary>
    public async void RequestClose()
    {
        try
        {
            await RequestCloseAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "EditCompanyModal.RequestClose");
        }
    }

    /// <summary>
    /// Requests to close the modal, showing unsaved changes dialog if needed.
    /// </summary>
    private async Task RequestCloseAsync()
    {
        if (HasChanges)
        {
            var dialog = App.ConfirmationDialog;
            if (dialog != null)
            {
                var result = await dialog.ShowAsync(new ConfirmationDialogOptions
                {
                    Title = "Unsaved Changes".Translate(),
                    Message = "You have unsaved changes to your company information. Do you want to save them before closing?".Translate(),
                    PrimaryButtonText = "Save".Translate(),
                    SecondaryButtonText = "Don't Save".Translate(),
                    CancelButtonText = "Cancel".Translate()
                });

                switch (result)
                {
                    case ConfirmationResult.Primary:
                        // Save and close
                        await SaveAsync();
                        return;
                    case ConfirmationResult.Secondary:
                        // Don't save, just close
                        IsOpen = false;
                        return;
                    case ConfirmationResult.Cancel:
                    case ConfirmationResult.None:
                        // Stay open
                        return;
                }
            }
        }

        IsOpen = false;
    }

    [RelayCommand]
    private void CancelCurrencyLoading()
    {
        _currencyLoadingCts?.Cancel();
    }

    [RelayCommand]
    private void DismissCurrencyError()
    {
        HasCurrencyError = false;
        CurrencyErrorMessage = string.Empty;
        // Revert the currency selection since the user cancelled
        if (_pendingCurrencyCode != null)
        {
            SelectedCurrency = _originalCurrency;
            _pendingCurrencyCode = null;
        }
    }

    [RelayCommand]
    private async Task RetryCurrencySaveAsync()
    {
        if (_pendingCurrencyCode == null)
        {
            HasCurrencyError = false;
            CurrencyErrorMessage = string.Empty;
            await SaveAsync();
            return;
        }

        // Keep the modal open but switch to loading state
        CurrencyErrorMessage = string.Empty;
        _currencyLoadingCts?.Cancel();
        _currencyLoadingCts = new CancellationTokenSource();
        CurrencyLoadingProgress = 0;
        IsSavingCurrency = true;

        bool success;
        try
        {
            // Run the preload and a minimum display time in parallel so the spinner is always visible
            var preloadTask = PreloadExchangeRatesForCurrencyAsync(_pendingCurrencyCode, _currencyLoadingCts.Token);
            var minimumDisplayTask = Task.Delay(1000, _currencyLoadingCts.Token);
            await Task.WhenAll(preloadTask, minimumDisplayTask);
            success = preloadTask.Result;
        }
        catch (OperationCanceledException)
        {
            IsSavingCurrency = false;
            HasCurrencyError = false;
            SelectedCurrency = _originalCurrency;
            _pendingCurrencyCode = null;
            return;
        }
        finally
        {
            _currencyLoadingCts?.Dispose();
            _currencyLoadingCts = null;
        }

        IsSavingCurrency = false;

        if (!success)
        {
            // Still failing, error state is already set by PreloadExchangeRatesForCurrencyAsync
            return;
        }

        // Rates loaded successfully, dismiss error and proceed with save
        HasCurrencyError = false;
        CurrencyErrorMessage = string.Empty;
        _pendingCurrencyCode = null;
        await SaveAsync(skipCurrencyValidation: true);
    }

    /// <summary>
    /// Saves the changes and closes the modal.
    /// </summary>
    [RelayCommand]
    private Task SaveAsync() => SaveAsync(skipCurrencyValidation: false);

    private async Task SaveAsync(bool skipCurrencyValidation)
    {
        if (!CanSave) return;
        if (IsIndia && !India.Validate()) return;
        if (IsCzech && !Czech.Validate()) return;
        if (IsSpain && !Spain.Validate()) return;

        // Warn (but allow) when the chosen currency doesn't match the country.
        if (!skipCurrencyValidation &&
            (Country != _originalCountry || SelectedCurrency != _originalCurrency))
        {
            var selectedCode = CurrencyInfo.ParseCodeFromDisplayString(SelectedCurrency);
            if (!await CurrencyCountryMatcher.ConfirmIfMismatchAsync(Country, selectedCode))
                return;
        }

        var currencyChanged = SelectedCurrency != _originalCurrency;

        // If currency changed and we haven't already validated rates via retry
        if (currencyChanged && !skipCurrencyValidation)
        {
            var dialog = App.ConfirmationDialog;
            if (dialog != null)
            {
                var result = await dialog.ShowAsync(new ConfirmationDialogOptions
                {
                    Title = "Change Default Currency".Translate(),
                    Message = "Changing the default currency will update how all amounts are displayed throughout the app. Existing transactions will be converted using historical exchange rates. This may result in small rounding differences. You can change it back any time.".Translate(),
                    PrimaryButtonText = "Change Currency".Translate(),
                    CancelButtonText = "Cancel".Translate(),
                    IsPrimaryDestructive = false
                });

                if (result != ConfirmationResult.Primary)
                    return;
            }

            // Preload exchange rates for the new currency
            var newCurrencyCode = CurrencyInfo.ParseCodeFromDisplayString(SelectedCurrency);
            _currencyLoadingCts?.Cancel();
            _currencyLoadingCts = new CancellationTokenSource();
            CurrencyLoadingProgress = 0;
            IsSavingCurrency = true;

            bool success;
            try
            {
                success = await PreloadExchangeRatesForCurrencyAsync(newCurrencyCode, _currencyLoadingCts.Token);
            }
            catch (OperationCanceledException)
            {
                IsSavingCurrency = false;
                SelectedCurrency = _originalCurrency;
                return;
            }
            finally
            {
                _currencyLoadingCts?.Dispose();
                _currencyLoadingCts = null;
            }

            IsSavingCurrency = false;

            if (!success)
            {
                // Store the pending currency so retry can pick it up
                _pendingCurrencyCode = newCurrencyCode;
                return;
            }
            _pendingCurrencyCode = null;
        }

        // Validate phone number completeness
        PhoneNumberError = null;
        if (!string.IsNullOrWhiteSpace(PhoneNumber) && SelectedPhoneCountry != null)
        {
            var digits = new string(PhoneNumber.Where(char.IsDigit).ToArray());
            var expectedDigits = SelectedPhoneCountry.PhoneFormat.Count(c => c == 'X');
            if (digits.Length > 0 && digits.Length < expectedDigits)
            {
                PhoneNumberError = "Please enter a complete phone number.".Translate();
                return;
            }
        }

        if (!TryReadOpeningBalance(out var openingBalance))
            return;

        // Build the full phone number with country code
        string? fullPhone = null;
        if (!string.IsNullOrWhiteSpace(PhoneNumber))
        {
            var dialCode = SelectedPhoneCountry?.DialCode ?? "";
            fullPhone = string.IsNullOrEmpty(dialCode) ? PhoneNumber : $"{dialCode} {PhoneNumber}";
        }

        // If currency changed, save it to company settings and notify
        if (currencyChanged)
        {
            var newCurrencyCode = CurrencyInfo.ParseCodeFromDisplayString(SelectedCurrency);
            var settings = App.CompanyManager?.CompanyData?.Settings;
            if (settings != null)
            {
                settings.Localization.Currency = newCurrencyCode;
            }
            _originalCurrency = SelectedCurrency;

            CurrencyService.NotifyCurrencyChanged();
        }

        CompanySaved?.Invoke(this, new CompanyEditedEventArgs
        {
            CompanyName = CompanyName,
            BusinessType = BusinessType,
            FinancialYearStart = FinancialYearStartToSave,
            Industry = Industry,
            LogoSource = LogoSource,
            LogoPath = LogoPath,
            Phone = fullPhone,
            Email = string.IsNullOrWhiteSpace(Email) ? null : Email.Trim(),
            Country = Country,
            City = City,
            Address = Address,
            ProvinceState = ProvinceState,
            OpeningBalance = openingBalance,
            SalesTaxRegistrations = RegistrationsToSave(),
            // A company that moves away from India keeps its Indian details in case it moves back.
            India = IsIndia ? India.ToSave() : _originalIndia,
            Czech = IsCzech ? Czech.ToSave() : _originalCzech,
            Spain = IsSpain ? Spain.ToSave() : _originalSpain
        });

        IsOpen = false;
    }

    /// <summary>
    /// The opening balance to save: none when the box is empty. A typed amount corrects the saved
    /// balance on its own day and in its own currency, or, with none saved, is today's balance.
    /// </summary>
    private bool TryReadOpeningBalance(out OpeningBalance? openingBalance)
    {
        var read = OpeningBalanceInput.TryRead(OpeningBalanceText,
            CurrencyInfo.ParseCodeFromDisplayString(SelectedCurrency), out openingBalance, out var error);
        OpeningBalanceError = error;
        if (!read)
            return false;

        if (openingBalance is { } typed && _originalOpeningBalance is { } saved)
            openingBalance = typed.Amount == saved.Amount ? saved : saved with { Amount = typed.Amount };
        return true;
    }

    /// <summary>
    /// Preloads exchange rates for the selected currency.
    /// Returns true if successful, false if exchange rates could not be fetched.
    /// </summary>
    private async Task<bool> PreloadExchangeRatesForCurrencyAsync(string currencyCode, CancellationToken cancellationToken = default)
    {
        // Skip if USD (no conversion needed)
        if (UsdConversion.IsUsd(currencyCode))
            return true;

        CurrencyLoadingProgress = 0;

        var exchangeService = ExchangeRateService.Instance;
        if (exchangeService == null)
        {
            HasCurrencyError = true;
            CurrencyErrorMessage = "Exchange rate service is not available. Please restart the application.".Translate();
            return false;
        }

        // Check if there are any transactions that need conversion
        var companyData = App.CompanyManager?.CompanyData;
        var hasTransactions = companyData != null &&
            (companyData.Expenses.Any() || companyData.Revenues.Any());

        CurrencyLoadingProgress = 10;
        cancellationToken.ThrowIfCancellationRequested();

        // Check connectivity first
        var connectivityService = new ConnectivityService();
        var hasInternet = await connectivityService.IsInternetAvailableAsync();

        if (!hasInternet)
        {
            if (hasTransactions)
            {
                HasCurrencyError = true;
                CurrencyErrorMessage = "No internet connection. Exchange rates are required to convert existing transactions.".Translate();
                return false;
            }
            // No transactions, allow the change without rates
            return true;
        }

        CurrencyLoadingProgress = 20;
        cancellationToken.ThrowIfCancellationRequested();

        // Try to get exchange rate for today
        var today = DateTime.Today;
        var rate = await exchangeService.GetExchangeRateAsync(currencyCode, "USD", today, fetchIfMissing: true, cancellationToken: cancellationToken);

        if (rate <= 0)
        {
            if (hasTransactions)
            {
                HasCurrencyError = true;
                CurrencyErrorMessage = "Unable to fetch exchange rates. Please check your connection and try again.".Translate();
                return false;
            }
            // No transactions, allow the change even if rate fetch failed
            return true;
        }

        CurrencyLoadingProgress = 30;
        cancellationToken.ThrowIfCancellationRequested();

        // Preload exchange rates for all transaction dates so conversions are ready
        try
        {
            var dates = companyData != null ? DisplayCurrency.ReportDates(companyData, today) : [today];
            // Map PreloadRatesAsync progress (0-100) into our 30-100 range
            var progress = new Progress<int>(p => CurrencyLoadingProgress = 30 + (p * 70 / 100));
            await exchangeService.PreloadRatesAsync(dates, progress, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Preloading additional dates failed, but we have today's rate so it's OK
        }

        CurrencyLoadingProgress = 100;
        return true;
    }

    /// <summary>
    /// Opens the logo file picker.
    /// </summary>
    [RelayCommand]
    private void BrowseLogo()
    {
        BrowseLogoRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes the current logo.
    /// </summary>
    [RelayCommand]
    private void RemoveLogo()
    {
        LogoSource = null;
        HasLogo = false;
        LogoPath = null;
        OnPropertyChanged(nameof(HasChanges));
    }

    /// <summary>
    /// Sets the logo from a file.
    /// </summary>
    public void SetLogo(string path, Bitmap bitmap)
    {
        LogoPath = path;
        LogoSource = bitmap;
        HasLogo = true;
        OnPropertyChanged(nameof(HasChanges));
    }

    partial void OnCompanyNameChanged(string value)
    {
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(HasChanges));
    }

    partial void OnIsOpenChanged(bool value)
    {
        if (value) return;
        RegistrationModal.IsOpen = false;
        GstRegistrationModal.IsOpen = false;
    }

    partial void OnBusinessTypeChanged(string? value)
    {
        if (!_showingBusinessTypes && SelectedBusinessTypeOption?.Value != value)
            ShowBusinessTypes();
        ShowFinancialYear();
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(IsBusinessTypeMissing));
        OnPropertyChanged(nameof(HasChanges));
    }
    partial void OnOpeningBalanceTextChanged(string value) => OnPropertyChanged(nameof(HasChanges));
    partial void OnIndustryChanged(string? value) => OnPropertyChanged(nameof(HasChanges));
    partial void OnPhoneNumberChanged(string value) => OnPropertyChanged(nameof(HasChanges));
    partial void OnSelectedPhoneCountryChanged(CountryDialCode? value) => OnPropertyChanged(nameof(HasChanges));
    partial void OnCountryChanged(string? value)
    {
        ShowDocumentNumbers();
        OnPropertyChanged(nameof(IsIndia));
        OnPropertyChanged(nameof(IsCzech));
        OnPropertyChanged(nameof(IsSpain));
        OnPropertyChanged(nameof(IsFinancialYearFixed));
        OnPropertyChanged(nameof(IsProvinceRequired));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(HasChanges));
        ShowBusinessTypes();
        ShowFinancialYear();
        SuggestRegistrations();
    }
    partial void OnCityChanged(string? value) => OnPropertyChanged(nameof(HasChanges));
    partial void OnAddressChanged(string? value) => OnPropertyChanged(nameof(HasChanges));
    partial void OnProvinceStateChanged(string? value)
    {
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(HasChanges));
        SuggestRegistrations();
    }

    /// <summary>A copy, so editing a row never changes the saved registration until the company is saved.</summary>
    public static TaxRegistration Copy(TaxRegistration r) => new()
    {
        Id = r.Id, Country = r.Country, AgencyId = r.AgencyId, Frequency = r.Frequency, YearStartMonth = r.YearStartMonth,
        FilingMethodId = r.FilingMethodId, CashBasis = r.CashBasis, SchemeOption = r.SchemeOption, SurchargeOption = r.SurchargeOption, SchemeStart = r.SchemeStart,
        Number = r.Number, IsHome = r.IsHome, IsOss = r.IsOss, FullReporting = r.FullReporting, DueExtended = r.DueExtended, Options = r.Options?.ToList(), India = r.India?.Copy(),
        Advances = r.Advances?.Select(a => new SalesTaxAdvance { Year = a.Year, Amount = a.Amount }).ToList()
    };
    partial void OnEmailChanged(string value) => OnPropertyChanged(nameof(HasChanges));
    partial void OnSelectedCurrencyChanged(string value) => OnPropertyChanged(nameof(HasChanges));
    partial void OnIsSavingCurrencyChanged(bool value) => OnPropertyChanged(nameof(ShowCurrencyLoading));
    partial void OnHasCurrencyErrorChanged(bool value) => OnPropertyChanged(nameof(ShowCurrencyLoading));

    /// <summary>
    /// Event raised when the company is saved.
    /// </summary>
    public event EventHandler<CompanyEditedEventArgs>? CompanySaved;

    /// <summary>
    /// Event raised when the logo browse button is clicked.
    /// </summary>
    public event EventHandler? BrowseLogoRequested;
}

/// <summary>A business type as stored, with the name the company's country uses for it.</summary>
public sealed record BusinessTypeOption(string Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A day a financial year can start on, with its name.</summary>
public sealed record FinancialYearOption(YearStart Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Event args for when company is edited.
/// </summary>
public class CompanyEditedEventArgs : EventArgs
{
    public string CompanyName { get; set; } = "";
    public string? BusinessType { get; set; }

    /// <summary>The financial year start the company set, or null to follow its country.</summary>
    public YearStart? FinancialYearStart { get; set; }

    public string? Industry { get; set; }
    public Bitmap? LogoSource { get; set; }
    public string? LogoPath { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Country { get; set; }
    public string? City { get; set; }
    public string? Address { get; set; }
    public string? ProvinceState { get; set; }
    public OpeningBalance? OpeningBalance { get; set; }
    public List<TaxRegistration> SalesTaxRegistrations { get; set; } = [];

    /// <summary>The company's India details as they are to be saved.</summary>
    public CompanyIndia? India { get; set; }

    /// <summary>The company's Czech details as they are to be saved.</summary>
    public CompanyCzech? Czech { get; set; }

    /// <summary>The company's Spanish details as they are to be saved.</summary>
    public Core.Models.Spain.CompanySpain? Spain { get; set; }
}
