using System.Collections.ObjectModel;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Services;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Employees page, the list of people on the payroll.
///
/// Archived employees are hidden by default but never deleted, because a T4 must still be
/// produceable for someone who left part way through the year.
/// </summary>
public partial class EmployeesPageViewModel : SortablePageViewModelBase
{
    private readonly List<Employee> _all = [];

    public EmployeesTableColumnWidths ColumnWidths => App.EmployeesColumnWidths;

    /// <summary>The India table's columns: job, work state, monthly pay and tax regime in place of pay type, rate and frequency.</summary>
    public IndiaEmployeesTableColumnWidths IndiaColumnWidths { get; } = new();

    public ObservableCollection<EmployeeDisplayItem> Employees { get; } = [];

    #region Statistics

    [ObservableProperty]
    private int _activeCount;

    [ObservableProperty]
    private string _annualPayroll = "$0";

    [ObservableProperty]
    private int _archivedCount;

    /// <summary>What active employees are paid in a month on their salaries in force today, for the countries whose page shows it.</summary>
    [ObservableProperty]
    private string _monthlyPayroll = string.Empty;

    #endregion

    #region Filters

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    /// <summary>
    /// Mirrors of the filter modal's state. The page keeps its own copy so cancelling the
    /// modal cannot change what the list shows.
    /// </summary>
    [ObservableProperty]
    /// <summary>
    /// Everyone by default, archived included. Archiving is a status change, not a deletion,
    /// so hiding the row the moment it is archived reads as though the record went away.
    /// </summary>
    private string _filterStatus = "All";

    [ObservableProperty]
    private string _filterProvince = "All";

    [ObservableProperty]
    private string _filterPayType = "All";

    [ObservableProperty]
    private string _filterFrequency = "All";

    partial void OnSearchQueryChanged(string value) => Filter();

    #endregion

    #region Payroll plan

    /// <summary>Employees stay listed and editable without the payroll plan, but adding one or settling a leaver's final pay needs it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPayrollUpgradePrompt))]
    private bool _hasPayroll;

    public bool ShowPayrollUpgradePrompt => !HasPayroll;

    /// <summary>Raised when something needs the payroll plan, so the shell can open the upgrade window.</summary>
    public event EventHandler? UpgradeRequested;

    /// <summary>True for the Canadian payroll plan in a company outside Canada, which needs its own message rather than the general one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PayrollUpgradeTitle))]
    private bool _planCoversCanadaOnly;

    public string PayrollUpgradeTitle => PlanCoversCanadaOnly
        ? UpgradeModalViewModel.CanadaOnlyNoteFor(PayrollAccess.CountryFor(App.CompanyManager?.CompanyData))
        : "Running payroll needs Premium with payroll".Translate();

    [RelayCommand]
    private void Upgrade() => UpgradeRequested?.Invoke(this, EventArgs.Empty);

    private void OnPlanStatusChanged(object? sender, PlanStatusChangedEventArgs e)
    {
        PlanCoversCanadaOnly = e.CanadianPayrollOnly;
        HasPayroll = e.HasPayrollFeatures;
        OnPropertyChanged(nameof(PayrollUpgradeTitle));
    }

    #endregion

    public EmployeesPageViewModel()
    {
        Load();

        App.PlanStatusChanged += OnPlanStatusChanged;

        // The modal lives on the shell rather than on this page, so a save has to tell the list to refresh. Without this a newly added employee only appears after navigating away and back.
        if (App.PayrollModalsViewModel is { } modals)
        {
            modals.EmployeeSaved += OnEmployeeSaved;
            modals.FiltersApplied += OnFiltersApplied;
            modals.FiltersCleared += OnFiltersCleared;
        }

        if (App.UsEmployeeModalViewModel is { } us)
        {
            us.EmployeeSaved += OnEmployeeSaved;
        }

        if (App.IndiaEmployeeModalViewModel is { } india)
        {
            india.EmployeeSaved += OnEmployeeSaved;
        }

        if (App.IndiaFinalSettlementModalViewModel is { } settlement)
        {
            settlement.SettlementChanged += OnEmployeeSaved;
        }

        if (App.ZaPayrollHub is { } za)
        {
            za.Changed += OnEmployeeSaved;
        }

        if (App.SgPayrollHub is { } sg)
        {
            sg.Changed += OnEmployeeSaved;
        }

        if (App.IePayrollHub is { } ie)
        {
            ie.Changed += OnEmployeeSaved;
        }

        if (App.CoPayrollHub is { } co)
        {
            co.Changed += OnEmployeeSaved;
        }
    }

