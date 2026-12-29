using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The GST registration window, which an Indian company uses in place of the general registration window.</summary>
public partial class GstRegistrationModalViewModel : ViewModelBase
{
    /// <summary>The composition options in the India rules file, as the window offers them.</summary>
    public const string TraderOption = "trader";
    public const string ManufacturerOption = "manufacturer";
    public const string RestaurantOption = "restaurant";
    public const string ServicesOption = "services";

    /// <summary>Above this turnover last year a business can't file quarterly under QRMP.</summary>
    public const decimal QuarterlyTurnoverLine = 5_00_00_000m;

    private TaxRegistration? _editing;
    private string? _companyPan;
    private decimal? _turnover;
    private bool _choosing;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GstinCheck), nameof(GstinError))]
    private string _gstin = "";

    [ObservableProperty]
    private string _legalName = "";

    [ObservableProperty]
    private string _tradeName = "";

    [ObservableProperty]
    private DateTimeOffset? _registeredFrom;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLut))]
    private bool _isRegularScheme = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFilingFrequency), nameof(ShowMonthlyPayment))]
    private bool _isCompositionScheme;

    [ObservableProperty]
    private bool _filesMonthly = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMonthlyPayment))]
    private bool _filesQuarterly;

    [ObservableProperty]
    private bool _paysFixedSum = true;

    [ObservableProperty]
    private bool _paysSelfAssessed;

    [ObservableProperty]
    private IReadOnlyList<IndiaChoice<string>> _compositionRates = [];

    [ObservableProperty]
    private IndiaChoice<string>? _compositionRate;

    [ObservableProperty]
    private string _lutArn = "";

    [ObservableProperty]
    private string? _error;

    private GstinLine Line => IndiaFieldText.Gstin(Gstin, _companyPan);

    /// <summary>The line under a valid GSTIN: its state, the PAN inside it and the check digit.</summary>
    public string? GstinCheck => Line.Check;

    public string? GstinError => Line.Error;

    public bool ShowFilingFrequency => !IsCompositionScheme;

    public bool ShowMonthlyPayment => FilesQuarterly && !IsCompositionScheme;

    // A composition dealer can't supply outside its state, so it never exports under a LUT.
    public bool ShowLut => IsRegularScheme;

    /// <summary>Whether last year's turnover lets the business file quarterly.</summary>
    public bool CanFileQuarterly => !(_turnover > QuarterlyTurnoverLine);

    /// <summary>The grey card under the form: what last year's turnover means for e-invoices and HSN digits.</summary>
    public string TurnoverNote => IndiaCompany.OverEInvoiceLine(_turnover)
        ? "Your turnover is over ₹5 crore, so invoices to businesses need e-invoices, and HSN codes need 6 digits.".Translate()
        : "Your turnover is under ₹5 crore, so you don't need e-invoices, and 4-digit HSN codes are enough.".Translate();

    /// <summary>Raised with the registration as filled in, when the owner saves.</summary>
    public event EventHandler<TaxRegistration>? Saved;

    /// <summary>Opens an empty window for a new GST registration.</summary>
    /// <param name="companyPan">The PAN typed in Edit Company, which the GSTIN must be built on, or null when none is typed.</param>
    /// <param name="tradeName">The company's name, which the trade name starts as.</param>
    /// <param name="turnoverLastYear">The turnover typed in Edit Company, for the quarterly line and the note.</param>
    public void OpenAdd(string? companyPan, string? tradeName, decimal? turnoverLastYear)
    {
        _editing = null;
        Prepare(companyPan, turnoverLastYear);
        Gstin = "";
        LegalName = "";
        TradeName = tradeName ?? "";
        RegisteredFrom = null;
        ChooseScheme(composition: false);
        ChooseFrequency(quarterly: false);
        ChoosePayment(selfAssessed: false);
        CompositionRate = CompositionRates[0];
        LutArn = "";
        IsOpen = true;
    }

    /// <summary>Opens the window filled in from a saved GST registration, which keeps its id and anything the window doesn't show.</summary>
    public void OpenEdit(TaxRegistration registration, string? companyPan, string? tradeName, decimal? turnoverLastYear)
    {
        _editing = registration;
        Prepare(companyPan, turnoverLastYear);
        var india = registration.India;
        Gstin = registration.Number ?? "";
        LegalName = india?.LegalName ?? "";
        TradeName = india?.TradeName ?? tradeName ?? "";
        RegisteredFrom = india?.RegisteredFrom is { } from ? new DateTimeOffset(from.Date, TimeSpan.Zero) : null;
        ChooseScheme(IndiaCompany.IsComposition(registration));
        ChooseFrequency(registration.Frequency == SalesTaxFrequency.Quarterly);
        ChoosePayment(india?.PaysSelfAssessed == true);
        CompositionRate = CompositionRates.FirstOrDefault(r => r.Value == registration.SchemeOption)
                          ?? (registration.SchemeOption == ManufacturerOption ? CompositionRates[0] : null)
                          ?? CompositionRates[0];
        LutArn = IndiaCompany.LutFor(registration, DateTime.Today) ?? "";
        IsOpen = true;
    }

    private void Prepare(string? companyPan, decimal? turnoverLastYear)
    {
        _companyPan = IndianIds.IsPan(companyPan) ? IndianIds.Clean(companyPan) : null;
        _turnover = turnoverLastYear;
        Error = null;
        // The first choice stands for traders and manufacturers alike, so a manufacturer keeps its own option when saved again.
        var traderOption = _editing?.SchemeOption == ManufacturerOption ? ManufacturerOption : TraderOption;
        CompositionRates =
        [
            new(traderOption, "1% · Traders and manufacturers".Translate()),
            new(RestaurantOption, "5% · Restaurants".Translate()),
            new(ServicesOption, "6% · Services".Translate())
        ];
        OnPropertyChanged(nameof(CanFileQuarterly));
        OnPropertyChanged(nameof(TurnoverNote));
        OnPropertyChanged(nameof(GstinCheck));
        OnPropertyChanged(nameof(GstinError));
    }

    // Each radio pair is two properties, so setting one sets the other without the change handlers undoing it.
    private void ChooseScheme(bool composition)
    {
        _choosing = true;
        IsCompositionScheme = composition;
        IsRegularScheme = !composition;
        _choosing = false;
    }

    private void ChooseFrequency(bool quarterly)
    {
        _choosing = true;
        FilesQuarterly = quarterly;
        FilesMonthly = !quarterly;
        _choosing = false;
    }

    private void ChoosePayment(bool selfAssessed)
    {
        _choosing = true;
        PaysSelfAssessed = selfAssessed;
        PaysFixedSum = !selfAssessed;
        _choosing = false;
    }

    partial void OnIsRegularSchemeChanged(bool value)
    {
        if (!_choosing && value) ChooseScheme(composition: false);
    }

    partial void OnIsCompositionSchemeChanged(bool value)
    {
        if (!_choosing && value) ChooseScheme(composition: true);
    }

    partial void OnFilesMonthlyChanged(bool value)
    {
        if (!_choosing && value) ChooseFrequency(quarterly: false);
    }

    partial void OnFilesQuarterlyChanged(bool value)
    {
        if (!_choosing && value) ChooseFrequency(quarterly: true);
    }

    partial void OnPaysFixedSumChanged(bool value)
    {
        if (!_choosing && value) ChoosePayment(selfAssessed: false);
    }

    partial void OnPaysSelfAssessedChanged(bool value)
    {
        if (!_choosing && value) ChoosePayment(selfAssessed: true);
    }

    partial void OnGstinChanged(string value) => Error = null;

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void Save()
    {
        if (string.IsNullOrWhiteSpace(Gstin))
        {
            Error = "Enter your GSTIN.".Translate();
            return;
        }

        if (GstinError is { } gstinError)
        {
            Error = gstinError;
            return;
        }

        if (ShowMonthlyPayment && !CanFileQuarterly)
        {
            Error = "Quarterly filing (QRMP) is open only to businesses with turnover up to ₹5 crore. Choose Monthly.".Translate();
            return;
        }

        Error = null;
        var composition = IsCompositionScheme;
        var india = (_editing?.India?.Copy() ?? new GstRegistrationDetails()) with
        {
            LegalName = string.IsNullOrWhiteSpace(LegalName) ? null : LegalName.Trim(),
            TradeName = string.IsNullOrWhiteSpace(TradeName) ? null : TradeName.Trim(),
            RegisteredFrom = RegisteredFrom?.Date,
            PaysSelfAssessed = ShowMonthlyPayment && PaysSelfAssessed
        };
        india.Luts = WithThisYearsLut(india.Luts, composition ? "" : LutArn);

        var registration = _editing == null ? new TaxRegistration() : EditCompanyModalViewModel.Copy(_editing);
        registration.Id = _editing?.Id ?? Guid.NewGuid().ToString("N");
        registration.Country = "IN";
        registration.AgencyId = IndiaCompany.GstAgencyId;
        registration.IsHome = true;
        registration.Number = IndianIds.Clean(Gstin);
        registration.YearStartMonth = 4;
        // Composition dealers file CMP-08 every quarter, so the window hides the choice and saves it.
        registration.Frequency = composition || FilesQuarterly ? SalesTaxFrequency.Quarterly : SalesTaxFrequency.Monthly;
        registration.FilingMethodId = composition ? IndiaCompany.CompositionMethodId : "regular";
        registration.SchemeOption = composition ? CompositionRate?.Value ?? TraderOption : null;
        registration.India = india;

        IsOpen = false;
        Saved?.Invoke(this, registration);
    }

    /// <summary>The LUTs as saved, with this financial year's ARN set to what is typed, or removed when the box is empty.</summary>
    private static List<GstLut>? WithThisYearsLut(List<GstLut>? luts, string arn)
    {
        var year = DocumentNumbering.FinancialYearOf(DateTime.Today);
        var kept = luts?.Where(l => l.Year != year).ToList() ?? [];
        if (!string.IsNullOrWhiteSpace(arn))
            kept.Add(new GstLut { Year = year, Arn = arn.Trim().ToUpperInvariant() });
        return kept.Count > 0 ? kept.OrderBy(l => l.Year).ToList() : null;
    }
}
