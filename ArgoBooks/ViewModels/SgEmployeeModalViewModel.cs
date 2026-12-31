using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Singapore employee window (P4): details, pay, CPF and the self-help group funds, and what was paid earlier in the year.</summary>
public partial class SgEmployeeModalViewModel : ViewModelBase, ICompanyWindow
{
    private const decimal WeeksInYear = 52m;

    private static readonly HashSet<string> Inputs =
    [
        nameof(FullName), nameof(SexIndex), nameof(DateOfBirth), nameof(IdNumber), nameof(CitizenshipIndex), nameof(PrSince), nameof(PrRatesIndex),
        nameof(PassIndex), nameof(RaceIndex), nameof(Muslim), nameof(StartDate), nameof(WorkWeekIndex), nameof(RestDayIndex), nameof(Workman),
        nameof(ManagerOrExecutive), nameof(PayKindIndex), nameof(SalaryFrom), nameof(HourlyRate), nameof(UsualHours), nameof(CommunityChest),
        nameof(CommunityChestAmount),
    ];

    // The banks most Singapore employees use, under the names IRAS's IR8A bank list spells them, so the IR8A file can carry them.
    private static readonly (string Name, string Label)[] CommonBanks =
    [
        ("DBS/POSB", "DBS/POSB"), ("OCBC", "OCBC"), ("UOB", "UOB"), ("MAYBANK SINGAPORE LIMITED", "Maybank"),
        ("STANDARD CHARTERED BANK (SG)", "Standard Chartered"), ("HSBC BANK (SINGAPORE) LIMITED", "HSBC"), ("CITIBANK SINGAPORE LTD", "Citibank"),
        ("GXS BANK PTE. LTD", "GXS"), ("TRUST BANK SINGAPORE LIMITED", "Trust Bank"), ("MARIBANK SINGAPORE PTE LTD", "MariBank"), ("ANEXT BANK", "ANEXT"),
    ];

    private const string OtherBanks = "OTHERS";

    private readonly SgPayrollRateService _rates;
    private Employee? _editing;
    private bool _loading;
    private bool _refreshing;
    private int _openRequests;
    private string _snapshot = string.Empty;
    private List<SgSalary> _priorSalaries = [];
    private List<SgFundChoice> _savedFunds = [];

    public SgEmployeeModalViewModel(SgPayrollRateService? rates = null, DateTime? asOf = null)
    {
        _rates = rates ?? SgPayrollRateService.Shared;
        AsOf = asOf;
    }

    /// <summary>The day the window works its lines and figures out for; today unless a test sets another.</summary>
    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    private DateTime ThisMonth => new(Today.Year, Today.Month, 1);

    public event EventHandler? EmployeeSaved;

    /// <summary>The wait for the first read of the Singapore editions, after which the figures are worked out.</summary>
    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private static SgPayrollSetup Setup => Data?.Settings.Company.SgPayroll ?? new SgPayrollSetup();

    private SgPayrollRateTable? Rates =>
        _rates.IsLoaded ? _rates.GetForDate(Today) ?? _rates.GetAll().OrderByDescending(t => t.EffectiveFrom).FirstOrDefault() : null;