    public override void Cleanup()
    {
        base.Cleanup();
        App.PlanStatusChanged -= OnPlanStatusChanged;
        if (App.PayrollModalsViewModel is { } modals)
        {
            modals.EmployeeSaved -= OnEmployeeSaved;
            modals.FiltersApplied -= OnFiltersApplied;
            modals.FiltersCleared -= OnFiltersCleared;
        }

        if (App.UsEmployeeModalViewModel is { } us)
        {
            us.EmployeeSaved -= OnEmployeeSaved;
        }

        if (App.IndiaEmployeeModalViewModel is { } india)
        {
            india.EmployeeSaved -= OnEmployeeSaved;
        }

        if (App.IndiaFinalSettlementModalViewModel is { } settlement)
        {
            settlement.SettlementChanged -= OnEmployeeSaved;
        }

        if (App.ZaPayrollHub is { } za)
        {
            za.Changed -= OnEmployeeSaved;
        }

        if (App.SgPayrollHub is { } sg)
        {
            sg.Changed -= OnEmployeeSaved;
        }

        if (App.IePayrollHub is { } ie)
        {
            ie.Changed -= OnEmployeeSaved;
        }

        if (App.CoPayrollHub is { } co)
        {
            co.Changed -= OnEmployeeSaved;
        }
    }

    private void OnEmployeeSaved(object? sender, EventArgs e) => Load();

    private void OnFiltersApplied(object? sender, EventArgs e)
    {
        if (App.PayrollModalsViewModel is { } modals)
        {
            FilterStatus = modals.FilterStatus;
            FilterProvince = modals.FilterProvince;
            FilterPayType = modals.FilterPayType;
            FilterFrequency = modals.FilterFrequency;
            ActiveFilterCount = modals.ActiveFilterCount;
        }

        CurrentPage = 1;
        RefreshShowingLoading();
    }

    protected override void ClearTableFilters() => App.PayrollModalsViewModel?.ClearFiltersCommand.Execute(null);

    private void OnFiltersCleared(object? sender, EventArgs e)
    {
        ActiveFilterCount = 0;
        FilterStatus = "All";
        FilterProvince = "All";
        FilterPayType = "All";
        FilterFrequency = "All";
        CurrentPage = 1;
        RefreshShowingLoading();
    }

    [RelayCommand]
    private void OpenFilterModal() => App.PayrollModalsViewModel?.OpenFilterModal();

    #region Column visibility

    private static readonly ColumnVisibilityDefaults ColumnDefaults = new("Employees", new Dictionary<string, bool>
    {
        ["Employee"] = true,
        ["Province"] = true,
        ["PayType"] = true,
        ["PayRate"] = true,
        ["Frequency"] = true,
        ["Status"] = true,
    });

    protected override ColumnVisibilityDefaults ColumnVisibility => ColumnDefaults;

    [ObservableProperty]
    private bool _showEmployeeColumn = ColumnDefaults.Load("Employee");

    [ObservableProperty]
    private bool _showProvinceColumn = ColumnDefaults.Load("Province");

    [ObservableProperty]
    private bool _showPayTypeColumn = ColumnDefaults.Load("PayType");

    [ObservableProperty]
    private bool _showPayRateColumn = ColumnDefaults.Load("PayRate");

    [ObservableProperty]
    private bool _showFrequencyColumn = ColumnDefaults.Load("Frequency");

    [ObservableProperty]
    private bool _showStatusColumn = ColumnDefaults.Load("Status");

    #endregion

    #region Country text

