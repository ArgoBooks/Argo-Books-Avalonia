using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The window that adds or edits one sales tax registration: the agency, how often the business files there and how it works out the return.</summary>
public partial class TaxRegistrationModalViewModel : ViewModelBase
{
    private readonly SalesTaxRulesService _rules;
    private string? _homeCode;
    private string? _homeRegion;
    private TaxRegistration? _editing;
    private bool _loading;
    private HashSet<string> _heldAgencyIds = [];

    public TaxRegistrationModalViewModel() : this(null)
    {
    }

    public TaxRegistrationModalViewModel(SalesTaxRulesService? rules)
    {
        _rules = rules ?? SalesTaxRulesService.Shared;
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    private bool _isEditing;

    public string Title => IsEditing ? "Edit Registration".Translate() : "Add Registration".Translate();

    public ObservableCollection<RegistrationChoice> CountryOptions { get; } = [];

    public ObservableCollection<RegistrationChoice> AgencyOptions { get; } = [];

    public ObservableCollection<RegistrationChoice> FrequencyOptions { get; } = [];

    public ObservableCollection<RegistrationChoice> YearStartOptions { get; } =
        new(Enumerable.Range(1, 12).Select(m => new RegistrationChoice(m.ToString(), TaxRegistrationText.Month(m))));

    public ObservableCollection<RegistrationChoice> FilingMethodOptions { get; } = [];

    public ObservableCollection<RegistrationChoice> SchemeOptions { get; } = [];

    /// <summary>The choices an agency's surcharges are charged by, such as where in China the business is located.</summary>
    public ObservableCollection<RegistrationChoice> SurchargeOptions { get; } = [];

    /// <summary>The agency's yes-or-no questions about the business, such as whether it is a small low-profit enterprise in China.</summary>
    public ObservableCollection<RegistrationOptionRow> RegistrationOptions { get; } = [];

    [ObservableProperty]
    private RegistrationChoice? _selectedCountry;

    [ObservableProperty]
    private RegistrationChoice? _selectedAgency;

    [ObservableProperty]
    private RegistrationChoice? _selectedFrequency;

    [ObservableProperty]
    private RegistrationChoice? _selectedYearStart;

    [ObservableProperty]
    private RegistrationChoice? _selectedFilingMethod;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private RegistrationChoice? _selectedSchemeOption;

    [ObservableProperty]
    private RegistrationChoice? _selectedSurchargeOption;

    [ObservableProperty]
    private DateTimeOffset? _schemeStart;

    [ObservableProperty]
    private bool _cashBasis;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NumberWarning))]
    private string _number = string.Empty;

    /// <summary>A note that the number does not look like the agency's usual format, or null; the number still saves.</summary>
    public string? NumberWarning => SalesTaxRegistrations.NumberLooksWrong(Agency(), Number)
        ? "This number does not match the usual format for {0}.".TranslateFormat(SelectedAgency?.Name ?? string.Empty)
        : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAdvance))]
    private bool _dueExtended;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private string _advanceAmount = string.Empty;

    /// <summary>Shown when the agency grants a longer time to file at the chosen frequency.</summary>
    public bool ShowDueExtension => Agency()?.DueExtension is { } extension && SelectedFrequencyValue is { } f && extension.Frequencies.Contains(f);

    public string DueExtensionName => Agency()?.DueExtension?.Name ?? string.Empty;

    /// <summary>Shown when the agency takes a payment on account at the chosen frequency.</summary>
    public bool ShowAdvance => Agency()?.Advance is { } advance && SelectedFrequencyValue is { } f && advance.Frequencies.Contains(f)
                               && (!advance.RequiresExtension || (DueExtended && ShowDueExtension));

    public string AdvanceLabel => Agency()?.Advance is { } advance ? $"{advance.Name} ({AdvanceYear})" : string.Empty;

    public string AdvanceText => Agency()?.Advance?.Text ?? string.Empty;

    /// <summary>The tax year the advance amount is for: the one running today.</summary>
    private int AdvanceYear
    {
        get
        {
            var today = DateTime.Today;
            var start = SelectedYearStart is { } s ? int.Parse(s.Id) : 1;
            return today.Month >= start ? today.Year : today.Year - 1;
        }
    }

    private bool AdvanceAmountValid => !ShowAdvance || string.IsNullOrWhiteSpace(AdvanceAmount) || ParsedAdvance() != null;

    private decimal? ParsedAdvance() =>
        decimal.TryParse(AdvanceAmount, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.CurrentCulture, out var amount) && amount >= 0
            ? Math.Round(amount, 2)
            : null;

    private SalesTaxFrequency? SelectedFrequencyValue =>
        SelectedFrequency != null && Enum.TryParse<SalesTaxFrequency>(SelectedFrequency.Id, out var f) ? f : null;

    public bool HasSchemeOptions => SchemeOptions.Count > 0;

    public bool HasSurchargeOptions => SurchargeOptions.Count > 0;

    public bool HasRegistrationOptions => RegistrationOptions.Count > 0;

    /// <summary>Shown for a scheme with a first-year reduction, which counts from the day the business joined it.</summary>
    public bool ShowSchemeStart => Method()?.FirstYearReductionPoints != null;

    public bool ShowCashBasis => Method()?.CashBasisAllowed == true;

    /// <summary>True for a method the law allows only on cash basis, such as Mexico's, so the box stays ticked.</summary>
    public bool CashBasisLocked => Method()?.CashBasisOnly == true;

    public string CashBasisLockedNote => "Tax here is always counted when it is paid.".Translate();

    /// <summary>False for a registration with filed returns, whose filings lock records by its agency.</summary>
    [ObservableProperty]
    private bool _canChangeCountryAndAgency = true;

    /// <summary>Why the last save was refused, or null.</summary>
    [ObservableProperty]
    private string? _error;

    public bool CanSave => SelectedCountry != null && SelectedAgency != null && SelectedFrequency != null && SelectedYearStart != null
                           && SelectedFilingMethod != null && (!HasSchemeOptions || SelectedSchemeOption != null) && AdvanceAmountValid;

    /// <summary>Raised with the registration as filled in, when the owner saves.</summary>
    public event EventHandler<TaxRegistration>? Saved;

    /// <summary>Opens an empty form, starting on the company's own country.</summary>
    /// <param name="heldAgencyIds">The agencies the business already holds a registration with, which can't be added again.</param>
    public void OpenAdd(string? homeCountry, string? homeRegion, IEnumerable<string>? heldAgencyIds = null)
    {
        _editing = null;
        Prepare(homeCountry, homeRegion, heldAgencyIds);
        CanChangeCountryAndAgency = true;
        IsEditing = false;
        SelectedCountry = CountryOptions.FirstOrDefault(c => c.Id == _homeCode) ?? CountryOptions.FirstOrDefault();
        Number = string.Empty;
        IsOpen = true;
    }

    /// <summary>Opens the form filled in from a saved registration, which keeps its id when saved.</summary>
    /// <param name="isFiled">True when returns were filed for it, so its country and agency can't change.</param>
    /// <param name="heldAgencyIds">The agencies of the business's other registrations, which this one can't move to.</param>
    public void OpenEdit(TaxRegistration registration, string? homeCountry, string? homeRegion, bool isFiled = false,
        IEnumerable<string>? heldAgencyIds = null)
    {
        _editing = registration;
        Prepare(homeCountry, homeRegion, heldAgencyIds);
        CanChangeCountryAndAgency = !isFiled;
        IsEditing = true;

        _loading = true;
        try
        {
            if (CountryOptions.All(c => !Same(c.Id, registration.Country)))
                CountryOptions.Add(new RegistrationChoice(registration.Country, TaxRegistrationText.CountryName(registration.Country, _rules)));
            SelectedCountry = CountryOptions.First(c => Same(c.Id, registration.Country));
            LoadAgencies();
            if (AgencyOptions.All(a => a.Id != registration.AgencyId))
                AgencyOptions.Add(new RegistrationChoice(registration.AgencyId, TaxRegistrationText.AgencyName(registration, _rules)));
            SelectedAgency = AgencyOptions.First(a => a.Id == registration.AgencyId);
            LoadAgencyChoices();
            SelectedSurchargeOption = Pick(SurchargeOptions, registration.SurchargeOption ?? string.Empty);
            foreach (var option in RegistrationOptions)
                option.IsChecked = registration.Options?.Contains(option.Id, StringComparer.OrdinalIgnoreCase) == true;
            SelectedFrequency = Pick(FrequencyOptions, registration.Frequency.ToString());
            SelectedYearStart = Pick(YearStartOptions, registration.YearStartMonth.ToString());
            SelectedFilingMethod = Pick(FilingMethodOptions, registration.FilingMethodId);
            LoadMethodChoices();
            SelectedSchemeOption = SchemeOptions.FirstOrDefault(o => o.Id == registration.SchemeOption);
            SchemeStart = registration.SchemeStart;
            CashBasis = registration.CashBasis || CashBasisLocked;
            Number = registration.Number ?? string.Empty;
            DueExtended = registration.DueExtended;
            AdvanceAmount = registration.Advances?.FirstOrDefault(a => a.Year == AdvanceYear)?.Amount.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture)
                            ?? string.Empty;
        }
        finally
        {
            _loading = false;
        }

        NotifyChoices();
        IsOpen = true;
    }

    private void Prepare(string? homeCountry, string? homeRegion, IEnumerable<string>? heldAgencyIds)
    {
        _heldAgencyIds = heldAgencyIds?.ToHashSet() ?? [];
        Error = null;
        _homeCode = _rules.For(homeCountry)?.Country ?? Countries.Find(homeCountry)?.Code;
        _homeRegion = RegionCodes.Normalize(homeCountry, homeRegion);

        var codes = _rules.All().Where(r => r.Bloc == null).Select(r => r.Country).ToList();
        if (_homeCode != null && !codes.Contains(_homeCode, StringComparer.OrdinalIgnoreCase))
            codes.Add(_homeCode);

        _loading = true;
        try
        {
            // Choices are records, so one equal to the last form's would raise no change and keep that form's choices.
            SelectedCountry = null;
            SelectedAgency = null;
            SelectedFrequency = null;
            SelectedYearStart = null;
            SelectedFilingMethod = null;
            SelectedSchemeOption = null;
            SelectedSurchargeOption = null;
            SurchargeOptions.Clear();
            RegistrationOptions.Clear();
            AgencyOptions.Clear();
            FrequencyOptions.Clear();
            FilingMethodOptions.Clear();
            SchemeOptions.Clear();
            CountryOptions.Clear();
            foreach (var choice in codes.Select(c => new RegistrationChoice(c, TaxRegistrationText.CountryName(c, _rules)))
                         .OrderBy(c => c.Name, StringComparer.CurrentCulture))
                CountryOptions.Add(choice);
            SchemeStart = null;
            CashBasis = false;
            DueExtended = false;
            AdvanceAmount = string.Empty;
        }
        finally
        {
            _loading = false;
        }
    }

    private static RegistrationChoice? Pick(IEnumerable<RegistrationChoice> options, string id) =>
        options.FirstOrDefault(o => o.Id == id) ?? options.FirstOrDefault();

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private bool IsHomeCountry => Same(SelectedCountry?.Id, _homeCode);

    private SalesTaxRules? File => _rules.For(SelectedCountry?.Id);

    private bool IsOssChosen => SelectedAgency?.Id == OssAgencyId(SelectedCountry?.Id);

    private static string OssAgencyId(string? country) => $"{country?.ToLowerInvariant()}-oss";

    private TaxAgencyRule? Agency() => IsOssChosen ? null : File?.Agency(SelectedAgency?.Id ?? string.Empty);

    private FilingMethodRule? Method() =>
        IsOssChosen ? null : File?.FilingMethods.FirstOrDefault(m => m.Id == SelectedFilingMethod?.Id);

    partial void OnSelectedCountryChanged(RegistrationChoice? value)
    {
        if (_loading) return;
        LoadAgencies();
        // An agency the business already holds can't be added again, so it is never the starting choice.
        var first = AgencyOptions.FirstOrDefault();
        SelectedAgency = first == null || _heldAgencyIds.Contains(first.Id) ? null : first;
    }

    partial void OnSelectedAgencyChanged(RegistrationChoice? value)
    {
        OnPropertyChanged(nameof(NumberWarning));
        if (_loading) return;
        Error = null;
        LoadAgencyChoices();
        SelectedSurchargeOption = SurchargeOptions.FirstOrDefault();
        OnPropertyChanged(nameof(HasSurchargeOptions));
        OnPropertyChanged(nameof(HasRegistrationOptions));
        var agency = Agency();
        SelectedFrequency = Pick(FrequencyOptions, (agency?.DefaultFrequency ?? DefaultFrequency()).ToString());
        SelectedYearStart = Pick(YearStartOptions, (agency?.DefaultYearStartMonth ?? 1).ToString());
        SelectedFilingMethod = Pick(FilingMethodOptions,
            File?.FilingMethods.FirstOrDefault(m => m.IsDefault && FilingMethodOptions.Any(o => o.Id == m.Id))?.Id ?? "regular");
    }

    partial void OnSelectedFilingMethodChanged(RegistrationChoice? value)
    {
        if (_loading) return;
        LoadMethodChoices();
        SelectedSchemeOption = SchemeOptions.Count == 1 ? SchemeOptions[0] : null;
        if (!ShowCashBasis) CashBasis = false;
        if (CashBasisLocked) CashBasis = true;
        if (!ShowSchemeStart) SchemeStart = null;
        NotifyChoices();
    }

    partial void OnSelectedFrequencyChanged(RegistrationChoice? value) => NotifyChoices();

    partial void OnSelectedYearStartChanged(RegistrationChoice? value)
    {
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(AdvanceLabel));
    }

    private SalesTaxFrequency DefaultFrequency() =>
        IsOssChosen && File?.MemberOf is { } bloc && _rules.Bloc(bloc)?.Bloc?.OssFrequencies.FirstOrDefault() is { } oss
            ? oss
            : SalesTaxFrequency.Quarterly;

    /// <summary>The country's agencies, optional ones included, and the One Stop Shop for a home country in a bloc; an unchecked country has its one custom agency.</summary>
    private void LoadAgencies()
    {
        AgencyOptions.Clear();
        var code = SelectedCountry?.Id;
        if (code == null)
            return;

        if (File is not { } file)
        {
            var custom = new TaxRegistration { Country = code, AgencyId = TaxCodeCatalog.CustomPrefix + code };
            AgencyOptions.Add(new RegistrationChoice(custom.AgencyId, TaxRegistrationText.AgencyName(custom, _rules)));
            return;
        }

        foreach (var agency in file.Agencies)
            AgencyOptions.Add(new RegistrationChoice(agency.Id, agency.Name));
        if (IsHomeCountry && file.MemberOf is { } bloc && _rules.Bloc(bloc) != null)
            AgencyOptions.Add(new RegistrationChoice(OssAgencyId(code), "One Stop Shop".Translate()));
    }

    private void LoadAgencyChoices()
    {
        FrequencyOptions.Clear();
        FilingMethodOptions.Clear();
        SurchargeOptions.Clear();
        RegistrationOptions.Clear();
        if (SelectedAgency == null)
            return;

        foreach (var option in Agency()?.RegistrationOptions ?? [])
            RegistrationOptions.Add(new RegistrationOptionRow(option.Id, option.Name, option.Text));

        foreach (var rate in (Agency()?.Surcharges ?? []).SelectMany(s => s.Rates).Where(r => r.Option != null).DistinctBy(r => r.Option))
            SurchargeOptions.Add(new RegistrationChoice(rate.Option!, rate.Name ?? rate.Option!));

        IEnumerable<SalesTaxFrequency> frequencies = Agency()?.Frequencies
            ?? (IsOssChosen && File?.MemberOf is { } bloc ? _rules.Bloc(bloc)?.Bloc?.OssFrequencies : null)
            ?? TaxRegistrationText.AllFrequencies;
        foreach (var frequency in frequencies)
            FrequencyOptions.Add(new RegistrationChoice(frequency.ToString(), TaxRegistrationText.Frequency(frequency)));

        var methods = Agency() is { } agency && File is { } file
            ? agency.FilingMethods.Select(id => file.FilingMethods.FirstOrDefault(m => m.Id == id)).OfType<FilingMethodRule>().ToList()
            : [];
        foreach (var method in methods)
            FilingMethodOptions.Add(new RegistrationChoice(method.Id, method.Name));
        if (FilingMethodOptions.Count == 0)
            FilingMethodOptions.Add(new RegistrationChoice("regular", "Regular method".Translate()));
    }

    /// <summary>The scheme's rate options for the business's region, named once each.</summary>
    private void LoadMethodChoices()
    {
        SchemeOptions.Clear();
        if (Method() is not { Kind: not FilingMethodKind.Regular } method)
            return;

        var region = Agency()?.Region ?? (IsHomeCountry ? _homeRegion : null);
        var rates = method.Rates.Where(r => r.Region == null || Same(r.Region, region)).ToList();
        foreach (var option in rates.Select(r => r.Option).Distinct())
            SchemeOptions.Add(new RegistrationChoice(option, TaxRegistrationText.OptionName(rates.Where(r => r.Option == option).Select(r => r.Name))));
    }

    private void NotifyChoices()
    {
        OnPropertyChanged(nameof(HasSchemeOptions));
        OnPropertyChanged(nameof(HasSurchargeOptions));
        OnPropertyChanged(nameof(HasRegistrationOptions));
        OnPropertyChanged(nameof(ShowSchemeStart));
        OnPropertyChanged(nameof(ShowCashBasis));
        OnPropertyChanged(nameof(CashBasisLocked));
        OnPropertyChanged(nameof(ShowDueExtension));
        OnPropertyChanged(nameof(DueExtensionName));
        OnPropertyChanged(nameof(ShowAdvance));
        OnPropertyChanged(nameof(AdvanceLabel));
        OnPropertyChanged(nameof(AdvanceText));
        OnPropertyChanged(nameof(CanSave));
    }

    /// <summary>The advances of other years kept as saved, with the running year's set from the form.</summary>
    private List<SalesTaxAdvance>? Advances()
    {
        var advances = _editing?.Advances?.Where(a => a.Year != AdvanceYear).Select(a => new SalesTaxAdvance { Year = a.Year, Amount = a.Amount }).ToList() ?? [];
        if (ShowAdvance && ParsedAdvance() is { } amount and not 0)
            advances.Add(new SalesTaxAdvance { Year = AdvanceYear, Amount = amount });
        return advances.Count > 0 ? advances.OrderBy(a => a.Year).ToList() : null;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void Save()
    {
        if (!CanSave)
            return;

        if (_editing != null && !CanChangeCountryAndAgency
            && (!Same(SelectedCountry!.Id, _editing.Country) || SelectedAgency!.Id != _editing.AgencyId))
        {
            Error = "This registration has filed returns. Its country and agency stay as they are.".Translate();
            return;
        }

        if (_heldAgencyIds.Contains(SelectedAgency!.Id))
        {
            Error = "You're already registered with this agency.".Translate();
            return;
        }

        Error = null;
        var oss = IsOssChosen;
        var registration = new TaxRegistration
        {
            Id = _editing?.Id ?? Guid.NewGuid().ToString("N"),
            Country = SelectedCountry!.Id,
            AgencyId = SelectedAgency!.Id,
            Frequency = Enum.Parse<SalesTaxFrequency>(SelectedFrequency!.Id),
            YearStartMonth = int.Parse(SelectedYearStart!.Id),
            FilingMethodId = SelectedFilingMethod!.Id,
            CashBasis = ShowCashBasis && (CashBasis || CashBasisLocked),
            SchemeOption = HasSchemeOptions ? SelectedSchemeOption?.Id : null,
            SurchargeOption = HasSurchargeOptions ? SelectedSurchargeOption?.Id : null,
            SchemeStart = ShowSchemeStart ? SchemeStart?.Date : null,
            Number = string.IsNullOrWhiteSpace(Number) ? null : Number.Trim(),
            IsHome = IsHomeCountry,
            IsOss = oss,
            FullReporting = _editing?.FullReporting == true && _editing.AgencyId == SelectedAgency!.Id,
            DueExtended = ShowDueExtension && DueExtended,
            Options = RegistrationOptions.Where(o => o.IsChecked).Select(o => o.Id).ToList() is { Count: > 0 } ticked ? ticked : null,
            Advances = Advances()
        };

        IsOpen = false;
        Saved?.Invoke(this, registration);
    }
}