    #region Window

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isLoadingRates;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailsTab), nameof(IsPayTab), nameof(IsCpfTab), nameof(IsEarlierTab))]
    private int _selectedTab;

    public bool IsDetailsTab => SelectedTab == 0;

    public bool IsPayTab => SelectedTab == 1;

    public bool IsCpfTab => SelectedTab == 2;

    public bool IsEarlierTab => SelectedTab == 3;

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
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadSgRates");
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
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.FillSgEmployee");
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
        _savedFunds = [];
    }

    /// <summary>Opens the leaving window for the employee, after asking about unsaved changes.</summary>
    [RelayCommand]
    private async Task LeavingAsync()
    {
        if (_editing is not { } employee)
            return;
        if (HasChanges && !await ConfirmDiscardEditsAsync())
            return;

        Close();
        SgPayrollWindows.OpenLeaving(employee);
    }

    #endregion

    #region Details

    /// <summary>In the order of <see cref="SgSex"/>, so the index is the value.</summary>
    public IReadOnlyList<string> Sexes { get; } = ["Female".Translate(), "Male".Translate()];

    /// <summary>In the order of <see cref="SgCitizenship"/>, so the index is the value.</summary>
    public IReadOnlyList<string> Citizenships { get; } = ["Singapore citizen".Translate(), "Permanent resident".Translate(), "Foreigner".Translate()];

    /// <summary>In the order of <see cref="SgPrRates"/>, so the index is the value.</summary>
    public IReadOnlyList<string> PrRateChoices { get; } =
        ["Graduated (the default)".Translate(), "Full employer, graduated employee".Translate(), "Full rates".Translate()];

    public IReadOnlyList<SgEmployeeChoice<SgPass>> Passes { get; } =
    [
        new(SgPass.EmploymentPass, "Employment Pass".Translate()), new(SgPass.SPass, "S Pass".Translate()),
        new(SgPass.WorkPermit, "Work Permit".Translate()), new(SgPass.Other, "Other".Translate()),
    ];

    /// <summary>In the order of <see cref="SgRace"/>, so the index is the value.</summary>
    public IReadOnlyList<string> Races { get; } = ["Chinese".Translate(), "Malay".Translate(), "Indian".Translate(), "Eurasian".Translate(), "Other".Translate()];

    /// <summary>In the order of <see cref="SgWorkWeek"/>, so the index is the value.</summary>
    public IReadOnlyList<string> WorkWeeks { get; } =
        ["5 days, Monday to Friday".Translate(), "5½ days (Saturday half)".Translate(), "6 days, Monday to Saturday".Translate()];

    /// <summary>Monday to Sunday, the order a Singapore week is read in.</summary>
    public IReadOnlyList<string> RestDays { get; } =
    [
        "Monday".Translate(), "Tuesday".Translate(), "Wednesday".Translate(), "Thursday".Translate(), "Friday".Translate(),
        "Saturday".Translate(), "Sunday".Translate(),
    ];

    [ObservableProperty]
    private string _fullName = string.Empty;

    [ObservableProperty]
    private string _fullNameError = string.Empty;

    [ObservableProperty]
    private int _sexIndex;

    [ObservableProperty]
    private string _sexError = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _dateOfBirth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IdKind))]
    private string _idNumber = string.Empty;

    [ObservableProperty]
    private string _idNumberError = string.Empty;

    /// <summary>What the number is, read from its first letter: NRIC, FIN, Malaysian IC or, for a foreigner, a passport.</summary>
    public string IdKind
    {
        get
        {
            string id = SgIds.Normalize(IdNumber);
            if (id.Length == 0)
                return string.Empty;
            return SgIds.Check(id).Type switch
            {
                SgIdType.Nric => "NRIC".Translate(),
                SgIdType.Fin => "FIN".Translate(),
                SgIdType.MalaysianIc => "Malaysian IC".Translate(),
                _ => IsForeigner ? "Passport".Translate() : string.Empty,
            };
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPermanentResident), nameof(IsForeigner), nameof(IdKind))]
    private int _citizenshipIndex;

    public bool IsPermanentResident => Citizenship == SgCitizenship.PermanentResident;

    public bool IsForeigner => Citizenship == SgCitizenship.Foreigner;

    [ObservableProperty]
    private DateTimeOffset? _prSince;

    [ObservableProperty]
    private int _prRatesIndex;

    [ObservableProperty]
    private string _prLine = string.Empty;

    [ObservableProperty]
    private int _passIndex = -1;

    [ObservableProperty]
    private int _raceIndex;

    [ObservableProperty]
    private bool _muslim;

    [ObservableProperty]
    private string _jobTitle = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _startDate;

    [ObservableProperty]
    private string _startDateError = string.Empty;

    [ObservableProperty]
    private int _workWeekIndex;

    [ObservableProperty]
    private int _restDayIndex = 6;

    [ObservableProperty]
    private bool _workman;

    [ObservableProperty]
    private bool _managerOrExecutive;

    [ObservableProperty]
    private string _part4Line = string.Empty;

    [ObservableProperty]
    private string _street = string.Empty;

    [ObservableProperty]
    private string _postalCode = string.Empty;

    [ObservableProperty]
    private string _postalCodeError = string.Empty;

    [ObservableProperty]
    private string _email = string.Empty;

    [ObservableProperty]
    private string _emailError = string.Empty;

    [ObservableProperty]
    private string _mobile = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<SgEmployeeChoice<string>> _banks = [];

    [ObservableProperty]
    private int _bankIndex = -1;

    [ObservableProperty]
    private string _bankAccount = string.Empty;

    [ObservableProperty]
    private string _unusedLeave = string.Empty;

    [ObservableProperty]
    private string _unusedLeaveError = string.Empty;

    [ObservableProperty]
    private string _leaveHelp = string.Empty;

    private SgCitizenship Citizenship => CitizenshipIndex is >= 0 and <= 2 ? (SgCitizenship)CitizenshipIndex : SgCitizenship.Citizen;

    private SgSex Sex => SexIndex == 1 ? SgSex.Male : SgSex.Female;

    private SgWorkWeek WorkWeek => WorkWeekIndex is >= 0 and <= 2 ? (SgWorkWeek)WorkWeekIndex : SgWorkWeek.FiveDays;

    private DayOfWeek RestDay => (DayOfWeek)((Math.Clamp(RestDayIndex, 0, 6) + 1) % 7);

    private static int DayIndex(DayOfWeek day) => ((int)day + 6) % 7;

    // Before the sex is chosen, the previews say "they" rather than guess.
    private string Pick(string he, string she, string they) => SexIndex switch { 1 => he, 0 => she, _ => they };

    // A new employee's first salary starts the day they start.
    partial void OnStartDateChanged(DateTimeOffset? value)
    {
        if (!_loading && _editing == null && _priorSalaries.Count == 0)
            SalaryFrom = value;
    }

    #endregion

    #region Pay

    /// <summary>A monthly salary, or pay by the hour.</summary>
    public IReadOnlyList<string> PayKinds { get; } = ["A monthly salary".Translate(), "By the hour".Translate()];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHourly), nameof(IsSalaried))]
    private int _payKindIndex;

    public bool IsHourly => PayKindIndex == 1;

    public bool IsSalaried => !IsHourly;

    public ObservableCollection<SgEmployeeSalaryRow> SalaryRows { get; } = [];

    [ObservableProperty]
    private DateTimeOffset? _salaryFrom;

    [ObservableProperty]
    private string _salaryError = string.Empty;

    [ObservableProperty]
    private string _hourlyRate = string.Empty;

    [ObservableProperty]
    private string _usualHours = string.Empty;

    public ObservableCollection<SgEmployeeFigureRow> PayFigures { get; } = [];

    [ObservableProperty]
    private string _payFiguresNote = string.Empty;

    [ObservableProperty]
    private string _earlierSalaries = string.Empty;

    private IReadOnlyList<SgPayItem> Items => SgEarnings.Items(Setup);

    private List<SgEmployeeChoice<string>> MonthlyItems() =>
        Items.Where(i => i.PaidAs == SgPaidAs.MonthlyAmount).Select(i => new SgEmployeeChoice<string>(i.Id, i.Name.Translate())).ToList();

    private List<SgSalaryItem> CurrentItems() =>
        SalaryRows.Where(r => r.IsValid && r.Amount > 0m && r.ItemId.Length > 0)
            .GroupBy(r => r.ItemId, StringComparer.OrdinalIgnoreCase)
            .Select(g => new SgSalaryItem { ItemId = g.Key, MonthlyAmount = g.Sum(r => r.Amount) })
            .ToList();

    private decimal MonthlyGross => CurrentItems().Sum(i => i.MonthlyAmount);

    private decimal HourlyRateValue => SgEmployeeText.AmountOf(HourlyRate);

    private decimal? UsualHoursValue => SgEmployeeText.TryAmount(UsualHours, out decimal hours) && hours > 0m ? hours : null;

    [RelayCommand]
    private void AddItem()
    {
        List<SgEmployeeChoice<string>> choices = MonthlyItems();
        var taken = SalaryRows.Select(r => r.ItemId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string first = choices.FirstOrDefault(c => !taken.Contains(c.Value))?.Value ?? choices.FirstOrDefault()?.Value ?? string.Empty;
        SalaryRows.Add(new SgEmployeeSalaryRow(choices, first, 0m, isPicked: false, Changed));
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

        _priorSalaries.Add(new SgSalary { From = from.Date, Items = CurrentItems() });
        DateTime next = ThisMonth.AddMonths(1);
        SalaryFrom = new DateTimeOffset(next > from.Date ? next : from.Date.AddMonths(1));
        SalaryError = string.Empty;
        Refresh();
    }

    #endregion

    #region CPF and funds

    [ObservableProperty]
    private bool _hasCpf;

    [ObservableProperty]
    private string _cpfLine = string.Empty;

    [ObservableProperty]
    private string _noCpfLine = string.Empty;

    [ObservableProperty]
    private string _cpfNextYearLine = string.Empty;

    [ObservableProperty]
    private string _bonusRoom = string.Empty;

    [ObservableProperty]
    private string _bonusRoomNote = string.Empty;

    public ObservableCollection<SgEmployeeFundRow> FundRows { get; } = [];

    public bool HasFunds => FundRows.Count > 0;

    [ObservableProperty]
    private bool _communityChest;

    [ObservableProperty]
    private string _communityChestAmount = string.Empty;

    [ObservableProperty]
    private string _communityChestNote = string.Empty;

    [ObservableProperty]
    private string _fundsError = string.Empty;

    #endregion

    #region Earlier this year

    [ObservableProperty]
    private string _earlierNote = string.Empty;

    public ObservableCollection<SgEmployeeEarlierMonthRow> EarlierMonths { get; } = [];

    public bool HasEarlierMonths => EarlierMonths.Count > 0;

    [ObservableProperty]
    private string _cpfEmployeeHeader = string.Empty;

    [ObservableProperty]
    private string _fundHeader = string.Empty;

    [ObservableProperty]
    private string _totalOw = string.Empty;

    [ObservableProperty]
    private string _totalAw = string.Empty;

    [ObservableProperty]
    private string _totalCpfEmployee = string.Empty;

    [ObservableProperty]
    private string _totalCpfEmployer = string.Empty;

    [ObservableProperty]
    private string _totalFund = string.Empty;

    public ObservableCollection<SgEmployeeIr8aRow> Ir8aAmounts { get; } = [];

    [ObservableProperty]
    private string _earlierError = string.Empty;

    /// <summary>Adds the month after the last one listed, with its figures to start from, skipping months already run in Argo Books.</summary>
    [RelayCommand]
    private void AddMonth()
    {
        EarlierError = string.Empty;
        DateTime yearStart = new(Today.Year, 1, 1);
        DateTime? started = StartDate?.Date;
        DateTime first = started is { } s && s > yearStart ? new DateTime(s.Year, s.Month, 1) : yearStart;
        SgEmployeeEarlierMonthRow? last = EarlierMonths.LastOrDefault();
        HashSet<DateTime> run = RunMonths();
        HashSet<DateTime> listed = EarlierMonths.Select(m => m.Month).ToHashSet();

        DateTime month = last != null ? last.Month.AddMonths(1) : first;
        while (month <= ThisMonth && (run.Contains(month) || listed.Contains(month)))
            month = month.AddMonths(1);

        if (month > ThisMonth)
        {
            EarlierError = "Every month up to {0} is already here or run in Argo Books.".TranslateFormat(SgEmployeeText.MonthYear(ThisMonth));
            return;
        }

        SgEarlierMonth? start = last?.ToSaved(0m);
        var row = new SgEmployeeEarlierMonthRow(month, start, Changed);
        int index = EarlierMonths.TakeWhile(m => m.Month < month).Count();
        EarlierMonths.Insert(index, row);
        OnPropertyChanged(nameof(HasEarlierMonths));
        Refresh();
    }

    /// <summary>The wage months this year that a standing Argo Books run already paid the employee for.</summary>
    private HashSet<DateTime> RunMonths()
    {
        if (_editing is not { } employee || Data is not { } data)
            return [];
        return data.PayRuns
            .Where(r => SgPayrollService.Stands(r) && r.Lines.Any(l => l.EmployeeId == employee.Id && l.Sg != null))
            .Select(SgPayrollService.WageMonthOf)
            .Where(m => m.Year == Today.Year)
            .ToHashSet();
    }

    #endregion

    #region Loading

    private void Load(Employee? e)
    {
        _loading = true;
        try
        {
            SgPayrollSetup setup = Setup;
            SgEmployee sg = e?.Sg ?? new SgEmployee { WorkWeek = setup.WorkWeek, RestDay = setup.RestDay };

            FullName = e?.Name.Trim() ?? string.Empty;
            // Someone new starts with no sex picked, so the IR8A never carries one nobody chose.
            SexIndex = e?.Sg != null ? (int)sg.Sex : -1;
            DateOfBirth = Offset(sg.DateOfBirth);
            IdNumber = sg.IdNumber;
            CitizenshipIndex = (int)sg.Citizenship;
            PrSince = Offset(sg.PrSince);
            PrRatesIndex = (int)sg.PrRates;
            PassIndex = Passes.ToList().FindIndex(p => p.Value == sg.Pass);
            RaceIndex = (int)sg.Race;
            Muslim = sg.Muslim;
            JobTitle = sg.JobTitle;
            StartDate = Offset(e?.StartDate);
            WorkWeekIndex = (int)sg.WorkWeek;
            RestDayIndex = DayIndex(sg.RestDay);
            Workman = sg.Workman;
            ManagerOrExecutive = sg.ManagerOrExecutive;
            Street = e?.Address.Street ?? string.Empty;
            PostalCode = e?.Address.ZipCode ?? string.Empty;
            Email = sg.Email;
            Mobile = sg.Mobile;
            LoadBanks(sg.BankName);
            BankAccount = sg.BankAccountNumber;
            UnusedLeave = sg.UnusedLeaveDays == 0m ? string.Empty : SgEmployeeText.Count(sg.UnusedLeaveDays);

            bool hourly = e?.PayType == PayType.Hourly;
            PayKindIndex = hourly ? 1 : 0;
            HourlyRate = hourly ? SgEmployeeText.Typed(e!.PayRate) : string.Empty;
            UsualHours = hourly && e!.StandardHoursPerWeek is { } usual ? SgEmployeeText.Count(usual) : string.Empty;
            List<SgSalary> salaries = sg.Salaries.OrderBy(s => s.From).ToList();
            SgSalary? current = salaries.LastOrDefault();
            _priorSalaries = salaries.Take(Math.Max(0, salaries.Count - 1)).Select(Clone).ToList();
            SalaryFrom = current != null ? new DateTimeOffset(current.From) : StartDate;
            LoadSalaryRows(current);

            _savedFunds = sg.Funds.Where(f => f.Fund != SgFund.CommunityChest).Select(Clone).ToList();
            FundRows.Clear();
            SgFundChoice? chest = sg.Funds.FirstOrDefault(f => f.Fund == SgFund.CommunityChest && f.Mode == SgFundMode.Fixed);
            CommunityChest = chest != null;
            CommunityChestAmount = SgEmployeeText.Typed(chest?.FixedAmount ?? 0m);

            LoadEarlier(sg);
            ClearErrors();
        }
        finally
        {
            _loading = false;
        }

        Refresh();
    }

    private void LoadBanks(string saved)
    {
        List<SgEmployeeChoice<string>> banks = [.. CommonBanks.Select(b => new SgEmployeeChoice<string>(b.Name, b.Label))];
        banks.Add(new SgEmployeeChoice<string>(OtherBanks, "Others".Translate()));
        string name = saved.Trim();

        // A bank saved from the rest of IRAS's list stays on the list under its own name, so saving keeps it.
        if (name.Length > 0 && !banks.Any(b => string.Equals(b.Value, name, StringComparison.OrdinalIgnoreCase)))
            banks.Insert(banks.Count - 1, new SgEmployeeChoice<string>(name, name));
        Banks = banks;
        BankIndex = name.Length == 0 ? -1 : banks.FindIndex(b => string.Equals(b.Value, name, StringComparison.OrdinalIgnoreCase));
    }

    private void LoadSalaryRows(SgSalary? current)
    {
        SalaryRows.Clear();
        List<SgEmployeeChoice<string>> choices = MonthlyItems();
        List<SgSalaryItem> parts = current?.Items ?? [];
        if (parts.Count == 0)
            parts = choices.Where(c => c.Value == "basic").Select(c => new SgSalaryItem { ItemId = c.Value }).ToList();

        // An item the setup no longer pays monthly stays on the salary under its own name, so saving keeps it.
        foreach (SgSalaryItem part in parts.OrderBy(p => Order(p.ItemId)))
        {
            List<SgEmployeeChoice<string>> rowChoices = choices.Any(c => string.Equals(c.Value, part.ItemId, StringComparison.OrdinalIgnoreCase))
                ? choices
                : [.. choices, new SgEmployeeChoice<string>(part.ItemId, Items.FirstOrDefault(i => i.Id == part.ItemId)?.Name ?? part.ItemId)];
            SalaryRows.Add(new SgEmployeeSalaryRow(rowChoices, part.ItemId, part.MonthlyAmount, isPicked: true, Changed));
        }
    }

    private int Order(string id)
    {
        int index = Items.ToList().FindIndex(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? int.MaxValue : index;
    }

    private void LoadEarlier(SgEmployee sg)
    {
        int year = Today.Year;
        EarlierMonths.Clear();
        foreach (SgEarlierMonth month in sg.EarlierMonths.Where(m => m.Month.Year == year).OrderBy(m => m.Month))
            EarlierMonths.Add(new SgEmployeeEarlierMonthRow(month.Month, month, Changed));
        OnPropertyChanged(nameof(HasEarlierMonths));

        SgEarlierIr8a saved = sg.EarlierIr8a.FirstOrDefault(r => r.Year == year) ?? new SgEarlierIr8a { Year = year };
        Ir8aAmounts.Clear();
        Ir8aAmounts.Add(new SgEmployeeIr8aRow("salary", "a) Salary".Translate(), saved.Salary, Changed));
        Ir8aAmounts.Add(new SgEmployeeIr8aRow("bonus", "b) Bonus".Translate(), saved.Bonus, Changed));
        Ir8aAmounts.Add(new SgEmployeeIr8aRow("directorFees", "c) Director's fees".Translate(), saved.DirectorFees, Changed));
        Ir8aAmounts.Add(new SgEmployeeIr8aRow("allowances", "d1) Allowances".Translate(), saved.Allowances, Changed));
        Ir8aAmounts.Add(new SgEmployeeIr8aRow("commission", "d2) Commission".Translate(), saved.Commission, Changed));
        Ir8aAmounts.Add(new SgEmployeeIr8aRow("lumpSum", "d3) Lump sum".Translate(), saved.LumpSum, Changed));
    }

    private void ClearErrors()
    {
        FullNameError = SexError = IdNumberError = StartDateError = PostalCodeError = EmailError = UnusedLeaveError = string.Empty;
        SalaryError = FundsError = EarlierError = string.Empty;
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
            RefreshFundRows();
            Employee draft = Draft();
            SgEmployee sg = draft.Sg!;
            RefreshEarlierTotals(sg);
            SgPayrollRateTable? rates = Rates;
            CompanyData? data = Data;
            if (rates == null || data == null)
                return;

            MonthlyPay pay = PayFor(draft, rates);
            RefreshDetails(draft, sg, rates, pay);
            RefreshPay(sg, rates, pay);
            RefreshCpf(data, draft, sg, rates, pay);
            RefreshFundAmounts(data, draft, sg, rates, pay);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.SgEmployeeFigures");
        }
        finally
        {
            _refreshing = false;
        }
    }

    /// <summary>A usual month's pay from the form: the salary in force, or the hourly rate over the usual hours.</summary>
    private sealed record MonthlyPay(decimal Basic, decimal GrossRate, decimal Gross, decimal Ow, decimal Aw, decimal HourlyBasic, decimal DailyBasic, decimal Hours);

    private MonthlyPay PayFor(Employee draft, SgPayrollRateTable rates)
    {
        SgEmploymentActRates ea = rates.EmploymentAct;
        SgWorkWeek week = WorkWeek;
        if (IsHourly)
        {
            decimal rate = HourlyRateValue;
            decimal hours = draft.StandardHoursPerWeek ?? ea.HoursPerWeek;
            decimal month = Cents(rate * hours * WeeksInYear / 12m);
            decimal daily = Cents(rate * hours / SgWorkCalendar.DaysAWeek(week));
            return new MonthlyPay(month, month, month, month, 0m, rate, daily, hours);
        }

        IReadOnlyList<SgPayItem> items = Items;
        List<SgSalaryItem> current = CurrentItems();
        decimal Sum(Func<SgPayItem, bool> counts) =>
            current.Where(i => items.FirstOrDefault(p => string.Equals(p.Id, i.ItemId, StringComparison.OrdinalIgnoreCase)) is { } item && counts(item))
                .Sum(i => i.MonthlyAmount);

        decimal basic = Sum(i => i.Role == SgItemRole.Basic);
        return new MonthlyPay(basic, Sum(i => i.InGrossRate), current.Sum(i => i.MonthlyAmount), Sum(i => i.Cpf == SgCpfWage.Ordinary),
            Sum(i => i.Cpf == SgCpfWage.Additional), SgEmploymentAct.HourlyBasic(ea, basic, Workman), SgEmploymentAct.DailyRate(basic, week), 0m);
    }

    private void RefreshDetails(Employee draft, SgEmployee sg, SgPayrollRateTable rates, MonthlyPay pay)
    {
        PrLine = IsPermanentResident ? PrText(sg) : string.Empty;

        SgEmploymentActRates ea = rates.EmploymentAct;
        // Part-time staff paid by the hour are covered by Part 4 unless they manage, as in the pay run.
        Part4Line = (IsHourly ? !ManagerOrExecutive : SgEmploymentAct.CoveredByPart4(ea, Workman, ManagerOrExecutive, pay.Basic))
            ? Pick("Part 4 of the Employment Act covers him: overtime, rest day and public holiday pay rules apply.".Translate(),
                "Part 4 of the Employment Act covers her: overtime, rest day and public holiday pay rules apply.".Translate(),
                "Part 4 of the Employment Act covers them: overtime, rest day and public holiday pay rules apply.".Translate())
            : ManagerOrExecutive
                ? Pick("Part 4 doesn't cover him: he's a manager or executive.".Translate(), "Part 4 doesn't cover her: she's a manager or executive.".Translate(),
                    "Part 4 doesn't cover them: they're a manager or executive.".Translate())
                : Workman
                    ? Pick("Part 4 doesn't cover him: a workman earning over {0}.", "Part 4 doesn't cover her: a workman earning over {0}.",
                            "Part 4 doesn't cover them: a workman earning over {0}.")
                        .TranslateFormat(SgEmployeeText.WholeDollars(ea.WorkmanBasicLimit))
                    : Pick("Part 4 doesn't cover him: a non-workman earning over {0}.", "Part 4 doesn't cover her: a non-workman earning over {0}.",
                            "Part 4 doesn't cover them: a non-workman earning over {0}.")
                        .TranslateFormat(SgEmployeeText.WholeDollars(ea.NonWorkmanBasicLimit));

        LeaveHelp = draft.StartDate is { } started && started <= Today && ea.AnnualLeaveDays.Count > 0
            ? LeaveText(started, ea)
            : string.Empty;
    }

    private string PrText(SgEmployee sg)
    {
        if (sg.PrSince is not { } since)
            return "Enter the date permanent residence was granted. CPF goes by the year of permanent residence.".Translate();
        if (ThisMonth < new DateTime(since.Year, since.Month, 1))
            return "CPF starts in {0}, the month permanent residence starts.".TranslateFormat(SgEmployeeText.MonthYear(since));

        int year = SgCpfTables.PrYear(since, ThisMonth);
        if (year >= 3)
            return "Full CPF rates since {0}.".TranslateFormat(SgEmployeeText.LongDate(YearEnd(since, 2).AddDays(1)));

        DateTime end = YearEnd(since, year);
        string first = year == 1
            ? "1st year as a permanent resident until {0}.".TranslateFormat(SgEmployeeText.LongDate(end))
            : "2nd year as a permanent resident until {0}.".TranslateFormat(SgEmployeeText.LongDate(end));
        string next = sg.PrRates == SgPrRates.Full
            ? "Full CPF rates apply by joint application.".Translate()
            : year == 1
                ? "Higher CPF rates from {0}.".TranslateFormat(SgEmployeeText.LongDate(end.AddDays(1)))
                : "Full CPF rates from {0}.".TranslateFormat(SgEmployeeText.LongDate(end.AddDays(1)));
        return first + " " + next;
    }

    /// <summary>The last day of a permanent resident's year: the end of the month of that anniversary.</summary>
    private static DateTime YearEnd(DateTime prSince, int year)
    {
        DateTime anniversary = prSince.AddYears(year);
        return new DateTime(anniversary.Year, anniversary.Month, 1).AddMonths(1).AddDays(-1);
    }

    private string LeaveText(DateTime started, SgEmploymentActRates ea)
    {
        int days = SgEmploymentAct.AnnualLeaveDays(ea, started, Today);
        int completed = Today.Year - started.Year - (started.Date.AddYears(Today.Year - started.Year) > Today ? 1 : 0);
        int serviceYear = completed + 1;
        string ordinal = SgEmployeeText.Ordinal(Math.Min(serviceYear, ea.AnnualLeaveDays.Count));
        return serviceYear < ea.AnnualLeaveDays.Count
            ? Pick("{0} days a year in his {1} year of service", "{0} days a year in her {1} year of service", "{0} days a year in their {1} year of service")
                .TranslateFormat(days, ordinal)
            : Pick("{0} days a year from his {1} year of service", "{0} days a year from her {1} year of service", "{0} days a year from their {1} year of service")
                .TranslateFormat(days, ordinal);
    }

    private void RefreshPay(SgEmployee sg, SgPayrollRateTable rates, MonthlyPay pay)
    {
        decimal employerCpf = SgCpfTables.RateFor(rates.Cpf, sg, ThisMonth) is { } rate
            ? SgCpf.Contribution(rates.Cpf, rate, pay.Ow, pay.Aw, pay.Aw).Employer
            : 0m;
        decimal sdl = SgSdl.ForEmployee(rates.Sdl, pay.Ow + pay.Aw);

        PayFigures.Clear();
        if (IsHourly)
        {
            PayFigures.Add(new SgEmployeeFigureRow("Hourly basic (overtime)".Translate(), SgEmployeeText.Amount(pay.HourlyBasic)));
            PayFigures.Add(new SgEmployeeFigureRow("Daily basic (rest day and holiday work)".Translate(), SgEmployeeText.Amount(pay.DailyBasic)));
            PayFigures.Add(new SgEmployeeFigureRow("A usual month".Translate(), SgEmployeeText.Amount(pay.Gross)));
            PayFiguresNote = "A usual month is {0} hours a week for 52 weeks, shared over 12 months.".TranslateFormat(SgEmployeeText.Count(pay.Hours));
        }
        else
        {
            PayFigures.Add(new SgEmployeeFigureRow("Gross rate (leave, notice and holidays)".Translate(), SgEmployeeText.Amount(pay.GrossRate)));
            PayFigures.Add(new SgEmployeeFigureRow("Hourly basic (overtime)".Translate(), SgEmployeeText.Amount(pay.HourlyBasic)));
            PayFigures.Add(new SgEmployeeFigureRow("Daily basic (rest day and holiday work)".Translate(), SgEmployeeText.Amount(pay.DailyBasic)));
            PayFiguresNote = string.Empty;
        }

        PayFigures.Add(new SgEmployeeFigureRow("Your CPF".Translate(), SgEmployeeText.Amount(employerCpf)));
        PayFigures.Add(new SgEmployeeFigureRow("SDL".Translate(), SgEmployeeText.Amount(sdl)));
        PayFigures.Add(new SgEmployeeFigureRow("Cost a month".Translate(), SgEmployeeText.Amount(pay.Gross + employerCpf + sdl), IsTotal: true));

        EarlierSalaries = _priorSalaries.Count == 0
            ? "Earlier salaries: none".Translate()
            : "Earlier salaries: {0}".TranslateFormat(string.Join("; ", _priorSalaries.OrderBy(s => s.From)
                .Select(s => "{0} {1} a month".TranslateFormat(SgEmployeeText.Date(s.From), SgEmployeeText.Dollars(s.Items.Sum(i => i.MonthlyAmount))))));
    }

    private void RefreshCpf(CompanyData data, Employee draft, SgEmployee sg, SgPayrollRateTable rates, MonthlyPay pay)
    {
        SgCpfRates cpf = rates.Cpf;
        SgCpfRate? rate = SgCpfTables.RateFor(cpf, sg, ThisMonth);
        HasCpf = rate != null;
        CpfNextYearLine = string.Empty;
        if (rate == null)
        {
            CpfLine = BonusRoom = BonusRoomNote = string.Empty;
            NoCpfLine = sg.Citizenship == SgCitizenship.Foreigner
                ? "No CPF for foreigners.".Translate()
                : sg.DateOfBirth == null
                    ? "Enter the date of birth on the Details tab. CPF goes by age.".Translate()
                    : PrText(sg);
            return;
        }

        NoCpfLine = string.Empty;
        string table = TableText(rate.TableId, sg);
        string band = BandText(rate.Band);
        string you = SgEmployeeText.Percent(rate.Employer), them = SgEmployeeText.Percent(rate.Employee);
        int age = SgCpfTables.AgeAbove(sg.DateOfBirth!.Value, ThisMonth);
        if (age > 0)
        {
            DateTime birthday = sg.DateOfBirth.Value.AddYears(age);
            DateTime from = new DateTime(birthday.Year, birthday.Month, 1).AddMonths(1);
            CpfLine = Pick("{0}, {1} from {2}: {3} from you, {4} from him.", "{0}, {1} from {2}: {3} from you, {4} from her.",
                              "{0}, {1} from {2}: {3} from you, {4} from them.")
                          .TranslateFormat(table, band, SgEmployeeText.LongDate(from), you, them)
                      + " " + Pick("His {0}th birthday was {1}.", "Her {0}th birthday was {1}.", "Their {0}th birthday was {1}.")
                          .TranslateFormat(age, SgEmployeeText.LongDate(birthday));
        }
        else
        {
            CpfLine = Pick("{0}, {1}: {2} from you, {3} from him.", "{0}, {1}: {2} from you, {3} from her.", "{0}, {1}: {2} from you, {3} from them.")
                .TranslateFormat(table, band, you, them);
        }

        var january = new DateTime(Today.Year + 1, 1, 1);
        if (_rates.GetForDate(january) is { } next && next.EditionId != rates.EditionId
            && SgCpfTables.RateFor(next.Cpf, sg, january) is { } later && later.TableId == rate.TableId && later.Band == rate.Band
            && (later.Employer != rate.Employer || later.Employee != rate.Employee))
        {
            string text = later.Employer + later.Employee >= rate.Employer + rate.Employee
                ? Pick("From January {0} the rates for his age go up to {1} and {2}.", "From January {0} the rates for her age go up to {1} and {2}.",
                    "From January {0} the rates for their age go up to {1} and {2}.")
                : Pick("From January {0} the rates for his age go down to {1} and {2}.", "From January {0} the rates for her age go down to {1} and {2}.",
                    "From January {0} the rates for their age go down to {1} and {2}.");
            CpfNextYearLine = text.TranslateFormat(january.Year, SgEmployeeText.Percent(later.Employer), SgEmployeeText.Percent(later.Employee));
        }

        (decimal ow, decimal expected, decimal aw) = CeilingUsed(data, draft, sg, cpf, pay);
        BonusRoom = SgEmployeeText.Dollars(Math.Max(0m, cpf.AnnualCeiling - ow - expected - aw));
        BonusRoomNote = expected == 0m
            ? "Worked out as {0} less {1} of ordinary wages and {2} of bonuses that already had CPF.".TranslateFormat(
                SgEmployeeText.WholeDollars(cpf.AnnualCeiling), SgEmployeeText.Dollars(ow), SgEmployeeText.Dollars(aw))
            : "Worked out as {0} less {1} of ordinary wages so far, {2} expected for the rest of the year and {3} of bonuses that already had CPF.".TranslateFormat(
                SgEmployeeText.WholeDollars(cpf.AnnualCeiling), SgEmployeeText.Dollars(ow), SgEmployeeText.Dollars(expected), SgEmployeeText.Dollars(aw));
    }

    /// <summary>This year's ordinary wages subject to CPF so far, those still to come at the usual pay, and the additional wages that already had CPF.</summary>
    private (decimal Ow, decimal Expected, decimal Aw) CeilingUsed(CompanyData data, Employee draft, SgEmployee sg, SgCpfRates cpf, MonthlyPay pay)
    {
        int year = Today.Year;
        List<SgPayLine> recorded = [.. data.PayRuns
            .Where(r => SgPayrollService.Stands(r) && SgPayrollService.WageMonthOf(r).Year == year)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == draft.Id && l.Sg is { CpfTable: not null }).Select(l => l.Sg!))];
        HashSet<int> runMonths = recorded.Select(l => l.WageMonth.Month).ToHashSet();
        var counted = new HashSet<int>(runMonths);
        decimal ow = recorded.Sum(l => l.OwSubject), aw = recorded.Sum(l => l.AwSubject), allAw = recorded.Sum(l => l.Aw);

        // A typed month says nothing of how much of its bonus had CPF, so it is what CPF's estimate allowed at the time, as the pay run counts it.
        foreach (SgEarlierMonth typed in sg.EarlierMonths.Where(m => m.Month.Year == year && !runMonths.Contains(m.Month.Month)).OrderBy(m => m.Month))
        {
            DateTime month = new(year, typed.Month.Month, 1);
            if (SgCpfTables.RateFor(cpf, sg, month) == null)
                continue;
            decimal owSubject = Math.Min(typed.Ow, cpf.OwCeiling);
            decimal awSubject = Math.Min(typed.Aw, SgAwCeiling.Estimate(cpf, ow, typed.Ow, MonthsLeft(draft, month), aw));
            ow += owSubject;
            aw += awSubject;
            allAw += typed.Aw;
            counted.Add(month.Month);
        }

        // Once December's recompute has topped up the earlier bonuses, they had CPF up to the ceiling the year's actual wages leave.
        if (recorded.Any(l => l.AwTopUp.Count > 0))
            aw = Math.Max(aw, Math.Min(allAw, Math.Max(0m, cpf.AnnualCeiling - ow)));

        // Months of the year employed but neither run nor typed are counted at the usual pay, as CPF's estimate counts the months to come.
        int firstMonth = draft.StartDate is { } started && started.Year >= year ? (started.Year == year ? started.Month : 13) : 1;
        int lastMonth = SgEarnings.LastDay(draft) is { } leaves && leaves.Year <= year ? (leaves.Year == year ? leaves.Month : 0) : 12;
        int ahead = Enumerable.Range(1, 12).Count(m => m >= firstMonth && m <= lastMonth && !counted.Contains(m));
        return (ow, ahead * Math.Min(pay.Ow, cpf.OwCeiling), aw);
    }

    private static int MonthsLeft(Employee employee, DateTime month) => SgEarnings.LastDay(employee) switch
    {
        { } last when last.Year == month.Year => Math.Max(1, last.Month - month.Month + 1),
        { } last when last.Year < month.Year => 1,
        _ => 13 - month.Month,
    };

    private string TableText(string tableId, SgEmployee sg) => tableId switch
    {
        "1" when sg.Citizenship == SgCitizenship.Citizen => "Table 1 (citizen)".Translate(),
        "1" when sg.PrRates == SgPrRates.Full && sg.PrSince is { } since && SgCpfTables.PrYear(since, ThisMonth) < 3 =>
            "Table 1 (permanent resident, full rates)".Translate(),
        "1" => "Table 1 (permanent resident from the 3rd year)".Translate(),
        "2" => "Table 2 (1st-year permanent resident, graduated rates)".Translate(),
        "3" => "Table 3 (2nd-year permanent resident, graduated rates)".Translate(),
        "4" => "Table 4 (1st-year permanent resident, full employer rates)".Translate(),
        "5" => "Table 5 (2nd-year permanent resident, full employer rates)".Translate(),
        _ => "Table {0}".TranslateFormat(tableId),
    };

    // The edition names a band as a heading ("Above 60 to 65"); inside a sentence it follows a comma, so it starts in lower case.
    private static string BandText(string band) =>
        (band.StartsWith("Above ", StringComparison.Ordinal) ? "above " + band["Above ".Length..] : band).Translate();

    /// <summary>Keeps one row per fund the employee falls under, with what was chosen for it, as the details that decide the funds change.</summary>
    private void RefreshFundRows()
    {
        var probe = new SgEmployee { Citizenship = Citizenship, Race = (SgRace)Math.Clamp(RaceIndex, 0, 4), Muslim = Muslim, Pass = IsForeigner ? Pass : SgPass.None };
        List<SgFund> funds = SgFunds.Applies(probe).Where(f => f != SgFund.CommunityChest).ToList();
        if (funds.SequenceEqual(FundRows.Select(r => r.Fund)))
            return;

        Dictionary<SgFund, SgEmployeeFundRow> kept = FundRows.ToDictionary(r => r.Fund);
        FundRows.Clear();
        foreach (SgFund fund in funds)
            FundRows.Add(kept.GetValueOrDefault(fund) ?? new SgEmployeeFundRow(fund, _savedFunds.FirstOrDefault(f => f.Fund == fund), Changed));
        OnPropertyChanged(nameof(HasFunds));
    }

    private void RefreshFundAmounts(CompanyData data, Employee draft, SgEmployee sg, SgPayrollRateTable rates, MonthlyPay pay)
    {
        CommunityChestNote = Setup.CommunityChest ? string.Empty : "Community Chest is off in payroll setup, so none is taken.".Translate();

        // The month's own wages decide the band once it is run; before that, the usual month does.
        List<SgPayLine> paid = [.. data.PayRuns
            .Where(r => SgPayrollService.Stands(r) && SgPayrollService.WageMonthOf(r) == ThisMonth)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == draft.Id && l.Sg != null).Select(l => l.Sg!))];
        decimal wages = paid.Count > 0 ? paid.Sum(l => l.Ow + l.Aw) : pay.Ow + pay.Aw;

        IReadOnlyList<SgFundAmount> amounts;
        try
        {
            amounts = SgFunds.For(rates.Funds, sg, wages);
        }
        catch (SgPayrollNotSupportedException)
        {
            amounts = [];
        }

        foreach (SgEmployeeFundRow row in FundRows)
        {
            SgFundAmount? amount = amounts.FirstOrDefault(a => a.Fund == row.Fund);
            string dollars = SgEmployeeText.Dollars(amount?.Amount ?? 0m);
            row.ThisMonth = amount?.AgencyId switch
            {
                SgAgencies.Muis => "{0} this month, paid to MUIS".TranslateFormat(dollars),
                SgAgencies.Sinda => "{0} this month, paid to SINDA".TranslateFormat(dollars),
                _ => "{0} this month".TranslateFormat(dollars),
            };
        }
    }

    private void RefreshEarlierTotals(SgEmployee sg)
    {
        CpfEmployeeHeader = Pick("CPF, his".Translate(), "CPF, hers".Translate(), "CPF, theirs".Translate());
        List<SgFund> funds = SgFunds.Applies(sg).Where(f => f != SgFund.CommunityChest).ToList();
        FundHeader = funds.Count == 1
            ? funds[0] switch
            {
                SgFund.Cdac => SgPayrollEngine.CdacName,
                SgFund.Ecf => SgPayrollEngine.EcfName,
                SgFund.Mbmf => SgPayrollEngine.MbmfName,
                _ => SgPayrollEngine.SindaName,
            }
            : "Funds".Translate();

        TotalOw = SgEmployeeText.Amount(EarlierMonths.Sum(m => m.OwAmount));
        TotalAw = SgEmployeeText.Amount(EarlierMonths.Sum(m => m.AwAmount));
        TotalCpfEmployee = SgEmployeeText.Cpf(EarlierMonths.Sum(m => m.CpfEmployeeAmount));
        TotalCpfEmployer = SgEmployeeText.Cpf(EarlierMonths.Sum(m => m.CpfEmployerAmount));
        TotalFund = SgEmployeeText.Amount(EarlierMonths.Sum(m => m.FundAmount));

        DateTime yearStart = new(Today.Year, 1, 1);
        EarlierNote = StartDate?.Date is { } started && started > yearStart && started.Year == Today.Year
            ? "{0} joined on {1}. Add the months you paid before using Argo Books.".TranslateFormat(
                FullName.Trim().Length > 0 ? FullName.Trim() : "This employee".Translate(), SgEmployeeText.LongDate(started))
            : "Add each month of {0} you paid before using Argo Books.".TranslateFormat(Today.Year);
    }

    #endregion

    #region Saving

    private SgPass Pass => PassIndex >= 0 && PassIndex < Passes.Count ? Passes[PassIndex].Value : SgPass.None;

    /// <summary>The employee as the form describes them, on the same id, for the working-out between saves.</summary>
    private Employee Draft()
    {
        SgEmployee sg = BuildSg(_editing?.Sg is { } saved ? CloneSg(saved) : new SgEmployee());
        return new Employee
        {
            Id = _editing?.Id ?? "sg-draft",
            Name = FullName.Trim(),
            PayType = IsHourly ? PayType.Hourly : PayType.Salary,
            PayFrequency = PayFrequency.Monthly,
            PayRate = IsHourly ? HourlyRateValue : MonthlyGross * 12m,
            StandardHoursPerWeek = IsHourly ? UsualHoursValue : null,
            StartDate = StartDate?.Date,
            EndDate = _editing?.EndDate,
            Sg = sg,
        };
    }

    /// <summary>Writes the form onto the Singapore details, keeping what the window doesn't show, such as other years and the leaving.</summary>
    private SgEmployee BuildSg(SgEmployee sg)
    {
        string id = SgIds.Normalize(IdNumber);
        sg.IdNumber = id;
        if (id.Length > 0)
            sg.IdType = SgIds.Check(id).Type ?? SgIdType.Passport;
        sg.Citizenship = Citizenship;
        sg.PrSince = IsPermanentResident ? PrSince?.Date : null;
        sg.PrRates = IsPermanentResident && PrRatesIndex is >= 0 and <= 2 ? (SgPrRates)PrRatesIndex : SgPrRates.Graduated;
        sg.Pass = IsForeigner ? Pass : SgPass.None;
        sg.DateOfBirth = DateOfBirth?.Date;
        sg.Sex = Sex;
        sg.Race = (SgRace)Math.Clamp(RaceIndex, 0, 4);
        sg.Muslim = Muslim;
        sg.JobTitle = JobTitle.Trim();
        sg.Workman = Workman;
        sg.ManagerOrExecutive = ManagerOrExecutive;
        sg.WorkWeek = WorkWeek;
        sg.RestDay = RestDay;
        sg.Email = Email.Trim();
        sg.Mobile = Mobile.Trim();
        sg.BankName = BankIndex >= 0 && BankIndex < Banks.Count ? Banks[BankIndex].Value : string.Empty;
        sg.BankAccountNumber = BankAccount.Trim();
        sg.UnusedLeaveDays = SgEmployeeText.TryAmount(UnusedLeave, out decimal leave) && leave > 0m ? leave : 0m;

        // An hourly employee is paid from the rate, so the salaries on record stay as they were.
        if (IsSalaried)
        {
            List<SgSalary> salaries = _priorSalaries.Select(Clone).ToList();
            List<SgSalaryItem> current = CurrentItems();
            if (current.Count > 0)
                salaries.Add(new SgSalary { From = SalaryFrom?.Date ?? StartDate?.Date ?? Today, Items = current });
            sg.Salaries = salaries.OrderBy(s => s.From).ToList();
        }

        List<SgFundChoice> funds = [.. FundRows.Select(r => r.ToSaved()).OfType<SgFundChoice>()];
        if (CommunityChest)
            funds.Add(new SgFundChoice { Fund = SgFund.CommunityChest, Mode = SgFundMode.Fixed, FixedAmount = SgEmployeeText.AmountOf(CommunityChestAmount) });
        sg.Funds = funds;

        int year = Today.Year;
        sg.EarlierMonths =
        [
            .. sg.EarlierMonths.Where(m => m.Month.Year != year),
            .. EarlierMonths.Where(m => !m.IsEmpty).Select(m => m.ToSaved(MendakiOf(sg, m))),
        ];
        sg.EarlierMonths = sg.EarlierMonths.OrderBy(m => m.Month).ToList();

        // With no IR8A amounts typed, the IR8A reports the months' ordinary wages as salary and their additional wages as bonus.
        sg.EarlierIr8a.RemoveAll(r => r.Year == year);
        if (Ir8aAmounts.Any(a => a.Value != 0m))
        {
            sg.EarlierIr8a.Add(new SgEarlierIr8a
            {
                Year = year, Salary = Ir8a("salary"), Bonus = Ir8a("bonus"), DirectorFees = Ir8a("directorFees"), Allowances = Ir8a("allowances"),
                Commission = Ir8a("commission"), LumpSum = Ir8a("lumpSum"),
            });
        }

        return sg;
    }

    private decimal Ir8a(string key) => Ir8aAmounts.FirstOrDefault(a => a.Key == key)?.Value ?? 0m;

    /// <summary>The Mendaki part of a typed month's MBMF: the table's split for the month's wages, else the employee's fixed parts, else none.</summary>
    private decimal MendakiOf(SgEmployee sg, SgEmployeeEarlierMonthRow month)
    {
        decimal fund = month.FundAmount;
        if (!sg.Muslim || fund <= 0m)
            return 0m;

        decimal wages = month.OwAmount + month.AwAmount;
        SgFundBand? band = (_rates.IsLoaded ? _rates.GetForDate(month.Month) ?? Rates : null)?.Funds.Tables
            .FirstOrDefault(t => t.Fund == SgFund.Mbmf)?.Bands.FirstOrDefault(b => b.UpTo is not { } upTo || wages <= upTo);
        if (band != null && band.Amount == fund)
            return band.Mendaki ?? 0m;
        SgMbmfParts? parts = FundRows.FirstOrDefault(r => r.Fund == SgFund.Mbmf)?.ToSaved()?.MbmfParts;
        return parts != null && parts.Total == fund ? parts.Mendaki : 0m;
    }

    private string IdProblem()
    {
        string id = SgIds.Normalize(IdNumber);
        if (id.Length == 0)
            return string.Empty;

        SgIdCheck check = SgIds.Check(id);
        bool local = !IsForeigner;
        if (check.Type == SgIdType.Nric || (local && check.Type != SgIdType.Nric))
        {
            if (check.Type != SgIdType.Nric || !check.Shape)
                return "An NRIC is S or T, 7 digits and a letter, like S1234567D.".Translate();
            return check.CheckLetter == false ? "The last letter of this NRIC doesn't match its digits. Check it against the card.".Translate() : string.Empty;
        }

        if (check.Type == SgIdType.Fin)
        {
            if (!check.Shape)
                return "A FIN is F, G or M, 7 digits and a letter.".Translate();
            return check.CheckLetter == false ? "The last letter of this FIN doesn't match its digits. Check it against the card.".Translate() : string.Empty;
        }

        return string.Empty;
    }

    private bool Validate()
    {
        ClearErrors();
        string amountsMessage = "Enter amounts as numbers, like 4,000.00.".Translate();
        FullNameError = string.IsNullOrWhiteSpace(FullName) ? "Enter the full name as on the NRIC or work pass.".Translate() : string.Empty;
        SexError = SexIndex is 0 or 1 ? string.Empty : "Choose their sex.".Translate();
        IdNumberError = IdProblem();
        StartDateError = StartDate == null ? "Enter the date they joined.".Translate() : string.Empty;
        PostalCodeError = PostalCode.Trim().Length > 0 && !SgIds.IsPostalCode(PostalCode) ? "A postal code is 6 digits, like 199463.".Translate() : string.Empty;
        EmailError = Email.Trim().Length > 0 && !DataValidator.IsValidEmail(Email.Trim()) ? "Please enter a valid email address.".Translate() : string.Empty;
        UnusedLeaveError = !SgEmployeeText.IsAmount(UnusedLeave) ? "Enter a number of days.".Translate() : string.Empty;

        if (IsHourly)
        {
            SalaryError = !SgEmployeeText.IsAmount(HourlyRate) || HourlyRateValue <= 0m
                ? "Enter the hourly rate, like 12.50.".Translate()
                : UsualHours.Trim().Length > 0 && UsualHoursValue is not (> 0m and <= 168m)
                    ? "Enter the usual hours a week, like 22.".Translate()
                    : string.Empty;
        }
        else
        {
            DateTime? latest = _priorSalaries.Count > 0 ? _priorSalaries.Max(s => s.From) : null;
            SalaryError = SalaryRows.Any(r => !r.IsValid)
                ? amountsMessage
                : MonthlyGross <= 0m
                    ? "Enter their monthly salary.".Translate()
                    : SalaryFrom == null
                        ? "Enter the date this salary starts.".Translate()
                        : latest is { } before && SalaryFrom.Value.Date <= before
                            ? "A raise starts after the salary before it, which started on {0}.".TranslateFormat(SgEmployeeText.Date(before))
                            : string.Empty;
        }

        FundsError = FundRows.Any(r => !r.IsValid) || !SgEmployeeText.IsAmount(CommunityChestAmount)
            ? amountsMessage
            : CommunityChest && SgEmployeeText.AmountOf(CommunityChestAmount) <= 0m
                ? "Enter the Community Chest amount a month.".Translate()
                : string.Empty;
        EarlierError = EarlierMonths.Any(m => !m.IsValid) || Ir8aAmounts.Any(a => !a.IsValid) ? amountsMessage : string.Empty;

        bool details = FullNameError.Length + SexError.Length + IdNumberError.Length + StartDateError.Length + PostalCodeError.Length + EmailError.Length
            + UnusedLeaveError.Length == 0;
        if (!details)
            SelectedTab = 0;
        else if (SalaryError.Length > 0)
            SelectedTab = 1;
        else if (FundsError.Length > 0)
            SelectedTab = 2;
        else if (EarlierError.Length > 0)
            SelectedTab = 3;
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
        Saved();
    }

    private void Saved()
    {
        EmployeeSaved?.Invoke(this, EventArgs.Empty);
        App.SgPayrollHub?.RaiseChanged();
    }

    private void Add(CompanyData data)
    {
        var employee = new Employee { Id = new IdGenerator(data).NextEmployeeId(), CreatedAt = DateTime.UtcNow };
        ApplyFormTo(employee);
        data.Employees.Add(employee);

        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Add employee {0}".TranslateFormat(employee.Name),
            () =>
            {
                data.Employees.RemoveRecord(employee);
                App.CompanyManager?.MarkAsChanged();
                Saved();
            },
            () =>
            {
                data.Employees.RestoreRecord(employee);
                App.CompanyManager?.MarkAsChanged();
                Saved();
            }));
    }

    // Edits in place so the pay run lines and lists holding the same object stay valid.
    private void Update(Employee employee)
    {
        Employee before = Snapshot(employee);
        ApplyFormTo(employee);
        Employee after = Snapshot(employee);

        HistoryFields.SgEmployee.Note(before, after);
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

    private void ApplyFormTo(Employee employee)
    {
        employee.Sg = BuildSg(employee.Sg is { } saved ? CloneSg(saved) : new SgEmployee());
        employee.Name = FullName.Trim();
        employee.PayType = IsHourly ? PayType.Hourly : PayType.Salary;
        employee.PayFrequency = PayFrequency.Monthly;
        employee.PayRate = IsHourly
            ? HourlyRateValue
            : (SgEarnings.SalaryOn(employee.Sg, Today) ?? employee.Sg.Salaries.LastOrDefault())?.Items.Sum(i => i.MonthlyAmount) * 12m ?? 0m;
        employee.StandardHoursPerWeek = IsHourly ? UsualHoursValue : employee.StandardHoursPerWeek;
        employee.StartDate = StartDate?.Date;
        employee.Address = Clone(employee.Address);
        employee.Address.Street = Street.Trim();
        employee.Address.ZipCode = SgIds.Normalize(PostalCode);
        if (employee.Address.City.Length == 0)
            employee.Address.City = "Singapore";
        employee.Address.Country = "Singapore";
        employee.UpdatedAt = DateTime.UtcNow;
    }

    private static SgEmployee CloneSg(SgEmployee sg) => JsonSerializer.Deserialize<SgEmployee>(JsonSerializer.Serialize(sg))!;

    private static SgSalary Clone(SgSalary s) => new()
    {
        From = s.From,
        Items = s.Items.Select(i => new SgSalaryItem { ItemId = i.ItemId, MonthlyAmount = i.MonthlyAmount }).ToList(),
    };

    private static SgFundChoice Clone(SgFundChoice f) => JsonSerializer.Deserialize<SgFundChoice>(JsonSerializer.Serialize(f))!;

    private static Employee Snapshot(Employee e) => new()
    {
        Name = e.Name,
        PayType = e.PayType,
        PayRate = e.PayRate,
        PayFrequency = e.PayFrequency,
        StandardHoursPerWeek = e.StandardHoursPerWeek,
        StartDate = e.StartDate,
        Address = Clone(e.Address),
        Sg = e.Sg == null ? null : CloneSg(e.Sg),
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
        target.Address = Clone(from.Address);
        target.Sg = from.Sg == null ? null : CloneSg(from.Sg);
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

    private static DateTimeOffset? Offset(DateTime? date) => date is { } day ? new DateTimeOffset(day.Date) : null;

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    private string FormSnapshot() => string.Join('\u001f',
        FullName, SexIndex, DateOfBirth, IdNumber, CitizenshipIndex, PrSince, PrRatesIndex, PassIndex, RaceIndex, Muslim, JobTitle, StartDate,
        WorkWeekIndex, RestDayIndex, Workman, ManagerOrExecutive, Street, PostalCode, Email, Mobile, BankIndex, BankAccount, UnusedLeave,
        PayKindIndex, SalaryFrom, HourlyRate, UsualHours, string.Join(';', SalaryRows.Select(r => $"{r.ItemId}={r.Monthly}")), _priorSalaries.Count,
        string.Join(';', FundRows.Select(r => $"{r.Fund}:{r.Snapshot()}")), CommunityChest, CommunityChestAmount,
        string.Join(';', EarlierMonths.Select(m => $"{m.Month:yyyy-MM}:{m.Snapshot()}")), string.Join(';', Ir8aAmounts.Select(a => a.Amount)));

    #endregion
}
