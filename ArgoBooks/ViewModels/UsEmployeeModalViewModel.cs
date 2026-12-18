using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Data;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A local tax area offered as a tick box, with the rate that applies to this side of the employee.</summary>
public partial class UsLocalAreaChoice : ObservableObject
{
    private readonly Action? _picked;

    /// <param name="picked">Called when the owner ticks or unticks the box, not when the list is built.</param>
    public UsLocalAreaChoice(UsLocalArea area, bool isHome, bool isSelected, Action? picked = null)
    {
        Area = area;
        IsSelected = isSelected;
        _picked = picked;
        decimal rate = isHome ? area.ResidentRate : area.NonresidentRate;
        Label = $"{area.Name} {(rate * 100).ToString("0.####", CultureInfo.InvariantCulture)}%";
    }

    public UsLocalArea Area { get; }

    public string Label { get; }

    [ObservableProperty]
    private bool _isSelected;

    partial void OnIsSelectedChanged(bool value) => _picked?.Invoke();
}

/// <summary>A kind of deduction offered in the picker, with its shown name.</summary>
public record UsDeductionKindChoice(UsDeductionKind Kind, string Label);

/// <summary>One deduction line on the Deductions tab.</summary>
public partial class UsDeductionRow : ObservableObject
{
    private readonly Action<UsDeductionRow> _kindChanged;

    public UsDeductionRow(
        UsDeductionKind kind, string amount, bool isPercentOfGross,
        IReadOnlyList<UsDeductionKindChoice> kindChoices, IReadOnlyList<string> modeChoices,
        Action<UsDeductionRow> remove, Action<UsDeductionRow> kindChanged)
    {
        _kind = kind;
        _amount = amount;
        _isPercentOfGross = isPercentOfGross;
        _kindChanged = kindChanged;
        KindChoices = kindChoices;
        ModeChoices = modeChoices;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public IReadOnlyList<UsDeductionKindChoice> KindChoices { get; }

    public IReadOnlyList<string> ModeChoices { get; }

    public IRelayCommand RemoveCommand { get; }

    [ObservableProperty]
    private UsDeductionKind _kind;

    [ObservableProperty]
    private string _amount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AmountModeIndex))]
    private bool _isPercentOfGross;

    /// <summary>0 is "% of gross" and 1 is "$ each pay", for the picker.</summary>
    public int AmountModeIndex
    {
        get => IsPercentOfGross ? 0 : 1;
        set => IsPercentOfGross = value == 0;
    }

    partial void OnKindChanged(UsDeductionKind value) => _kindChanged(this);
}

/// <summary>
/// The US employee form: a window of tabs. This part holds the Details tab, and the other tabs
/// are filled in beside it.
/// </summary>
public partial class UsEmployeeModalViewModel : ViewModelBase
{
    private const string NewHireDirectory =
        "https://www.acf.hhs.gov/css/contact-information/state-new-hire-reporting-websites";

    private readonly IUsLocalAreaSource _areas;

    // Saved area ids the list can't show, kept until the owner picks again so an edit never drops their local tax.
    private readonly List<string> _workHeldIds = [];
    private readonly List<string> _homeHeldIds = [];

    private Employee? _editing;
    private bool _loading;
    private string _snapshot = string.Empty;

    public UsEmployeeModalViewModel(IUsLocalAreaSource? areas = null)
    {
        _areas = areas ?? new EditionLocalAreas(UsPayrollRateService.Shared);
    }

    /// <summary>Raised after a save, so the page can reload.</summary>
    public event EventHandler? EmployeeSaved;

    public ObservableCollection<PayFrequency> Frequencies { get; } =
        [PayFrequency.Weekly, PayFrequency.Biweekly, PayFrequency.SemiMonthly, PayFrequency.Monthly];

    public ObservableCollection<UsLocalAreaChoice> WorkAreaChoices { get; } = [];

