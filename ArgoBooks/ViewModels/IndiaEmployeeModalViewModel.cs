using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CoreComponent = ArgoBooks.Core.Models.Payroll.India.IndiaSalaryComponent;

namespace ArgoBooks.ViewModels;

/// <summary>The India employee window (P4): details, salary, PF, ESI and the state levies, income tax and what was paid earlier in the year.</summary>
public partial class IndiaEmployeeModalViewModel : ViewModelBase
{
    private static readonly HashSet<string> Inputs =
    [
        nameof(FirstName), nameof(LastName), nameof(GenderIndex), nameof(DateOfBirth), nameof(DateJoined), nameof(EmploymentIndex),
        nameof(WorkStateIndex), nameof(City), nameof(Pan), nameof(SalaryFrom), nameof(IsPfMember), nameof(InPensionScheme),
        nameof(PfBasisIndex), nameof(VoluntaryPf), nameof(HasDisability), nameof(PtExempt), nameof(PtReasonIndex), nameof(LocalBodyIndex),
        nameof(IsManagerOrSupervisor), nameof(RoleIndex), nameof(LwfExempt), nameof(IsNewRegime), nameof(ParentsAreSenior),
    ];

    private readonly IndiaPayrollRateService _rates;
    private Employee? _editing;
    private bool _loading;
    private bool _refreshing;
    private bool _loadedPfMember;
    private bool _pensionFollowsPay;
    private int _openRequests;
    private string _snapshot = string.Empty;
    private List<IndiaSalary> _priorSalaries = [];

    public IndiaEmployeeModalViewModel(IndiaPayrollRateService? rates = null, DateTime? asOf = null)
    {
        _rates = rates ?? IndiaPayrollRateService.Shared;
        AsOf = asOf;
    }

    /// <summary>The day the window works its notes out for; today unless a test sets another.</summary>
    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    public event EventHandler? EmployeeSaved;

    /// <summary>The wait for the first read of the India editions, which finishes once the form is filled in.</summary>
    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private static IndiaPayrollSetup Setup => Data?.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();

    private IndiaPayrollRateTable? Rates =>
        _rates.IsLoaded ? _rates.GetForDate(Today) ?? _rates.GetAll().OrderByDescending(t => t.EffectiveFrom).FirstOrDefault() : null;

