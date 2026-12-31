using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The employee window for an Irish employee (IE3 to IE5): details, pay, tax and PRSI, pension and benefits, and earlier this year.</summary>
public partial class IeEmployeeModalViewModel : ViewModelBase, ICompanyWindow
{
    private static readonly HashSet<string> Inputs =
    [
        nameof(FirstName), nameof(Ppsn), nameof(DateOfBirth), nameof(Started), nameof(FrequencyIndex), nameof(PayKindIndex), nameof(Rate),
        nameof(RateFrom), nameof(ContractedHours), nameof(WorkingDays), nameof(OvertimeRate), nameof(LeaveDays), nameof(Board), nameof(Lodging),
        nameof(Iban), nameof(HasCar), nameof(CarFuelIndex), nameof(CarCo2), nameof(CarOriginalValue), nameof(CarFrom), nameof(CarTo), nameof(CarKmIndex),
        nameof(CarLowKmRelief), nameof(CarEmployeePays), nameof(HasMedical),
    ];

    private static readonly IePaymentMethod[] PaymentMethods = [IePaymentMethod.BankTransfer, IePaymentMethod.Cash, IePaymentMethod.Cheque];

    private readonly IePayrollRateService _rates;
    private Employee? _editing;
    private bool _loading;
    private bool _refreshing;
    private int _openRequests;
    private string _snapshot = string.Empty;
    private List<IeSalary> _priorSalaries = [];
    private bool _savedHourly;