    public ObservableCollection<UsLocalAreaChoice> HomeAreaChoices { get; } = [];

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _modalTitle = "Add employee";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailsTab))]
    [NotifyPropertyChangedFor(nameof(IsTaxFormsTab))]
    [NotifyPropertyChangedFor(nameof(IsDeductionsTab))]
    [NotifyPropertyChangedFor(nameof(IsSickLeaveTab))]
    [NotifyPropertyChangedFor(nameof(IsEarlierTab))]
    private int _selectedTabIndex;

    partial void OnSelectedTabIndexChanged(int value)
    {
        if (value == 4)
        {
            RefreshEarlierRows();
        }
    }

    public bool IsDetailsTab => SelectedTabIndex == 0;

    public bool IsTaxFormsTab => SelectedTabIndex == 1;

    public bool IsDeductionsTab => SelectedTabIndex == 2;

    public bool IsSickLeaveTab => SelectedTabIndex == 3;

    public bool IsEarlierTab => SelectedTabIndex == 4;

    #region Details fields

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _employeeNumber = string.Empty;

    [ObservableProperty]
    private bool _isSalaried = true;

    [ObservableProperty]
    private string _payRate = string.Empty;

    [ObservableProperty]
    private PayFrequency _payFrequency = PayFrequency.Biweekly;

    [ObservableProperty]
    private string _workStreet = string.Empty;

    [ObservableProperty]
    private string _workCity = string.Empty;

    [ObservableProperty]
    private string _workState = string.Empty;

    [ObservableProperty]
    private string _workZip = string.Empty;

    [ObservableProperty]
    private string _homeStreet = string.Empty;

    [ObservableProperty]
    private string _homeCity = string.Empty;

    [ObservableProperty]
    private string _homeState = string.Empty;

    [ObservableProperty]
    private string _homeZip = string.Empty;

    [ObservableProperty]
    private string _homeCountry = "United States";

    [ObservableProperty]
    private bool _homeStateCertificateFiled;

    [ObservableProperty]
    private string _ssn = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _startDate;

    [ObservableProperty]
    private DateTimeOffset? _endDate;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private string _nameError = string.Empty;

    [ObservableProperty]
    private string _payRateError = string.Empty;

    [ObservableProperty]
    private string _workStateError = string.Empty;

    [ObservableProperty]
    private string _ssnError = string.Empty;

    [ObservableProperty]
    private string _endDateError = string.Empty;

    public string PayRateHint => IsSalaried ? "Annual salary before deductions." : "Rate per hour.";

    partial void OnIsSalariedChanged(bool value) => OnPropertyChanged(nameof(PayRateHint));

    #endregion

    #region Local areas

    [ObservableProperty]
    private bool _showWorkAreas;

    [ObservableProperty]
    private bool _showWorkAreaList;

    [ObservableProperty]
    private string _workSingleAreaText = string.Empty;

    [ObservableProperty]
    private string _workAreasNote = string.Empty;

    [ObservableProperty]
    private bool _showHomeAreas;

    [ObservableProperty]
    private bool _showHomeAreaList;

    [ObservableProperty]
    private string _homeSingleAreaText = string.Empty;

    [ObservableProperty]
    private string _homeAreasNote = string.Empty;

    private const string SeveralAreasNote =
        "This ZIP code covers more than one tax area. Pick theirs, or find it from the address.";

    partial void OnWorkZipChanged(string value) => RefreshAreas(false);

    partial void OnWorkStateChanged(string value)
    {
        RefreshAreas(false);
        RefreshStateNotes();
        if (!_loading)
        {
            RefreshStateForm(null);
        }
    }

    partial void OnHomeZipChanged(string value) => RefreshAreas(true);

    partial void OnHomeStateChanged(string value)
    {
        RefreshAreas(true);
        RefreshStateNotes();
    }

    partial void OnHomeCountryChanged(string value)
    {
        RefreshAreas(true);
        RefreshStateNotes();
    }

    /// <summary>Rebuilds one side's list from its ZIP and state, keeping ticks that still apply.</summary>
    private void RefreshAreas(bool home, IEnumerable<string>? selectedIds = null)
    {
        if (_loading)
        {
            return;
        }

        var choices = home ? HomeAreaChoices : WorkAreaChoices;
        List<string> held = home ? _homeHeldIds : _workHeldIds;
        string state = (home ? HomeState : WorkState).Trim();
        string zip = home ? HomeZip : WorkZip;
        bool usAddress = !home || Core.Services.Payroll.CraFormat.IsUnitedStates(HomeCountry);

        // Every saved id starts held and leaves the held list once the list can show it.
        if (selectedIds != null)
        {
            held.Clear();
            held.AddRange(selectedIds);
        }

        var keep = held.ToHashSet();
        if (selectedIds == null)
        {
            keep.UnionWith(choices.Where(c => c.IsSelected).Select(c => c.Area.Id));
        }

        var found = usAddress
            ? _areas.ForZip(zip)
                .Where(a => state.Length == 0 || string.Equals(a.State, state, StringComparison.OrdinalIgnoreCase))
                .ToList()
            : [];

        held.RemoveAll(id => found.Any(a => a.Id == id));

        // A lone area is ticked for them only when nothing saved is waiting on a replacement pick.
        bool pickedForThem = found.Count == 1 && held.Count == 0;
        choices.Clear();
        foreach (var area in found)
        {
            choices.Add(new UsLocalAreaChoice(area, home, pickedForThem || keep.Contains(area.Id), held.Clear));
        }

        bool hasLocalTax = usAddress && state.Length > 0 && _areas.StateHasLocalTax(state);
        bool show = found.Count > 0 || hasLocalTax;
        bool list = found.Count > 1 || (found.Count == 1 && held.Count > 0);
        string single = found.Count == 1 && !list ? choices[0].Label : string.Empty;
        string note = found.Count > 1
            ? SeveralAreasNote.Translate()
            : found.Count == 0 && hasLocalTax
                ? "No local tax found for this ZIP code.".Translate()
                : string.Empty;

        if (home)
        {
            ShowHomeAreas = show;
            ShowHomeAreaList = list;
            HomeSingleAreaText = single;
            HomeAreasNote = note;
        }
        else
        {
            ShowWorkAreas = show;
            ShowWorkAreaList = list;
            WorkSingleAreaText = single;
            WorkAreasNote = note;
        }

        RefreshEarlierRows();
    }

    // The address lookup needs the tax engine, so for now it picks the first area listed.
    [RelayCommand]
    private void FindWorkAreaFromAddress() => FindFirst(WorkAreaChoices, true);

    [RelayCommand]
    private void FindHomeAreaFromAddress() => FindFirst(HomeAreaChoices, false);

    private void FindFirst(ObservableCollection<UsLocalAreaChoice> choices, bool work)
    {
        if (choices.Count == 0)
        {
            return;
        }

        foreach (var choice in choices)
        {
            choice.IsSelected = choice == choices[0];
        }

        RefreshEarlierRows();
        string message = "Address lookup arrives with the tax engine.".Translate();
        if (work)
        {
            WorkAreasNote = message;
        }
        else
        {
            HomeAreasNote = message;
        }
    }

    #endregion

    #region State notes

    public bool ShowHomeCertificate =>
        WorkState.Trim().Length > 0 && HomeState.Trim().Length > 0
        && !string.Equals(WorkState.Trim(), HomeState.Trim(), StringComparison.OrdinalIgnoreCase)
        && Core.Services.Payroll.CraFormat.IsUnitedStates(HomeCountry);

    public string HomeCertificateText =>
        "They gave you {0}'s exemption certificate".TranslateFormat(UsStates.Name(HomeState.Trim().ToUpperInvariant()));

    public bool ShowNewHireNote => _editing == null && WorkState.Trim().Length > 0;

    public string NewHireNote =>
        "Report new hires to {0} within 20 days.".TranslateFormat(UsStates.Name(WorkState.Trim().ToUpperInvariant()));

    public string NewHireLink => NewHireDirectory;

    private void RefreshStateNotes()
    {
        OnPropertyChanged(nameof(ShowHomeCertificate));
        OnPropertyChanged(nameof(HomeCertificateText));
        OnPropertyChanged(nameof(ShowNewHireNote));
        OnPropertyChanged(nameof(NewHireNote));
        OnPropertyChanged(nameof(NewHireLink));
    }

    [RelayCommand]
    private void OpenNewHireLink() => UrlHelper.SafeOpenUrl(NewHireLink);

    #endregion

    #region Open and close

    public void OpenAdd()
    {
        _editing = null;
        ModalTitle = "Add employee";
        Load(null);

        CompanyInfo? company = App.CompanyManager?.CompanyData?.Settings.Company;
        if (company != null)
        {
            _loading = true;
            WorkStreet = company.Address ?? string.Empty;
            WorkCity = company.City ?? string.Empty;
            WorkState = StateCode(company.ProvinceState);
            WorkZip = company.PostalCode ?? string.Empty;
            _loading = false;
            RefreshAreas(false);
            RefreshStateNotes();
            RefreshStateForm(null);
        }

        _snapshot = FormSnapshot();
        IsOpen = true;
    }

    public void OpenEdit(Employee employee)
    {
        _editing = employee;
        ModalTitle = "Edit employee";
        Load(employee);
        _snapshot = FormSnapshot();
        IsOpen = true;
    }

    private static string StateCode(string? value)
    {
        string text = (value ?? string.Empty).Trim();
        if (text.Length == 2)
        {
            return text.ToUpperInvariant();
        }

        return Regions.Find(Regions.UnitedStates, text)?.Code ?? string.Empty;
    }

    private void Load(Employee? e)
    {
        _loading = true;
        SelectedTabIndex = 0;
        Name = e?.Name ?? string.Empty;
        EmployeeNumber = e?.EmployeeNumber ?? string.Empty;
        IsSalaried = e == null || e.PayType == PayType.Salary;
        PayRate = e == null || e.PayRate == 0m ? string.Empty : CurrencyService.Format(e.PayRate);
        PayFrequency = e?.PayFrequency ?? PayFrequency.Biweekly;
        StartDate = e?.StartDate is { } start ? new DateTimeOffset(start) : null;
        EndDate = e?.EndDate is { } end ? new DateTimeOffset(end) : null;
        Notes = e?.Notes ?? string.Empty;

        UsEmployee us = e?.Us ?? new UsEmployee();
        Ssn = us.Ssn;
        WorkStreet = us.WorkAddress.Street;
        WorkCity = us.WorkAddress.City;
        WorkState = string.IsNullOrWhiteSpace(us.WorkAddress.State) ? e?.Province ?? string.Empty : us.WorkAddress.State;
        WorkZip = us.WorkAddress.ZipCode;
        HomeStreet = e?.Address.Street ?? string.Empty;
        HomeCity = e?.Address.City ?? string.Empty;
        HomeState = e?.Address.State ?? string.Empty;
        HomeZip = e?.Address.ZipCode ?? string.Empty;
        HomeCountry = string.IsNullOrWhiteSpace(e?.Address.Country) ? "United States" : e.Address.Country;
        HomeStateCertificateFiled = us.HomeStateCertificateFiled;
        LoadTaxTabs(us);
        LoadEarlier(e?.EarlierThisYear);

        NameError = PayRateError = WorkStateError = SsnError = EndDateError = string.Empty;
        TaxFormsError = DeductionsError = SickLeaveError = EarlierError = string.Empty;
        _loading = false;

        RefreshAreas(false, us.WorkLocalAreaIds);
        RefreshAreas(true, us.HomeLocalAreaIds);
        RefreshStateNotes();
        RefreshStateForm(us.StateForm);
        RefreshEarlierRows();
    }

    private string FormSnapshot() => string.Join('\u001f',
        Name, EmployeeNumber, IsSalaried, PayRate, PayFrequency,
        WorkStreet, WorkCity, WorkState, WorkZip, HomeStreet, HomeCity, HomeState, HomeZip, HomeCountry,
        HomeStateCertificateFiled, Ssn, StartDate, EndDate, Notes,
        string.Join(',', SavedAreaIds(false)), string.Join(',', SavedAreaIds(true)),
        W4VersionIndex, W4FilingStatusIndex, W4MultipleJobs, W4Dependents, W4OtherIncome, W4Deductions,
        W4ExtraWithholding, W4Exempt, W4MaritalIndex, W4Allowances,
        StateFilingStatusIndex, StateAllowances, StateAdditionalWithholding, StateExempt,
        ExemptFromSocialSecurityAndMedicare, ExemptFromFuta, NonresidentAlien, StatutoryEmployee,
        Age50OrOlder, CoveredByRetirementPlan, EmployerHsa,
        string.Join(',', DeductionRows.Select(r => $"{r.Kind}:{r.Amount}:{r.IsPercentOfGross}")),
        SickLeaveOn, SickByPeriod, SickPerHoursWorked, SickHoursEachPeriod, SickCap, SickOpeningBalance,
        EarlierPaidUpTo, EarlierGrossPay,
        string.Join(',', EarlierTaxRows.Select(r => $"{r.Code}:{r.TaxableWages}:{r.Withheld}")),
        string.Join(',', EarlierDeductionRows.Select(r => $"{r.Kind}:{r.Amount}")));

    public bool HasChanges => FormSnapshot() != _snapshot;

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (HasChanges)
        {
            bool confirmed = _editing == null
                ? await ConfirmDiscardNewAsync()
                : await ConfirmDiscardEditsAsync();

            if (!confirmed)
            {
                return;
            }
        }

        Close();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    #endregion

    #region Tax forms, deductions and sick leave

    private const string AmountError = "Enter an amount of 0 or more.";
    private const string WholeNumberError = "Enter a whole number of 0 or more.";

    public IReadOnlyList<string> W4Versions { get; } = ["2020 or later".Translate(), "Before 2020".Translate()];

    public IReadOnlyList<string> W4FilingStatuses { get; } =
    [
        "Single or married filing separately".Translate(),
        "Married filing jointly".Translate(),
        "Head of household".Translate(),
    ];

    public IReadOnlyList<string> W4MaritalStatuses { get; } = ["Single".Translate(), "Married".Translate()];

    public IReadOnlyList<UsDeductionKindChoice> DeductionKinds { get; } =
    [
        new(UsDeductionKind.Traditional401k, "401(k)".Translate()),
        new(UsDeductionKind.SimpleIra, "SIMPLE IRA".Translate()),
        new(UsDeductionKind.Section125Health, "Health insurance (Section 125)".Translate()),
        new(UsDeductionKind.Hsa, "HSA".Translate()),
    ];

    public IReadOnlyList<string> AmountModes { get; } = ["% of gross".Translate(), "$ each pay".Translate()];

    public ObservableCollection<UsDeductionRow> DeductionRows { get; } = [];

    public ObservableCollection<string> StateFilingStatusOptions { get; } = [];

    [ObservableProperty]
    private string _taxFormsError = string.Empty;

    [ObservableProperty]
    private string _deductionsError = string.Empty;

    [ObservableProperty]
    private string _sickLeaveError = string.Empty;

    #region Federal W-4

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsW4Before2020))]
    [NotifyPropertyChangedFor(nameof(IsW42020OrLater))]
    private int _w4VersionIndex;

    public bool IsW4Before2020 => W4VersionIndex == 1;

    public bool IsW42020OrLater => W4VersionIndex != 1;

    [ObservableProperty]
    private int _w4FilingStatusIndex;

    [ObservableProperty]
    private bool _w4MultipleJobs;

    [ObservableProperty]
    private string _w4Dependents = string.Empty;

    [ObservableProperty]
    private string _w4OtherIncome = string.Empty;

    [ObservableProperty]
    private string _w4Deductions = string.Empty;

    [ObservableProperty]
    private string _w4ExtraWithholding = string.Empty;

    [ObservableProperty]
    private bool _w4Exempt;

    [ObservableProperty]
    private int _w4MaritalIndex;

    [ObservableProperty]
    private string _w4Allowances = string.Empty;

    #endregion

    #region State form

    private UsStateFormInfo _stateInfo = UsStateForms.For(string.Empty);

    [ObservableProperty]
    private int _stateFilingStatusIndex;

    [ObservableProperty]
    private string _stateAllowances = string.Empty;

    [ObservableProperty]
    private string _stateAdditionalWithholding = string.Empty;

    [ObservableProperty]
    private bool _stateExempt;

    public bool ShowStateForm => WorkState.Trim().Length > 0;

    public bool ShowStateFormFields => ShowStateForm && _stateInfo.HasIncomeTax && !_stateInfo.UsesFederalW4;

    public bool ShowStateFilingStatus => ShowStateFormFields && _stateInfo.FilingStatuses.Count > 0;

    public bool ShowStateAllowances => ShowStateFormFields && _stateInfo.AsksAllowances;

    public string StateFormTitle
    {
        get
        {
            string name = _stateInfo.FormName;
            if (name.Length == 0 || name == "state withholding form")
            {
                return "State withholding form".Translate();
            }

            return "State form: {0}".TranslateFormat(name.Translate());
        }
    }

    public string StateNote
    {
        get
        {
            string state = UsStates.Name(_stateInfo.State);
            if (!_stateInfo.HasIncomeTax)
            {
                return "{0} has no state income tax.".TranslateFormat(state);
            }

            return _stateInfo.UsesFederalW4 ? "{0} uses the federal W-4.".TranslateFormat(state) : string.Empty;
        }
    }

    /// <summary>Rebuilds the state form's choices for the work state, keeping the filed status when one is given.</summary>
    private void RefreshStateForm(UsStateForm? filed)
    {
        _stateInfo = UsStateForms.For(WorkState);
        StateFilingStatusOptions.Clear();
        foreach (string status in _stateInfo.FilingStatuses)
        {
            StateFilingStatusOptions.Add(status.Translate());
        }

        int index = filed == null ? -1 : _stateInfo.FilingStatuses.ToList().IndexOf(filed.Choice(UsStateForm.FilingStatusKey, string.Empty));
        StateFilingStatusIndex = _stateInfo.FilingStatuses.Count == 0 ? -1 : Math.Max(index, 0);

        if (filed == null)
        {
            StateAllowances = string.Empty;
            StateAdditionalWithholding = string.Empty;
            StateExempt = false;
        }

        OnPropertyChanged(nameof(ShowStateForm));
        OnPropertyChanged(nameof(ShowStateFormFields));
        OnPropertyChanged(nameof(ShowStateFilingStatus));
        OnPropertyChanged(nameof(ShowStateAllowances));
        OnPropertyChanged(nameof(StateFormTitle));
        OnPropertyChanged(nameof(StateNote));
    }

    #endregion

    #region Tax flags and deductions

    [ObservableProperty]
    private bool _exemptFromSocialSecurityAndMedicare;

    [ObservableProperty]
    private bool _exemptFromFuta;

    [ObservableProperty]
    private bool _nonresidentAlien;

    [ObservableProperty]
    private bool _statutoryEmployee;

    [ObservableProperty]
    private bool _age50OrOlder;

    [ObservableProperty]
    private bool _coveredByRetirementPlan;

    [ObservableProperty]
    private string _employerHsa = string.Empty;

    [RelayCommand]
    private void AddDeduction()
    {
        DeductionRows.Add(NewRow(UsDeductionKind.Traditional401k, string.Empty, true));
        CoveredByRetirementPlan = true;
        RefreshEarlierRows();
    }

    private UsDeductionRow NewRow(UsDeductionKind kind, string amount, bool percent) =>
        new(kind, amount, percent, DeductionKinds, AmountModes,
            row =>
            {
                DeductionRows.Remove(row);
                RefreshEarlierRows();
            }, OnDeductionKindChanged);

    private void OnDeductionKindChanged(UsDeductionRow row)
    {
        RefreshEarlierRows();
        if (!_loading && row.Kind is UsDeductionKind.Traditional401k or UsDeductionKind.SimpleIra)
        {
            CoveredByRetirementPlan = true;
        }
    }

    #endregion

    #region Sick leave

    [ObservableProperty]
    private bool _sickLeaveOn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SickByPeriod))]
    [NotifyPropertyChangedFor(nameof(SickPerHours))]
    [NotifyPropertyChangedFor(nameof(SickPerPeriod))]
    private int _sickModeIndex;

    public bool SickByPeriod => SickModeIndex == 1;

    /// <summary>The "per hours worked" choice, for its radio button.</summary>
    public bool SickPerHours
    {
        get => SickModeIndex != 1;
        set
        {
            if (value)
            {
                SickModeIndex = 0;
            }
        }
    }

    /// <summary>The "each pay period" choice, for its radio button.</summary>
    public bool SickPerPeriod
    {
        get => SickModeIndex == 1;
        set
        {
            if (value)
            {
                SickModeIndex = 1;
            }
        }
    }

    [ObservableProperty]
    private string _sickPerHoursWorked = "30";

    [ObservableProperty]
    private string _sickHoursEachPeriod = string.Empty;

    [ObservableProperty]
    private string _sickCap = string.Empty;

    [ObservableProperty]
    private string _sickOpeningBalance = "0";

    #endregion

    private static string Fmt(decimal value) => value == 0m ? string.Empty : value.ToString("0.##", CultureInfo.InvariantCulture);

    private static bool TryAmount(string text, out decimal value)
    {
        value = 0m;
        return string.IsNullOrWhiteSpace(text)
            || (Behaviors.CurrencyInputBehavior.TryParse(text, out value) && value >= 0m);
    }

    private static bool TryWhole(string text, out int value)
    {
        value = 0;
        return string.IsNullOrWhiteSpace(text) || (int.TryParse(text.Trim(), out value) && value >= 0);
    }

    private static decimal Amount(string text) => TryAmount(text, out decimal v) ? v : 0m;

    private void LoadTaxTabs(UsEmployee us)
    {
        UsW4 w4 = us.W4;
        W4VersionIndex = w4.Version == UsW4Version.Before2020 ? 1 : 0;
        W4FilingStatusIndex = (int)w4.FilingStatus;
        W4MaritalIndex = w4.FilingStatus == UsFilingStatus.MarriedJointly ? 1 : 0;
        W4MultipleJobs = w4.MultipleJobs;
        W4Dependents = Fmt(w4.DependentsAmount);
        W4OtherIncome = Fmt(w4.OtherIncome);
        W4Deductions = Fmt(w4.Deductions);
        W4ExtraWithholding = Fmt(w4.ExtraWithholding);
        W4Exempt = w4.Exempt;
        W4Allowances = w4.Allowances == 0 ? string.Empty : w4.Allowances.ToString(CultureInfo.InvariantCulture);

        UsStateForm state = us.StateForm;
        decimal stateAllowances = state.Number(UsStateForm.AllowancesKey);
        StateAllowances = stateAllowances == 0m ? string.Empty : stateAllowances.ToString("0", CultureInfo.InvariantCulture);
        StateAdditionalWithholding = Fmt(state.AdditionalWithholding);
        StateExempt = state.Exempt;

        ExemptFromSocialSecurityAndMedicare = us.ExemptFromSocialSecurityAndMedicare;
        ExemptFromFuta = us.ExemptFromFuta;
        NonresidentAlien = us.NonresidentAlien;
        StatutoryEmployee = us.StatutoryEmployee;
        Age50OrOlder = us.Age50OrOlder;
        CoveredByRetirementPlan = us.RetirementPlan;
        EmployerHsa = Fmt(us.EmployerHsaPerPeriod);

        DeductionRows.Clear();
        foreach (UsDeduction d in us.Deductions)
        {
            DeductionRows.Add(NewRow(d.Kind, Fmt(d.Amount), d.IsPercentOfGross));
        }

        UsSickLeave? sick = us.SickLeave;
        SickLeaveOn = sick != null;
        SickModeIndex = sick?.Mode == UsSickAccrual.PerPayPeriod ? 1 : 0;
        SickPerHoursWorked = sick is { PerHoursWorked: > 0 } ? Fmt(sick.PerHoursWorked) : "30";
        SickHoursEachPeriod = sick?.Mode == UsSickAccrual.PerPayPeriod ? Fmt(sick.HoursEarned) : string.Empty;
        SickCap = sick?.Cap is { } cap ? cap.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
        SickOpeningBalance = sick == null ? "0" : sick.OpeningBalance.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private void ValidateTaxTabs()
    {
        bool badAmount = !TryAmount(W4ExtraWithholding, out _);
        bool badWhole = false;

        if (IsW4Before2020)
        {
            badWhole = !TryWhole(W4Allowances, out _);
        }
        else
        {
            badAmount |= !TryAmount(W4Dependents, out _) || !TryAmount(W4OtherIncome, out _)
                || !TryAmount(W4Deductions, out _);
        }

        if (ShowStateFormFields)
        {
            badAmount |= !TryAmount(StateAdditionalWithholding, out _);
            badWhole |= ShowStateAllowances && !TryWhole(StateAllowances, out _);
        }

        TaxFormsError = badAmount ? AmountError.Translate() : badWhole ? WholeNumberError.Translate() : string.Empty;

        string deductions = string.Empty;
        if (!TryAmount(EmployerHsa, out _))
        {
            deductions = AmountError;
        }

        foreach (UsDeductionRow row in DeductionRows)
        {
            if (!TryAmount(row.Amount, out decimal amount))
            {
                deductions = AmountError;
            }
            else if (row.IsPercentOfGross && amount > 100m)
            {
                deductions = "A percent cannot be more than 100.";
            }
        }

        DeductionsError = deductions.Length == 0 ? string.Empty : deductions.Translate();

        SickLeaveError = string.Empty;
        if (SickLeaveOn)
        {
            string rate = SickByPeriod ? SickHoursEachPeriod : SickPerHoursWorked;
            if (!TryAmount(SickCap, out _) || !TryAmount(SickOpeningBalance, out _))
            {
                SickLeaveError = AmountError.Translate();
            }
            else if (!TryAmount(rate, out decimal value) || value <= 0m)
            {
                SickLeaveError = (SickByPeriod
                    ? "Enter how many hours they earn each pay period."
                    : "Enter how many hours worked earn 1 hour.").Translate();
            }
        }
    }

    private void ApplyTaxTabsTo(UsEmployee us)
    {
        bool before2020 = IsW4Before2020;
        UsW4 w4 = us.W4;
        w4.Version = before2020 ? UsW4Version.Before2020 : UsW4Version.Form2020OrLater;
        w4.FilingStatus = before2020
            ? W4MaritalIndex == 1 ? UsFilingStatus.MarriedJointly : UsFilingStatus.SingleOrMarriedSeparately
            : (UsFilingStatus)Math.Clamp(W4FilingStatusIndex, 0, 2);
        w4.MultipleJobs = W4MultipleJobs;
        w4.DependentsAmount = Amount(W4Dependents);
        w4.OtherIncome = Amount(W4OtherIncome);
        w4.Deductions = Amount(W4Deductions);
        w4.ExtraWithholding = Amount(W4ExtraWithholding);
        w4.Exempt = W4Exempt;
        TryWhole(W4Allowances, out int allowances);
        w4.Allowances = allowances;

        // A state with nothing to ask keeps whatever was filed before.
        if (ShowStateFormFields)
        {
            UsStateForm state = us.StateForm;
            if (_stateInfo.FilingStatuses.Count > 0 && StateFilingStatusIndex >= 0
                && StateFilingStatusIndex < _stateInfo.FilingStatuses.Count)
            {
                state.Fields[UsStateForm.FilingStatusKey] = _stateInfo.FilingStatuses[StateFilingStatusIndex];
            }

            if (_stateInfo.AsksAllowances)
            {
                TryWhole(StateAllowances, out int stateAllowances);
                state.Fields[UsStateForm.AllowancesKey] = stateAllowances.ToString(CultureInfo.InvariantCulture);
            }

            state.AdditionalWithholding = Amount(StateAdditionalWithholding);
            state.Exempt = StateExempt;
        }

        us.ExemptFromSocialSecurityAndMedicare = ExemptFromSocialSecurityAndMedicare;
        us.ExemptFromFuta = ExemptFromFuta;
        us.NonresidentAlien = NonresidentAlien;
        us.StatutoryEmployee = StatutoryEmployee;
        us.Age50OrOlder = Age50OrOlder;
        us.RetirementPlan = CoveredByRetirementPlan;
        us.EmployerHsaPerPeriod = Amount(EmployerHsa);
        us.Deductions = DeductionRows
            .Select(r => new UsDeduction { Kind = r.Kind, Amount = Amount(r.Amount), IsPercentOfGross = r.IsPercentOfGross })
            .ToList();

        us.SickLeave = SickLeaveOn
            ? new UsSickLeave
            {
                Mode = SickByPeriod ? UsSickAccrual.PerPayPeriod : UsSickAccrual.PerHoursWorked,
                HoursEarned = SickByPeriod ? Amount(SickHoursEachPeriod) : 1m,
                PerHoursWorked = Amount(SickPerHoursWorked),
                Cap = string.IsNullOrWhiteSpace(SickCap) ? null : Amount(SickCap),
                OpeningBalance = Amount(SickOpeningBalance),
            }
            : null;
    }

    #endregion

    #region Earlier this year

    public bool ShowEarlierThisYear => PayrollPreview.Enabled;

    public ObservableCollection<EarlierTaxRow> EarlierTaxRows { get; } = [];

    public ObservableCollection<EarlierDeductionRow> EarlierDeductionRows { get; } = [];

    // The saved figures, used to fill rows that have not been typed into yet.
    private EarlierThisYear? _earlierSaved;

    [ObservableProperty]
    private DateTimeOffset? _earlierPaidUpTo;

    [ObservableProperty]
    private string _earlierGrossPay = string.Empty;

    [ObservableProperty]
    private string _earlierError = string.Empty;

    private void LoadEarlier(EarlierThisYear? e)
    {
        _earlierSaved = e;
        EarlierPaidUpTo = e == null ? null : new DateTimeOffset(e.PaidThrough);
        EarlierGrossPay = Fmt(e?.GrossPay ?? 0m);
        EarlierTaxRows.Clear();
        EarlierDeductionRows.Clear();
    }

    /// <summary>The taxes and deductions this employee has right now, keeping anything already typed.</summary>
    private void RefreshEarlierRows()
    {
        if (_loading)
        {
            return;
        }

        var typedTaxes = EarlierTaxRows.ToDictionary(r => r.Code);
        var typedDeductions = EarlierDeductionRows.ToDictionary(r => r.Kind, r => r.Amount);
        string state = WorkState.Trim().ToUpperInvariant();

        var wanted = new List<(string Code, string Label)>
        {
            ("federal", "Federal income tax".Translate()),
            ("social-security", "Social Security".Translate()),
            ("medicare", "Medicare".Translate()),
            ("futa", "FUTA".Translate()),
        };

        if (state.Length > 0)
        {
            string name = UsStates.Name(state);
            if (UsStateForms.For(state).HasIncomeTax)
            {
                wanted.Add(($"state:{state}", "{0} income tax".TranslateFormat(name)));
            }

            wanted.Add(($"sui:{state}", "{0} unemployment tax".TranslateFormat(name)));
        }

        foreach (string id in SavedAreaIds(false).Concat(SavedAreaIds(true)).Distinct())
        {
            wanted.Add(($"local:{id}", _areas.Find(id)?.Name ?? id));
        }

        EarlierTaxRows.Clear();
        foreach ((string code, string label) in wanted)
        {
            UsTaxAmount? saved = _earlierSaved?.UsTaxes.FirstOrDefault(t => t.Code == code);
            if (typedTaxes.TryGetValue(code, out EarlierTaxRow? typed))
            {
                EarlierTaxRows.Add(new EarlierTaxRow(code, label, typed.TaxableWages, typed.Withheld));
            }
            else
            {
                EarlierTaxRows.Add(new EarlierTaxRow(code, label, Fmt(saved?.TaxableWages ?? 0m), Fmt(saved?.Withheld ?? 0m)));
            }
        }

        EarlierDeductionRows.Clear();
        foreach (UsDeductionKind kind in DeductionRows.Select(r => r.Kind).Distinct())
        {
            string amount = typedDeductions.TryGetValue(kind, out string? typed)
                ? typed
                : Fmt(_earlierSaved?.UsDeductions.FirstOrDefault(d => d.Kind == kind)?.Amount ?? 0m);
            string label = DeductionKinds.First(k => k.Kind == kind).Label;
            EarlierDeductionRows.Add(new EarlierDeductionRow(kind, label, amount));
        }
    }

    private bool EarlierIsEmpty() =>
        EarlierPaidUpTo == null
        && string.IsNullOrWhiteSpace(EarlierGrossPay)
        && EarlierTaxRows.All(r => string.IsNullOrWhiteSpace(r.TaxableWages) && string.IsNullOrWhiteSpace(r.Withheld))
        && EarlierDeductionRows.All(r => string.IsNullOrWhiteSpace(r.Amount));

    private void ValidateEarlier()
    {
        EarlierError = string.Empty;
        if (!ShowEarlierThisYear)
        {
            return;
        }

        RefreshEarlierRows();
        if (EarlierIsEmpty())
        {
            return;
        }

        bool bad = !TryAmount(EarlierGrossPay, out _)
            || EarlierTaxRows.Any(r => !TryAmount(r.TaxableWages, out _) || !TryAmount(r.Withheld, out _))
            || EarlierDeductionRows.Any(r => !TryAmount(r.Amount, out _));

        if (bad)
        {
            EarlierError = AmountError.Translate();
        }
        else if (EarlierPaidUpTo == null)
        {
            EarlierError = "Enter the date they were paid up to.".Translate();
        }
    }

    private EarlierThisYear? BuildEarlier()
    {
        if (EarlierIsEmpty() || EarlierPaidUpTo is not { } paidUpTo)
        {
            return null;
        }

        return new EarlierThisYear
        {
            Year = paidUpTo.Year,
            PaidThrough = paidUpTo.DateTime.Date,
            GrossPay = Amount(EarlierGrossPay),
            UsTaxes = EarlierTaxRows
                .Select(r => new UsTaxAmount { Code = r.Code, TaxableWages = Amount(r.TaxableWages), Withheld = Amount(r.Withheld) })
                .ToList(),
            UsDeductions = EarlierDeductionRows
                .Select(r => new UsDeductionAmount { Kind = r.Kind, Amount = Amount(r.Amount) })
                .ToList(),
        };
    }

    #endregion

    #region Save

    private List<string> SavedAreaIds(bool home) =>
        (home ? HomeAreaChoices : WorkAreaChoices).Where(c => c.IsSelected).Select(c => c.Area.Id)
            .Concat(home ? _homeHeldIds : _workHeldIds)
            .Distinct()
            .ToList();

    private static decimal Parse(string text) =>
        Behaviors.CurrencyInputBehavior.TryParse(text, out decimal d) ? d : 0m;

    [RelayCommand]
    private void Save()
    {
        decimal rate = Parse(PayRate);

        NameError = string.IsNullOrWhiteSpace(Name) ? "Enter a name." : string.Empty;
        PayRateError = rate <= 0 ? "Enter a pay rate." : string.Empty;
        WorkStateError = WorkState.Trim().Length == 0 ? "Choose the state where they work." : string.Empty;
        EndDateError = StartDate is { } start && EndDate is { } end && end < start
            ? "The end date cannot be before the start date."
            : string.Empty;

        // Checked but not required, so someone can be paid before their number arrives.
        string digits = new(Ssn.Where(char.IsAsciiDigit).ToArray());
        SsnError = Ssn.Trim().Length > 0 && digits.Length != 9
            ? "A Social Security number is 9 digits."
            : string.Empty;

        ValidateTaxTabs();
        ValidateEarlier();

        if (NameError.Length > 0 || PayRateError.Length > 0 || WorkStateError.Length > 0
            || EndDateError.Length > 0 || SsnError.Length > 0)
        {
            return;
        }

        if (TaxFormsError.Length > 0 || DeductionsError.Length > 0 || SickLeaveError.Length > 0
            || EarlierError.Length > 0)
        {
            SelectedTabIndex = TaxFormsError.Length > 0 ? 1
                : DeductionsError.Length > 0 ? 2
                : SickLeaveError.Length > 0 ? 3
                : 4;
            return;
        }

        CompanyData? data = App.CompanyManager?.CompanyData;
        if (data == null)
        {
            return;
        }

        if (_editing == null)
        {
            Add(data, rate);
        }
        else
        {
            Update(data, _editing, rate);
        }

        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
        EmployeeSaved?.Invoke(this, EventArgs.Empty);
    }

    private void Add(CompanyData data, decimal rate)
    {
        var employee = new Employee
        {
            Id = new IdGenerator(data).NextEmployeeId(),
            CreatedAt = DateTime.UtcNow,
        };

        ApplyFormTo(employee, rate);
        data.Employees.Add(employee);

        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Add employee '{employee.Name}'",
            () =>
            {
                data.Employees.RemoveRecord(employee);
                App.CompanyManager?.MarkAsChanged();
                EmployeeSaved?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                data.Employees.RestoreRecord(employee);
                App.CompanyManager?.MarkAsChanged();
                EmployeeSaved?.Invoke(this, EventArgs.Empty);
            }));
    }

    // Edits in place so the pay run lines and lists holding the same object stay valid.
    private void Update(CompanyData data, Employee employee, decimal rate)
    {
        Employee before = Snapshot(employee);
        ApplyFormTo(employee, rate);
        Employee after = Snapshot(employee);

        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Edit employee '{employee.Name}'",
            () =>
            {
                Restore(employee, before);
                App.CompanyManager?.MarkAsChanged();
                EmployeeSaved?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                Restore(employee, after);
                App.CompanyManager?.MarkAsChanged();
                EmployeeSaved?.Invoke(this, EventArgs.Empty);
            }));
    }

    private void ApplyFormTo(Employee employee, decimal rate)
    {
        string workState = WorkState.Trim().ToUpperInvariant();

        employee.Name = Name.Trim();
        employee.EmployeeNumber = EmployeeNumber.Trim();
        employee.Province = workState;
        employee.PayType = IsSalaried ? PayType.Salary : PayType.Hourly;
        employee.PayRate = rate;
        employee.PayFrequency = PayFrequency;
        employee.StartDate = StartDate?.DateTime;
        employee.EndDate = EndDate?.DateTime;
        employee.Notes = Notes.Trim();
        employee.Address = new Address
        {
            Street = HomeStreet.Trim(),
            City = HomeCity.Trim(),
            State = HomeState.Trim().ToUpperInvariant(),
            ZipCode = HomeZip.Trim(),
            Country = HomeCountry.Trim(),
        };

        // Edited in place, so the tax forms, deductions and sick leave that other tabs own are kept.
        UsEmployee us = employee.Us ??= new UsEmployee();
        us.Ssn = new string(Ssn.Where(char.IsAsciiDigit).ToArray());
        us.WorkAddress = new Address
        {
            Street = WorkStreet.Trim(),
            City = WorkCity.Trim(),
            State = workState,
            ZipCode = WorkZip.Trim(),
            Country = "United States",
        };
        us.WorkLocalAreaIds = SavedAreaIds(false);
        us.HomeLocalAreaIds = SavedAreaIds(true);
        us.HomeStateCertificateFiled = ShowHomeCertificate && HomeStateCertificateFiled;
        ApplyTaxTabsTo(us);
        if (ShowEarlierThisYear)
        {
            employee.EarlierThisYear = BuildEarlier();
        }

        employee.UpdatedAt = DateTime.UtcNow;
    }

    private static Employee Snapshot(Employee e) => new()
    {
        Name = e.Name,
        EmployeeNumber = e.EmployeeNumber,
        Province = e.Province,
        PayType = e.PayType,
        PayRate = e.PayRate,
        PayFrequency = e.PayFrequency,
        StartDate = e.StartDate,
        EndDate = e.EndDate,
        Notes = e.Notes,
        Address = Clone(e.Address),
        Us = e.Us == null ? null : JsonSerializer.Deserialize<UsEmployee>(JsonSerializer.Serialize(e.Us)),
        EarlierThisYear = e.EarlierThisYear?.Clone(),
        UpdatedAt = e.UpdatedAt,
    };

    private static void Restore(Employee target, Employee from)
    {
        target.Name = from.Name;
        target.EmployeeNumber = from.EmployeeNumber;
        target.Province = from.Province;
        target.PayType = from.PayType;
        target.PayRate = from.PayRate;
        target.PayFrequency = from.PayFrequency;
        target.StartDate = from.StartDate;
        target.EndDate = from.EndDate;
        target.Notes = from.Notes;
        target.Address = Clone(from.Address);
        target.Us = from.Us == null ? null : JsonSerializer.Deserialize<UsEmployee>(JsonSerializer.Serialize(from.Us));
        target.EarlierThisYear = from.EarlierThisYear?.Clone();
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

    #endregion
}