/// <summary>One of an agency's yes-or-no questions in the registration window, with whether the business ticked it.</summary>
public partial class RegistrationOptionRow(string id, string name, string? text) : ObservableObject
{
    public string Id { get; } = id;

    public string Name { get; } = name;

    public string? Text { get; } = text;

    public bool HasText => !string.IsNullOrWhiteSpace(Text);

    [ObservableProperty]
    private bool _isChecked;
}

/// <summary>One entry in a registration picker: the id saved and the name shown.</summary>
public sealed record RegistrationChoice(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>A registration as listed in company settings, or offered as a suggestion to tick.</summary>
public partial class TaxRegistrationRow : ObservableObject
{
    public TaxRegistrationRow(TaxRegistration registration, SalesTaxRulesService rules)
    {
        Registration = registration;
        AgencyName = TaxRegistrationText.AgencyName(registration, rules);
        Details = TaxRegistrationText.Details(registration, rules);
    }

    public TaxRegistration Registration { get; }

    public string AgencyName { get; }

    public string Details { get; }

    /// <summary>Whether a suggested registration is kept when the form is saved.</summary>
    [ObservableProperty]
    private bool _isIncluded = true;
}

/// <summary>The words a registration is shown with.</summary>
public static class TaxRegistrationText
{
    public static IReadOnlyList<SalesTaxFrequency> AllFrequencies { get; } =
    [
        SalesTaxFrequency.Monthly, SalesTaxFrequency.TwoMonthly, SalesTaxFrequency.Quarterly,
        SalesTaxFrequency.FourMonthly, SalesTaxFrequency.HalfYearly, SalesTaxFrequency.Yearly
    ];

    public static string CountryName(string code, SalesTaxRulesService rules) =>
        Countries.Find(code)?.Name ?? rules.For(code)?.Name ?? code;

    public static string AgencyName(TaxRegistration registration, SalesTaxRulesService rules)
    {
        if (registration.IsOss)
            return "One Stop Shop".Translate();
        if (registration.AgencyId.StartsWith(TaxCodeCatalog.CustomPrefix, StringComparison.Ordinal))
            return "{0} tax authority".TranslateFormat(CountryName(registration.Country, rules));
        return rules.For(registration.Country)?.Agency(registration.AgencyId)?.Name ?? registration.AgencyId;
    }

    /// <summary>Country, frequency, tax year start, filing method and number in one line.</summary>
    public static string Details(TaxRegistration registration, SalesTaxRulesService rules)
    {
        // A GST registration leads with its GSTIN, the way Indian businesses name it.
        if (registration.AgencyId == ArgoBooks.Core.Services.India.IndiaCompany.GstAgencyId)
        {
            var scheme = ArgoBooks.Core.Services.India.IndiaCompany.IsComposition(registration) ? "Composition".Translate() : "Regular".Translate();
            return string.Join(" · ", new[] { registration.Number, scheme, Frequency(registration.Frequency) }.Where(p => !string.IsNullOrWhiteSpace(p)));
        }

        var method = registration.IsOss ? null : rules.For(registration.Country)?.FilingMethods.FirstOrDefault(m => m.Id == registration.FilingMethodId)?.Name;
        var parts = new List<string>
        {
            CountryName(registration.Country, rules),
            Frequency(registration.Frequency),
            "Tax year starts in {0}".TranslateFormat(Month(registration.YearStartMonth)),
            method ?? "Regular method".Translate()
        };
        if (SalesTaxReturns.UsesCashBasis(registration, rules))
            parts.Add("Cash basis".Translate());
        if (!string.IsNullOrWhiteSpace(registration.Number))
            parts.Add("Number {0}".TranslateFormat(registration.Number));
        return string.Join(" · ", parts);
    }

    public static string Frequency(SalesTaxFrequency frequency) => frequency switch
    {
        SalesTaxFrequency.Monthly => "Monthly".Translate(),
        SalesTaxFrequency.TwoMonthly => "Every two months".Translate(),
        SalesTaxFrequency.Quarterly => "Quarterly".Translate(),
        SalesTaxFrequency.FourMonthly => "Every four months".Translate(),
        SalesTaxFrequency.HalfYearly => "Every six months".Translate(),
        _ => "Yearly".Translate()
    };

    public static string Month(int month) => month switch
    {
        1 => "January".Translate(),
        2 => "February".Translate(),
        3 => "March".Translate(),
        4 => "April".Translate(),
        5 => "May".Translate(),
        6 => "June".Translate(),
        7 => "July".Translate(),
        8 => "August".Translate(),
        9 => "September".Translate(),
        10 => "October".Translate(),
        11 => "November".Translate(),
        _ => "December".Translate()
    };

    /// <summary>A scheme option's name: the shared part before the first comma when its rows name the sales they cover, otherwise the row's name.</summary>
    public static string OptionName(IEnumerable<string> rowNames)
    {
        var names = rowNames.Distinct().ToList();
        if (names.Count == 1)
            return names[0];
        var heads = names.Select(n => n.Split(", ", 2)[0]).Distinct().ToList();
        return heads.Count == 1 ? heads[0] : names[0];
    }
}