    /// <summary>Which country's payroll the page shows. Only a Canadian company has the Record of Employment, which is a Canadian form.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnitedStates))]
    [NotifyPropertyChangedFor(nameof(IsIndia))]
    [NotifyPropertyChangedFor(nameof(IsCanada))]
    [NotifyPropertyChangedFor(nameof(IsSouthAfrica))]
    [NotifyPropertyChangedFor(nameof(IsSingapore))]
    [NotifyPropertyChangedFor(nameof(IsIreland))]
    [NotifyPropertyChangedFor(nameof(IsColombia))]
    private PayrollRegion _region;

    public bool IsUnitedStates => Region == PayrollRegion.UnitedStates;

    public bool IsIndia => Region == PayrollRegion.India;

    public bool IsCanada => Region == PayrollRegion.Canada;

    public bool IsSouthAfrica => Region == PayrollRegion.SouthAfrica;

    public bool IsSingapore => Region == PayrollRegion.Singapore;

    [ObservableProperty]
    private string _provinceLabel = "Province".Translate();

    [ObservableProperty]
    private string _emptyMessage = CanadianEmptyMessage;

    private static string CanadianEmptyMessage =>
        "Add the people you pay, then run payroll to work out their deductions. Payroll is Canada only: it uses CRA rates for every province and territory.".Translate();

    private static string UsEmptyMessage =>
        "Add the people you pay in any US state, then run payroll to work out their federal, state and local taxes.".Translate();

    private static string IndiaEmptyMessage =>
        "Add the people you pay in any Indian state, then run payroll to work out their PF, ESI, Professional Tax and income tax.".Translate();

    private void RefreshCountryText()
    {
        Region = PayrollCountry.For();
        ProvinceLabel = IsCanada ? "Province".Translate() : "State".Translate();
        EmptyMessage = Region switch
        {
            PayrollRegion.UnitedStates => UsEmptyMessage,
            PayrollRegion.India => IndiaEmptyMessage,
            _ => CanadianEmptyMessage,
        };

        switch (Region)
        {
            case PayrollRegion.SouthAfrica:
                ApplyZaText();
                break;
            case PayrollRegion.Singapore:
                ApplySgText();
                break;
            case PayrollRegion.Ireland:
                ApplyIeText();
                break;
            case PayrollRegion.Colombia:
                ApplyCoText();
                break;
        }
    }

    protected override void OnLanguageChanged(object? sender, LanguageChangedEventArgs e)
    {
        RefreshCountryText();
        OnPropertyChanged(nameof(PayrollUpgradeTitle));
        base.OnLanguageChanged(sender, e);
    }

    #endregion

    #region Commands

    [RelayCommand]
    private void AddEmployee()
    {
        if (!HasPayroll)
        {
            UpgradeRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        switch (PayrollCountry.For())
        {
            case PayrollRegion.UnitedStates:
                App.UsEmployeeModalViewModel?.OpenAdd();
                return;
            case PayrollRegion.India:
                IndiaPayrollWindows.OpenAddEmployee();
                return;
            case PayrollRegion.SouthAfrica:
                ZaPayrollWindows.OpenAddEmployee();
                return;
            case PayrollRegion.Singapore:
                SgPayrollWindows.OpenAddEmployee();
                return;
            case PayrollRegion.Ireland:
                IePayrollWindows.OpenAddEmployee();
                return;
            case PayrollRegion.Colombia:
                CoPayrollWindows.OpenAddEmployee();
                return;
            default:
                App.PayrollModalsViewModel?.OpenAddEmployeeModal();
                return;
        }
    }

    [RelayCommand]
    private void EditEmployee(EmployeeDisplayItem? item)
    {
        if (item == null)
        {
            return;
        }

        Employee? employee = _all.FirstOrDefault(e => e.Id == item.Id);
        if (employee == null)
        {
            return;
        }

        switch (PayrollCountry.For())
        {
            case PayrollRegion.UnitedStates:
                App.UsEmployeeModalViewModel?.OpenEdit(employee);
                return;
            case PayrollRegion.India:
                IndiaPayrollWindows.OpenEditEmployee(employee);
                return;
            case PayrollRegion.SouthAfrica:
                ZaPayrollWindows.OpenEditEmployee(employee);
                return;
            case PayrollRegion.Singapore:
                SgPayrollWindows.OpenEditEmployee(employee);
                return;
            case PayrollRegion.Ireland:
                IeOpen(() => IePayrollWindows.OpenEditEmployee(employee));
                return;
            case PayrollRegion.Colombia:
                CoPayrollWindows.OpenEditEmployee(employee);
                return;
            default:
                App.PayrollModalsViewModel?.OpenEditEmployeeModal(employee);
                return;
        }
    }

    /// <summary>
    /// Opens the Record of Employment form: the worksheet to key into ROE Web, or the payroll
    /// extract XML to upload instead of keying anything.
    ///
    /// Offered per employee rather than at year end because an ROE is due five calendar days
    /// after the pay period in which someone stops being paid, which has nothing to do with
    /// December.
    /// </summary>
    [RelayCommand]
    private async Task RecordOfEmploymentAsync(EmployeeDisplayItem? item)
    {
        if (item == null || App.CompanyManager?.CompanyData is not { } data || PayrollCountry.For(data) != PayrollRegion.Canada)
        {
            return;
        }

        try
        {
            RoeWorksheet sheet = new RoeService().Build(data, item.Id);
            App.PayrollModalsViewModel?.Roe.Show(sheet);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Validation, "Payroll.Roe");
        }
    }

