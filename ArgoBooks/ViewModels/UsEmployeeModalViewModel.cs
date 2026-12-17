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
using ArgoBooks.Data;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A local tax area offered as a tick box, with the rate that applies to this side of the employee.</summary>
public partial class UsLocalAreaChoice : ObservableObject
{
    public UsLocalAreaChoice(UsLocalArea area, bool isHome, bool isSelected)
    {
        Area = area;
        IsSelected = isSelected;
        decimal rate = isHome ? area.ResidentRate : area.NonresidentRate;
        Label = $"{area.Name} {(rate * 100).ToString("0.####", CultureInfo.InvariantCulture)}%";
    }

    public UsLocalArea Area { get; }

    public string Label { get; }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// The US employee form: a window of tabs. This part holds the Details tab, and the other tabs
/// are filled in beside it.
/// </summary>
public partial class UsEmployeeModalViewModel : ViewModelBase
{
    private const string NewHireDirectory =
        "https://www.acf.hhs.gov/css/contact-information/state-new-hire-reporting-websites";

    /// <summary>Where each state takes new hire reports; any state not listed uses the national directory.</summary>
    public static readonly IReadOnlyDictionary<string, string> UsNewHireLinks =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["CA"] = "https://edd.ca.gov/en/payroll_taxes/new_employee_registry_and_independent_contractor_reporting/",
            ["NY"] = "https://www.nynewhire.com/",
            ["PA"] = "https://www.panewhires.com/",
            ["OH"] = "https://ohionewhire.com/",
            ["TX"] = "https://portal.cs.oag.state.tx.us/wps/portal/employer",
            ["FL"] = "https://floridanewhire.com/",
        };

    private readonly IUsLocalAreaSource _areas;
    private Employee? _editing;
    private bool _loading;
    private string _snapshot = string.Empty;

    public UsEmployeeModalViewModel(IUsLocalAreaSource? areas = null)
    {
        _areas = areas ?? new SampleUsLocalAreas();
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
    private int _selectedTabIndex;

    public bool IsDetailsTab => SelectedTabIndex == 0;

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
        string state = (home ? HomeState : WorkState).Trim();
        string zip = home ? HomeZip : WorkZip;
        bool usAddress = !home || Core.Services.Payroll.CraFormat.IsUnitedStates(HomeCountry);

        var keep = selectedIds != null
            ? selectedIds.ToHashSet()
            : choices.Where(c => c.IsSelected).Select(c => c.Area.Id).ToHashSet();

        var found = usAddress
            ? _areas.ForZip(zip)
                .Where(a => state.Length == 0 || string.Equals(a.State, state, StringComparison.OrdinalIgnoreCase))
                .ToList()
            : [];

        choices.Clear();
        foreach (var area in found)
        {
            choices.Add(new UsLocalAreaChoice(area, home, found.Count == 1 || keep.Contains(area.Id)));
        }

        bool hasLocalTax = usAddress && state.Length > 0 && _areas.StateHasLocalTax(state);
        bool show = found.Count > 0 || hasLocalTax;
        bool list = found.Count > 1;
        string single = found.Count == 1 ? choices[0].Label : string.Empty;
        string note = list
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

    public string NewHireLink =>
        UsNewHireLinks.TryGetValue(WorkState.Trim(), out string? link) ? link : NewHireDirectory;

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

        NameError = PayRateError = WorkStateError = SsnError = EndDateError = string.Empty;
        _loading = false;

        RefreshAreas(false, us.WorkLocalAreaIds);
        RefreshAreas(true, us.HomeLocalAreaIds);
        RefreshStateNotes();
    }

    private string FormSnapshot() => string.Join('\u001f',
        Name, EmployeeNumber, IsSalaried, PayRate, PayFrequency,
        WorkStreet, WorkCity, WorkState, WorkZip, HomeStreet, HomeCity, HomeState, HomeZip, HomeCountry,
        HomeStateCertificateFiled, Ssn, StartDate, EndDate, Notes,
        string.Join(',', SelectedIds(WorkAreaChoices)), string.Join(',', SelectedIds(HomeAreaChoices)));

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

    #region Save

    private static List<string> SelectedIds(IEnumerable<UsLocalAreaChoice> choices) =>
        choices.Where(c => c.IsSelected).Select(c => c.Area.Id).ToList();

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

        if (NameError.Length > 0 || PayRateError.Length > 0 || WorkStateError.Length > 0
            || EndDateError.Length > 0 || SsnError.Length > 0)
        {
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
        us.WorkLocalAreaIds = SelectedIds(WorkAreaChoices);
        us.HomeLocalAreaIds = SelectedIds(HomeAreaChoices);
        us.HomeStateCertificateFiled = ShowHomeCertificate && HomeStateCertificateFiled;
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
