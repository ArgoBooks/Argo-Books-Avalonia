using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CoreComponent = ArgoBooks.Core.Models.Payroll.India.IndiaSalaryComponent;

namespace ArgoBooks.ViewModels;

/// <summary>The Run payroll window for a company in India: the month and who is paid, attendance and extra pay, then every line to review before approving.</summary>
public partial class IndiaPayRunModalViewModel : ViewModelBase, ICompanyWindow
{
    private readonly IndiaPayrollRateService _rates;
    private readonly IndiaPayrollService _payroll;
    private PayRun? _draft;
    private int _openRequests;
    private bool _applying;
    private IReadOnlyDictionary<string, decimal>? _bonuses;
    private string? _bonusYear;

    public IndiaPayRunModalViewModel(IndiaPayrollRateService? rates = null, DateTime? asOf = null)
    {
        _rates = rates ?? IndiaPayrollRateService.Shared;
        _payroll = new IndiaPayrollService(rates: _rates);
        AsOf = asOf;
        WorthKnowing.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasWorthKnowing));
        Blocks.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasBlocks));
            OnPropertyChanged(nameof(CanGoNext));
        };
    }

    /// <summary>The day the window counts as today, which picks the month to pay.</summary>
    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>Raised after approving and after its undo or redo, so the Pay Runs page reloads.</summary>
    public event EventHandler? PayRunChanged;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private IndiaPayrollRateTable? Table => _rates.IsLoaded && PayDate is { } date ? _rates.GetForDate(date.Date) : null;

    /// <summary>The draft the window is working on, for tests.</summary>
    internal PayRun? Draft => _draft;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private bool _isLoadingRates;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPeriodStep), nameof(IsAttendanceStep), nameof(IsReviewStep), nameof(BackText), nameof(NextText), nameof(CanGoNext))]
    private int _step = 1;

    public bool IsPeriodStep => Step == 1;

    public bool IsAttendanceStep => Step == 2;

    public bool IsReviewStep => Step == 3;

    public string BackText => Step == 1 ? "Cancel".Translate() : "Back".Translate();

    public string NextText => Step == 3 ? "Approve".Translate() : "Next".Translate();

    public bool CanGoNext => !IsLoadingRates && Step switch
    {
        1 => !HasNobodyToPay && PayDateError == null && PeriodError.Length == 0 && BlockingError.Length == 0,
        2 => AttendanceError.Length == 0,
        _ => AttendanceError.Length == 0 && Blocks.All(b => b.IsOverridden),
    };

    #region Step 1: the period

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private DateTimeOffset? _payDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private string? _payDateError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodError), nameof(CanGoNext))]
    private DateTimeOffset? _periodStart;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodError), nameof(CanGoNext))]
    private DateTimeOffset? _periodEnd;

    public string PeriodError =>
        PeriodStart is { } start && PeriodEnd is { } end && end.Date < start.Date
            ? "The period ends before it starts.".Translate()
            : string.Empty;

    [ObservableProperty]
    private string _rateEditionNote = string.Empty;

    /// <summary>Why the run can't be worked out for this pay date, such as no rates covering it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private string _blockingError = string.Empty;

    public ObservableCollection<PayRunEmployeeSelection> SelectableEmployees { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNobodyToPay), nameof(CanGoNext))]
    private string _noEmployeesMessage = string.Empty;

    public bool HasNobodyToPay => NoEmployeesMessage.Length > 0;

    partial void OnPayDateChanged(DateTimeOffset? value)
    {
        RefreshPayDateError();
        RefreshRateEdition();
        PrefillPeriod();
    }

    #endregion

    #region Step 2: attendance and pay

    public ObservableCollection<IndiaPayRunAttendanceRow> Attendance { get; } = [];

    [ObservableProperty]
    private string _monthNote = string.Empty;

    [ObservableProperty]
    private string _totalGross = string.Empty;

    [ObservableProperty]
    private string _overtimeNote = string.Empty;

    /// <summary>Which salary component the Other pay column is paid as.</summary>
    [ObservableProperty]
    private string _otherPayTip = string.Empty;

    /// <summary>Why the typed figures can't be worked out, or empty when they can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private string _attendanceError = string.Empty;

    #endregion

    #region Step 3: review

    public ObservableCollection<string> WorthKnowing { get; } = [];

    public bool HasWorthKnowing => WorthKnowing.Count > 0;

    public ObservableCollection<IndiaPayRunBlock> Blocks { get; } = [];

    public bool HasBlocks => Blocks.Count > 0;

    public ObservableCollection<IndiaPayRunReviewEmployee> ReviewEmployees { get; } = [];

    [ObservableProperty]
    private string _totalNet = string.Empty;

    [ObservableProperty]
    private string _netNote = string.Empty;

    [ObservableProperty]
    private string _owed = string.Empty;

    [ObservableProperty]
    private string _owedNote = string.Empty;

    [ObservableProperty]
    private string _takenFromPay = string.Empty;

    [ObservableProperty]
    private string _employerShare = string.Empty;

    [ObservableProperty]
    private string _pfAdminNote = string.Empty;

    [ObservableProperty]
    private string _totalCost = string.Empty;

    #endregion

    #region Opening and closing

    public void Open()
    {
        int request = ++_openRequests;
        _draft = null;
        _bonuses = null;
        Step = 1;
        Attendance.Clear();
        ClearReview();
        AttendanceError = string.Empty;
        BlockingError = string.Empty;
        IsOpen = true;

        if (_rates.IsLoaded)
        {
            IsLoadingRates = false;
            Start();
            return;
        }

        IsLoadingRates = true;
        RateEditionNote = "Loading the Indian payroll rates...".Translate();
        RatesLoaded = LoadOnceReadAsync(request);
    }

    /// <summary>Opens the window with the statutory bonus for the year filled in for each employee, ready to pay in the next pay run.</summary>
    public void OpenWithBonuses(IReadOnlyDictionary<string, decimal> bonuses, string year)
    {
        Open();
        _bonuses = bonuses;
        _bonusYear = year;
    }

    private async Task LoadOnceReadAsync(int request)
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
            Start();
    }

    private void Start()
    {
        if (Data is not { } data)
            return;

        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        DateTime month = NextMonthToPay(data, setup);
        DateTime payDate = PayDateFor(month, setup);
        if (PayDate?.Date == payDate)
        {
            OnPayDateChanged(PayDate);
        }
        else
        {
            PayDate = new DateTimeOffset(payDate);
        }

        LoadSelectableEmployees(data);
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
        _bonuses = null;
        Close();
        SelectableEmployees.Clear();
        Attendance.Clear();
        ClearReview();
    }

    // The month after the last one paid, or with nothing paid yet the month being worked in, or the one before it where pay goes out on the 7th.
    private DateTime NextMonthToPay(CompanyData data, IndiaPayrollSetup setup)
    {
        DateTime? lastPaid = data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 } && r.Lines.Any(l => l.India is { Settlement: null }))
            .Select(r => (DateTime?)r.PeriodEnd)
            .Max();
        if (lastPaid is { } last)
            return MonthOf(last).AddMonths(1);

        return setup.PayDay == IndiaPayDay.SeventhOfNextMonth && Today.Day <= 15 ? MonthOf(Today).AddMonths(-1) : MonthOf(Today);
    }

    /// <summary>The month's pay date under the setup's pay day, stepping back from the month's end past days the business doesn't work.</summary>
    public static DateTime PayDateFor(DateTime month, IndiaPayrollSetup setup)
    {
        DateTime last = MonthOf(month).AddMonths(1).AddDays(-1);
        switch (setup.PayDay)
        {
            case IndiaPayDay.SeventhOfNextMonth:
                return last.AddDays(7);
            case IndiaPayDay.LastDay:
                return last;
        }

        while (last.DayOfWeek == DayOfWeek.Sunday || (setup.WorkingDays == IndiaWorkingDays.MondayToFriday && last.DayOfWeek == DayOfWeek.Saturday))
        {
            if (setup.WorkingDays == IndiaWorkingDays.EveryDay)
                break;
            last = last.AddDays(-1);
        }

        return last;
    }

    // The period is the month the pay date pays for: its own month, or the one before where salaries go out on the 7th.
    private void PrefillPeriod()
    {
        if (PayDate is not { } date)
            return;

        IndiaPayrollSetup setup = Data?.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        DateTime month = setup.PayDay == IndiaPayDay.SeventhOfNextMonth && date.Day <= 15 ? MonthOf(date.Date).AddMonths(-1) : MonthOf(date.Date);
        PeriodStart = new DateTimeOffset(month);
        PeriodEnd = new DateTimeOffset(month.AddMonths(1).AddDays(-1));
    }

    private void LoadSelectableEmployees(CompanyData data)
    {
        SelectableEmployees.Clear();
        NoEmployeesMessage = string.Empty;
        foreach (Employee e in data.Employees.Where(e => !e.IsArchived).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            SelectableEmployees.Add(new PayRunEmployeeSelection
            {
                Id = e.Id,
                Name = e.Name,
                Detail = e.EndDate is { } leaving
                    ? "{0} · Leaving {1}".TranslateFormat(RegionCodes.NameOf("India", e.Province), leaving.ToString("d MMM yyyy", CultureInfo.InvariantCulture))
                    : RegionCodes.NameOf("India", e.Province),
                IsSelected = true,
            });
        }

        if (SelectableEmployees.Count == 0)
        {
            NoEmployeesMessage = data.Employees.Count > 0
                ? "Every employee is archived, so there is nobody to pay. Restore someone on the Employees page first.".Translate()
                : "There are no employees yet. Add one on the Employees page, then come back and run payroll.".Translate();
        }
    }

    private void RefreshPayDateError() => PayDateError = FiledPeriodText.FormError(Data, PayDate);

    private void RefreshRateEdition()
    {
        if (IsLoadingRates || PayDate is not { } date)
            return;

        if (Table == null)
        {
            BlockingError = "Argo Books doesn't have Indian payroll rates for a pay date of {0} yet.".TranslateFormat(IndiaPayText.LongDate(date.Date));
            RateEditionNote = string.Empty;
            return;
        }

        BlockingError = string.Empty;
        RateEditionNote = "Worked out on the payroll rates for {0}.".TranslateFormat(IndiaTaxYear.Label(date.Date));
    }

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
        RefreshPayDateError();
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
        if (Data is not { } data || PayDate is not { } payDate || PeriodStart is not { } start || PeriodEnd is not { } end)
            return false;

        List<string> chosen = [.. SelectableEmployees.Where(e => e.IsSelected).Select(e => e.Id)];
        if (chosen.Count == 0)
        {
            BlockingError = "Tick at least one employee to pay.".Translate();
            return false;
        }

        try
        {
            _draft = _payroll.CreateDraft(data, payDate.Date, start.Date, end.Date, chosen);
        }
        catch (IndiaPayrollNotSupportedException ex)
        {
            BlockingError = CantWorkOut(ex);
            return false;
        }

        if (_draft == null)
        {
            RefreshRateEdition();
            return false;
        }

        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunDrafted, PayRunModalsViewModel.TelemetryRegionFor(PayrollRegion.India));
        FillAttendance(data);
        return true;
    }

    private void FillAttendance(CompanyData data)
    {
        Attendance.Clear();
        AttendanceError = string.Empty;
        if (_draft == null)
            return;

        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        _applying = true;
        foreach (PayRunLine line in _draft.Lines)
        {
            var row = new IndiaPayRunAttendanceRow(line.EmployeeId, line.EmployeeName, ApplyAttendance);
            if (_bonuses?.GetValueOrDefault(line.EmployeeId) is > 0m and var bonus)
                row.Bonus = IndiaPayText.Typed(bonus);
            Attendance.Add(row);
        }

        _applying = false;
        if (_bonuses is { Count: > 0 })
            ApplyAttendance();
        ShowWorkedOut();

        DateTime wageEnd = MonthOf(_draft.PeriodEnd).AddMonths(1).AddDays(-1);
        string month = $"{IndiaPayText.MonthName(wageEnd.Month)} {wageEnd.Year}";
        MonthNote = setup.UnpaidDayBasis switch
        {
            IndiaUnpaidDayBasis.Thirty => "{0}: days without pay come off at 1/30 of monthly pay.".TranslateFormat(month),
            IndiaUnpaidDayBasis.TwentySix => "{0}: days without pay come off at 1/26 of monthly pay.".TranslateFormat(month),
            _ => "{0} has {1} days. Days without pay come off at 1/{1} of monthly pay.".TranslateFormat(month, wageEnd.Day),
        };

        IndiaWageRules rules = Table?.Wages ?? new IndiaWageRules();
        OvertimeNote = rules.OvertimeMultiplier == 2m
            ? "Overtime is paid at twice the normal rate: Code wages ÷ {0} days ÷ {1} hours × 2.".TranslateFormat(Number(rules.OvertimeDaysPerMonth), Number(rules.OvertimeHoursPerDay))
            : "Overtime is paid at {2} times the normal rate: Code wages ÷ {0} days ÷ {1} hours × {2}.".TranslateFormat(
                Number(rules.OvertimeDaysPerMonth), Number(rules.OvertimeHoursPerDay), Number(rules.OvertimeMultiplier));
        OtherPayTip = "Paid as {0}".TranslateFormat(OtherPayComponent(setup).Name.Translate());
    }

    /// <summary>The one-off component the Other pay column is paid as: the setup's first one-off pay that isn't the bonus.</summary>
    private static CoreComponent OtherPayComponent(IndiaPayrollSetup setup) =>
        setup.Components.FirstOrDefault(c => c.PaidAs == IndiaComponentPaidAs.OneOff && !string.Equals(c.Id, CoreComponent.BonusId, StringComparison.OrdinalIgnoreCase))
        ?? CoreComponent.Defaults().First(c => c.Id == "commission");

    // Puts what was typed on the draft's lines and works the run out again, so each gross follows the typing.
    private void ApplyAttendance()
    {
        if (_applying || _draft == null || Data is not { } data)
            return;

        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        string other = OtherPayComponent(setup).Id;
        string error = string.Empty;
        foreach (IndiaPayRunAttendanceRow row in Attendance)
        {
            PayRunLine? line = _draft.Lines.FirstOrDefault(l => l.EmployeeId == row.EmployeeId);
            if (line?.India is not { } india)
                continue;

            if (!TryCount(row.DaysWithoutPay, out decimal days) || !TryCount(row.OvertimeHours, out decimal hours)
                || !IndiaPayText.TryAmount(row.Bonus, out decimal bonus) || !IndiaPayText.TryAmount(row.OtherPay, out decimal otherPay))
            {
                error = error.Length > 0 ? error : "{0}: enter numbers only.".TranslateFormat(row.Name);
                continue;
            }

            if (bonus < 0m || otherPay < 0m)
            {
                error = error.Length > 0 ? error : "{0}: amounts can't be below zero.".TranslateFormat(row.Name);
                continue;
            }

            if (india.DaysInMonth > 0 && days > india.DaysInMonth)
            {
                error = error.Length > 0 ? error : "{0} has more days without pay than the month has.".TranslateFormat(row.Name);
                continue;
            }

            india.DaysWithoutPay = days;
            india.OvertimeHours = hours;
            line.Bonus = bonus;
            india.BonusYear = bonus > 0m && _bonuses?.ContainsKey(line.EmployeeId) == true ? _bonusYear : null;
            india.OneOffs = otherPay > 0m ? [new IndiaComponentAmount { ComponentId = other, Amount = otherPay }] : [];
        }

        if (error.Length == 0)
        {
            try
            {
                _payroll.Recalculate(data, _draft);
            }
            catch (IndiaPayrollNotSupportedException ex)
            {
                error = CantWorkOut(ex);
            }
        }

        AttendanceError = error;
        ShowWorkedOut();
    }

    private void ShowWorkedOut()
    {
        if (_draft == null)
            return;

        foreach (IndiaPayRunAttendanceRow row in Attendance)
        {
            if (_draft.Lines.FirstOrDefault(l => l.EmployeeId == row.EmployeeId) is not { India: { } india } line)
                continue;
            row.MonthlyPay = IndiaPayText.Amount(MonthlyPay(india));
            row.DaysPaid = Number(Math.Max(0m, india.DaysPaid));
            row.Gross = IndiaPayText.Amount(line.GrossPay);
        }

        TotalGross = IndiaPayText.Amount(_draft.TotalGross);
    }

    private static bool TryCount(string? text, out decimal count)
    {
        count = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        return decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out count) && count >= 0m;
    }

    #endregion
}