    /// <summary>Opens the final settlement for an India employee who is leaving, which needs the payroll plan because all it does is make their last pay run.</summary>
    [RelayCommand]
    private void FinalSettlement(EmployeeDisplayItem? item)
    {
        if (!HasPayroll)
        {
            UpgradeRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (item != null && _all.FirstOrDefault(e => e.Id == item.Id) is { } employee)
        {
            IndiaPayrollWindows.OpenFinalSettlement(employee);
        }
    }

    /// <summary>Opens the leaving window for a South African, Singapore or Irish employee: their last pay and the papers they are owed.</summary>
    [RelayCommand]
    private void Leaving(EmployeeDisplayItem? item)
    {
        if (item == null || _all.FirstOrDefault(e => e.Id == item.Id) is not { } employee)
        {
            return;
        }

        switch (PayrollCountry.For())
        {
            case PayrollRegion.SouthAfrica:
                ZaPayrollWindows.OpenLeaving(employee);
                return;
            case PayrollRegion.Singapore:
                SgPayrollWindows.OpenLeaving(employee);
                return;
            case PayrollRegion.Ireland:
                IeOpen(() => IePayrollWindows.OpenLeaving(employee));
                return;
        }
    }

    /// <summary>
    /// Archives rather than deletes. Pay history references the employee, and a T4 has to
    /// remain produceable, so removing the record outright would break both.
    /// </summary>
    [RelayCommand]
    private void ArchiveEmployee(EmployeeDisplayItem? item)
    {
        if (item == null)
        {
            return;
        }

        Employee? employee = _all.FirstOrDefault(e => e.Id == item.Id);
        if (employee == null)
        {
            return;
        }

        bool wasArchived = employee.IsArchived;
        DateTime previousUpdate = employee.UpdatedAt;

        Apply(!wasArchived, DateTime.UtcNow);

        HistoryFields.Note(new()
        {
            ["Status"] = new() { OldValue = wasArchived ? "Archived" : "Active", NewValue = wasArchived ? "Active" : "Archived" }
        });
        App.UndoRedoManager.RecordAction(new DelegateAction(
            wasArchived ? $"Restore employee '{employee.Name}'" : $"Archive employee '{employee.Name}'",
            () => Apply(wasArchived, previousUpdate),
            () => Apply(!wasArchived, DateTime.UtcNow)));

        void Apply(bool archived, DateTime updatedAt)
        {
            employee.IsArchived = archived;
            employee.UpdatedAt = updatedAt;
            App.CompanyManager?.MarkAsChanged();
            Load();
        }
    }

    #endregion

    /// <summary>
    /// Re-applies the filter when the sort column or page changes. The list is small enough
    /// that rebuilding it is cheaper than tracking incremental changes.
    /// </summary>
    protected override void OnSortOrPageChanged() => Filter();

    /// <summary>Reloads from company data. Called on navigation and after any edit.</summary>
    public void Load()
    {
        _all.Clear();
        RefreshCountryText();
        if (IsUnitedStates)
        {
            UsPayrollRateUpdateService.CheckForUpdateOnce();
        }
        else if (IsIndia)
        {
            IndiaPayrollRateUpdateService.CheckForUpdateOnce();
        }
        else if (IsSouthAfrica)
        {
            ZaPayrollWindows.CheckForRateUpdate();
        }
        else if (IsSingapore)
        {
            SgPayrollWindows.CheckForRateUpdate();
        }
        else if (IsIreland)
        {
            IePayrollWindows.CheckForRateUpdate();
        }

        List<Employee>? employees = App.CompanyManager?.CompanyData?.Employees;
        if (employees != null)
        {
            _all.AddRange(employees);
        }

        UpdateStatistics();
        Filter();
    }

    private void UpdateStatistics()
    {
        List<Employee> active = _all.Where(e => !e.IsArchived).ToList();

        ActiveCount = active.Count;
        ArchivedCount = _all.Count - active.Count;

        // Salaried people have a known annual cost. Hourly people do not until their hours are
        // entered on a pay run, so they are left out rather than guessed at.
        decimal annual = active
            .Where(e => e.PayType == PayType.Salary)
            .Sum(e => e.PayRate);

        AnnualPayroll = CurrencyService.Format(annual);
        MonthlyPayroll = Region switch
        {
            PayrollRegion.SouthAfrica => ZaMonthlyPayroll(App.CompanyManager?.CompanyData),
            PayrollRegion.Singapore => SgMonthlyPayroll(App.CompanyManager?.CompanyData),
            PayrollRegion.Ireland => IeMonthlyPayroll(),
            PayrollRegion.Colombia => CoMonthlyPayroll(),
            _ => Core.Services.MoneyFormat.Format(active.Sum(e => EmployeeDisplayItem.IndiaMonthlyPay(e, DateTime.Today)), "INR", "₹", 0),
        };
    }

    private string RegionName(string code) => Region switch
    {
        PayrollRegion.India => Core.Data.RegionCodes.NameOf("India", code).Translate(),
        PayrollRegion.SouthAfrica => ZaRegionName(code),
        PayrollRegion.Singapore => SgRegionName(code),
        PayrollRegion.Ireland => code,
        PayrollRegion.Colombia => code,
        _ => (Regions.NameFor(Region == PayrollRegion.UnitedStates ? "United States" : "Canada", code) ?? code).Translate(),
    };

    private void Filter()
    {
        Employees.Clear();

        IEnumerable<Employee> filtered = FilterStatus switch
        {
            "Archived" => _all.Where(e => e.IsArchived),
            "All" => _all,
            _ => _all.Where(e => !e.IsArchived),
        };

        if (FilterProvince != "All")
        {
            filtered = filtered.Where(e => e.Province == FilterProvince);
        }

        if (FilterPayType != "All")
        {
            PayType wanted = FilterPayType == "Hourly" ? PayType.Hourly : PayType.Salary;
            filtered = filtered.Where(e => e.PayType == wanted);
        }

        if (FilterFrequency != "All")
        {
            filtered = filtered.Where(e => e.PayFrequency.DisplayName() == FilterFrequency);
        }

        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            string q = SearchQuery.Trim();
            filtered = filtered.Where(e =>
                e.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.EmployeeNumber.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        // Name unless a header says otherwise.
        IEnumerable<Employee> sorted = SortDirection == Controls.SortDirection.None
            ? filtered.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            : filtered.ApplySort(
                SortColumn,
                SortDirection,
                new Dictionary<string, Func<Employee, object?>>
                {
                    ["Employee"] = e => e.Name,
                    ["Province"] = e => RegionName(e.Province),
                    ["PayType"] = e => e.PayType,
                    ["PayRate"] = e => e.PayRate,
                    ["Frequency"] = e => e.PayFrequency,
                    ["Status"] = e => e.IsArchived,
                });

        List<Employee> ordered = sorted.ToList();

        foreach (Employee e in Paginate(ordered, "employee", "employees"))
        {
            Employees.Add(Region switch
            {
                PayrollRegion.India => EmployeeDisplayItem.ForIndia(e, RegionName(e.Province), DateTime.Today),
                PayrollRegion.SouthAfrica => EmployeeDisplayItem.ForZa(e, RegionName(e.Province), DateTime.Today),
                PayrollRegion.Singapore => EmployeeDisplayItem.ForSg(e, RegionName(e.Province), DateTime.Today),
                PayrollRegion.Ireland => EmployeeDisplayItem.ForIe(e, RegionName(e.Province), DateTime.Today),
                PayrollRegion.Colombia => EmployeeDisplayItem.ForCo(e, RegionName(e.Province)),
                _ => EmployeeDisplayItem.From(e, RegionName(e.Province)),
            });
        }
    }
}

/// <summary>One row of the employees table, already formatted for display.</summary>
public partial class EmployeeDisplayItem : ObservableObject
{
    [ObservableProperty]
    private string _id = string.Empty;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _employeeNumber = string.Empty;

    /// <summary>Chosen beside ArchiveTooltip so the arrow and the words cannot disagree.</summary>
    [ObservableProperty]
    private string _archiveIcon = Icons.Archive;

    [ObservableProperty]
    private string _province = string.Empty;

    [ObservableProperty]
    private string _payType = string.Empty;

    [ObservableProperty]
    private string _payRate = string.Empty;

    [ObservableProperty]
    private string _frequency = string.Empty;

    [ObservableProperty]
    private string _status = string.Empty;

    [ObservableProperty]
    private bool _isArchived;

    [ObservableProperty]
    private string _job = string.Empty;

    [ObservableProperty]
    private string _monthlyPay = string.Empty;

    [ObservableProperty]
    private string _taxRegime = string.Empty;

    /// <summary>
    /// The action the button will actually perform, not both possibilities at once. A tooltip
    /// that says "archive or restore" makes the reader work out which one applies.
    /// </summary>
    [ObservableProperty]
    private string _archiveTooltip = "Archive";

    public static EmployeeDisplayItem From(Employee e, string region) => new()
    {
        Id = e.Id,
        Name = e.Name,
        EmployeeNumber = e.EmployeeNumber,
        Province = region,
        PayType = e.PayType == Core.Models.Payroll.PayType.Salary ? "Salary" : "Hourly",
        PayRate = e.PayType == Core.Models.Payroll.PayType.Salary
            ? $"{CurrencyService.Format(e.PayRate)} / year"
            : $"{CurrencyService.Format(e.PayRate)} / hour",
        Frequency = e.PayFrequency.DisplayName(),
        Status = e.IsArchived ? "Archived" : "Active",
        IsArchived = e.IsArchived,
        ArchiveTooltip = e.IsArchived ? "Restore" : "Archive",
        ArchiveIcon = e.IsArchived ? Icons.Unarchive : Icons.Archive,
    };

    /// <summary>A row for an India company: job, monthly pay on the salary in force, tax regime, and the leaving date once one is set.</summary>
    public static EmployeeDisplayItem ForIndia(Employee e, string region, DateTime today)
    {
        EmployeeDisplayItem item = From(e, region);
        item.Job = e.India?.JobTitle ?? string.Empty;
        item.MonthlyPay = Core.Models.Common.CurrencyInfo.FormatAmount(IndiaMonthlyPay(e, today), "INR");
        item.TaxRegime = e.India?.TaxRegime == IndiaTaxRegime.Old ? "Old".Translate() : "New".Translate();
        item.Status = e.IsArchived
            ? "Archived".Translate()
            : e.EndDate is { } end && end.Date >= today.Date
                ? "Leaving {0}".TranslateFormat(DateFormatService.Format(end))
                : "Active".Translate();
        return item;
    }

    /// <summary>The monthly gross of the salary in force on the day, or of the first salary for someone who hasn't started yet.</summary>
    public static decimal IndiaMonthlyPay(Employee e, DateTime day) =>
        e.India is { } india ? (india.SalaryOn(day) ?? india.Salaries.OrderBy(s => s.From).FirstOrDefault())?.MonthlyGross ?? 0m : 0m;
}