    #region Window

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isLoadingRates;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailsTab), nameof(IsSalaryTab), nameof(IsProgramsTab), nameof(IsIncomeTaxTab), nameof(IsEarlierTab))]
    private int _selectedTab;

    public bool IsDetailsTab => SelectedTab == 0;

    public bool IsSalaryTab => SelectedTab == 1;

    public bool IsProgramsTab => SelectedTab == 2;

    public bool IsIncomeTaxTab => SelectedTab == 3;

    public bool IsEarlierTab => SelectedTab == 4;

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
        SelectedTab = 0;
        if (_rates.IsLoaded)
        {
            IsLoadingRates = false;
            if (Fill())
                IsOpen = true;
            return;
        }

        // The first read checks any cached copies, which can take a moment, so the window opens at once and fills in after it.
        IsLoadingRates = true;
        IsOpen = true;
        RatesLoaded = FillOnceReadAsync(request);
    }

    private async Task FillOnceReadAsync(int request)
    {
        try
        {
            await _rates.LoadAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadIndiaRates");
        }

        if (request != _openRequests)
            return;
        IsLoadingRates = false;
        if (IsOpen)
            Fill();
    }

    private bool Fill()
    {
        try
        {
            Load(_editing);
            _snapshot = FormSnapshot();
            return true;
        }

        // A form that stopped partway may still hold the last employee's figures, so it closes rather than let Save write them here.
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.FillIndiaEmployee");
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
        if (!IsLoadingRates && HasChanges)
        {
            bool confirmed = _editing == null ? await ConfirmDiscardNewAsync() : await ConfirmDiscardEditsAsync();
            if (!confirmed)
                return;
        }

        Close();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    /// <summary>Opens the final settlement for the employee, after asking about unsaved changes.</summary>
    [RelayCommand]
    private async Task LeavingAsync()
    {
        if (_editing is not { } employee)
            return;
        if (!IsLoadingRates && HasChanges && !await ConfirmDiscardEditsAsync())
            return;

        Close();
        IndiaPayrollWindows.OpenFinalSettlement(employee);
    }

    #endregion

    #region Details

    public IReadOnlyList<IndiaChoice<IndiaGender>> Genders { get; } =
    [
        new(IndiaGender.Male, "Male".Translate()), new(IndiaGender.Female, "Female".Translate()), new(IndiaGender.Transgender, "Transgender".Translate()),
    ];

    public IReadOnlyList<IndiaChoice<IndiaEmploymentKind>> Employments { get; } =
    [
        new(IndiaEmploymentKind.Permanent, "Permanent".Translate()), new(IndiaEmploymentKind.FixedTerm, "Fixed-term".Translate()),
        new(IndiaEmploymentKind.Apprentice, "Apprentice".Translate()),
    ];

    public IReadOnlyList<IndiaChoice<string>> WorkStates { get; } =
        GstStates.States.Where(s => s.IsoCode != null).Select(s => new IndiaChoice<string>(s.IsoCode!, s.Name.Translate())).ToList();

    [ObservableProperty]
    private string _firstName = string.Empty;

    [ObservableProperty]
    private string _lastName = string.Empty;

    [ObservableProperty]
    private string _firstNameError = string.Empty;

    [ObservableProperty]
    private string _lastNameError = string.Empty;

    [ObservableProperty]
    private int _genderIndex;

    [ObservableProperty]
    private string _genderHelp = string.Empty;

    [ObservableProperty]
    private string _fatherOrSpouse = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _dateOfBirth;

    [ObservableProperty]
    private DateTimeOffset? _dateJoined;

    [ObservableProperty]
    private string _dateJoinedError = string.Empty;

    [ObservableProperty]
    private string _jobTitle = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFixedTerm))]
    private int _employmentIndex;

    public bool IsFixedTerm => Employment == IndiaEmploymentKind.FixedTerm;

    [ObservableProperty]
    private DateTimeOffset? _contractEnds;

    [ObservableProperty]
    private string _contractEndsError = string.Empty;

    [ObservableProperty]
    private int _workStateIndex = -1;

    [ObservableProperty]
    private string _workStateError = string.Empty;

    [ObservableProperty]
    private string _city = string.Empty;

    [ObservableProperty]
    private string _cityHelp = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PanKind))]
    private string _pan = string.Empty;

    public string PanKind => IndiaFieldText.PanHolder(Pan) ?? string.Empty;

    [ObservableProperty]
    private string _panError = string.Empty;

    [ObservableProperty]
    private string _email = string.Empty;

    [ObservableProperty]
    private string _mobile = string.Empty;

    [ObservableProperty]
    private string _bankAccount = string.Empty;

    [ObservableProperty]
    private string _ifsc = string.Empty;

    [ObservableProperty]
    private string _ifscError = string.Empty;

    [ObservableProperty]
    private string _unusedLeave = string.Empty;

    [ObservableProperty]
    private string _unusedLeaveError = string.Empty;

    private IndiaGender Gender => GenderIndex >= 0 && GenderIndex < Genders.Count ? Genders[GenderIndex].Value : IndiaGender.Male;

    private IndiaEmploymentKind Employment =>
        EmploymentIndex >= 0 && EmploymentIndex < Employments.Count ? Employments[EmploymentIndex].Value : IndiaEmploymentKind.Permanent;

    private string State => WorkStateIndex >= 0 && WorkStateIndex < WorkStates.Count ? WorkStates[WorkStateIndex].Value : string.Empty;

    private string StateName => WorkStateIndex >= 0 && WorkStateIndex < WorkStates.Count ? WorkStates[WorkStateIndex].Label : string.Empty;

    private string Pick(string he, string she, string they) => Gender switch
    {
        IndiaGender.Female => she,
        IndiaGender.Male => he,
        _ => they,
    };

    // A new employee's first salary starts the day they join.
    partial void OnDateJoinedChanged(DateTimeOffset? value)
    {
        if (!_loading && _editing == null && _priorSalaries.Count == 0)
            SalaryFrom = value;
    }

    partial void OnEmploymentIndexChanged(int value)
    {
        if (!_loading && Employment == IndiaEmploymentKind.Apprentice)
            LwfExempt = true;
    }

    #endregion

    #region Salary

    public ObservableCollection<IndiaSalaryRow> SalaryRows { get; } = [];

    [ObservableProperty]
    private DateTimeOffset? _salaryFrom;

    [ObservableProperty]
    private string _salaryError = string.Empty;

    [ObservableProperty]
    private IndiaFigureRow _gross = new(string.Empty, string.Empty, string.Empty);

    [ObservableProperty]
    private IndiaFigureRow _employerPf = new(string.Empty, string.Empty, string.Empty);

    [ObservableProperty]
    private IndiaFigureRow _employerEsi = new(string.Empty, string.Empty, string.Empty);

    [ObservableProperty]
    private bool _hasEmployerEsi;

    [ObservableProperty]
    private IndiaFigureRow _costToCompany = new(string.Empty, string.Empty, string.Empty);

    [ObservableProperty]
    private string _codeWagesNote = string.Empty;

    [ObservableProperty]
    private string _earlierSalaries = string.Empty;

    private List<IndiaChoice<string>> MonthlyComponents() =>
        Setup.Components.Where(c => c.PaidAs == IndiaComponentPaidAs.Monthly).Select(c => new IndiaChoice<string>(c.Id, c.Name.Translate())).ToList();

    private List<IndiaComponentAmount> CurrentComponents() =>
        SalaryRows.Where(r => r.IsValid && r.Amount > 0m && r.ComponentId.Length > 0)
            .GroupBy(r => r.ComponentId)
            .Select(g => new IndiaComponentAmount { ComponentId = g.Key, Amount = g.Sum(r => r.Amount) })
            .ToList();

    private decimal MonthlyGross => CurrentComponents().Sum(c => c.Amount);

    [RelayCommand]
    private void AddComponent()
    {
        List<IndiaChoice<string>> choices = MonthlyComponents();
        var taken = SalaryRows.Select(r => r.ComponentId).ToHashSet();
        string first = choices.FirstOrDefault(c => !taken.Contains(c.Value))?.Value ?? choices.FirstOrDefault()?.Value ?? string.Empty;
        SalaryRows.Add(new IndiaSalaryRow(choices, first, 0m, isPicked: false, Changed));
    }

    /// <summary>Keeps the salary shown as the one before the raise, and starts a new one from the first of next month with the same amounts.</summary>
    [RelayCommand]
    private void AddRaise()
    {
        if (SalaryFrom is not { } from || MonthlyGross <= 0m)
        {
            SalaryError = "Enter the salary before adding a raise.".Translate();
            SelectedTab = 1;
            return;
        }

        _priorSalaries.Add(new IndiaSalary { From = from.Date, Components = CurrentComponents() });
        DateTime next = new DateTime(Today.Year, Today.Month, 1).AddMonths(1);
        SalaryFrom = new DateTimeOffset(next > from.Date ? next : from.Date.AddMonths(1));
        SalaryError = string.Empty;
        Refresh();
    }

    #endregion

    #region PF, ESI and more

    [ObservableProperty]
    private bool _isPfMember;

    [ObservableProperty]
    private string _uan = string.Empty;

    [ObservableProperty]
    private string _uanError = string.Empty;

    [ObservableProperty]
    private bool _inPensionScheme;

    [ObservableProperty]
    private string _pensionNote = string.Empty;

    [ObservableProperty]
    private string _pfExcludedNote = string.Empty;

    [ObservableProperty]
    private string _pfOffNote = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<string> _pfBases = [];

    [ObservableProperty]
    private int _pfBasisIndex;

    [ObservableProperty]
    private string _voluntaryPfLabel = string.Empty;

    [ObservableProperty]
    private string _voluntaryPf = string.Empty;

    [ObservableProperty]
    private string _voluntaryPfError = string.Empty;

    [ObservableProperty]
    private bool _isEsiCovered;

    [ObservableProperty]
    private string _esiNumber = string.Empty;

    [ObservableProperty]
    private string _esiNumberError = string.Empty;

    [ObservableProperty]
    private string _esiNote = string.Empty;

    [ObservableProperty]
    private bool _hasDisability;

    [ObservableProperty]
    private string _disabilityLabel = string.Empty;

    [ObservableProperty]
    private string _professionalTaxTitle = string.Empty;

    [ObservableProperty]
    private string _professionalTaxNote = string.Empty;

    [ObservableProperty]
    private bool _hasProfessionalTax;

    [ObservableProperty]
    private string _professionalTaxWarning = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPtReason))]
    private bool _ptExempt;

    public bool ShowPtReason => PtExempt && PtReasons.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPtReason))]
    private IReadOnlyList<IndiaChoice<IndiaPtExemptReason>> _ptReasons = [];

    [ObservableProperty]
    private int _ptReasonIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLocalBodies))]
    private IReadOnlyList<IndiaChoice<string?>> _localBodies = [];

    public bool HasLocalBodies => LocalBodies.Count > 0;

    [ObservableProperty]
    private int _localBodyIndex;

    [ObservableProperty]
    private string _welfareFundTitle = string.Empty;

    [ObservableProperty]
    private string _welfareFundNote = string.Empty;

    [ObservableProperty]
    private bool _hasWelfareFund;

    [ObservableProperty]
    private string _welfareFundWarning = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRole))]
    private bool _isManagerOrSupervisor;

    public bool ShowRole => IsManagerOrSupervisor;

    public IReadOnlyList<IndiaChoice<IndiaLwfRole>> Roles { get; } =
        [new(IndiaLwfRole.Manager, "Manager".Translate()), new(IndiaLwfRole.Supervisor, "Supervisor".Translate())];

    [ObservableProperty]
    private int _roleIndex;

    [ObservableProperty]
    private string _roleNote = string.Empty;

    [ObservableProperty]
    private bool _lwfExempt;

    public ObservableCollection<IndiaStateIdRow> StateIds { get; } = [];

    public bool HasStateIds => StateIds.Count > 0;

    [ObservableProperty]
    private string _gratuityNote = string.Empty;

    private IndiaPfWageBasis PfBasis => (IndiaPfWageBasis)Math.Clamp(PfBasisIndex, 0, 2);

    partial void OnInPensionSchemeChanged(bool value)
    {
        if (!_loading && !_settingPension)
            _pensionFollowsPay = false;
    }

    private bool _settingPension;

    partial void OnIsPfMemberChanged(bool value)
    {
        if (!_loading && value && !_loadedPfMember)
            _pensionFollowsPay = true;
    }

    #endregion

    #region Income tax

    [ObservableProperty]
    private bool _isNewRegime = true;

    public ObservableCollection<IndiaDeclarationRow> Declarations { get; } = [];

    [ObservableProperty]
    private bool _parentsAreSenior;

    [ObservableProperty]
    private string _declarationsError = string.Empty;

    [ObservableProperty]
    private string _taxCardTitle = string.Empty;

    public ObservableCollection<IndiaEmployeeTaxLine> TaxCardLines { get; } = [];

    [ObservableProperty]
    private string _taxCardNote = string.Empty;

    #endregion

    #region Earlier this year

    [ObservableProperty]
    private string _beforeArgoNote = string.Empty;

    public ObservableCollection<IndiaEarlierMonthRow> EarlierMonths { get; } = [];

    public bool HasEarlierMonths => EarlierMonths.Count > 0;

    [ObservableProperty]
    private string _earlierEmployersNote = string.Empty;

    public ObservableCollection<IndiaEarlierEmployerRow> EarlierAmounts { get; } = [];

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
            IndiaPayrollSetup setup = Setup;
            IndiaPayrollRateTable? rates = Rates;
            IndiaEmployee india = e?.India ?? new IndiaEmployee
            {
                PfMember = setup.ProvidentFund,
                PfWageBasis = setup.PfAboveCeiling ? IndiaPfWageBasis.AllCodeWages : IndiaPfWageBasis.CodeWagesUpToCeiling,
            };
            _loadedPfMember = e != null && india.PfMember;
            _pensionFollowsPay = e == null;

            string name = e?.Name.Trim() ?? string.Empty;
            int space = name.IndexOf(' ');
            FirstName = space < 0 ? name : name[..space];
            LastName = space < 0 ? string.Empty : name[(space + 1)..].Trim();
            GenderIndex = Math.Max(0, Genders.ToList().FindIndex(g => g.Value == india.Gender));
            FatherOrSpouse = india.FatherOrSpouseName;
            DateOfBirth = india.DateOfBirth is { } born ? new DateTimeOffset(born) : null;
            DateJoined = e?.StartDate is { } joined ? new DateTimeOffset(joined) : null;
            JobTitle = india.JobTitle;
            EmploymentIndex = Math.Max(0, Employments.ToList().FindIndex(c => c.Value == india.Employment));
            ContractEnds = india.ContractEnds is { } ends ? new DateTimeOffset(ends) : null;
            string state = e != null
                ? RegionCodes.Known("India", e.Province) ?? e.Province
                : RegionCodes.Known("India", data?.Settings.Company.ProvinceState ?? string.Empty) ?? string.Empty;
            WorkStateIndex = WorkStates.ToList().FindIndex(s => string.Equals(s.Value, state, StringComparison.OrdinalIgnoreCase));
            City = e?.Address.City ?? data?.Settings.Company.City ?? string.Empty;
            Pan = india.Pan;
            Email = india.Email;
            Mobile = india.Mobile;
            BankAccount = india.BankAccount;
            Ifsc = india.Ifsc;
            UnusedLeave = india.UnusedLeaveDays == 0m ? string.Empty : india.UnusedLeaveDays.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

            List<IndiaSalary> salaries = india.Salaries.OrderBy(s => s.From).ToList();
            IndiaSalary? current = salaries.LastOrDefault();
            _priorSalaries = salaries.Take(Math.Max(0, salaries.Count - 1)).Select(Clone).ToList();
            SalaryFrom = current != null ? new DateTimeOffset(current.From) : DateJoined;
            LoadSalaryRows(setup, current);

            IsPfMember = india.PfMember;
            Uan = india.Uan;
            InPensionScheme = india.InPensionScheme;
            decimal ceiling = rates?.ProvidentFund.CeilingOn(Today) ?? rates?.ProvidentFund.WageCeilings.MaxBy(c => c.From)?.Amount ?? 0m;
            PfBases =
            [
                "Code wages, up to {0}".TranslateFormat(IndiaPayText.Rupees(ceiling)), "All of Code wages".Translate(),
                "Basic only, up to {0}".TranslateFormat(IndiaPayText.Rupees(ceiling)),
            ];
            PfBasisIndex = (int)india.PfWageBasis;
            VoluntaryPf = india.VoluntaryPfPercent == 0m ? "0" : india.VoluntaryPfPercent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            EsiNumber = india.EsiNumber;
            HasDisability = india.HasDisability;

            IndiaStateLevyChoices levies = india.StateLevies;
            PtExempt = levies.ProfessionalTaxExempt;
            IsManagerOrSupervisor = levies.Role != IndiaLwfRole.Worker;
            RoleIndex = levies.Role == IndiaLwfRole.Supervisor ? 1 : 0;
            LwfExempt = levies.LabourWelfareFundExempt;
            LoadStateChoices(levies);

            IsNewRegime = india.TaxRegime == IndiaTaxRegime.New;
            IndiaTaxYearDetails? year = india.TaxYear(IndiaTaxYear.Label(Today));
            LoadDeclarations(year?.Declarations ?? new IndiaTaxDeclarations(), rates);
            LoadEarlier(e, year);

            ClearErrors();
        }
        finally
        {
            _loading = false;
        }

        Refresh();
    }

    private void LoadSalaryRows(IndiaPayrollSetup setup, IndiaSalary? current)
    {
        SalaryRows.Clear();
        List<IndiaChoice<string>> choices = MonthlyComponents();
        List<IndiaComponentAmount> parts = current?.Components ?? [];
        if (parts.Count == 0)
            parts = choices.Where(c => c.Value is CoreComponent.BasicId or "hra" or "special").Select(c => new IndiaComponentAmount { ComponentId = c.Value }).ToList();

        // A component the setup no longer pays monthly stays on the salary under its own name, so saving keeps it.
        foreach (IndiaComponentAmount part in parts.OrderBy(p => Order(setup, p.ComponentId)))
        {
            List<IndiaChoice<string>> rowChoices = choices.Any(c => c.Value == part.ComponentId)
                ? choices
                : [.. choices, new IndiaChoice<string>(part.ComponentId, setup.Component(part.ComponentId)?.Name ?? part.ComponentId)];
            SalaryRows.Add(new IndiaSalaryRow(rowChoices, part.ComponentId, part.Amount, isPicked: true, Changed));
        }
    }

    private static int Order(IndiaPayrollSetup setup, string id)
    {
        int index = setup.Components.FindIndex(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? int.MaxValue : index;
    }

    /// <summary>The PT reason, local body and state IDs the work state's rules ask about, with the employee's saved answers.</summary>
    private void LoadStateChoices(IndiaStateLevyChoices levies)
    {
        bool was = _loading;
        _loading = true;
        try
        {
            IndiaPayrollRateTable? rates = Rates;
            string state = State;
            IndiaProfessionalTaxRates? pt = rates?.ProfessionalTaxFor(state, Today);
            IndiaLabourWelfareFundRates? lwf = rates?.LabourWelfareFundFor(state, Today, Setup.StateLevies.WelfareFunds.GetValueOrDefault(state));

            if (pt is { Levied: true, LocalBodies.Count: > 0 })
            {
                string setupBody = Setup.StateLevies.ProfessionalTaxLocalBodies.GetValueOrDefault(state) ?? pt.DefaultLocalBody ?? string.Empty;
                string setupName = pt.LocalBodyFor(setupBody)?.Name ?? string.Empty;
                LocalBodies =
                [
                    new IndiaChoice<string?>(null, setupName.Length > 0 ? "As in payroll setup ({0})".TranslateFormat(setupName) : "As in payroll setup".Translate()),
                    .. pt.LocalBodies.Select(b => new IndiaChoice<string?>(b.Id, b.Name)),
                ];
                LocalBodyIndex = Math.Max(0, LocalBodies.ToList().FindIndex(b => b.Value != null && string.Equals(b.Value, levies.ProfessionalTaxLocalBody, StringComparison.OrdinalIgnoreCase)));
            }
            else
            {
                LocalBodies = [];
                LocalBodyIndex = 0;
            }

            LoadPtReasons(levies.ProfessionalTaxExemptReason);
            StateIds.Clear();
            if (pt is { Levied: true, EmployeeId: { } ptId })
            {
                string key = IndiaStatutoryCodes.ProfessionalTax(state);
                StateIds.Add(new IndiaStateIdRow(key, ptId, levies.StateIds.GetValueOrDefault(key) ?? string.Empty));
            }

            if (lwf is { Levied: true, EmployeeId: { } lwfId })
            {
                string key = IndiaStatutoryCodes.LabourWelfareFund(state);
                StateIds.Add(new IndiaStateIdRow(key, lwfId, levies.StateIds.GetValueOrDefault(key) ?? string.Empty));
            }

            OnPropertyChanged(nameof(HasStateIds));
        }
        finally
        {
            _loading = was;
        }
    }

    /// <summary>The PT exemption reasons of the employee's local body, or the business's for someone with none of their own, where it sets its own, and the state's otherwise.</summary>
    private void LoadPtReasons(IndiaPtExemptReason? chosen)
    {
        bool was = _loading;
        _loading = true;
        try
        {
            string state = State;
            IndiaProfessionalTaxRates? pt = Rates?.ProfessionalTaxFor(state, Today);
            if (pt is { Levied: true, LocalBodies.Count: > 0 })
            {
                string? own = LocalBodyIndex > 0 && LocalBodyIndex < LocalBodies.Count ? LocalBodies[LocalBodyIndex].Value : null;
                pt = pt.ForLocalBody(own ?? Setup.StateLevies.ProfessionalTaxLocalBodies.GetValueOrDefault(state));
            }

            IEnumerable<IndiaPtExemptReason> reasons = pt is { Levied: true }
                ? pt.ExemptionReasons.Count > 0 ? pt.ExemptionReasons : Enum.GetValues<IndiaPtExemptReason>()
                : [];
            PtReasons = reasons.Select(r => new IndiaChoice<IndiaPtExemptReason>(r, ReasonLabel(r, pt))).ToList();
            PtReasonIndex = Math.Max(0, PtReasons.ToList().FindIndex(r => r.Value == chosen));
        }
        finally
        {
            _loading = was;
        }
    }

    private static string ReasonLabel(IndiaPtExemptReason reason, IndiaProfessionalTaxRates? pt) => reason switch
    {
        IndiaPtExemptReason.Disability => "Disability of 40% or more".Translate(),
        IndiaPtExemptReason.ParentOfChildWithDisability => "Parent of a child with a disability".Translate(),
        IndiaPtExemptReason.ArmedForces => "Member of the armed forces".Translate(),
        IndiaPtExemptReason.CentralArmedPolice => "Member of a central armed police force".Translate(),
        IndiaPtExemptReason.SeniorCitizen => pt?.ExemptFromAge is { } age ? "Aged {0} or over".TranslateFormat(age) : "Senior citizen".Translate(),
        IndiaPtExemptReason.PaysTheTaxThemselves => "Pays the tax directly to the state".Translate(),
        IndiaPtExemptReason.CasualWorker => "Casual worker".Translate(),
        _ => "Other".Translate(),
    };

    private void LoadDeclarations(IndiaTaxDeclarations saved, IndiaPayrollRateTable? rates)
    {
        Declarations.Clear();
        IndiaOldRegimeClaims limits = rates?.IncomeTax.OldRegimeClaims ?? new IndiaOldRegimeClaims();
        string Limit(string text, decimal limit) => limit > 0m ? string.Format(text, IndiaPayText.Rupees(limit)) : string.Empty;

        Declarations.Add(new IndiaDeclarationRow("rent", "Rent paid a month".Translate(), string.Empty, true, saved.RentPerMonth.Amount, saved.RentPerMonth.ProofReceived, Changed));
        Declarations.Add(new IndiaDeclarationRow("savings", "PPF, life insurance, ELSS, home-loan principal".Translate(),
            Limit("Limit {0} with PF".Translate(), limits.SavingsLimit), true, saved.Savings.Amount, saved.Savings.ProofReceived, Changed));
        Declarations.Add(new IndiaDeclarationRow("health", "Health insurance".Translate(), Limit("Limit {0}".Translate(), limits.HealthInsuranceLimit), true,
            saved.HealthInsurance.Amount, saved.HealthInsurance.ProofReceived, Changed));
        Declarations.Add(new IndiaDeclarationRow("parentsHealth", "Health insurance for parents".Translate(),
            Limit("Limit {0}, or more for parents aged 60 or over".Translate(), limits.HealthInsuranceLimit), true,
            saved.ParentsHealthInsurance.Amount, saved.ParentsHealthInsurance.ProofReceived, Changed));
        Declarations.Add(new IndiaDeclarationRow("homeLoan", "Home-loan interest".Translate(), Limit("Limit {0}".Translate(), limits.HomeLoanInterestLimit), true,
            saved.HomeLoanInterest.Amount, saved.HomeLoanInterest.ProofReceived, Changed));
        Declarations.Add(new IndiaDeclarationRow("ownPension", "NPS, their own".Translate(), Limit("Limit {0}".Translate(), limits.OwnPensionLimit), true,
            saved.OwnPension.Amount, saved.OwnPension.ProofReceived, Changed));
        ParentsAreSenior = saved.ParentsAreSenior;
    }

    private void LoadEarlier(Employee? e, IndiaTaxYearDetails? year)
    {
        CompanyData? data = Data;
        DateTime yearStart = IndiaTaxYear.Start(Today);
        string label = IndiaTaxYear.Label(Today);
        DateTime? joined = DateJoined?.Date;
        DateTime from = joined is { } j && j > yearStart ? new DateTime(j.Year, j.Month, 1) : yearStart;

        DateTime? firstRun = data?.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.Lines.Any(l => l.India != null))
            .SelectMany(r => r.Lines.Where(l => l.India != null).Select(l => l.India!.WageMonth == default ? new DateTime(r.PeriodEnd.Year, r.PeriodEnd.Month, 1) : l.India!.WageMonth))
            .Where(m => m >= yearStart)
            .Select(m => (DateTime?)m)
            .Min();
        DateTime until = firstRun ?? new DateTime(Today.Year, Today.Month, 1);

        EarlierMonths.Clear();
        for (DateTime month = from; month < until; month = month.AddMonths(1))
            EarlierMonths.Add(new IndiaEarlierMonthRow(month, year?.PaidBeforeArgo.FirstOrDefault(m => m.Month.Year == month.Year && m.Month.Month == month.Month), Changed));
        OnPropertyChanged(nameof(HasEarlierMonths));

        bool named = FirstName.Length > 0;
        BeforeArgoNote = EarlierMonths.Count > 0
            ? "Enter what you paid each month before you started payroll in Argo Books. These count towards the year's tax and statements.".Translate()
            : firstRun == null
                ? "Nothing to add: the tax year started this month.".Translate()
                : joined is { } since && since > yearStart
                    ? named
                        ? "Argo Books has run every pay since {0} joined, so there's nothing to add.".TranslateFormat(FirstName)
                        : "Argo Books has run every pay since they joined, so there's nothing to add.".Translate()
                    : "Argo Books has run every pay since April, so there's nothing to add.".Translate();

        EarlierEmployersNote = joined is { } start && start > yearStart
            ? "{0} joined on {1}. Enter what earlier employers paid this year so tax is right for the whole year.".TranslateFormat(
                $"{FirstName} {LastName}".Trim(), IndiaPayText.Date(start))
            : named
                ? "{0} worked here all of {1}.".TranslateFormat(FirstName, label)
                : "They worked here all of {0}.".TranslateFormat(label);

        IndiaEarlierEmployers earlier = year?.EarlierEmployers ?? new IndiaEarlierEmployers();
        EarlierAmounts.Clear();
        EarlierAmounts.Add(new IndiaEarlierEmployerRow("salary", "Salary".Translate(), "From their Form 122".Translate(), earlier.Salary, Changed));
        EarlierAmounts.Add(new IndiaEarlierEmployerRow("tds", "TDS they took".Translate(), string.Empty, earlier.Tds, Changed));
        EarlierAmounts.Add(new IndiaEarlierEmployerRow("pf", "PF they took".Translate(), string.Empty, earlier.ProvidentFund, Changed));
        EarlierAmounts.Add(new IndiaEarlierEmployerRow("pt", "Professional Tax they took".Translate(), string.Empty, earlier.ProfessionalTax, Changed));
        EarlierAmounts.Add(new IndiaEarlierEmployerRow("other", Pick("Other income he asked you to include".Translate(), "Other income she asked you to include".Translate(),
            "Other income they asked you to include".Translate()), string.Empty, earlier.OtherIncome, Changed));
    }

    private void ClearErrors()
    {
        FirstNameError = LastNameError = DateJoinedError = ContractEndsError = WorkStateError = PanError = IfscError = UnusedLeaveError = string.Empty;
        SalaryError = UanError = VoluntaryPfError = EsiNumberError = DeclarationsError = EarlierError = string.Empty;
        foreach (IndiaStateIdRow row in StateIds)
            row.Error = string.Empty;
    }

    private static IndiaSalary Clone(IndiaSalary s) => new()
    {
        From = s.From,
        Components = s.Components.Select(c => new IndiaComponentAmount { ComponentId = c.ComponentId, Amount = c.Amount }).ToList(),
    };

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
        if (e.PropertyName == nameof(WorkStateIndex))
            LoadStateChoices(BuildIndia(new IndiaEmployee()).StateLevies);
        else if (e.PropertyName == nameof(LocalBodyIndex))
            LoadPtReasons(PtReasonIndex >= 0 && PtReasonIndex < PtReasons.Count ? PtReasons[PtReasonIndex].Value : null);
        Refresh();
    }

    /// <summary>Works every note and figure out again from the form as it stands.</summary>
    private void Refresh()
    {
        IndiaPayrollRateTable? rates = Rates;
        CompanyData? data = Data;
        if (rates == null || data == null || _refreshing)
            return;

        _refreshing = true;
        try
        {
            IndiaPayrollSetup setup = Setup;
            Employee draft = Draft();
            IndiaEmployee india = draft.India!;
            List<IndiaComponentAmount> parts = CurrentComponents();
            decimal gross = parts.Sum(p => p.Amount);
            IndiaCodeWages wages = IndiaEmployeeFigures.CodeWages(parts, setup, rates);

            RefreshDetails(rates);
            RefreshPensionDefault(wages.Wages, rates);
            india.InPensionScheme = InPensionScheme;

            (bool covered, DateTime until) = IndiaEmployeeFigures.Esi(data, draft, wages.Wages, rates, Today);
            IsEsiCovered = setup.Esi && covered;
            IndiaMonthlyEmployerCost cost = IndiaEmployeeFigures.EmployerCost(india, parts, setup, rates, Today, IsEsiCovered);
            RefreshSalary(gross, wages, cost, rates);
            RefreshProvidentFund(wages.Wages, rates, setup);
            RefreshEsi(gross, until, rates, setup);
            RefreshLevies(draft, gross, rates, setup);
            RefreshGratuity(setup);
            RefreshTaxCard(data, draft, rates);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.IndiaEmployeeFigures");
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void RefreshDetails(IndiaPayrollRateTable rates)
    {
        IndiaProfessionalTaxRates? pt = rates.ProfessionalTaxFor(State, Today);
        GenderHelp = pt is { Levied: true, BandsForWomen: not null } ? "{0}'s Professional Tax is different for women.".TranslateFormat(StateName) : string.Empty;

        IndiaOldRegimeClaims limits = rates.IncomeTax.OldRegimeClaims;
        string city = City.Trim();
        CityHelp = city.Length == 0
            ? "Used for the HRA rule on house rent allowance.".Translate()
            : IndiaSalaryTaxYear.IsHigherRateCity(city, limits)
                ? "Used for the HRA rule: {0} is one of the eight cities where 50% of salary counts.".TranslateFormat(city)
                : "Used for the HRA rule: outside the eight cities, 40% of salary counts.".Translate();
        VoluntaryPfLabel = Pick("Extra PF he chooses to pay (VPF)".Translate(), "Extra PF she chooses to pay (VPF)".Translate(), "Extra PF they choose to pay (VPF)".Translate());
        DisabilityLabel = "Has a disability (ESI covers Code wages up to {0})".TranslateFormat(IndiaPayText.Rupees(rates.Esi.DisabilityWageCeiling));
    }

    /// <summary>A new PF member joins the pension scheme only when their Code wages are within the ceiling on the day they join.</summary>
    private void RefreshPensionDefault(decimal codeWages, IndiaPayrollRateTable rates)
    {
        if (!_pensionFollowsPay || !IsPfMember)
            return;
        DateTime joined = DateJoined?.Date ?? Today;
        _settingPension = true;
        InPensionScheme = codeWages <= 0m || IndiaProvidentFund.JoinsPensionScheme(codeWages, joined, rates.ProvidentFund);
        _settingPension = false;
    }

    private void RefreshSalary(decimal gross, IndiaCodeWages wages, IndiaMonthlyEmployerCost cost, IndiaPayrollRateTable rates)
    {
        Gross = new IndiaFigureRow("Gross pay".Translate(), IndiaPayText.Amount(gross), IndiaPayText.Amount(gross * 12));
        EmployerPf = new IndiaFigureRow("Employer PF, EDLI and admin".Translate(), IndiaPayText.Amount(cost.ProvidentFund), IndiaPayText.Amount(cost.ProvidentFund * 12));
        HasEmployerEsi = cost.Esi > 0m;
        EmployerEsi = new IndiaFigureRow("Employer ESI".Translate(), IndiaPayText.Amount(cost.Esi), IndiaPayText.Amount(cost.Esi * 12));
        decimal ctc = gross + cost.Total;
        CostToCompany = new IndiaFigureRow("Cost to company (CTC)".Translate(), IndiaPayText.Amount(ctc), IndiaPayText.Amount(ctc * 12));

        CodeWagesNote = gross <= 0m
            ? string.Empty
            : wages.AddedBack > 0m
                ? "Code wages {0} a month. Left-out items are {1} of pay, over half, so {2} counts as wages anyway.".TranslateFormat(
                    IndiaPayText.Rupees(wages.Wages), IndiaPayText.WholePercent(wages.LeftOutShare), IndiaPayText.Rupees(wages.AddedBack))
                : "Code wages {0} a month. Left-out items are {1} of pay, under half.".TranslateFormat(
                    IndiaPayText.Rupees(wages.Wages), IndiaPayText.WholePercent(wages.LeftOutShare));

        EarlierSalaries = _priorSalaries.Count == 0
            ? "Earlier salaries: none".Translate()
            : "Earlier salaries: {0}".TranslateFormat(string.Join("; ", _priorSalaries.OrderBy(s => s.From)
                .Select(s => "{0} {1} a month".TranslateFormat(IndiaPayText.Date(s.From), IndiaPayText.Rupees(s.MonthlyGross)))));
    }

    private void RefreshProvidentFund(decimal codeWages, IndiaPayrollRateTable rates, IndiaPayrollSetup setup)
    {
        decimal ceiling = rates.ProvidentFund.CeilingOn(Today) ?? rates.ProvidentFund.WageCeilings.MaxBy(c => c.From)?.Amount ?? 0m;
        PensionNote = "New members earning over {0} when they join aren't in the pension scheme.".TranslateFormat(IndiaPayText.Rupees(ceiling));
        PfOffNote = setup.ProvidentFund ? string.Empty : "Provident Fund is off in payroll setup, so none is taken.".Translate();

        // Someone joining PF above the ceiling is an "excluded employee": PF is only needed if both sides choose it.
        bool joining = _editing == null || !_loadedPfMember;
        PfExcludedNote = IsPfMember && joining && codeWages > ceiling
            ? FirstName.Length > 0
                ? "Earning over {0} when joining makes {1} an \"excluded employee\" under paragraph 2(f)(i) of the EPF Scheme: PF is only needed if you both agree to it. Leave this ticked if you do."
                    .TranslateFormat(IndiaPayText.Rupees(ceiling), FirstName)
                : "Earning over {0} when joining makes this employee an \"excluded employee\" under paragraph 2(f)(i) of the EPF Scheme: PF is only needed if you both agree to it. Leave this ticked if you do."
                    .TranslateFormat(IndiaPayText.Rupees(ceiling))
            : string.Empty;
    }

    private void RefreshEsi(decimal gross, DateTime until, IndiaPayrollRateTable rates, IndiaPayrollSetup setup)
    {
        decimal ceiling = HasDisability ? rates.Esi.DisabilityWageCeiling : rates.Esi.WageCeiling;
        string nextMonth = IndiaPayText.MonthName(until.AddDays(1).Month);
        EsiNote = !setup.Esi
            ? "ESI is off in payroll setup, so none is taken.".Translate()
            : gross <= 0m
                ? "Covered while Code wages are up to {0} a month.".TranslateFormat(IndiaPayText.Rupees(ceiling))
                : IsEsiCovered
                    ? Pick("Covered until {0}. Argo Books checks his wages again in {1}.".Translate(), "Covered until {0}. Argo Books checks her wages again in {1}.".Translate(),
                        "Covered until {0}. Argo Books checks their wages again in {1}.".Translate()).Replace("{0}", IndiaPayText.LongDate(until)).Replace("{1}", nextMonth)
                    : "Not covered: Code wages are over {0} a month.".TranslateFormat(IndiaPayText.Rupees(ceiling));
    }

    private void RefreshLevies(Employee draft, decimal gross, IndiaPayrollRateTable rates, IndiaPayrollSetup setup)
    {
        string state = State;
        string stateName = StateName;
        IndiaProfessionalTaxRates? pt = rates.ProfessionalTaxFor(state, Today);
        IndiaLabourWelfareFundRates? lwf = rates.LabourWelfareFundFor(state, Today, setup.StateLevies.WelfareFunds.GetValueOrDefault(state));
        bool ptOff = setup.StateLevies.ProfessionalTaxOff.Contains(state, StringComparer.OrdinalIgnoreCase);
        bool lwfOff = setup.StateLevies.WelfareFundOff.Contains(state, StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<IndiaLevyMonth> year = state.Length == 0 ? [] : IndiaEmployeeFigures.LevyYear(draft, setup, rates, Today);
        int Month(IndiaLevyMonth m) => m.Month.Month;

        ProfessionalTaxTitle = state.Length == 0 ? "Professional Tax".Translate() : "Professional Tax · {0}".TranslateFormat(stateName);
        HasProfessionalTax = pt is { Levied: true } && !ptOff;
        ProfessionalTaxNote = state.Length == 0
            ? "Choose the work state on the Details tab.".Translate()
            : pt is not { Levied: true }
                ? "{0} has no Professional Tax.".TranslateFormat(stateName)
                : ptOff
                    ? "Professional Tax is off for {0} in payroll setup.".TranslateFormat(stateName)
                    : PtExempt
                        ? "Exempt: no Professional Tax is taken.".Translate()
                        : Describe(IndiaLevyPattern.Of(year.Select(m => (Month(m), m.ProfessionalTax))))
                          ?? NilNote(draft, gross, pt, rates, setup);

        WelfareFundTitle = state.Length == 0 ? "Labour Welfare Fund".Translate() : "Labour Welfare Fund · {0}".TranslateFormat(stateName);
        HasWelfareFund = lwf is { Levied: true } && !lwfOff;
        RoleNote = lwf is { ExcludesSupervisors: true, SupervisorWageLimit: { } limit }
            ? "Supervisors earning over {0} a month are left out; those on less are covered.".TranslateFormat(IndiaPayText.Rupees(limit))
            : string.Empty;
        WelfareFundNote = state.Length == 0
            ? "Choose the work state on the Details tab.".Translate()
            : lwf is not { Levied: true }
                ? "{0} has no Labour Welfare Fund.".TranslateFormat(stateName)
                : lwfOff
                    ? "The Labour Welfare Fund is off for {0} in payroll setup.".TranslateFormat(stateName)
                    : Describe(IndiaLevyPattern.Of(year.Select(m => (Month(m), m.WelfareFund))))
                      ?? "Not covered, so none is taken.".Translate();

        // A due date nobody has read changes when to pay, not what is taken from the employee, so it doesn't call the figures into question.
        var notChecked = IndiaStateLevies.Unchecked(rates, state, Today, draft)
            .Where(u => u.Parts.Any(p => p != IndiaUncheckedPart.Due)).Select(u => u.Rates).ToList();
        ProfessionalTaxWarning = HasProfessionalTax && notChecked.OfType<IndiaProfessionalTaxRates>().Any()
            ? "Argo Books hasn't checked {0}'s Professional Tax figures on an official page yet. Confirm them before you pay.".TranslateFormat(stateName)
            : string.Empty;
        WelfareFundWarning = HasWelfareFund && notChecked.OfType<IndiaLabourWelfareFundRates>().Any()
            ? "Argo Books hasn't checked {0}'s Labour Welfare Fund figures on an official page yet. Confirm them before you pay.".TranslateFormat(stateName)
            : string.Empty;
    }

    private string NilNote(Employee draft, decimal gross, IndiaProfessionalTaxRates pt, IndiaPayrollRateTable rates, IndiaPayrollSetup setup)
    {
        if (gross <= 0m)
            return "Worked out from the salary once it is entered.".Translate();
        if (IndiaEmployeeFigures.NilBand(draft, gross, setup, rates, Today) is { Edge: { } edge })
        {
            return Gender == IndiaGender.Female && pt.BandsForWomen != null
                ? "Nil: women earning up to {0} a month pay none.".TranslateFormat(IndiaPayText.Rupees(edge))
                : "Nil: people earning up to {0} a month pay none.".TranslateFormat(IndiaPayText.Rupees(edge));
        }

        return "None is taken at this pay.".Translate();
    }

    /// <summary>A year of a levy in words, such as "₹200 a month, and ₹300 in February."; null when nothing is taken.</summary>
    private static string? Describe(IndiaLevyPattern? pattern)
    {
        if (pattern == null)
            return null;
        string usual = IndiaPayText.Rupees(pattern.Usual);
        List<string> others = pattern.Others.Select(o => "{0} in {1}".TranslateFormat(IndiaPayText.Rupees(o.Amount), IndiaPayText.MonthName(o.Month))).ToList();
        if (pattern.EveryMonth)
            return others.Count == 0 ? "{0} a month.".TranslateFormat(usual) : "{0} a month, and {1}.".TranslateFormat(usual, IndiaPayText.List(others));

        string months = IndiaPayText.List(pattern.Months.Select(IndiaPayText.MonthName).ToList());
        return others.Count == 0
            ? "{0} from {1} pay.".TranslateFormat(usual, months)
            : "{0} from {1} pay, and {2}.".TranslateFormat(usual, months, IndiaPayText.List(others));
    }

    private void RefreshGratuity(IndiaPayrollSetup setup)
    {
        DateTime? joined = DateJoined?.Date;
        GratuityNote = !setup.Gratuity
            ? "Gratuity is off in payroll setup.".Translate()
            : Employment switch
            {
                IndiaEmploymentKind.Apprentice => "Apprentices don't earn gratuity.".Translate(),
                IndiaEmploymentKind.FixedTerm => joined is { } j
                    ? "Due when the contract ends after a year or more of service: from {0}.".TranslateFormat(IndiaPayText.LongDate(j.AddYears(1)))
                    : "Due when the contract ends after a year or more of service.".Translate(),
                _ => joined is { } start
                    ? Pick("Due if he leaves after 5 years of service: from {0}.".Translate(), "Due if she leaves after 5 years of service: from {0}.".Translate(),
                        "Due if they leave after 5 years of service: from {0}.".Translate()).Replace("{0}", IndiaPayText.LongDate(start.AddYears(5)))
                    : "Due after 5 years of service.".Translate(),
            };
    }

    private void RefreshTaxCard(CompanyData data, Employee draft, IndiaPayrollRateTable rates)
    {
        IndiaTaxRegime regime = IsNewRegime ? IndiaTaxRegime.New : IndiaTaxRegime.Old;
        IndiaTaxWorking w = IndiaSalaryTds.Estimate(data, draft, rates, Today, regime);
        string label = IndiaTaxYear.Label(Today);
        TaxCardTitle = (IsNewRegime ? "Tax for {0}, new regime" : "Tax for {0}, old regime").TranslateFormat(label);

        TaxCardLines.Clear();
        void Line(string name, decimal amount, bool total = false) => TaxCardLines.Add(new IndiaEmployeeTaxLine(name, IndiaPayText.Amount(amount), total));
        void Less(string name, decimal amount)
        {
            if (amount > 0m)
                Line(name, -amount);
        }

        Line("Salary for the year".Translate(), w.Salary);
        if (w.OtherIncome != 0m)
            Line("Other income".Translate(), w.OtherIncome);
        Less("House rent allowance exempt".Translate(), w.HraExempt);
        Less("Standard deduction".Translate(), w.StandardDeduction);
        Less("Professional Tax".Translate(), w.Regime == IndiaTaxRegime.Old ? w.ProfessionalTax : 0m);
        Less("Home-loan interest".Translate(), w.HomeLoanInterest);
        Less("PF, PPF, insurance and other savings".Translate(), w.Savings);
        Less("NPS, their own".Translate(), w.OwnPension);
        Less("Health insurance".Translate(), w.HealthInsurance);
        Line("Taxable income".Translate(), w.TaxableIncome, true);
        Line("Tax".Translate(), w.Tax);
        Less("Rebate".Translate(), w.Rebate);
        if (w.Surcharge > 0m)
            Line("Surcharge".Translate(), w.Surcharge);
        TaxCardLines.Add(new IndiaEmployeeTaxLine("Health and education cess ({0})".TranslateFormat(IndiaPayText.Percent(rates.IncomeTax.CessRate)), IndiaPayText.Amount(w.Cess)));
        Line("Tax for the year".Translate(), w.TaxForYear, true);

        DateTime yearStart = IndiaTaxYear.Start(Today);
        DateTime? lastPaid = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Date >= yearStart && r.PayDate.Date <= Today && r.Lines.Any(l => l.EmployeeId == draft.Id))
            .Select(r => (DateTime?)r.PayDate)
            .Max();
        string taken = lastPaid is { } last
            ? last.Month == yearStart.Month && last.Year == yearStart.Year
                ? "Taken in {0}".TranslateFormat(IndiaPayText.MonthName(last.Month))
                : "Taken {0} to {1}".TranslateFormat(IndiaPayText.MonthName(Later(yearStart, draft.StartDate).Month), IndiaPayText.MonthName(last.Month))
            : "Taken so far".Translate();
        TaxCardLines.Add(new IndiaEmployeeTaxLine(taken, IndiaPayText.Amount(w.TakenSoFar)));
        if (w.MonthsAfter > 0)
            Line("Each month for the rest of the year".Translate(), w.EachMonthAfter, true);

        if (w.NoPan)
        {
            TaxCardNote = "No PAN: tax is taken at {0} or the slab rate, whichever is higher.".TranslateFormat(IndiaPayText.Percent(rates.IncomeTax.NoPanRate));
            return;
        }

        IndiaTaxWorking other = IndiaSalaryTds.Estimate(data, draft, rates, Today, IsNewRegime ? IndiaTaxRegime.Old : IndiaTaxRegime.New);
        TaxCardNote = IsNewRegime
            ? Pick("The old regime would be {0} with what he's declared.".Translate(), "The old regime would be {0} with what she's declared.".Translate(),
                "The old regime would be {0} with what they've declared.".Translate()).Replace("{0}", IndiaPayText.Rupees(other.TaxForYear))
            : "The new regime would be {0}.".TranslateFormat(IndiaPayText.Rupees(other.TaxForYear));
    }

    private static DateTime Later(DateTime yearStart, DateTime? joined) => joined is { } j && j > yearStart ? j : yearStart;

    #endregion

    #region Saving

    /// <summary>The employee as the form describes them, on the same id, for the working-out between saves.</summary>
    private Employee Draft()
    {
        IndiaEmployee india = BuildIndia(_editing?.India is { } saved ? CloneIndia(saved) : new IndiaEmployee());
        return new Employee
        {
            Id = _editing?.Id ?? "india-draft",
            Name = $"{FirstName.Trim()} {LastName.Trim()}".Trim(),
            Province = State,
            PayType = PayType.Salary,
            PayFrequency = PayFrequency.Monthly,
            PayRate = MonthlyGross * 12,
            StartDate = DateJoined?.Date,
            Address = new Address { City = City.Trim() },
            India = india,
        };
    }

    /// <summary>Writes the form onto the India details, keeping what the window doesn't show, such as other tax years.</summary>
    private IndiaEmployee BuildIndia(IndiaEmployee india)
    {
        india.Pan = IndianIds.Clean(Pan);
        india.Gender = Gender;
        india.FatherOrSpouseName = FatherOrSpouse.Trim();
        india.DateOfBirth = DateOfBirth?.Date;
        india.JobTitle = JobTitle.Trim();
        india.Employment = Employment;
        india.ContractEnds = IsFixedTerm ? ContractEnds?.Date : null;
        india.Email = Email.Trim();
        india.Mobile = Mobile.Trim();
        india.BankAccount = BankAccount.Trim();
        india.Ifsc = IndianIds.Clean(Ifsc);
        india.UnusedLeaveDays = decimal.TryParse(UnusedLeave.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal leave) ? leave : 0m;

        List<IndiaSalary> salaries = _priorSalaries.Select(Clone).ToList();
        List<IndiaComponentAmount> current = CurrentComponents();
        if (current.Count > 0)
            salaries.Add(new IndiaSalary { From = SalaryFrom?.Date ?? DateJoined?.Date ?? Today, Components = current });
        india.Salaries = salaries.OrderBy(s => s.From).ToList();

        india.PfMember = IsPfMember;
        india.Uan = IndianIds.Clean(Uan);
        india.InPensionScheme = IsPfMember && InPensionScheme;
        india.PfWageBasis = PfBasis;
        india.VoluntaryPfPercent = IndiaPayText.AmountOf(VoluntaryPf);
        india.EsiNumber = IndianIds.Clean(EsiNumber);
        india.HasDisability = HasDisability;

        IndiaStateLevyChoices levies = india.StateLevies;
        levies.ProfessionalTaxExempt = PtExempt;
        levies.ProfessionalTaxExemptReason = PtExempt && PtReasonIndex >= 0 && PtReasonIndex < PtReasons.Count ? PtReasons[PtReasonIndex].Value : null;
        levies.ProfessionalTaxLocalBody = LocalBodyIndex > 0 && LocalBodyIndex < LocalBodies.Count ? LocalBodies[LocalBodyIndex].Value : null;
        levies.LabourWelfareFundExempt = LwfExempt;
        levies.Role = !IsManagerOrSupervisor ? IndiaLwfRole.Worker : RoleIndex == 1 ? IndiaLwfRole.Supervisor : IndiaLwfRole.Manager;
        foreach (IndiaStateIdRow row in StateIds)
        {
            if (row.Cleaned.Length > 0)
                levies.StateIds[row.Key] = row.Cleaned;
            else
                levies.StateIds.Remove(row.Key);
        }

        india.TaxRegime = IsNewRegime ? IndiaTaxRegime.New : IndiaTaxRegime.Old;
        string label = IndiaTaxYear.Label(Today);
        IndiaTaxYearDetails year = india.TaxYear(label) ?? new IndiaTaxYearDetails { TaxYear = label };
        if (!india.TaxYears.Contains(year))
            india.TaxYears.Add(year);
        year.Declarations = BuildDeclarations();
        year.EarlierEmployers = new IndiaEarlierEmployers
        {
            Salary = Earlier("salary"), Tds = Earlier("tds"), ProvidentFund = Earlier("pf"), ProfessionalTax = Earlier("pt"), OtherIncome = Earlier("other"),
        };
        year.PaidBeforeArgo = EarlierMonths.Where(m => !m.IsEmpty).Select(m => m.ToSaved()).ToList();
        return india;
    }

    private decimal Earlier(string key) => EarlierAmounts.FirstOrDefault(r => r.Key == key)?.Value ?? 0m;

    private IndiaTaxDeclarations BuildDeclarations()
    {
        Core.Models.Payroll.India.IndiaTaxDeclaration Of(string key) =>
            Declarations.FirstOrDefault(d => d.Key == key) is { } row
                ? new Core.Models.Payroll.India.IndiaTaxDeclaration { Amount = row.Amount, ProofReceived = row.ProofReceived }
                : new Core.Models.Payroll.India.IndiaTaxDeclaration();

        return new IndiaTaxDeclarations
        {
            RentPerMonth = Of("rent"), Savings = Of("savings"), HealthInsurance = Of("health"), ParentsHealthInsurance = Of("parentsHealth"),
            ParentsAreSenior = ParentsAreSenior, HomeLoanInterest = Of("homeLoan"), OwnPension = Of("ownPension"),
        };
    }

    private bool Validate()
    {
        ClearErrors();
        FirstNameError = string.IsNullOrWhiteSpace(FirstName) ? "Enter a first name.".Translate() : string.Empty;
        LastNameError = string.IsNullOrWhiteSpace(LastName) ? "Enter a last name.".Translate() : string.Empty;
        WorkStateError = State.Length == 0 ? "Choose the state where they work.".Translate() : string.Empty;
        DateJoinedError = DateJoined == null ? "Enter the date they joined.".Translate() : string.Empty;
        ContractEndsError = IsFixedTerm && ContractEnds is { } ends && DateJoined is { } joined && ends.Date <= joined.Date
            ? "The contract ends after the date they joined.".Translate()
            : string.Empty;
        PanError = Pan.Trim().Length > 0 && !IndianIds.IsPan(Pan) ? IndianIds.PanMessage.Translate() : string.Empty;
        IfscError = Ifsc.Trim().Length > 0 && !IndianIds.IsIfsc(Ifsc) ? IndianIds.IfscMessage.Translate() : string.Empty;
        UnusedLeaveError = UnusedLeave.Trim().Length > 0
                           && !(decimal.TryParse(UnusedLeave.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal days) && days >= 0m)
            ? "Enter a number of days.".Translate()
            : string.Empty;

        DateTime? earliest = _priorSalaries.Count > 0 ? _priorSalaries.Max(s => s.From) : null;
        SalaryError = SalaryRows.Any(r => !r.IsValid)
            ? "Enter amounts as numbers, like 25,000.".Translate()
            : MonthlyGross <= 0m
                ? "Enter their monthly salary.".Translate()
                : SalaryFrom == null
                    ? "Enter the date this salary starts.".Translate()
                    : earliest is { } before && SalaryFrom.Value.Date <= before
                        ? "A raise starts after the salary before it, which started on {0}.".TranslateFormat(IndiaPayText.Date(before))
                        : string.Empty;

        UanError = Uan.Trim().Length > 0 && !IndianIds.IsUan(Uan) ? IndianIds.UanMessage.Translate() : string.Empty;
        EsiNumberError = EsiNumber.Trim().Length > 0 && !IndianIds.IsEsiNumber(EsiNumber) ? IndianIds.EsiNumberMessage.Translate() : string.Empty;
        VoluntaryPfError = !IndiaPayText.TryAmount(VoluntaryPf, out decimal vpf) || vpf < 0m || vpf > 100m
            ? "Enter a percent from 0 to 100.".Translate()
            : string.Empty;
        bool idsOk = StateIds.Aggregate(true, (ok, row) => row.Check() && ok);

        DeclarationsError = Declarations.Any(d => !d.IsValid) ? "Enter amounts as numbers, like 25,000.".Translate() : string.Empty;
        EarlierError = EarlierAmounts.Any(a => !a.IsValid) || EarlierMonths.Any(m => !m.IsValid)
            ? "Enter amounts as numbers, like 25,000.".Translate()
            : string.Empty;

        bool details = FirstNameError.Length + LastNameError.Length + WorkStateError.Length + DateJoinedError.Length + ContractEndsError.Length
            + PanError.Length + IfscError.Length + UnusedLeaveError.Length == 0;
        bool programs = UanError.Length + EsiNumberError.Length + VoluntaryPfError.Length == 0 && idsOk;
        if (!details)
            SelectedTab = 0;
        else if (SalaryError.Length > 0)
            SelectedTab = 1;
        else if (!programs)
            SelectedTab = 2;
        else if (DeclarationsError.Length > 0)
            SelectedTab = 3;
        else if (EarlierError.Length > 0)
            SelectedTab = 4;
        else
            return true;
        return false;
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
        EmployeeSaved?.Invoke(this, EventArgs.Empty);
    }

    private void Add(CompanyData data)
    {
        var employee = new Employee { Id = new IdGenerator(data).NextEmployeeId(), CreatedAt = DateTime.UtcNow };
        ApplyFormTo(employee);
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
    private void Update(Employee employee)
    {
        Employee before = Snapshot(employee);
        ApplyFormTo(employee);
        Employee after = Snapshot(employee);

        HistoryFields.IndiaEmployee.Note(before, after);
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

    private void ApplyFormTo(Employee employee)
    {
        employee.India = BuildIndia(employee.India is { } saved ? CloneIndia(saved) : new IndiaEmployee());
        employee.Name = $"{FirstName.Trim()} {LastName.Trim()}".Trim();
        employee.Province = State;
        employee.PayType = PayType.Salary;
        employee.PayFrequency = PayFrequency.Monthly;
        employee.PayRate = (employee.India.SalaryOn(Today) ?? employee.India.Salaries.LastOrDefault())?.MonthlyGross * 12 ?? 0m;
        employee.StartDate = DateJoined?.Date;
        employee.Address = Clone(employee.Address);
        employee.Address.City = City.Trim();
        employee.Address.State = State;
        employee.Address.Country = "India";
        employee.UpdatedAt = DateTime.UtcNow;
    }

    private static IndiaEmployee CloneIndia(IndiaEmployee india)
    {
        IndiaEmployee copy = JsonSerializer.Deserialize<IndiaEmployee>(JsonSerializer.Serialize(india))!;
        copy.StateLevies.StateIds = new Dictionary<string, string>(copy.StateLevies.StateIds, StringComparer.OrdinalIgnoreCase);
        return copy;
    }

    private static Employee Snapshot(Employee e) => new()
    {
        Name = e.Name,
        Province = e.Province,
        PayType = e.PayType,
        PayRate = e.PayRate,
        PayFrequency = e.PayFrequency,
        StartDate = e.StartDate,
        Address = Clone(e.Address),
        India = e.India == null ? null : CloneIndia(e.India),
        UpdatedAt = e.UpdatedAt,
    };

    private static void Restore(Employee target, Employee from)
    {
        target.Name = from.Name;
        target.Province = from.Province;
        target.PayType = from.PayType;
        target.PayRate = from.PayRate;
        target.PayFrequency = from.PayFrequency;
        target.StartDate = from.StartDate;
        target.Address = Clone(from.Address);
        target.India = from.India == null ? null : CloneIndia(from.India);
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
        FirstName, LastName, GenderIndex, FatherOrSpouse, DateOfBirth, DateJoined, JobTitle, EmploymentIndex, ContractEnds, WorkStateIndex, City,
        Pan, Email, Mobile, BankAccount, Ifsc, UnusedLeave, SalaryFrom, string.Join(';', SalaryRows.Select(r => $"{r.ComponentId}={r.Monthly}")),
        _priorSalaries.Count, IsPfMember, Uan, InPensionScheme, PfBasisIndex, VoluntaryPf, EsiNumber, HasDisability, PtExempt, PtReasonIndex,
        LocalBodyIndex, IsManagerOrSupervisor, RoleIndex, LwfExempt, string.Join(';', StateIds.Select(s => s.Text)), IsNewRegime, ParentsAreSenior,
        string.Join(';', Declarations.Select(d => $"{d.Declared}:{d.ProofReceived}")), string.Join(';', EarlierMonths.Select(m => m.Snapshot())),
        string.Join(';', EarlierAmounts.Select(a => a.Amount)));

    #endregion
}
