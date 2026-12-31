using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Run payroll for an Irish company (IE7, IE8): the frequency, pay date and who is paid, the hours and pay, then every line to review before approving.</summary>
public partial class IePayRunModalViewModel : ViewModelBase, ICompanyWindow
{
    private const string Currency = "EUR";

    private readonly IePayrollRateService _rates;
    private readonly IePayrollService _payroll;
    private readonly Func<bool> _hasPayroll;
    private PayRun? _draft;
    private PayFrequency _frequency;
    private bool _secondRun;
    private int _openRequests;
    private bool _applying;
    private bool _watchingAepn;

    /// <summary>Tests and the screens tool give their own today, rates and plan check; the app leaves them to the calendar, the shared rates and the plan.</summary>
    public IePayRunModalViewModel(DateTime? asOf = null, IePayrollRateService? rates = null, Func<bool>? hasPayroll = null)
    {
        AsOf = asOf;
        _rates = rates ?? IePayrollRateService.Shared;
        _payroll = new IePayrollService(rates: _rates, errorLogger: App.ErrorLogger);
        _hasPayroll = hasPayroll ?? (() => App.HasPayrollFeatures);
        WorthKnowing.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasWorthKnowing));
        Blocks.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasBlocks));
            OnPropertyChanged(nameof(CanGoNext));
        };
    }

    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private static IePayrollSetup SetupOf(CompanyData data) => data.Settings.Company.IePayroll ?? new IePayrollSetup();

    /// <summary>The draft the window is working on, for tests.</summary>
    internal PayRun? Draft => _draft;

    /// <summary>Raised after a run is approved, undone or redone, so the pages reload.</summary>
    public event EventHandler? PayRunChanged;

    /// <summary>Tells the pages a run was approved.</summary>
    protected void RaisePayRunChanged() => PayRunChanged?.Invoke(this, EventArgs.Empty);

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private bool _isLoadingRates;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDateStep), nameof(IsHoursStep), nameof(IsReviewStep), nameof(BackText), nameof(NextText), nameof(CanGoNext))]
    private int _step = 1;

    public bool IsDateStep => Step == 1;

    public bool IsHoursStep => Step == 2;

    public bool IsReviewStep => Step == 3;

    public string BackText => Step == 1 ? "Cancel".Translate() : "Back".Translate();

    public string NextText => Step == 3 ? "Approve".Translate() : "Next".Translate();

    public bool CanGoNext => !IsLoadingRates && Step switch
    {
        1 => !HasNobodyToPay && SelectedFrequency != null && PayDate != null && PayDateError == null && BlockingError.Length == 0,
        2 => HoursError.Length == 0,
        _ => HoursError.Length == 0 && Blocks.Count == 0,
    };

    #region Step 1: the pay date

    public ObservableCollection<IePayRunFrequencyOption> FrequencyOptions { get; } = [];

    /// <summary>Whether step 1 offers a choice of frequency, which it does only when setup has more than one pay day on.</summary>
    public bool HasFrequencyChoice => FrequencyOptions.Count > 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private IePayRunFrequencyOption? _selectedFrequency;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private DateTimeOffset? _payDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private string? _payDateError;

    [ObservableProperty]
    private string _rateEditionNote = string.Empty;

    /// <summary>Why the run can't be worked out for this pay date, such as no rates covering it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private string _blockingError = string.Empty;

    /// <summary>Says the period already has a run, so this one is a second run for it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSecondRun))]
    private string _secondRunNote = string.Empty;

    public bool IsSecondRun => SecondRunNote.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRpnWarning))]
    private string _rpnWarning = string.Empty;

    public bool HasRpnWarning => RpnWarning.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAepnWarning))]
    private string _aepnWarning = string.Empty;

    public bool HasAepnWarning => AepnWarning.Length > 0;

    /// <summary>The user can't get new RPNs today, so an RPN older than the last import is a warning instead of a block.</summary>
    [ObservableProperty]
    private bool _noImportToday;

    public ObservableCollection<PayRunEmployeeSelection> SelectableEmployees { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNobodyToPay), nameof(CanGoNext))]
    private string _noEmployeesMessage = string.Empty;

    public bool HasNobodyToPay => NoEmployeesMessage.Length > 0;

    /// <summary>Setup has no pay day switched on, so step 1 offers the Payroll setup button.</summary>
    [ObservableProperty]
    private bool _isMissingPayDays;

    partial void OnSelectedFrequencyChanged(IePayRunFrequencyOption? value)
    {
        if (value == null || Data is not { } data)
            return;

        DateTime payDate = NextPayDate(data, value.Frequency);
        if (PayDate?.Date == payDate)
            RefreshForPayDate();
        else
            PayDate = new DateTimeOffset(payDate);
    }

    partial void OnPayDateChanged(DateTimeOffset? value) => RefreshForPayDate();

    partial void OnNoImportTodayChanged(bool value)
    {
        if (Step == 3)
            RefreshNotes();
    }

    [RelayCommand]
    private static void OpenRpns() => IePayrollWindows.OpenRpns();

    [RelayCommand]
    private static void OpenMyFutureFund() => IePayrollWindows.OpenMyFutureFund();

    [RelayCommand]
    private static void OpenSetup() => IePayrollWindows.OpenSetup();

    #endregion

    #region Step 2: hours and pay

    public ObservableCollection<IePayRunHoursRow> HoursRows { get; } = [];

    [ObservableProperty]
    private string _periodNote = string.Empty;

    /// <summary>The pay column's heading for the frequency: "Monthly pay", "Weekly pay" and so on.</summary>
    [ObservableProperty]
    private string _payColumn = string.Empty;

    [ObservableProperty]
    private string _totalGross = string.Empty;

    /// <summary>The notes under the table: what benefits are, and who is paid for part of the period.</summary>
    public ObservableCollection<string> HoursNotes { get; } = [];

    /// <summary>Why the typed figures can't be worked out, or empty when they can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private string _hoursError = string.Empty;

    #endregion

    #region Opening and closing

    public void Open()
    {
        if (!_hasPayroll())
        {
            App.OpenPayrollUpgrade();
            return;
        }

        WatchAepnImports();
        int request = ++_openRequests;
        _draft = null;
        Step = 1;
        HoursRows.Clear();
        HoursNotes.Clear();
        ClearReview();
        HoursError = string.Empty;
        BlockingError = string.Empty;
        NoImportToday = false;
        IsOpen = true;

        if (_rates.IsLoaded)
        {
            IsLoadingRates = false;
            Start();
            return;
        }

        IsLoadingRates = true;
        RateEditionNote = "Loading the Irish payroll rates...".Translate();
        RatesLoaded = LoadOnceReadAsync(request);
    }

    private async Task LoadOnceReadAsync(int request)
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
            Start();
    }

    private void Start()
    {
        if (Data is not { } data)
            return;

        IePayrollSetup setup = SetupOf(data);
        FrequencyOptions.Clear();
        foreach (PayFrequency frequency in IeFrequencies.All.Where(f => setup.PayDaysFor(f)?.On == true))
            FrequencyOptions.Add(new IePayRunFrequencyOption(frequency, IeFrequencies.DisplayName(frequency).Translate()));
        OnPropertyChanged(nameof(HasFrequencyChoice));

        IsMissingPayDays = FrequencyOptions.Count == 0;
        SelectedFrequency = null;
        if (IsMissingPayDays)
        {
            SelectableEmployees.Clear();
            RateEditionNote = string.Empty;
            RpnWarning = string.Empty;
            AepnWarning = string.Empty;
            NoEmployeesMessage = "Turn on a pay day in Payroll setup, then come back and run payroll.".Translate();
            return;
        }

        // The payroll due soonest is the one most likely to be run now, and a tie goes to the more frequent one.
        SelectedFrequency = FrequencyOptions.OrderBy(o => NextPayDate(data, o.Frequency)).First();
    }

    // An AEPN imported while the window is open changes whether step 1 warns about it.
    private void WatchAepnImports()
    {
        if (_watchingAepn || App.IePayrollHub is not { } hub)
            return;
        hub.AutoEnrolment.Changed += (_, _) => EmployeeChanged();
        _watchingAepn = true;
    }

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (Step > 1 && !await ConfirmDiscardNewAsync())
            return;
        Close();
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        _draft = null;
    }

    /// <summary>Closes the window and drops the run it was working out, so approving can never add it to another company.</summary>
    public void CloseForCompanyChange()
    {
        _openRequests++;
        Close();
        FrequencyOptions.Clear();
        SelectableEmployees.Clear();
        HoursRows.Clear();
        HoursNotes.Clear();
        ClearReview();
    }

    /// <summary>The frequency's next normal pay day: the one after the last period paid, or with nothing paid yet the first on or after today.</summary>
    private DateTime NextPayDate(CompanyData data, PayFrequency frequency)
    {
        IePayDays? days = SetupOf(data).PayDaysFor(frequency);
        // A leaver's final pay made ahead of the others doesn't move the period on.
        PayRun? last = data.PayRuns
            .Where(r => IePayrollService.Stands(r) && r.Lines.Any(l => l.Ie?.Frequency == frequency) && !r.Lines.All(l => l.Ie?.IsFinal == true))
            .OrderBy(r => r.PeriodEnd)
            .LastOrDefault();

        if (frequency == PayFrequency.Monthly)
        {
            if (last != null)
                return MonthlyPayDay(days, MonthOf(last.PeriodStart).AddMonths(1));
            DateTime thisMonth = MonthlyPayDay(days, MonthOf(Today));
            return thisMonth >= Today ? thisMonth : MonthlyPayDay(days, MonthOf(Today).AddMonths(1));
        }

        if (last != null)
            return last.PeriodEnd.Date.AddDays(7 * IePeriods.UnitsPerPeriod(frequency));

        DayOfWeek weekday = days?.Weekday ?? DayOfWeek.Friday;
        DateTime from = days?.FirstPayDate?.Date is { } first && first > Today ? first : Today;
        foreach (int year in new[] { from.Year, from.Year + 1 })
        {
            if (IePeriods.PayDays(frequency, year, weekday, days?.FirstPayDate).Where(d => d >= from).Select(d => (DateTime?)d).FirstOrDefault() is { } day)
                return day;
        }

        return IePeriods.NormalPayDay(frequency, from, weekday);
    }

    /// <summary>The month's pay day by setup's rule: the last Friday, the last working day, or a set day of the month.</summary>
    private DateTime MonthlyPayDay(IePayDays? days, DateTime month)
    {
        DateTime last = month.AddMonths(1).AddDays(-1);
        switch (days?.MonthlyRule ?? IeMonthlyPayDay.LastFriday)
        {
            case IeMonthlyPayDay.DayOfMonth:
                return new DateTime(month.Year, month.Month, Math.Clamp(days?.DayOfMonth ?? 25, 1, last.Day));
            case IeMonthlyPayDay.LastWorkingDay:
            {
                IePayrollRateTable? rates = _rates.IsLoaded ? _rates.GetForDate(last) : null;
                DateTime day = last;
                while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || rates?.IsPublicHoliday(day) == true)
                    day = day.AddDays(-1);
                return day;
            }
            default:
                return last.AddDays(-(((int)last.DayOfWeek - (int)DayOfWeek.Friday + 7) % 7));
        }
    }

    private void RefreshForPayDate()
    {
        PayDateError = FiledPeriodText.FormError(Data, PayDate);
        if (Data is not { } data || SelectedFrequency is not { } option || PayDate is not { } payDate)
            return;

        RefreshRateEdition();
        DateTime day = payDate.Date;
        (DateTime start, DateTime end) = IePayrollService.PeriodOf(data, option.Frequency, day);
        bool second = IePayrollService.IsSecondRun(data, option.Frequency, day);
        SecondRunNote = second
            ? "There is already a pay run for {0}, so this is a second run for it. Anyone it paid gets no salary again: add their bonus or other pay on the next step."
                .TranslateFormat(PeriodText(data, option.Frequency, day))
            : string.Empty;
        LoadSelectableEmployees(data, option.Frequency, day, start, end, second);
        RefreshWarnings();
    }

    private void LoadSelectableEmployees(CompanyData data, PayFrequency frequency, DateTime payDate, DateTime start, DateTime end, bool second)
    {
        HashSet<string> unticked = [.. SelectableEmployees.Where(e => !e.IsSelected).Select(e => e.Id)];
        SelectableEmployees.Clear();
        NoEmployeesMessage = string.Empty;
        foreach (Employee employee in data.Employees.Where(e => e.Ie != null && e.PayFrequency == frequency && OnPayroll(data, e, frequency, start, end, second)))
        {
            DateTime? lastDay = IeWorkCalendar.LastDay(employee);
            string job = employee.Ie?.JobTitle ?? string.Empty;
            var selection = new PayRunEmployeeSelection
            {
                Id = employee.Id,
                Name = employee.Name,
                Detail = lastDay is { } leaving
                    ? job.Length > 0 ? "{0} · Leaving {1}".TranslateFormat(job, IeDate(leaving)) : "Leaving on {0}".TranslateFormat(IeDate(leaving))
                    : job,
                IsSelected = !unticked.Contains(employee.Id),
            };
            selection.PropertyChanged += OnSelectionChanged;
            SelectableEmployees.Add(selection);
        }

        if (SelectableEmployees.Count == 0)
        {
            NoEmployeesMessage = data.Employees.Any(e => e.Ie != null)
                ? "Nobody on this payroll works for you in {0}, so there is nobody to pay.".TranslateFormat(PeriodText(data, frequency, payDate))
                : "There are no employees yet. Add one on the Employees page, then come back and run payroll.".Translate();
        }
    }

    private void OnSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PayRunEmployeeSelection.IsSelected))
            RefreshWarnings();
    }

    // Matches how the service picks who a draft pays, so the list shows exactly who the run will include.
    private static bool OnPayroll(CompanyData data, Employee employee, PayFrequency frequency, DateTime start, DateTime end, bool second)
    {
        DateTime? lastDay = IeWorkCalendar.LastDay(employee);
        if (employee.StartDate?.Date > end || lastDay < start)
            return false;
        bool paid = data.PayRuns.Any(r => IePayrollService.Stands(r) && r.PeriodEnd.Date == end.Date
                                          && r.Lines.Any(l => l.EmployeeId == employee.Id && l.Ie?.Frequency == frequency));
        return !employee.IsArchived || (lastDay != null && (second || !paid));
    }

    private void RefreshRateEdition()
    {
        if (IsLoadingRates || Data is not { } data || SelectedFrequency is not { } option || PayDate is not { } payDate)
            return;

        if (TableFor(data, option.Frequency, payDate.Date) is not { } table)
        {
            BlockingError = "Argo Books doesn't have Irish payroll rates for {0} yet.".TranslateFormat(
                NormalPayDay(data, option.Frequency, payDate.Date).Year.ToString(CultureInfo.InvariantCulture));
            RateEditionNote = string.Empty;
            return;
        }

        BlockingError = string.Empty;
        RateEditionNote = "Worked out on the {0} payroll rates.".TranslateFormat(table.EditionId);
    }

    private void RefreshWarnings()
    {
        if (Data is not { } data || SelectableEmployees.Count == 0)
        {
            RpnWarning = string.Empty;
            AepnWarning = string.Empty;
            return;
        }

        DateTime? imported = LastRpnImport(data);
        RpnWarning = imported is not { } last
            ? "You haven't imported any RPNs yet. Get the latest RPNs before you run payroll.".Translate()
            : last.Date < Today
                ? "Your last RPN import was {0}. Get the latest RPNs before you run payroll.".TranslateFormat(PayrollDateText.LongDate(last))
                : string.Empty;
        AepnWarning = AepnWarningFor(data);
    }

    /// <summary>The AEPN note a run for the ticked employees would carry, worded, or empty when the last AEPN import is new enough.</summary>
    private string AepnWarningFor(CompanyData data)
    {
        if (SelectedFrequency is not { } option || PayDate is not { } payDate || TableFor(data, option.Frequency, payDate.Date) is not { } table)
            return string.Empty;

        HashSet<string> chosen = [.. SelectableEmployees.Where(e => e.IsSelected).Select(e => e.Id)];
        if (chosen.Count == 0)
            return string.Empty;

        var probe = new PayRun { PayDate = payDate.Date };
        probe.Lines.AddRange(data.Employees.Where(e => chosen.Contains(e.Id)).Select(IePayrollService.NewLine));
        return IeEngineNotes.RunNotes(data, probe, table).FirstOrDefault(n => n.Kind == IeNoteKind.StaleAepn) is { } note
            ? Worded(note, string.Empty, table, option.Frequency, payDate.Date)
            : string.Empty;
    }

    /// <summary>When RPNs were last imported: the latest import record, or the newest RPN on an employee.</summary>
    private static DateTime? LastRpnImport(CompanyData data) =>
        (data.IePayrollFilings?.RpnImports ?? []).Select(i => (DateTime?)i.ImportedAt)
        .Concat(data.Employees.Select(e => e.Ie?.Rpn?.ImportedAt))
        .Where(d => d is { } day && day != default)
        .Max();

    private IePayrollRateTable? TableFor(CompanyData data, PayFrequency frequency, DateTime payDate) =>
        _rates.IsLoaded ? _rates.GetForDate(NormalPayDay(data, frequency, payDate)) : null;

    private static DateTime NormalPayDay(CompanyData data, PayFrequency frequency, DateTime payDate) =>
        IePeriods.NormalPayDay(frequency, payDate, SetupOf(data).PayDaysFor(frequency)?.Weekday ?? payDate.DayOfWeek);

    #endregion

    #region Navigation

    [RelayCommand]
    private void Back()
    {
        if (Step == 1)
        {
            Close();
            return;
        }

        Step--;
    }

    [RelayCommand]
    private void Next()
    {
        PayDateError = FiledPeriodText.FormError(Data, PayDate);
        if (!CanGoNext)
            return;

        switch (Step)
        {
            case 1:
                if (BuildDraft())
                    Step = 2;
                break;
            case 2:
                BuildReview();
                Step = 3;
                break;
            default:
                Approve();
                break;
        }
    }

    #endregion

    #region Step 1 to 2: the draft

    private bool BuildDraft()
    {
        if (Data is not { } data || PayDate is not { } payDate || SelectedFrequency is not { } option)
            return false;

        List<string> chosen = [.. SelectableEmployees.Where(e => e.IsSelected).Select(e => e.Id)];
        if (chosen.Count == 0)
        {
            BlockingError = "Tick at least one employee to pay.".Translate();
            return false;
        }

        bool second = IePayrollService.IsSecondRun(data, option.Frequency, payDate.Date);
        try
        {
            _draft = second
                ? _payroll.CreateSecondRun(data, option.Frequency, payDate.Date, chosen)
                : _payroll.CreateDraft(data, option.Frequency, payDate.Date, chosen);
        }
        catch (IePayrollNotSupportedException ex)
        {
            BlockingError = CantWorkOut(ex);
            return false;
        }

        if (_draft == null)
        {
            RefreshRateEdition();
            return false;
        }

        if (_draft.Lines.Count == 0)
        {
            _draft = null;
            BlockingError = "Nobody you ticked works for you in {0}.".TranslateFormat(PeriodText(data, option.Frequency, payDate.Date));
            return false;
        }

        _frequency = option.Frequency;
        _secondRun = second;
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunDrafted, PayRunModalsViewModel.TelemetryRegionFor(PayrollRegion.Ireland));
        FillRows(data);
        return true;
    }

    private void FillRows(CompanyData data)
    {
        HoursRows.Clear();
        HoursError = string.Empty;
        if (_draft == null)
            return;

        int periods = _frequency.PeriodsPerYear();
        IReadOnlyList<string> payNames = [.. IePayRunKinds.Pay.Select(k => k.Name.Translate())];
        IReadOnlyList<string> deductionNames = [.. IePayRunKinds.Deductions.Select(k => k.Name.Translate())];
        IReadOnlyList<string> travelNames = [.. IePayRunKinds.Travel.Select(k => k.Name.Translate())];
        PayColumn = _frequency switch
        {
            PayFrequency.Weekly => "Weekly pay".Translate(),
            PayFrequency.Biweekly => "Fortnightly pay".Translate(),
            PayFrequency.FourWeekly => "Four-weekly pay".Translate(),
            _ => "Monthly pay".Translate(),
        };

        _applying = true;
        foreach (PayRunLine line in _draft.Lines)
        {
            if (data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId) is not { } employee)
                continue;

            IeEmployee ie = employee.Ie ?? new IeEmployee();
            bool hourly = employee.PayType == PayType.Hourly;
            decimal rate = IePay.RateOn(employee, RateDay(employee));
            // Overtime is for employees; a director's pay is agreed, not worked by the hour.
            bool overtime = ie.Director == IeDirector.NotDirector || ie.OvertimeRate != null;
            bool alreadyPaid = _secondRun && line.Ie?.DaysPaid == 0m;
            HoursRows.Add(new IePayRunHoursRow(line.EmployeeId, line.EmployeeName, hourly, overtime, ApplyHours)
            {
                PayKindNames = payNames,
                DeductionKindNames = deductionNames,
                TravelCategoryNames = travelNames,
                InitialDaysPaid = line.Ie?.DaysPaid,
                MonthlyPay = hourly ? "{0} an hour".TranslateFormat(Amount(rate)) : Amount(Cents(rate / periods)),
                Hours = hourly && !alreadyPaid ? Number(ContractedHours(ie, periods)) : "0",
            });
        }

        _applying = false;
        ApplyHours();
        PeriodNote = PeriodNoteFor(data);
    }

    /// <summary>The hours a period of the employee's contract holds, which an hourly employee's hours start at.</summary>
    private static decimal ContractedHours(IeEmployee ie, int periods) =>
        ie.ContractedHoursPerWeek is { } weekly && weekly > 0m ? Math.Round(weekly * 52m / periods, 2, MidpointRounding.AwayFromZero) : 0m;

    private string PeriodNoteFor(CompanyData data)
    {
        PayRun draft = _draft!;
        var parts = new List<string>
        {
            "{0}, {1}. Pay date {2}.".TranslateFormat(IeFrequencies.DisplayName(_frequency).Translate(), PeriodText(data, _frequency, draft.PayDate),
                PayrollDateText.WithDay(draft.PayDate, IeDate(draft.PayDate))),
        };

        DateTime? imported = LastRpnImport(data);
        string time = imported?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;
        parts.Add(imported is not { } last
            ? "No RPNs imported yet.".Translate()
            : last.Date == Today
                ? "RPNs imported today at {0}.".TranslateFormat(time)
                : "RPNs imported on {0} at {1}.".TranslateFormat(PayrollDateText.LongDate(last), time));
        if (_secondRun)
            parts.Add("This is a second run for the period.".Translate());
        return string.Join(" ", parts);
    }

    // Puts what was typed on the draft's lines and works the run out again, so each gross follows the typing.
    private void ApplyHours()
    {
        if (_applying || _draft == null || Data is not { } data)
            return;

        string error = string.Empty;
        foreach (IePayRunHoursRow row in HoursRows)
        {
            PayRunLine? line = _draft.Lines.FirstOrDefault(l => l.EmployeeId == row.EmployeeId);
            if (line == null)
                continue;
            IePayLine ie = line.Ie ??= new IePayLine { Frequency = _frequency };

            if (!TryCount(row.DaysPaid, out decimal days) || !TryCount(row.Hours, out decimal hours) || !TryCount(row.Overtime, out decimal overtime)
                || !TryAmount(row.Bonus, out decimal bonus) || !TryEntries(row, out List<IeOtherPayItem> otherPay))
            {
                error = error.Length > 0 ? error : "{0}: enter numbers only.".TranslateFormat(row.Name);
                continue;
            }

            if (row.IsSalaried && row.DaysTyped && ie.WorkingDays > 0m && days > ie.WorkingDays)
            {
                error = error.Length > 0 ? error : "{0} has more days paid than the period's {1} working days.".TranslateFormat(row.Name, Number(ie.WorkingDays));
                continue;
            }

            // Days paid left at the days employed means the whole of that time, which the engine pays exactly.
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == row.EmployeeId);
            decimal worked = employee == null ? days : DefaultDays(employee, SickDays(otherPay, ie.SickDays));
            ie.DaysPaid = row.IsHourly || !row.DaysTyped ? row.InitialDaysPaid : days == worked && row.InitialDaysPaid == null ? null : days;
            ie.Hours = row.IsHourly ? hours : 0m;
            ie.OvertimeHours = row.HasOvertime ? overtime : 0m;
            ie.OtherPay = bonus > 0m ? [new IeOtherPayItem { Kind = IeOtherPayKind.Bonus, Amount = bonus }, .. otherPay] : otherPay;
        }

        if (error.Length == 0)
        {
            try
            {
                _payroll.Recalculate(data, _draft);
            }
            catch (IePayrollNotSupportedException ex)
            {
                error = CantWorkOut(ex);
            }
        }

        HoursError = error;
        ShowWorkedOut(data);
    }

    private static bool TryEntries(IePayRunHoursRow row, out List<IeOtherPayItem> items)
    {
        items = [];
        foreach (IePayRunOtherPayEntry entry in row.OtherPayItems)
        {
            if (!TryAmount(entry.Amount, out decimal amount) || !TryCount(entry.Quantity, out decimal quantity))
                return false;
            if (IePayRunKinds.PayKindAt(entry.KindIndex) is not { } kind || (amount == 0m && (quantity == 0m || !entry.HasQuantity)))
                continue;

            var item = new IeOtherPayItem { Kind = kind, Amount = amount };
            if (kind == IeOtherPayKind.HolidayPayInAdvance)
                item.Weeks = quantity;
            else if (entry.HasQuantity)
                item.Days = quantity;
            if (kind == IeOtherPayKind.TravelAndSubsistence)
                item.Category = IePayRunKinds.Travel[Math.Clamp(entry.CategoryIndex, 0, IePayRunKinds.Travel.Length - 1)].Category;
            if (kind == IeOtherPayKind.OtherPay)
                item.Description = entry.Description.Trim();
            items.Add(item);
        }

        foreach (IePayRunDeductionEntry entry in row.Deductions)
        {
            if (!TryAmount(entry.Amount, out decimal amount))
                return false;
            if (amount == 0m || entry.KindIndex < 0 || entry.KindIndex >= IePayRunKinds.Deductions.Length)
                continue;
            (IeOtherPayKind kind, IeSacrificeKind? sacrifice, _) = IePayRunKinds.Deductions[entry.KindIndex];
            items.Add(new IeOtherPayItem
            {
                Kind = kind,
                Sacrifice = sacrifice,
                Amount = amount,
                Description = kind == IeOtherPayKind.OtherDeduction ? entry.Description.Trim() : string.Empty,
            });
        }

        return true;
    }

    private void ShowWorkedOut(CompanyData data)
    {
        if (_draft == null)
            return;

        foreach (IePayRunHoursRow row in HoursRows)
        {
            if (_draft.Lines.FirstOrDefault(l => l.EmployeeId == row.EmployeeId) is not { Ie: { } ie } line)
                continue;
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == row.EmployeeId);
            row.Gross = Amount(line.GrossPay);
            row.DaysOf = "of {0}".TranslateFormat(Number(ie.WorkingDays));
            if (row.IsSalaried && !row.DaysTyped && employee != null)
                row.ShowDays(Number(row.InitialDaysPaid ?? DefaultDays(employee, IeSickPay.DaysOn(ie))));
            row.Benefits = BenefitsText(ie);
            TryAmount(row.Bonus, out decimal bonus);
            decimal extra = ie.Items.Where(i => !i.IsNotional && i.Kind is not (IePayItemKind.Salary or IePayItemKind.Hours or IePayItemKind.Overtime or IePayItemKind.UntakenLeave))
                .Sum(i => i.Amount);
            row.OtherPay = Amount(extra - bonus - ie.Deductions.Sum(d => d.Amount));
        }

        TotalGross = Amount(_draft.TotalGross);
        RefreshHoursNotes(data);
    }

    private static string BenefitsText(IePayLine ie)
    {
        List<IGrouping<IeBenefitKind, IeBenefitLine>> kinds = [.. ie.Benefits.Where(b => b.Amount != 0m).GroupBy(b => b.Kind)];
        if (kinds.Count == 0)
            return "–";
        decimal total = kinds.Sum(k => k.Sum(b => b.Amount));
        if (kinds.Count > 1)
            return "{0} in benefits".TranslateFormat(Amount(total));
        return (kinds[0].Key switch
        {
            IeBenefitKind.CompanyCar => "{0} car",
            IeBenefitKind.MedicalInsurance => "{0} medical",
            IeBenefitKind.Van => "{0} van",
            IeBenefitKind.Accommodation => "{0} accommodation",
            IeBenefitKind.PreferentialLoan => "{0} loan",
            _ => "{0} in benefits",
        }).TranslateFormat(Amount(total));
    }

    private void RefreshHoursNotes(CompanyData data)
    {
        HoursNotes.Clear();
        if (_draft == null)
            return;

        if (_draft.Lines.Any(l => l.Ie?.NotionalPay > 0m))
            HoursNotes.Add("Benefits are notional pay: taxed with the pay, never paid out.".Translate());

        bool monthly = _frequency == PayFrequency.Monthly;
        string month = PayrollDateText.MonthName(_draft.PeriodStart);
        foreach (PayRunLine line in _draft.Lines)
        {
            if (line.Ie is not { } ie || data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId) is not { } employee)
                continue;

            string first = FirstName(employee.Name);
            string working = Number(ie.WorkingDays);
            if (employee.PayType != PayType.Hourly && ie.DaysPaid != 0m)
            {
                string employed = Number(DefaultDays(employee, 0m));
                if (employee.StartDate?.Date is { } started && started > _draft.PeriodStart.Date && started <= _draft.PeriodEnd.Date)
                {
                    HoursNotes.Add(monthly
                        ? "{0} started on {1}: {2} of {3}'s {4} working days.".TranslateFormat(first, DayWithMonth(started), employed, month, working)
                        : "{0} started on {1}: {2} of the period's {3} working days.".TranslateFormat(first, DayWithMonth(started), employed, working));
                }

                if (IeWorkCalendar.LastDay(employee) is { } lastDay && lastDay < _draft.PeriodEnd.Date && lastDay >= _draft.PeriodStart.Date)
                {
                    HoursNotes.Add(monthly
                        ? "{0} leaves on {1}: {2} of {3}'s {4} working days.".TranslateFormat(first, DayWithMonth(lastDay), employed, month, working)
                        : "{0} leaves on {1}: {2} of the period's {3} working days.".TranslateFormat(first, DayWithMonth(lastDay), employed, working));
                }
            }

            if (ie.Items.FirstOrDefault(i => i.Kind == IePayItemKind.UntakenLeave) is { } untaken)
            {
                HoursNotes.Add("{0}'s final pay includes {1} days of annual leave not taken: {2}.".TranslateFormat(
                    first, Number(ie.UntakenLeaveDays), Amount(untaken.Amount)));
            }
        }
    }

    /// <summary>The working days the employee is employed for in the draft's period, less sick days, which days paid starts at.</summary>
    private decimal DefaultDays(Employee employee, decimal sickDays) =>
        Math.Max(0m, IeWorkCalendar.EmployedWorkingDays(_draft!.PeriodStart, _draft.PeriodEnd, employee.StartDate, IeWorkCalendar.LastDay(employee), IePay.DaysAWeek(employee.Ie))
                     - sickDays);

    private static decimal SickDays(List<IeOtherPayItem> otherPay, decimal lineSickDays)
    {
        List<IeOtherPayItem> sick = [.. otherPay.Where(o => o.Kind == IeOtherPayKind.SickPay)];
        return sick.Count > 0 ? sick.Sum(o => o.Days) : lineSickDays;
    }

    /// <summary>The day the period's rate is read on: the last day employed in it, as the engine reads it.</summary>
    private DateTime RateDay(Employee employee) =>
        IeWorkCalendar.Employed(_draft!.PeriodStart, _draft.PeriodEnd, employee.StartDate, IeWorkCalendar.LastDay(employee))?.To ?? _draft.PeriodEnd.Date;

    private static bool TryCount(string? text, out decimal count)
    {
        count = 0m;
        if (string.IsNullOrWhiteSpace(text) || text.Trim() == "–")
            return true;
        return decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out count) && count >= 0m;
    }

    private static bool TryAmount(string? text, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        string typed = text.Trim().Replace("€", string.Empty, StringComparison.Ordinal).Trim();
        return decimal.TryParse(typed, NumberStyles.Number, CultureInfo.CurrentCulture, out amount) && amount >= 0m;
    }

    #endregion
}