    /// <param name="asOf">The day the window counts from, today unless a test or the screens tool picks another.</param>
    /// <param name="rates">The Irish editions; null uses the shared ones.</param>
    public IeEmployeeModalViewModel(DateTime? asOf = null, IePayrollRateService? rates = null)
    {
        AsOf = asOf;
        _rates = rates ?? IePayrollRateService.Shared;
        Pensions.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasPensions));
    }

    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    /// <summary>Raised after a save or its undo, so the pages and the pay run window refresh.</summary>
    public event EventHandler? EmployeeSaved;

    /// <summary>The wait for the first read of the Irish editions, after which the figures are worked out.</summary>
    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private static IePayrollSetup? Setup => Data?.Settings.Company.IePayroll;

    private IePayrollRateTable? Rates =>
        _rates.IsLoaded ? _rates.GetForDate(Today) ?? _rates.GetAll().OrderByDescending(t => t.EffectiveFrom).FirstOrDefault() : null;

    #region Window

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isLoadingRates;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailsTab), nameof(IsPayTab), nameof(IsTaxTab), nameof(IsPensionTab), nameof(IsEarlierTab))]
    private int _selectedTab;

    public bool IsDetailsTab => SelectedTab == 0;

    public bool IsPayTab => SelectedTab == 1;

    public bool IsTaxTab => SelectedTab == 2;

    public bool IsPensionTab => SelectedTab == 3;

    public bool IsEarlierTab => SelectedTab == 4;

    /// <summary>The employee being edited, or null while adding one.</summary>
    public Employee? Editing => _editing;

    public bool IsAdding => _editing == null;

    public void OpenAdd()
    {
        _editing = null;
        Title = "Add employee".Translate();
        Open();
    }

    public void OpenEdit(Employee employee)
    {
        _editing = employee;
        Title = "Edit employee: {0}".TranslateFormat(employee.Name);
        Open();
    }

    private void Open()
    {
        int request = ++_openRequests;
        OnPropertyChanged(nameof(IsAdding));
        OnPropertyChanged(nameof(Editing));
        SelectedTab = 0;
        if (!Fill())
            return;
        IsOpen = true;
        if (_rates.IsLoaded)
        {
            IsLoadingRates = false;
            return;
        }

        // The first read checks any cached copies, which can take a moment, so the form opens at once and its figures follow.
        IsLoadingRates = true;
        RatesLoaded = RefreshOnceReadAsync(request);
    }

    private async Task RefreshOnceReadAsync(int request)
    {
        try
        {
            await _rates.LoadAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadIeRates");
        }

        if (request != _openRequests)
            return;
        IsLoadingRates = false;
        if (IsOpen)
            Refresh();
    }

    private bool Fill()
    {
        try
        {
            Load(_editing);
            _snapshot = FormSnapshot();
            return true;
        }

        // A form that stopped partway may still hold the last employee's details, so it stays shut rather than let Save write them here.
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.FillIeEmployee");
            _loading = false;
            IsOpen = false;
            _ = App.ShowErrorDialogAsync("Couldn't open this employee".Translate(),
                "Their saved details couldn't be read, so the window closed without changing anything.".Translate());
            return false;
        }
    }

    public bool HasChanges => FormSnapshot() != _snapshot;

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (HasChanges)
        {
            bool confirmed = _editing == null ? await ConfirmDiscardNewAsync() : await ConfirmDiscardEditsAsync();
            if (!confirmed)
                return;
        }

        Close();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        _editing = null;
        _priorSalaries = [];
    }

    /// <summary>Tells the pages a save happened.</summary>
    protected void RaiseEmployeeSaved() => EmployeeSaved?.Invoke(this, EventArgs.Empty);

    /// <summary>Opens the leaving window for the employee, after asking about unsaved changes.</summary>
    [RelayCommand]
    private async Task LeavingAsync()
    {
        if (_editing is not { } employee)
            return;
        if (HasChanges && !await ConfirmDiscardEditsAsync())
            return;

        Close();
        IePayrollWindows.OpenLeaving(employee);
    }

    /// <summary>Opens the Revenue Payroll Notifications window, after asking about unsaved changes.</summary>
    [RelayCommand]
    private async Task OpenRpnsAsync()
    {
        if (HasChanges && !(_editing == null ? await ConfirmDiscardNewAsync() : await ConfirmDiscardEditsAsync()))
            return;

        Close();
        IePayrollWindows.OpenRpns();
    }

    #endregion

    #region Details

    /// <summary>The choices in the order of <see cref="IeDirector"/>, so the index is the choice.</summary>
    public IReadOnlyList<string> Directors { get; } =
    [
        "Not a director".Translate(), "Proprietary director (owns or controls more than 15%)".Translate(), "Non-proprietary director".Translate(),
    ];

    public IReadOnlyList<string> PaidBy { get; } = ["Bank transfer".Translate(), "Cash".Translate(), "Cheque".Translate()];

    /// <summary>Ireland's 26 counties, which Revenue's files carry as written.</summary>
    public IReadOnlyList<string> Counties { get; private set; } =
    [
        "Carlow", "Cavan", "Clare", "Cork", "Donegal", "Dublin", "Galway", "Kerry", "Kildare", "Kilkenny", "Laois", "Leitrim", "Limerick", "Longford",
        "Louth", "Mayo", "Meath", "Monaghan", "Offaly", "Roscommon", "Sligo", "Tipperary", "Waterford", "Westmeath", "Wexford", "Wicklow",
    ];

    [ObservableProperty]
    private string _firstName = string.Empty;

    [ObservableProperty]
    private string _familyName = string.Empty;

    [ObservableProperty]
    private string _ppsn = string.Empty;

    [ObservableProperty]
    private string _ppsnHelp = string.Empty;

    [ObservableProperty]
    private bool _isPpsnChecked;

    [ObservableProperty]
    private string _employmentId = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _dateOfBirth;

    [ObservableProperty]
    private DateTimeOffset? _started;

    [ObservableProperty]
    private string _jobTitle = string.Empty;

    [ObservableProperty]
    private int _directorIndex;

    [ObservableProperty]
    private string _street = string.Empty;

    [ObservableProperty]
    private string _town = string.Empty;

    [ObservableProperty]
    private string? _county;

    [ObservableProperty]
    private string _eircode = string.Empty;

    [ObservableProperty]
    private string _email = string.Empty;

    [ObservableProperty]
    private string _mobile = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBankTransfer))]
    private int _paymentMethodIndex;

    public bool IsBankTransfer => PaymentMethod == IePaymentMethod.BankTransfer;

    [ObservableProperty]
    private string _iban = string.Empty;

    [ObservableProperty]
    private bool _isIbanChecked;

    [ObservableProperty]
    private string _bic = string.Empty;

    [ObservableProperty]
    private string _firstNameError = string.Empty;

    [ObservableProperty]
    private string _familyNameError = string.Empty;

    [ObservableProperty]
    private string _ppsnError = string.Empty;

    [ObservableProperty]
    private string _employmentIdError = string.Empty;

    [ObservableProperty]
    private string _startedError = string.Empty;

    [ObservableProperty]
    private string _eircodeError = string.Empty;

    [ObservableProperty]
    private string _emailError = string.Empty;

    [ObservableProperty]
    private string _ibanError = string.Empty;

    [ObservableProperty]
    private string _bicError = string.Empty;

    private IeDirector Director => DirectorIndex is >= 0 and <= 2 ? (IeDirector)DirectorIndex : IeDirector.NotDirector;

    private IePaymentMethod PaymentMethod => PaymentMethodIndex >= 0 && PaymentMethodIndex < PaymentMethods.Length ? PaymentMethods[PaymentMethodIndex] : IePaymentMethod.BankTransfer;

    // A director who owns the company defaults to Class S, so changing the director choice moves a class still on its old default.
    partial void OnDirectorIndexChanged(int oldValue, int newValue)
    {
        if (_loading)
            return;
        IePrsiClass oldDefault = IePrsiClasses.DefaultFor(oldValue is >= 0 and <= 2 ? (IeDirector)oldValue : IeDirector.NotDirector);
        if (PrsiClassIndex == (int)oldDefault)
            PrsiClassIndex = (int)IePrsiClasses.DefaultFor(Director);
    }

    #endregion

    #region Pay

    public IReadOnlyList<string> Frequencies { get; } = [.. IeFrequencies.All.Select(f => IeFrequencies.DisplayName(f).Translate())];

    public IReadOnlyList<string> PayKinds { get; } = ["A yearly salary".Translate(), "By the hour".Translate()];

    /// <summary>The leave years in the order of <see cref="IeLeaveYear"/>.</summary>
    public IReadOnlyList<string> LeaveYears { get; } = ["The calendar year".Translate(), "1 April to 31 March".Translate()];

    [ObservableProperty]
    private int _frequencyIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHourly), nameof(IsSalaried), nameof(RateLabel))]
    private int _payKindIndex;

    public bool IsHourly => PayKindIndex == 1;

    public bool IsSalaried => !IsHourly;

    public string RateLabel => IsHourly ? "Hourly rate".Translate() : "Yearly salary".Translate();

    [ObservableProperty]
    private string _rate = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _rateFrom;

    [ObservableProperty]
    private string _earlierRates = string.Empty;

    [ObservableProperty]
    private string _contractedHours = string.Empty;

    [ObservableProperty]
    private string _workingDays = string.Empty;

    [ObservableProperty]
    private string _overtimeRate = string.Empty;

    [ObservableProperty]
    private string _overtimeHelp = string.Empty;

    [ObservableProperty]
    private string _leaveDays = string.Empty;

    [ObservableProperty]
    private string _leaveHelp = string.Empty;

    [ObservableProperty]
    private int _leaveYearIndex;

    [ObservableProperty]
    private bool _board;

    [ObservableProperty]
    private bool _lodging;

    [ObservableProperty]
    private string _minimumWageLine = string.Empty;

    [ObservableProperty]
    private bool _isBelowMinimumWage;

    [ObservableProperty]
    private string _payError = string.Empty;

    private PayFrequency Frequency => FrequencyIndex >= 0 && FrequencyIndex < IeFrequencies.All.Count ? IeFrequencies.All[FrequencyIndex] : PayFrequency.Weekly;

    private decimal RateValue => IeEmployeeText.AmountOf(Rate);

    private decimal? ContractedHoursValue => IeEmployeeText.TryAmount(ContractedHours, out decimal hours) && hours > 0m ? hours : null;

    private decimal WorkingDaysValue => IeEmployeeText.TryAmount(WorkingDays, out decimal days) && days > 0m ? days : 5m;

    /// <summary>Keeps the salary or rate as it stands and starts a new one from the next day after it, for a raise.</summary>
    [RelayCommand]
    private void AddRaise()
    {
        if (RateFrom is not { } from || !IeEmployeeText.IsAmount(Rate) || RateValue <= 0m)
        {
            PayError = IsHourly ? "Enter the hourly rate, like 14.94.".Translate() : "Enter the yearly salary.".Translate();
            return;
        }

        _priorSalaries.Add(new IeSalary { From = from.Date, Amount = RateValue });
        RateFrom = new DateTimeOffset((Today > from.Date ? Today : from.Date.AddDays(1)).Date);
        PayError = string.Empty;
        ShowEarlierRates();
    }

    private void ShowEarlierRates()
    {
        EarlierRates = _priorSalaries.Count == 0
            ? "No earlier pay on record.".Translate()
            : "Earlier: {0}".TranslateFormat(string.Join(" · ", _priorSalaries.OrderBy(s => s.From).Select(s =>
                "{0} from {1}".TranslateFormat(IeEmployeeText.Euros(s.Amount), PayrollDateText.LongDate(s.From)))));
    }

    #endregion

    #region Tax and PRSI

    public IReadOnlyList<string> PrsiClasses { get; } = ["A", "J", "M", "S"];

    /// <summary>The reasons in the order of <see cref="IePrsiExemptReason"/>, so the index is the reason.</summary>
    public IReadOnlyList<string> ExemptReasons { get; } =
    [
        "A1 portable document".Translate(), "Certificate of coverage".Translate(), "Posted worker".Translate(), "Family member".Translate(),
        "Under 16".Translate(), "Social welfare scheme".Translate(), "Other".Translate(),
    ];

    [ObservableProperty]
    private bool _hasRpn;

    [ObservableProperty]
    private string _rpnTitle = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<IeRpnField> _rpnFields = [];

    [ObservableProperty]
    private string _noRpnText = string.Empty;

    [ObservableProperty]
    private string _noRpnReason = string.Empty;

    [ObservableProperty]
    private string _thisWeekLine = string.Empty;

    [ObservableProperty]
    private int _prsiClassIndex;

    [ObservableProperty]
    private string _lastPayLine = string.Empty;

    [ObservableProperty]
    private bool _prsiExempt;

    [ObservableProperty]
    private int _exemptReasonIndex;

    [ObservableProperty]
    private string _statePensionLine = string.Empty;

    #endregion

    #region Pension and benefits

    public ObservableCollection<IePensionRow> Pensions { get; } = [];

    public bool HasPensions => Pensions.Count > 0;

    /// <summary>The fuels in the order of <see cref="IeCarFuel"/>, so the index is the fuel.</summary>
    public IReadOnlyList<string> CarFuels { get; } = ["Petrol".Translate(), "Diesel".Translate(), "Hybrid".Translate(), "Plug-in hybrid".Translate(), "Battery electric".Translate()];

    /// <summary>The bands in the order of <see cref="IeBusinessKm"/>.</summary>
    public IReadOnlyList<string> CarKms { get; } = ["Up to 26,000".Translate(), "26,001 to 39,000".Translate(), "39,001 to 48,000".Translate(), "Over 48,000".Translate()];

    [ObservableProperty]
    private bool _hasCar;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsElectric), nameof(AsksCo2))]
    private int _carFuelIndex;

    public bool IsElectric => CarFuelIndex == (int)IeCarFuel.BatteryElectric;

    public bool AsksCo2 => !IsElectric;

    [ObservableProperty]
    private string _carCo2 = string.Empty;

    [ObservableProperty]
    private string _carCategoryLine = string.Empty;

    [ObservableProperty]
    private string _carOriginalValue = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _carFrom;

    [ObservableProperty]
    private DateTimeOffset? _carTo;

    [ObservableProperty]
    private int _carKmIndex;

    [ObservableProperty]
    private bool _carLowKmRelief;

    [ObservableProperty]
    private string _carEmployeePays = string.Empty;

    [ObservableProperty]
    private string _carPaysLabel = string.Empty;

    [ObservableProperty]
    private string _carSum = string.Empty;

    [ObservableProperty]
    private bool _hasMedical;

    [ObservableProperty]
    private string _medicalLabel = string.Empty;

    [ObservableProperty]
    private string _medicalPremium = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _medicalStart;

    public ObservableCollection<IeOtherBenefitRow> OtherBenefits { get; } = [];

    public ObservableCollection<IeSmallBenefitRow> SmallBenefits { get; } = [];

    [ObservableProperty]
    private string _smallBenefitsLine = string.Empty;

    [ObservableProperty]
    private string _myFutureFundLine = string.Empty;

    [ObservableProperty]
    private string _pensionError = string.Empty;

    [ObservableProperty]
    private string _benefitsError = string.Empty;

    [RelayCommand]
    private void AddPension() => Pensions.Add(new IePensionRow(new IePension { Id = "PEN-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant() }, Changed));

    [RelayCommand]
    private void RemovePension(IePensionRow? row)
    {
        if (row != null)
            Pensions.Remove(row);
    }

    [RelayCommand]
    private void AddBenefit() => OtherBenefits.Add(new IeOtherBenefitRow(new IeOtherBenefit { SpreadOverYear = true }, Changed));

    [RelayCommand]
    private void RemoveBenefit(IeOtherBenefitRow? row)
    {
        if (row != null)
            OtherBenefits.Remove(row);
    }

    [RelayCommand]
    private void AddSmallBenefit()
    {
        SmallBenefits.Add(new IeSmallBenefitRow(new IeSmallBenefit { Date = Today }, Changed));
        Changed();
    }

    [RelayCommand]
    private void RemoveSmallBenefit(IeSmallBenefitRow? row)
    {
        if (row != null && SmallBenefits.Remove(row))
            Changed();
    }

    #endregion

    #region Earlier this year

    [ObservableProperty]
    private string _earlierTitle = string.Empty;

    [ObservableProperty]
    private string _earlierPayForTax = string.Empty;

    [ObservableProperty]
    private string _earlierTax = string.Empty;

    [ObservableProperty]
    private string _earlierPayForUsc = string.Empty;

    [ObservableProperty]
    private string _earlierUsc = string.Empty;

    [ObservableProperty]
    private string _earlierLpt = string.Empty;

    [ObservableProperty]
    private string _earlierMffGross = string.Empty;

    [ObservableProperty]
    private string _earlierError = string.Empty;

    #endregion

    #region Loading

    private void Load(Employee? e)
    {
        _loading = true;
        try
        {
            CompanyData? data = Data;
            IeEmployee ie = e?.Ie ?? new IeEmployee();
            bool adding = e == null;

            FirstName = ie.FirstName;
            FamilyName = ie.FamilyName;
            Ppsn = ie.Ppsn;
            EmploymentId = adding && data != null ? NextEmploymentId(data).ToString(CultureInfo.InvariantCulture) : ie.EmploymentId;
            DateOfBirth = IeEmployeeText.Offset(ie.DateOfBirth);
            Started = IeEmployeeText.Offset(e?.StartDate);
            JobTitle = ie.JobTitle;
            DirectorIndex = (int)ie.Director;
            Street = ie.AddressLines.Count > 0 ? ie.AddressLines[0] : string.Empty;
            Town = ie.AddressLines.Count > 1 ? ie.AddressLines[^1] : string.Empty;
            LoadCounty(ie.County);
            Eircode = ie.Eircode;
            Email = ie.Email;
            Mobile = ie.Mobile;
            PaymentMethodIndex = Math.Max(0, Array.IndexOf(PaymentMethods, ie.PaymentMethod));
            // The IBAN is stored without spaces and shown in groups of four, as bank statements print it.
            Iban = string.Join(' ', IeIds.Normalize(ie.Iban).Chunk(4).Select(group => new string(group)));
            Bic = ie.Bic;

            PayFrequency frequency = e?.PayFrequency ?? PayFrequency.Weekly;
            FrequencyIndex = Math.Max(0, IeFrequencies.All.ToList().IndexOf(frequency));
            _savedHourly = e?.PayType == PayType.Hourly;
            PayKindIndex = _savedHourly ? 1 : 0;
            List<IeSalary> salaries = [.. ie.Salaries.OrderBy(s => s.From)];
            IeSalary? current = salaries.LastOrDefault();
            _priorSalaries = [.. salaries.Take(Math.Max(0, salaries.Count - 1)).Select(s => s.Copy())];
            Rate = IeEmployeeText.Typed(current?.Amount ?? (e?.PayRate ?? 0m));
            RateFrom = current != null ? new DateTimeOffset(current.From.Date) : Started;
            ShowEarlierRates();
            ContractedHours = IeEmployeeText.TypedCount(ie.ContractedHoursPerWeek ?? e?.StandardHoursPerWeek);
            WorkingDays = IeEmployeeText.Count(ie.WorkingDaysPerWeek > 0m ? ie.WorkingDaysPerWeek : 5m);
            OvertimeRate = ie.OvertimeRate is { } overtime ? IeEmployeeText.Amount(overtime) : string.Empty;
            LeaveDays = IeEmployeeText.TypedCount(ie.AnnualLeaveDays);
            LeaveYearIndex = (int)ie.LeaveYear;
            Board = ie.Board;
            Lodging = ie.Lodging;

            PrsiClassIndex = adding ? (int)IePrsiClasses.DefaultFor(ie.Director) : (int)ie.PrsiClass;
            PrsiExempt = ie.PrsiExempt;
            ExemptReasonIndex = (int)(ie.PrsiExemptReason ?? IePrsiExemptReason.A1PortableDocument);
            LoadRpn(data, e, ie);
            LastPayLine = data != null && e != null ? LastPayText(data, e) : string.Empty;

            Pensions.Clear();
            foreach (IePension pension in ie.Pensions)
                Pensions.Add(new IePensionRow(pension, Changed));
            LoadCar(ie.CompanyCar);
            HasMedical = ie.MedicalInsurance != null;
            MedicalPremium = IeEmployeeText.Typed(ie.MedicalInsurance?.YearlyPremium ?? 0m);
            MedicalStart = IeEmployeeText.Offset(ie.MedicalInsurance?.PolicyStart);
            OtherBenefits.Clear();
            foreach (IeOtherBenefit benefit in ie.OtherBenefits)
                OtherBenefits.Add(new IeOtherBenefitRow(benefit, Changed));
            SmallBenefits.Clear();
            foreach (IeSmallBenefit benefit in ie.SmallBenefits.Where(b => b.Date.Year == Today.Year).OrderBy(b => b.Date))
                SmallBenefits.Add(new IeSmallBenefitRow(benefit, Changed));

            LoadEarlier(ie);
            ClearErrors();
        }
        finally
        {
            _loading = false;
        }

        Refresh();
    }

    private void LoadCounty(string saved)
    {
        string county = saved.Trim();
        if (county.Length > 0 && !Counties.Contains(county, StringComparer.OrdinalIgnoreCase))
            Counties = [.. Counties, county];
        OnPropertyChanged(nameof(Counties));
        County = county.Length == 0 ? null : Counties.First(c => string.Equals(c, county, StringComparison.OrdinalIgnoreCase));
    }

    private void LoadCar(IeCompanyCar? car)
    {
        HasCar = car != null;
        CarFuelIndex = (int)(car?.Fuel ?? IeCarFuel.Petrol);
        CarCo2 = car?.Co2GramsPerKm is { } grams ? grams.ToString(CultureInfo.InvariantCulture) : string.Empty;
        CarOriginalValue = IeEmployeeText.Typed(car?.OriginalMarketValue ?? 0m);
        CarFrom = IeEmployeeText.Offset(car?.AvailableFrom);
        CarTo = IeEmployeeText.Offset(car?.AvailableTo);
        CarKmIndex = (int)(car?.BusinessKm ?? IeBusinessKm.UpTo26000);
        CarLowKmRelief = car?.LowKmRelief ?? false;
        CarEmployeePays = IeEmployeeText.Amount(car?.EmployeePaysYearly ?? 0m);
    }

    private void LoadEarlier(IeEmployee ie)
    {
        int year = Today.Year;
        IeEarlierThisYear earlier = ie.EarlierIn(year) ?? new IeEarlierThisYear { TaxYear = year };
        EarlierTitle = "Paid before Argo Books in {0}".TranslateFormat(year);
        EarlierPayForTax = IeEmployeeText.Typed(earlier.PayForIncomeTax);
        EarlierTax = IeEmployeeText.Typed(earlier.IncomeTax);
        EarlierPayForUsc = IeEmployeeText.Typed(earlier.PayForUsc);
        EarlierUsc = IeEmployeeText.Typed(earlier.Usc);
        EarlierLpt = IeEmployeeText.Typed(earlier.Lpt);
        EarlierMffGross = IeEmployeeText.Typed(earlier.MyFutureFundGross);
    }

    // The RPN is Revenue's, so the card only shows it; a newer one replaces it on the next import.
    private void LoadRpn(CompanyData? data, Employee? e, IeEmployee ie)
    {
        IeRpn? rpn = IePayrollService.RpnFor(ie, Today.Year);
        HasRpn = rpn != null;
        RpnFields = [];
        RpnTitle = string.Empty;
        NoRpnText = string.Empty;
        NoRpnReason = string.Empty;
        StatePensionLine = string.Empty;
        string name = ie.FirstName.Trim();
        if (rpn == null)
        {
            NoRpnText = name.Length > 0
                ? "No RPN yet. Until Revenue issues one, {0} pays emergency tax.".TranslateFormat(name)
                : "No RPN yet. Until Revenue issues one, they pay emergency tax.".Translate();
            if (data != null && e != null && IeRpnImporter.EmergencyReason(data, e, Today.Year) is { } reason)
                NoRpnReason = IeRpnImporter.Sentence(reason).TranslateFormat(name.Length > 0 ? name : e.Name);
            return;
        }

        RpnTitle = "RPN {0} · issued {1} · imported {2}".TranslateFormat(rpn.RpnNumber, IeEmployeeText.CardDate(rpn.IssueDate), IeEmployeeText.CardTime(rpn.ImportedAt));
        var fields = new List<IeRpnField>
        {
            new("Basis".Translate(), BasisName(rpn.Basis)),
            new("Tax credits for the year".Translate(), IeEmployeeText.Euros(rpn.YearlyTaxCredits)),
        };
        if (rpn.TaxRates.Count > 0)
        {
            string cutOff = rpn.TaxRates.Count > 1
                ? "{0} at {1}, then {2}".TranslateFormat(IeEmployeeText.Euros(rpn.YearlyStandardRateCutOff), IeEmployeeText.Percent(rpn.TaxRates[0].Rate),
                    IeEmployeeText.Percent(rpn.TaxRates[^1].Rate))
                : "{0} at {1}".TranslateFormat(IeEmployeeText.Euros(rpn.YearlyStandardRateCutOff), IeEmployeeText.Percent(rpn.TaxRates[0].Rate));
            fields.Add(new IeRpnField("Standard rate cut-off".Translate(), cutOff));
        }

        fields.Add(new IeRpnField("USC", UscText(rpn)));
        fields.Add(new IeRpnField("Earlier jobs this year".Translate(), "Pay {0} · tax {1} · USC {2}".TranslateFormat(
            IeEmployeeText.Euros(rpn.PayForIncomeTaxToDate), IeEmployeeText.Euros(rpn.IncomeTaxDeductedToDate), IeEmployeeText.Euros(rpn.UscDeductedToDate))));
        fields.Add(new IeRpnField("Local Property Tax".Translate(), IeEmployeeText.Euros(rpn.LptToDeduct)));
        fields.Add(new IeRpnField("Exclusion order".Translate(), rpn.ExclusionOrder ? "Yes".Translate() : "No".Translate()));
        RpnFields = fields;
        StatePensionLine = rpn.StatePensionContributory
            ? "State Pension (Contributory): Yes, from the RPN".Translate()
            : "State Pension (Contributory): No, from the RPN".Translate();
    }

    private static string BasisName(IeTaxBasis basis) => basis switch
    {
        IeTaxBasis.Week1 => "Week 1".Translate(),
        IeTaxBasis.Emergency => "Emergency".Translate(),
        _ => "Cumulative".Translate(),
    };

    private static string UscText(IeRpn rpn)
    {
        if (rpn.UscStatus == IeUscStatus.Exempt)
            return "Exempt".Translate();

        var bands = new List<string>();
        foreach (IeRateBand band in rpn.UscRates)
        {
            bands.Add(band.YearlyCutOff is { } upTo
                ? "{0} to {1}".TranslateFormat(IeEmployeeText.Percent(band.Rate), IeEmployeeText.ShortEuros(upTo))
                : "{0} above".TranslateFormat(IeEmployeeText.Percent(band.Rate)));
        }

        string list = string.Join(" · ", bands);
        return rpn.UscStatus == IeUscStatus.Reduced ? "Reduced: {0}".TranslateFormat(list) : "Ordinary: {0}".TranslateFormat(list);
    }

    /// <summary>The PRSI of the employee's latest pay that stands: its subclasses and weeks, and each side's share.</summary>
    private static string LastPayText(CompanyData data, Employee employee)
    {
        PayRunLine? last = data.PayRuns
            .Where(IePayrollService.Stands)
            .OrderBy(r => r.PayDate)
            .ThenBy(r => r.ApprovedAt ?? r.CreatedAt)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employee.Id && l.Ie != null))
            .LastOrDefault();
        if (last?.Ie?.Prsi is not { } prsi)
            return string.Empty;
        if (prsi.Exempt)
            return "Last pay: exempt from PRSI.".Translate();
        if (prsi.Weeks.Count == 0)
            return string.Empty;

        List<string> parts = [.. prsi.Weeks.Select(w => w.Weeks == 1
            ? "{0}, 1 week".TranslateFormat(w.Subclass)
            : "{0}, {1} weeks".TranslateFormat(w.Subclass, w.Weeks))];
        string weeks = parts.Count == 1 ? parts[0] : "{0} and {1}".TranslateFormat(string.Join(", ", parts[..^1]), parts[^1]);
        string name = FirstNameOf(employee);
        return "Last pay: {0}: {1} from {2}, {3} from you.".TranslateFormat(weeks, IeEmployeeText.Euros(prsi.Employee), name, IeEmployeeText.Euros(prsi.Employer));
    }

    private static string FirstNameOf(Employee employee) =>
        employee.Ie?.FirstName.Trim() is { Length: > 0 } first ? first : employee.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? employee.Name;

    private void ClearErrors()
    {
        FirstNameError = FamilyNameError = PpsnError = EmploymentIdError = StartedError = EircodeError = EmailError = IbanError = BicError = string.Empty;
        PayError = PensionError = BenefitsError = EarlierError = string.Empty;
    }

    #endregion

    #region Working out

    private void Changed()
    {
        if (!_loading)
            Refresh();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading || _refreshing || e.PropertyName == null || !Inputs.Contains(e.PropertyName))
            return;
        Refresh();
    }

    /// <summary>Works every line and figure out again from the form as it stands.</summary>
    private void Refresh()
    {
        if (_refreshing)
            return;

        _refreshing = true;
        try
        {
            string name = FirstName.Trim();
            RefreshDetails(name);
            CarPaysLabel = name.Length > 0 ? "{0} pays you towards it".TranslateFormat(name) : "They pay you towards it".Translate();
            MedicalLabel = name.Length > 0 ? "You pay {0}'s medical insurance".TranslateFormat(name) : "You pay their medical insurance".Translate();

            IePayrollRateTable? rates = Rates;
            if (rates == null)
                return;

            Employee draft = Draft();
            RefreshPay(draft, rates);
            RefreshThisWeek(draft, rates);
            RefreshCar(draft, rates);
            RefreshSmallBenefits(rates);
            RefreshMyFutureFund(draft, rates);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.IeEmployeeFigures");
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void RefreshDetails(string name)
    {
        IsPpsnChecked = IeIds.CheckLetterMatches(Ppsn);
        IsIbanChecked = IeIds.IsIban(Iban);
        if (IeIds.Normalize(Ppsn).Length == 0)
        {
            PpsnHelp = name.Length > 0
                ? "No PPSN: {0} pays emergency tax, and every submission carries their address and date of birth.".TranslateFormat(name)
                : "No PPSN: they pay emergency tax, and every submission carries their address and date of birth.".Translate();
        }
        else
        {
            PpsnHelp = "On their Public Services Card or a letter from Revenue.".Translate();
        }
    }

    private void RefreshPay(Employee draft, IePayrollRateTable rates)
    {
        decimal days = WorkingDaysValue;
        LeaveHelp = "Blank gives {0} working weeks: {1} days.".TranslateFormat(rates.Wages.AnnualLeaveWeeks, IeEmployeeText.Count(rates.Wages.AnnualLeaveWeeks * days));

        decimal hourly = HourlyPay(draft);
        OvertimeHelp = hourly > 0m
            ? "Blank pays one and a half times the hourly rate: {0} an hour.".TranslateFormat(IeEmployeeText.Euros(Math.Round(hourly * 1.5m, 2, MidpointRounding.AwayFromZero)))
            : "Blank pays one and a half times the hourly rate.".Translate();

        MinimumWageLine = string.Empty;
        IsBelowMinimumWage = false;
        if (hourly <= 0m)
            return;

        IeMinimumWageCheck check = IeMinimumWage.Check(hourly, ContractedHoursValue ?? 0m, Board, Lodging, DateOfBirth?.Date, Today, rates.Wages);
        if (check.Minimum <= 0m)
            return;
        string counted = IeEmployeeText.Euros(Math.Round(check.Counted, 2, MidpointRounding.AwayFromZero));
        IsBelowMinimumWage = check.IsBelow;
        MinimumWageLine = check.IsBelow
            ? "{0} an hour is below the minimum wage of {1} an hour. Pay runs show a warning until it goes up.".TranslateFormat(counted, IeEmployeeText.Euros(check.Minimum))
            : "{0} an hour meets the minimum wage of {1} an hour.".TranslateFormat(counted, IeEmployeeText.Euros(check.Minimum));
    }

    // A salary's hourly pay is a week's salary over the contracted hours, so it needs the hours.
    private decimal HourlyPay(Employee draft)
    {
        decimal rate = IePay.RateOn(draft, Today);
        if (IsHourly)
            return rate;
        return ContractedHoursValue is { } hours ? rate / 52m / hours : 0m;
    }

    private void RefreshThisWeek(Employee draft, IePayrollRateTable rates)
    {
        ThisWeekLine = string.Empty;
        if (IePayrollService.RpnFor(draft.Ie, Today.Year) is not { } rpn || rpn.Basis == IeTaxBasis.Emergency || rpn.TaxYear != Today.Year)
            return;

        PayFrequency frequency = Frequency;
        IePayPeriod period = IePeriods.For(frequency, Today, Setup?.PayDaysFor(frequency), draft.StartDate ?? Today);
        IePeriodRounding rounding = rates.IncomeTax.PeriodRounding;
        string credits = IeEmployeeText.Euros(IePeriods.PeriodFigure(rpn.YearlyTaxCredits, frequency, rounding));
        string cutOff = IeEmployeeText.Euros(IePeriods.PeriodFigure(rpn.YearlyStandardRateCutOff, frequency, rounding));
        if (rpn.Basis == IeTaxBasis.Week1)
        {
            ThisWeekLine = "On the week 1 basis, each pay gets credits {0} and cut-off {1}, with nothing carried from earlier pay.".TranslateFormat(credits, cutOff);
            return;
        }

        string creditsSoFar = IeEmployeeText.Euros(IePeriods.Cumulative(rpn.YearlyTaxCredits, frequency, period.CumulativeUnits, rounding));
        string cutOffSoFar = IeEmployeeText.Euros(IePeriods.Cumulative(rpn.YearlyStandardRateCutOff, frequency, period.CumulativeUnits, rounding));
        ThisWeekLine = frequency switch
        {
            PayFrequency.Biweekly => "This fortnight (period {0}): credits {1} and cut-off {2} a fortnight, so {3} and {4} so far this year."
                .TranslateFormat(period.PeriodNumber, credits, cutOff, creditsSoFar, cutOffSoFar),
            PayFrequency.FourWeekly => "This period (period {0}): credits {1} and cut-off {2} every four weeks, so {3} and {4} so far this year."
                .TranslateFormat(period.PeriodNumber, credits, cutOff, creditsSoFar, cutOffSoFar),
            PayFrequency.Monthly => "This month (month {0}): credits {1} and cut-off {2} a month, so {3} and {4} so far this year."
                .TranslateFormat(period.PeriodNumber, credits, cutOff, creditsSoFar, cutOffSoFar),
            _ => "This week (week {0}): credits {1} and cut-off {2} a week, so {3} and {4} so far this year."
                .TranslateFormat(period.PeriodNumber, credits, cutOff, creditsSoFar, cutOffSoFar),
        };
    }

    private void RefreshCar(Employee draft, IePayrollRateTable rates)
    {
        CarCategoryLine = string.Empty;
        CarSum = string.Empty;
        if (!HasCar || draft.Ie?.CompanyCar is not { } car)
            return;

        IeCarRates carRates = rates.Benefits.Car;
        if (car.Fuel == IeCarFuel.BatteryElectric)
            CarCategoryLine = "Emissions category {0} ({1} g/km)".TranslateFormat("A1", 0);
        else if (car.Co2GramsPerKm is { } grams && carRates.CategoryForCo2(grams) is { } category)
            CarCategoryLine = "Emissions category {0} ({1} g/km)".TranslateFormat(category.Category, grams);
        else
            CarCategoryLine = "Without its CO2 figure, the car counts as category E.".Translate();

        if (car.OriginalMarketValue <= 0m)
            return;

        int taxYear = Today.Year;
        if (IeBenefits.Available(car.AvailableFrom, car.AvailableTo, taxYear, draft) is not { } available)
        {
            CarSum = "The car isn't available to {0} in {1}.".TranslateFormat(FirstNameOf(draft), taxYear);
            return;
        }

        IeCarValue value;
        try
        {
            value = IeBenefits.CarValue(car, available, taxYear, carRates);
        }
        catch (IePayrollNotSupportedException)
        {
            CarSum = IeBenefits.NoCarTable.Translate();
            return;
        }

        var working = new List<string> { IeEmployeeText.ShortEuros(value.OriginalMarketValue) };
        if (value.CategoryReduction > 0m)
            working.Add("less {0} ({1} reduction)".TranslateFormat(IeEmployeeText.ShortEuros(value.CategoryReduction), taxYear));
        if (value.ElectricReduction > 0m)
            working.Add("less {0} (electric car)".TranslateFormat(IeEmployeeText.ShortEuros(value.ElectricReduction)));
        if (value.CategoryReduction > 0m || value.ElectricReduction > 0m)
            working.Add("= " + IeEmployeeText.ShortEuros(value.ReducedValue));
        working.Add("× " + IeEmployeeText.Percent(value.Percent));
        if (value.DaysAvailable < value.DaysInYear)
            working.Add("× {0} of {1} days".TranslateFormat(value.DaysAvailable, value.DaysInYear));
        if (value.LowKmRelief > 0m)
            working.Add("less {0} (low business kilometres relief)".TranslateFormat(IeEmployeeText.Euros(value.LowKmRelief)));
        if (value.EmployeePays > 0m)
            working.Add("less {0} paid by {1}".TranslateFormat(IeEmployeeText.Euros(value.EmployeePays), FirstNameOf(draft)));

        PayFrequency frequency = Frequency;
        IePayPeriod period = IePeriods.For(frequency, Today, Setup?.PayDaysFor(frequency), draft.StartDate ?? Today);
        string each = IeEmployeeText.Euros(IeBenefits.PeriodShare(value.Yearly, available, period));
        string sum = string.Join(" ", working);
        string yearly = IeEmployeeText.Euros(value.Yearly);
        CarSum = frequency switch
        {
            PayFrequency.Biweekly => "{0} = {1} a year, {2} added to each fortnightly pay.".TranslateFormat(sum, yearly, each),
            PayFrequency.FourWeekly => "{0} = {1} a year, {2} added to each four-weekly pay.".TranslateFormat(sum, yearly, each),
            PayFrequency.Monthly => "{0} = {1} a year, {2} added to each monthly pay.".TranslateFormat(sum, yearly, each),
            _ => "{0} = {1} a year, {2} added to each weekly pay.".TranslateFormat(sum, yearly, each),
        };
    }

    private void RefreshSmallBenefits(IePayrollRateTable rates)
    {
        int taxYear = Today.Year;
        IReadOnlyList<IeSmallBenefitCheck> checks = IeBenefits.SmallBenefits(SmallBenefits.Where(r => r.Date != null).Select(r => r.ToSaved()), taxYear, rates.Benefits);
        int used = checks.Count(c => !c.Benefit.IsCash);
        decimal taxFree = checks.Where(c => c.IsTaxFree).Sum(c => c.Benefit.Amount);
        SmallBenefitsLine = "{0} of {1} used · {2} of {3} tax free".TranslateFormat(used, rates.Benefits.SmallBenefitsMaxCount, IeEmployeeText.Euros(taxFree),
            IeEmployeeText.Euros(rates.Benefits.SmallBenefitsMaxTotal));
    }

    private void RefreshMyFutureFund(Employee draft, IePayrollRateTable rates)
    {
        IeEnrolment enrolment = IeAepnImporter.Enrolment(draft, Today, rates.MyFutureFund);
        string status = enrolment.Sentence.TranslateFormat(enrolment.Args.Select(ArgText).ToArray());
        string theirs = IeEmployeeText.Percent(enrolment.EmployeeRate);
        string yours = IeEmployeeText.Percent(enrolment.EmployerRate);
        if (enrolment.Status == IeEnrolmentStatus.Enrolled && enrolment.Since is { } since)
            MyFutureFundLine = "MyFutureFund: enrolled since {0}, at {1} from them and {2} from you.".TranslateFormat(PayrollDateText.LongDate(since), theirs, yours);
        else if (enrolment.IsEnrolled)
            MyFutureFundLine = "MyFutureFund: {0}, at {1} from them and {2} from you.".TranslateFormat(status, theirs, yours);
        else
            MyFutureFundLine = "MyFutureFund: {0}.".TranslateFormat(status);
    }

    private static object ArgText(object arg) => arg switch
    {
        DateTime date => PayrollDateText.LongDate(date),
        decimal amount => amount.ToString("#,##0.##", CultureInfo.InvariantCulture),
        _ => arg,
    };

    #endregion

    #region Saving

    /// <summary>The employee as the form describes them, on the same id, for the working-out between saves.</summary>
    private Employee Draft()
    {
        var draft = new Employee
        {
            Id = _editing?.Id ?? "ie-draft",
            Name = FullName,
            PayType = IsHourly ? PayType.Hourly : PayType.Salary,
            PayFrequency = Frequency,
            PayRate = RateValue,
            StandardHoursPerWeek = ContractedHoursValue,
            StartDate = Started?.Date,
            EndDate = _editing?.EndDate,
            Province = string.Empty,
        };
        draft.Ie = BuildIe(_editing?.Ie?.Copy() ?? new IeEmployee(), draft);
        return draft;
    }

    private string FullName => string.Join(' ', new[] { FirstName.Trim(), FamilyName.Trim() }.Where(n => n.Length > 0));

    /// <summary>Writes the form onto the Irish details, keeping what the window doesn't show, such as the RPN, the AEPN, the leaving and other years.</summary>
    private IeEmployee BuildIe(IeEmployee ie, Employee employee)
    {
        ie.FirstName = FirstName.Trim();
        ie.FamilyName = FamilyName.Trim();
        ie.Ppsn = IeIds.Normalize(Ppsn);
        ie.EmploymentId = EmploymentId.Trim();
        ie.DateOfBirth = DateOfBirth?.Date;
        ie.JobTitle = JobTitle.Trim();
        ie.Director = Director;
        List<string> middle = ie.AddressLines.Count > 2 ? ie.AddressLines.GetRange(1, ie.AddressLines.Count - 2) : [];
        ie.AddressLines = [.. new[] { Street.Trim() }.Concat(middle).Append(Town.Trim()).Where(l => l.Length > 0)];
        ie.County = County?.Trim() ?? string.Empty;
        ie.Eircode = Eircode.Trim().ToUpperInvariant();
        ie.Email = Email.Trim();
        ie.Mobile = Mobile.Trim();
        ie.PaymentMethod = PaymentMethod;
        ie.Iban = IeIds.Normalize(Iban);
        ie.Bic = Bic.Trim().ToUpperInvariant();

        // Earlier rates of the other kind would read as the wrong unit, so changing between a salary and an hourly rate starts the list again.
        List<IeSalary> salaries = IsHourly == _savedHourly ? [.. _priorSalaries.Select(s => s.Copy())] : [];
        if (RateValue > 0m)
            salaries.Add(new IeSalary { From = RateFrom?.Date ?? employee.StartDate ?? Today, Amount = RateValue });
        ie.Salaries = [.. salaries.OrderBy(s => s.From)];
        ie.ContractedHoursPerWeek = ContractedHoursValue;
        ie.WorkingDaysPerWeek = WorkingDaysValue;
        ie.OvertimeRate = OvertimeRate.Trim().Length > 0 ? IeEmployeeText.AmountOf(OvertimeRate) : null;
        ie.AnnualLeaveDays = LeaveDays.Trim().Length > 0 ? IeEmployeeText.AmountOf(LeaveDays) : null;
        ie.LeaveYear = LeaveYearIndex == 1 ? IeLeaveYear.AprilToMarch : IeLeaveYear.Calendar;
        ie.Board = Board;
        ie.Lodging = Lodging;

        ie.PrsiClass = (IePrsiClass)Math.Clamp(PrsiClassIndex, 0, PrsiClasses.Count - 1);
        ie.PrsiExempt = PrsiExempt;
        ie.PrsiExemptReason = PrsiExempt ? (IePrsiExemptReason)Math.Clamp(ExemptReasonIndex, 0, ExemptReasons.Count - 1) : null;

        ie.Pensions = [.. Pensions.Select(p => p.ToSaved())];
        ie.CompanyCar = HasCar ? BuildCar(ie.CompanyCar) : null;
        ie.MedicalInsurance = HasMedical
            ? new IeMedicalInsurance { YearlyPremium = IeEmployeeText.AmountOf(MedicalPremium), PolicyStart = MedicalStart?.Date }
            : null;
        ie.OtherBenefits = [.. OtherBenefits.Select(b => b.ToSaved())];
        int year = Today.Year;
        ie.SmallBenefits = [.. ie.SmallBenefits.Where(b => b.Date.Year != year), .. SmallBenefits.Select(b => b.ToSaved())];

        ie.EarlierThisYear.RemoveAll(e => e.TaxYear == year);
        var earlier = new IeEarlierThisYear
        {
            TaxYear = year,
            PayForIncomeTax = IeEmployeeText.AmountOf(EarlierPayForTax),
            IncomeTax = IeEmployeeText.AmountOf(EarlierTax),
            PayForUsc = IeEmployeeText.AmountOf(EarlierPayForUsc),
            Usc = IeEmployeeText.AmountOf(EarlierUsc),
            Lpt = IeEmployeeText.AmountOf(EarlierLpt),
            MyFutureFundGross = IeEmployeeText.AmountOf(EarlierMffGross),
        };
        if (earlier.PayForIncomeTax != 0m || earlier.IncomeTax != 0m || earlier.PayForUsc != 0m || earlier.Usc != 0m || earlier.Lpt != 0m || earlier.MyFutureFundGross != 0m)
            ie.EarlierThisYear.Add(earlier);
        ie.EarlierThisYear = [.. ie.EarlierThisYear.OrderBy(e => e.TaxYear)];
        return ie;
    }

    private IeCompanyCar BuildCar(IeCompanyCar? saved)
    {
        IeCompanyCar car = saved?.Copy() ?? new IeCompanyCar();
        car.Fuel = (IeCarFuel)Math.Clamp(CarFuelIndex, 0, CarFuels.Count - 1);
        if (car.Fuel == IeCarFuel.BatteryElectric)
        {
            car.Co2GramsPerKm = 0;
            car.Co2Category = IeCo2Category.A1;
        }
        else
        {
            car.Co2GramsPerKm = int.TryParse(CarCo2.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int grams) ? grams : null;
            car.Co2Category = null;
        }

        car.OriginalMarketValue = IeEmployeeText.AmountOf(CarOriginalValue);
        car.AvailableFrom = CarFrom?.Date;
        car.AvailableTo = CarTo?.Date;
        car.BusinessKm = (IeBusinessKm)Math.Clamp(CarKmIndex, 0, CarKms.Count - 1);
        car.LowKmRelief = CarLowKmRelief;
        car.EmployeePaysYearly = IeEmployeeText.AmountOf(CarEmployeePays);
        return car;
    }

    [GeneratedRegex(@"^[A-Z][0-9][0-9W] ?[0-9A-Z]{4}$")]
    private static partial Regex EircodePattern();

    [GeneratedRegex(@"^[A-Z]{6}[A-Z0-9]{2}([A-Z0-9]{3})?$")]
    private static partial Regex BicPattern();

    [GeneratedRegex(@"^PB[0-9]{1,6}$")]
    private static partial Regex TracingNumberPattern();

    private bool Validate()
    {
        ClearErrors();
        string amounts = "Enter amounts as numbers, like 1,250.00.".Translate();
        FirstNameError = string.IsNullOrWhiteSpace(FirstName) ? "Enter the first name.".Translate() : string.Empty;
        FamilyNameError = string.IsNullOrWhiteSpace(FamilyName) ? "Enter the family name.".Translate() : string.Empty;
        string ppsn = IeIds.Normalize(Ppsn);
        PpsnError = ppsn.Length == 0 ? string.Empty
            : !IeIds.HasNumberShape(ppsn) ? "A PPSN is 7 digits and 1 or 2 letters, like 1234567T or 1234567TA.".Translate()
            : !IeIds.CheckLetterMatches(ppsn) ? "The check letter doesn't match the digits. Check it against their Public Services Card.".Translate()
            : string.Empty;
        EmploymentIdError = EmploymentIdProblem(ppsn);
        StartedError = Started == null ? "Enter the date they started.".Translate() : string.Empty;
        EircodeError = Eircode.Trim().Length > 0 && !EircodePattern().IsMatch(Eircode.Trim().ToUpperInvariant())
            ? "An Eircode is 7 letters and digits, like H91 K2P8.".Translate()
            : string.Empty;
        EmailError = Email.Trim().Length > 0 && !DataValidator.IsValidEmail(Email.Trim()) ? "Please enter a valid email address.".Translate() : string.Empty;
        IbanError = Iban.Trim().Length > 0 && !IeIds.IsIban(Iban) ? "This IBAN doesn't pass the bank's check. Copy it again from a bank statement.".Translate() : string.Empty;
        BicError = Bic.Trim().Length > 0 && !BicPattern().IsMatch(Bic.Trim().ToUpperInvariant()) ? "A BIC is 8 or 11 letters and digits, like AIBKIE2D.".Translate() : string.Empty;

        PayError = PayProblem(amounts);

        PensionError = Pensions.Any(p => !p.IsValid) ? amounts
            : Pensions.Any(p => p.TracingNumber.Trim().Length > 0 && !TracingNumberPattern().IsMatch(p.TracingNumber.Trim().ToUpperInvariant()))
                ? "A pension tracing number is PB and up to 6 digits, like PB123456.".Translate()
                : string.Empty;
        BenefitsError = BenefitsProblem(amounts);
        EarlierError = new[] { EarlierPayForTax, EarlierTax, EarlierPayForUsc, EarlierUsc, EarlierLpt, EarlierMffGross }.All(IeEmployeeText.IsAmount)
            ? string.Empty
            : amounts;

        bool details = FirstNameError.Length + FamilyNameError.Length + PpsnError.Length + EmploymentIdError.Length + StartedError.Length + EircodeError.Length
            + EmailError.Length + IbanError.Length + BicError.Length == 0;
        if (!details)
            SelectedTab = 0;
        else if (PayError.Length > 0)
            SelectedTab = 1;
        else if (PensionError.Length + BenefitsError.Length > 0)
            SelectedTab = 3;
        else if (EarlierError.Length > 0)
            SelectedTab = 4;
        else
            return true;
        return false;
    }

    // Revenue tells two jobs with one PPSN apart by the Employment ID, so the same pair twice would make two people one employment.
    private string EmploymentIdProblem(string ppsn)
    {
        string id = EmploymentId.Trim();
        if (id.Length == 0)
            return "Enter the Employment ID.".Translate();
        if (!IeIds.IsEmploymentId(id))
            return "An Employment ID is up to 20 letters, digits, hyphens and underscores.".Translate();
        if (ppsn.Length == 0 || Data is not { } data)
            return string.Empty;

        Employee? other = data.Employees.FirstOrDefault(e => e.Id != _editing?.Id && e.Ie is { } ie && IeIds.Normalize(ie.Ppsn) == ppsn
                                                             && string.Equals(ie.EmploymentId.Trim(), id, StringComparison.OrdinalIgnoreCase));
        return other != null
            ? "{0} already has this PPSN and Employment ID. Give this job its own Employment ID.".TranslateFormat(other.Name)
            : string.Empty;
    }

    private string PayProblem(string amounts)
    {
        if (!IeEmployeeText.IsAmount(Rate) || RateValue <= 0m)
            return IsHourly ? "Enter the hourly rate, like 14.94.".Translate() : "Enter the yearly salary.".Translate();
        if (RateFrom == null)
            return "Enter the date this pay starts.".Translate();
        DateTime? latest = IsHourly == _savedHourly && _priorSalaries.Count > 0 ? _priorSalaries.Max(s => s.From) : null;
        if (latest is { } before && RateFrom.Value.Date <= before)
            return "A raise starts after the pay before it, which started on {0}.".TranslateFormat(PayrollDateText.LongDate(before));
        if (ContractedHours.Trim().Length > 0 && ContractedHoursValue is not (> 0m and <= 168m))
            return "Enter the contracted hours a week, like 39.".Translate();
        if (WorkingDays.Trim().Length > 0 && !(IeEmployeeText.TryAmount(WorkingDays, out decimal days) && days is > 0m and <= 7m))
            return "Enter the working days a week, from 1 to 7.".Translate();
        if (!IeEmployeeText.IsAmount(OvertimeRate) || !IeEmployeeText.IsAmount(LeaveDays))
            return amounts;
        return string.Empty;
    }

    private string BenefitsProblem(string amounts)
    {
        if (OtherBenefits.Any(b => !b.IsValid) || SmallBenefits.Any(b => !IeEmployeeText.IsAmount(b.Amount)) || !IeEmployeeText.IsAmount(MedicalPremium)
            || (HasCar && (!IeEmployeeText.IsAmount(CarOriginalValue) || !IeEmployeeText.IsAmount(CarEmployeePays))))
            return amounts;
        if (HasCar && IeEmployeeText.AmountOf(CarOriginalValue) <= 0m)
            return "Enter the car's original market value.".Translate();
        if (HasCar && !IsElectric && CarCo2.Trim().Length > 0 && !int.TryParse(CarCo2.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out _))
            return "Enter the CO2 emissions in whole grams a kilometre, like 120.".Translate();
        if (CarFrom != null && CarTo != null && CarTo.Value.Date < CarFrom.Value.Date)
            return "The car's last day is before its first.".Translate();
        if (SmallBenefits.Any(b => !b.IsValid))
            return "Give each voucher or gift a date and an amount.".Translate();
        return string.Empty;
    }

    [RelayCommand]
    private void Save()
    {
        if (IsLoadingRates || !IsOpen || !Validate())
            return;

        CompanyData? data = Data;
        if (data == null)
            return;

        if (_editing == null)
            Add(data);
        else
            Update(_editing);

        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
        Saved();
    }

    private void Saved()
    {
        RaiseEmployeeSaved();
        App.IePayrollHub?.RaiseChanged();
    }

    private void Add(CompanyData data)
    {
        var employee = new Employee { Id = new IdGenerator(data).NextEmployeeId(), CreatedAt = DateTime.UtcNow, Province = string.Empty };
        ApplyFormTo(data, employee);
        data.Employees.Add(employee);

        // The setup's next Employment ID moves past one just given, so the next new employee doesn't get it too.
        IePayrollSetup? setup = data.Settings.Company.IePayroll;
        int? nextBefore = setup?.NextEmploymentId;
        if (setup?.NextEmploymentId is { } next && int.TryParse(employee.Ie!.EmploymentId, NumberStyles.None, CultureInfo.InvariantCulture, out int given) && given >= next)
            setup.NextEmploymentId = given + 1;
        int? nextAfter = setup?.NextEmploymentId;

        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Add employee {0}".TranslateFormat(employee.Name),
            () =>
            {
                data.Employees.RemoveRecord(employee);
                if (setup != null)
                    setup.NextEmploymentId = nextBefore;
                App.CompanyManager?.MarkAsChanged();
                Saved();
            },
            () =>
            {
                data.Employees.RestoreRecord(employee);
                if (setup != null)
                    setup.NextEmploymentId = nextAfter;
                App.CompanyManager?.MarkAsChanged();
                Saved();
            }));
    }

    // Edits in place so the pay run lines and lists holding the same object stay valid.
    private void Update(Employee employee)
    {
        CompanyData? data = Data;
        Employee before = Snapshot(employee);
        if (data != null)
            ApplyFormTo(data, employee);
        Employee after = Snapshot(employee);

        HistoryFields.IeEmployee.Note(before, after);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Edit employee {0}".TranslateFormat(employee.Name),
            () =>
            {
                Restore(employee, before);
                App.CompanyManager?.MarkAsChanged();
                Saved();
            },
            () =>
            {
                Restore(employee, after);
                App.CompanyManager?.MarkAsChanged();
                Saved();
            }));
    }

    private void ApplyFormTo(CompanyData data, Employee employee)
    {
        employee.Ie = BuildIe(employee.Ie?.Copy() ?? new IeEmployee(), employee);
        IeEmployee ie = employee.Ie;

        // Without a PPSN, Revenue's files carry a reference the employer makes, which stays the same until the PPSN comes.
        if (ie.Ppsn.Length == 0 && string.IsNullOrWhiteSpace(ie.EmployerReference))
            ie.EmployerReference = IeIds.EmployerReference(NextEmployerReference(data));

        employee.Name = FullName;
        employee.PayType = IsHourly ? PayType.Hourly : PayType.Salary;
        employee.PayFrequency = Frequency;
        employee.StartDate = Started?.Date;
        decimal rateNow = IePay.RateOn(employee, Today);
        employee.PayRate = rateNow > 0m ? rateNow : ie.Salaries.Count > 0 ? ie.Salaries[^1].Amount : RateValue;
        employee.StandardHoursPerWeek = ie.ContractedHoursPerWeek;
        employee.Province = string.Empty;
        employee.Address = Clone(employee.Address);
        employee.Address.Street = Street.Trim();
        employee.Address.City = Town.Trim();
        employee.Address.State = ie.County;
        employee.Address.ZipCode = ie.Eircode;
        employee.Address.Country = "Ireland";
        employee.UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>The Employment ID a new employee gets: the setup's next one, and never one at or below the highest in use.</summary>
    private static int NextEmploymentId(CompanyData data)
    {
        int highest = data.Employees
            .Select(e => e.Ie != null && int.TryParse(e.Ie.EmploymentId.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : 0)
            .DefaultIfEmpty(0)
            .Max();
        int next = data.Settings.Company.IePayroll?.NextEmploymentId ?? 0;
        return Math.Max(next, highest + 1);
    }

    private static int NextEmployerReference(CompanyData data)
    {
        const string prefix = "ARGO-";
        int highest = data.Employees
            .Select(e => e.Ie?.EmployerReference is { } reference && reference.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                                                   && int.TryParse(reference[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                ? n
                : 0)
            .DefaultIfEmpty(0)
            .Max();
        return highest + 1;
    }

    private static Employee Snapshot(Employee e) => new()
    {
        Name = e.Name,
        PayType = e.PayType,
        PayRate = e.PayRate,
        PayFrequency = e.PayFrequency,
        StandardHoursPerWeek = e.StandardHoursPerWeek,
        StartDate = e.StartDate,
        Province = e.Province,
        Address = Clone(e.Address),
        Ie = e.Ie?.Copy(),
        UpdatedAt = e.UpdatedAt,
    };

    private static void Restore(Employee target, Employee from)
    {
        target.Name = from.Name;
        target.PayType = from.PayType;
        target.PayRate = from.PayRate;
        target.PayFrequency = from.PayFrequency;
        target.StandardHoursPerWeek = from.StandardHoursPerWeek;
        target.StartDate = from.StartDate;
        target.Province = from.Province;
        target.Address = Clone(from.Address);
        target.Ie = from.Ie?.Copy();
        target.UpdatedAt = from.UpdatedAt;
    }

    private static Address Clone(Address a) => new()
    {
        Street = a.Street,
        City = a.City,
        State = a.State,
        ZipCode = a.ZipCode,
        Country = a.Country,
    };

    private string FormSnapshot() => string.Join('\u001f',
        FirstName, FamilyName, Ppsn, EmploymentId, DateOfBirth, Started, JobTitle, DirectorIndex, Street, Town, County, Eircode, Email, Mobile,
        PaymentMethodIndex, Iban, Bic, FrequencyIndex, PayKindIndex, Rate, RateFrom, _priorSalaries.Count, ContractedHours, WorkingDays, OvertimeRate, LeaveDays,
        LeaveYearIndex, Board, Lodging, PrsiClassIndex, PrsiExempt, ExemptReasonIndex, string.Join(';', Pensions.Select(p => p.Snapshot())), HasCar, CarFuelIndex,
        CarCo2, CarOriginalValue, CarFrom, CarTo, CarKmIndex, CarLowKmRelief, CarEmployeePays, HasMedical, MedicalPremium, MedicalStart,
        string.Join(';', OtherBenefits.Select(b => b.Snapshot())), string.Join(';', SmallBenefits.Select(b => b.Snapshot())), EarlierPayForTax, EarlierTax,
        EarlierPayForUsc, EarlierUsc, EarlierLpt, EarlierMffGross);

    #endregion
}
