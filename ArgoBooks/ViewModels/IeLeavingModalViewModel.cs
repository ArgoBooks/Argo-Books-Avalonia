using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>An Irish employee leaving (IE13): the last day, the reason, the final pay and what goes to Revenue and NAERSA.</summary>
public partial class IeLeavingModalViewModel : ViewModelBase, ICompanyWindow
{
    private readonly IePayrollRateService _rates;
    private readonly IePayrollService _service;
    private readonly Func<bool> _hasPayroll;
    private readonly Action _openRun;
    private Employee? _employee;
    private IeLeaving? _entered;
    private DateTime _payDate;
    private bool _paysOnItsOwn;
    private bool _loading;
    private bool _leaveTyped;

    /// <param name="asOf">The day the window counts from, today unless a test or the screens tool picks another.</param>
    /// <param name="rates">The Irish editions; null uses the shared ones.</param>
    /// <param name="hasPayroll">Whether the plan unlocks payroll; null asks the app.</param>
    /// <param name="openRun">Opens Run payroll for a final pay that goes in the regular run; null opens the app's window.</param>
    public IeLeavingModalViewModel(DateTime? asOf = null, IePayrollRateService? rates = null, Func<bool>? hasPayroll = null, Action? openRun = null)
    {
        AsOf = asOf;
        _rates = rates ?? IePayrollRateService.Shared;
        _service = new IePayrollService(rates: _rates, errorLogger: App.ErrorLogger);
        _hasPayroll = hasPayroll ?? (() => App.HasPayrollFeatures);
        _openRun = openRun ?? IePayrollWindows.OpenRunPayroll;
    }

    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    /// <summary>The wait for the first read of the Irish editions, after which the final pay is worked out.</summary>
    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>Raised after the leaving is saved or a final pay run is made, so the pages refresh.</summary>
    public event EventHandler? LeavingChanged;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    /// <summary>The employee the window is open on.</summary>
    public Employee? Employee => _employee;

    [ObservableProperty]
    private DateTimeOffset? _lastDay;

    /// <summary>The reasons in the order of <see cref="IeLeavingReason"/>, so the index is the reason.</summary>
    public IReadOnlyList<string> Reasons { get; } =
    [
        "Resigned".Translate(), "Dismissed".Translate(), "Redundancy".Translate(), "Contract ended".Translate(), "Retired".Translate(), "Died".Translate(),
        "Never started".Translate(),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDied), nameof(IsNeverStarted), nameof(AsksLeave))]
    private int _reasonIndex;

    private IeLeavingReason Reason => ReasonIndex >= 0 && ReasonIndex < Reasons.Count ? (IeLeavingReason)ReasonIndex : IeLeavingReason.Resigned;

    public bool IsDied => Reason == IeLeavingReason.Died;

    public bool IsNeverStarted => Reason == IeLeavingReason.NeverStarted;

    public bool AsksLeave => !IsNeverStarted;

    [ObservableProperty]
    private DateTimeOffset? _dateOfDeath;

    [ObservableProperty]
    private string _untakenLeave = string.Empty;

    [ObservableProperty]
    private string _leaveHelp = string.Empty;

    /// <summary>The dates, reason and leave can change only until the final pay is recorded.</summary>
    [ObservableProperty]
    private bool _canEditLeaving = true;

    [ObservableProperty]
    private string _dueLine = string.Empty;

    [ObservableProperty]
    private bool _hasPay;

    [ObservableProperty]
    private IReadOnlyList<IeLeavingLine> _earnings = [];

    [ObservableProperty]
    private IReadOnlyList<IeLeavingLine> _deductions = [];

    [ObservableProperty]
    private string _netPay = string.Empty;

    [ObservableProperty]
    private string _prsiLine = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<string> _sends = [];

    [ObservableProperty]
    private string _summaryLine = string.Empty;

    [ObservableProperty]
    private string _finalRunText = string.Empty;

    [ObservableProperty]
    private string _error = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _canSave;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddToRunCommand))]
    private bool _canAddToRun;

    public void Open(Employee employee)
    {
        _employee = employee;
        Title = "Leaving · {0}".TranslateFormat(employee.Name);
        OnPropertyChanged(nameof(Employee));

        _loading = true;
        try
        {
            IeLeaving? saved = employee.Ie?.Leaving;
            LastDay = IeEmployeeText.Offset(saved?.LastDay ?? Today);
            ReasonIndex = (int)(saved?.Reason ?? IeLeavingReason.Resigned);
            DateOfDeath = IeEmployeeText.Offset(saved?.DateOfDeath);
            _leaveTyped = saved?.UntakenLeaveDays != null;
            UntakenLeave = saved?.UntakenLeaveDays is { } days ? IeEmployeeText.Count(days) : string.Empty;
            Error = string.Empty;
        }
        finally
        {
            _loading = false;
        }

        IsOpen = true;
        if (_rates.IsLoaded)
        {
            Refill();
            return;
        }

        RatesLoaded = RecalculateOnceReadAsync();
    }

    private void Refill()
    {
        if (!_leaveTyped)
            FillLeave();
        Recalculate();
    }

    private async Task RecalculateOnceReadAsync()
    {
        try
        {
            await _rates.LoadAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadIeRates");
        }

        if (IsOpen)
            Refill();
    }

    /// <summary>Opens the window for the employee a Due dates row names; does nothing when nobody has the id.</summary>
    public void OpenFor(string? employeeId)
    {
        if (Data?.Employees.FirstOrDefault(e => e.Id == employeeId) is { } employee)
            Open(employee);
    }

    /// <summary>Tells the pages the leaving changed.</summary>
    protected void RaiseLeavingChanged() => LeavingChanged?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        _employee = null;
        _entered = null;
    }

    partial void OnLastDayChanged(DateTimeOffset? value) => Refill();

    partial void OnReasonIndexChanged(int value) => Recalculate();

    partial void OnDateOfDeathChanged(DateTimeOffset? value) => Recalculate();

    partial void OnUntakenLeaveChanged(string value)
    {
        if (!_loading)
            _leaveTyped = true;
        Recalculate();
    }

    // The leave balance at the last day, which the user can change; set quietly so it still follows the last day until they do.
    private void FillLeave()
    {
        if (_loading || _employee is not { } employee || Data is not { } data || LastDay is not { } lastDay || !_rates.IsLoaded
            || _rates.GetForDate(lastDay.Date) is not { } table)
            return;

        IeLeaveBalance balance = IeLeave.Balance(employee, lastDay.Date, IeDatedLine.For(data.PayRuns, employee.Id), table.Wages);
        _loading = true;
        try
        {
            UntakenLeave = IeEmployeeText.Count(balance.Untaken);
        }
        finally
        {
            _loading = false;
        }
    }

    private void Clear()
    {
        _entered = null;
        Earnings = [];
        Deductions = [];
        NetPay = string.Empty;
        PrsiLine = string.Empty;
        Sends = [];
        SummaryLine = string.Empty;
        DueLine = string.Empty;
        LeaveHelp = string.Empty;
        HasPay = false;
        Error = string.Empty;
        CanSave = false;
        CanAddToRun = false;
        FinalRunText = "Add to the run".Translate();
    }

    private void Fail(string error)
    {
        HasPay = false;
        Error = error;
    }

    // Works the final pay out again from what is entered, on a copy of the employee and the company that nothing saves.
    private void Recalculate()
    {
        if (_loading || !IsOpen || _employee is not { Ie: { } ie } employee || Data is not { } data || !_rates.IsLoaded)
            return;

        Clear();
        if (!IeFrequencies.IsIrish(employee.PayFrequency))
        {
            Fail("Choose how often {0} is paid in the employee window first.".TranslateFormat(FirstName(employee)));
            return;
        }

        PayFrequency frequency = employee.PayFrequency;
        PayRun? recorded = FinalRun(data, employee);
        CanEditLeaving = recorded == null;
        if (LastDay is not { } picked)
        {
            Fail("Enter the last day.".Translate());
            return;
        }

        DateTime lastDay = picked.Date;
        if (Reason != IeLeavingReason.NeverStarted && employee.StartDate is { } started && lastDay < started.Date)
        {
            Fail("The last day is before {0} started.".TranslateFormat(FirstName(employee)));
            return;
        }

        if (!IeEmployeeText.IsAmount(IsNeverStarted ? null : UntakenLeave))
        {
            Fail("Enter the days of annual leave not taken, like 3.".Translate());
            return;
        }

        _entered = new IeLeaving
        {
            LastDay = lastDay,
            Reason = Reason,
            DateOfDeath = IsDied ? DateOfDeath?.Date : null,
            UntakenLeaveDays = IsNeverStarted ? 0m : IeEmployeeText.AmountOf(UntakenLeave),
            DailyRate = ie.Leaving?.DailyRate,
        };
        CanSave = recorded == null;
        ShowLeaveHelp(data, employee, lastDay);

        IePayDays? payDays = data.Settings.Company.IePayroll?.PayDaysFor(frequency);
        _payDate = recorded?.PayDate.Date ?? PayDateFor(frequency, lastDay, payDays);
        IePayPeriod period = IePeriods.For(frequency, _payDate, payDays, employee.StartDate ?? _payDate);
        bool standing = IePayrollService.IsSecondRun(data, frequency, _payDate);
        bool paid = data.PayRuns.Any(r => IePayrollService.Stands(r) && r.Lines.Any(l => l.EmployeeId == employee.Id && l.Ie is { } line
            && line.Frequency == frequency && line.TaxYear == period.TaxYear && line.PeriodNumber == period.PeriodNumber));
        _paysOnItsOwn = standing || IsNeverStarted;

        Employee preview = JsonSerializer.Deserialize<Employee>(JsonSerializer.Serialize(employee))!;
        preview.Ie!.Leaving = _entered;
        preview.EndDate = recorded != null ? employee.EndDate : lastDay;
        var previewData = new CompanyData
        {
            Settings = data.Settings,
            Employees = [.. data.Employees.Select(e => e.Id == employee.Id ? preview : e)],
            PayRuns = data.PayRuns,
            IePayrollFilings = data.IePayrollFilings,
        };

        PayRun? final;
        try
        {
            final = recorded ?? BuildFinalRun(previewData, preview, _payDate);
        }
        catch (IePayrollNotSupportedException ex)
        {
            Fail("Argo Books can't work out the final pay: {0}.".TranslateFormat(ex.Message.TrimEnd('.')));
            return;
        }

        if (final?.Lines.FirstOrDefault(l => l.EmployeeId == employee.Id) is not { Ie: { } finalLine } line)
        {
            Fail("The Irish payroll rates don't cover {0}.".TranslateFormat(PayrollDateText.LongDate(_payDate)));
            return;
        }

        string name = FirstName(employee);
        DueLine = DueText(name, frequency, period, recorded, standing, paid);
        ShowPay(line, finalLine, frequency, period, name);
        ShowSends(employee, finalLine, name);
        SummaryLine = "{0}'s {1} Employment Detail Summary is in their myAccount from January {2}.".TranslateFormat(name, period.TaxYear, period.TaxYear + 1);

        if (recorded != null)
        {
            FinalRunText = "Final pay recorded".Translate();
            return;
        }

        FinalRunText = _paysOnItsOwn ? "Make the final pay run".Translate() : frequency switch
        {
            PayFrequency.Weekly => "Add to the week {0} run".TranslateFormat(period.PeriodNumber),
            PayFrequency.Monthly => "Add to the {0} run".TranslateFormat(PayrollDateText.MonthName(_payDate)),
            _ => "Add to the period {0} run".TranslateFormat(period.PeriodNumber),
        };
        CanAddToRun = true;
    }

    private void ShowLeaveHelp(CompanyData data, Employee employee, DateTime lastDay)
    {
        if (IsNeverStarted || _rates.GetForDate(lastDay) is not { } table)
            return;
        IeLeaveBalance balance = IeLeave.Balance(employee, lastDay, IeDatedLine.For(data.PayRuns, employee.Id), table.Wages);
        LeaveHelp = "The leave balance gives {0}: {1} days earned this leave year and {2} taken.".TranslateFormat(
            IeEmployeeText.Count(balance.Untaken), IeEmployeeText.Count(IeLeave.RoundToHalfDay(balance.Earned)), IeEmployeeText.Count(balance.Taken));
    }

    // Someone who never started gets a submission with no pay, so their line pays no days and no leave.
    private PayRun? BuildFinalRun(CompanyData data, Employee employee, DateTime payDate)
    {
        PayRun? run = _service.CreateFinalRun(data, employee, payDate);
        if (run == null || employee.Ie?.Leaving?.Reason != IeLeavingReason.NeverStarted)
            return run;

        foreach (PayRunLine line in run.Lines.Where(l => l.Ie != null))
        {
            line.Ie!.DaysPaid = 0m;
            line.Ie.UntakenLeaveDays = 0m;
        }

        _service.Recalculate(data, run);
        return run;
    }

    private string DueText(string name, PayFrequency frequency, IePayPeriod period, PayRun? recorded, bool standing, bool paid)
    {
        string day = PayrollDateText.WithDay(_payDate, PayrollDateText.LongDate(_payDate));
        if (recorded != null)
            return "{0}'s final pay is recorded in the run for {1}.".TranslateFormat(name, day);
        if (IsNeverStarted)
            return "{0} never started, so Revenue gets a payslip with no pay and the leave date, in a run for {1}.".TranslateFormat(name, day);
        if (standing)
        {
            return paid
                ? "{0} was already paid in the run for {1}, so the final pay is a run of its own.".TranslateFormat(name, day)
                : "The run for {1} is already recorded without {0}, so the final pay is a run of its own.".TranslateFormat(name, day);
        }

        return frequency switch
        {
            PayFrequency.Weekly => "{0}'s final pay is in the weekly run for {1} (week {2}).".TranslateFormat(name, day, period.PeriodNumber),
            PayFrequency.Biweekly => "{0}'s final pay is in the fortnightly run for {1} (period {2}).".TranslateFormat(name, day, period.PeriodNumber),
            PayFrequency.FourWeekly => "{0}'s final pay is in the four-weekly run for {1} (period {2}).".TranslateFormat(name, day, period.PeriodNumber),
            _ => "{0}'s final pay is in the monthly run for {1}.".TranslateFormat(name, day),
        };
    }

    private void ShowPay(PayRunLine line, IePayLine ie, PayFrequency frequency, IePayPeriod period, string name)
    {
        var earnings = new List<IeLeavingLine>();
        foreach (IePayItemLine item in ie.Items.Where(i => i.Amount != 0m))
            earnings.Add(new IeLeavingLine(ItemName(item, ie, frequency, period), IeEmployeeText.Amount(item.Amount)));
        earnings.Add(new IeLeavingLine("Gross".Translate(), IeEmployeeText.Amount(line.GrossPay), IsTotal: true));
        Earnings = earnings;

        var deductions = new List<IeLeavingLine>();
        foreach (PayrollStatutoryLine statutory in ie.Statutory.Where(s => s.Employee != 0m))
            deductions.Add(new IeLeavingLine(statutory.Name.Translate(), IeEmployeeText.Amount(-statutory.Employee)));
        foreach (IeDeductionLine deduction in ie.Deductions.Where(d => d.Amount != 0m))
            deductions.Add(new IeLeavingLine(deduction.Name.Translate(), IeEmployeeText.Amount(-deduction.Amount)));
        Deductions = deductions;

        NetPay = IeEmployeeText.Amount(line.NetPay);
        PrsiLine = PrsiText(ie, name);
        HasPay = true;
    }

    // The pay for the period is named by its week or month, and leave not taken shows its days and daily rate, which is what the employee checks.
    private static string ItemName(IePayItemLine item, IePayLine ie, PayFrequency frequency, IePayPeriod period)
    {
        if (item.Kind is IePayItemKind.Salary or IePayItemKind.Hours)
        {
            return frequency switch
            {
                PayFrequency.Weekly => "Week {0} pay".TranslateFormat(period.PeriodNumber),
                PayFrequency.Monthly => "{0} pay".TranslateFormat(PayrollDateText.MonthName(period.NormalPayDay)),
                _ => "Period {0} pay".TranslateFormat(period.PeriodNumber),
            };
        }

        if (item.Kind == IePayItemKind.UntakenLeave && ie.UntakenLeaveDays > 0m)
        {
            string rate = IeEmployeeText.Amount(Math.Round(item.Amount / ie.UntakenLeaveDays, 2, MidpointRounding.AwayFromZero));
            return ie.UntakenLeaveDays == 1m
                ? "{0} (1 day at {1})".TranslateFormat(item.Name.Translate(), rate)
                : "{0} ({1} days at {2})".TranslateFormat(item.Name.Translate(), IeEmployeeText.Count(ie.UntakenLeaveDays), rate);
        }

        return item.Name.Translate();
    }

    // Leave not taken adds its own insurable weeks after the period's, so with two subclasses the second is the leave's.
    private static string PrsiText(IePayLine ie, string name)
    {
        IePrsiWorking prsi = ie.Prsi;
        if (prsi.Exempt)
            return "PRSI: none, {0} is exempt.".TranslateFormat(name);
        int total = prsi.Weeks.Sum(w => w.Weeks);
        if (total == 0)
            return string.Empty;

        bool leave = ie.Items.Any(i => i.Kind == IePayItemKind.UntakenLeave && i.Amount != 0m);
        if (leave && prsi.Weeks.Count == 2)
        {
            return prsi.Weeks[0].Weeks == 1
                ? "PRSI: {0} weeks, {1} for {2}'s last week and {3} for the leave.".TranslateFormat(total, prsi.Weeks[0].Subclass, name, prsi.Weeks[1].Subclass)
                : "PRSI: {0} weeks, {1} for the {2} weeks worked and {3} for the leave.".TranslateFormat(total, prsi.Weeks[0].Subclass, prsi.Weeks[0].Weeks,
                    prsi.Weeks[1].Subclass);
        }

        if (prsi.Weeks.Count == 1)
        {
            return total == 1
                ? "PRSI: 1 week at {0}.".TranslateFormat(prsi.Weeks[0].Subclass)
                : "PRSI: {0} weeks at {1}.".TranslateFormat(total, prsi.Weeks[0].Subclass);
        }

        string parts = string.Join(", ", prsi.Weeks.Select(w => "{0} for {1}".TranslateFormat(w.Subclass, w.Weeks == 1
            ? "1 week".Translate()
            : "{0} weeks".TranslateFormat(w.Weeks))));
        return "PRSI: {0} weeks, {1}.".TranslateFormat(total, parts);
    }

    private void ShowSends(Employee employee, IePayLine ie, string name)
    {
        var sends = new List<string>();
        if (IsNeverStarted)
            sends.Add("Revenue: a payslip with no pay and {0}'s leave date.".TranslateFormat(name));
        else if (IsDied)
            sends.Add("Revenue: {0}'s leave date on this payslip.".TranslateFormat(name));
        else
            sends.Add("Revenue: {0}'s leave date on this payslip. There is no P45: Revenue gives their next employer their pay and tax to date.".TranslateFormat(name));
        if (ie.MyFutureFund != null)
            sends.Add("MyFutureFund: {0}'s exit date in this pay date's contribution file.".TranslateFormat(name));
        string employmentId = employee.Ie?.EmploymentId.Trim() ?? string.Empty;
        if (employmentId.Length > 0)
            sends.Add("Employment ID {0} closes. A payment after today uses the same ID.".TranslateFormat(employmentId));
        Sends = sends;
    }

    /// <summary>The pay day of the run the final pay goes in: the payroll's next pay day on or after the last day, or that month's pay day.</summary>
    private DateTime PayDateFor(PayFrequency frequency, DateTime lastDay, IePayDays? days)
    {
        DayOfWeek weekday = days?.Weekday ?? DayOfWeek.Friday;
        if (frequency == PayFrequency.Monthly)
            return MonthlyPayDay(lastDay.Year, lastDay.Month, days);
        if (frequency == PayFrequency.Weekly)
            return IePeriods.NormalPayDay(frequency, lastDay, weekday);

        foreach (int year in new[] { lastDay.Year, lastDay.Year + 1 })
        {
            DateTime next = IePeriods.PayDays(frequency, year, weekday, days?.FirstPayDate).FirstOrDefault(d => d.Date >= lastDay);
            if (next != default)
                return next.Date;
        }

        return IePeriods.NormalPayDay(frequency, lastDay, weekday);
    }

    private DateTime MonthlyPayDay(int year, int month, IePayDays? days)
    {
        int daysInMonth = DateTime.DaysInMonth(year, month);
        DateTime day = new(year, month, daysInMonth);
        switch (days?.MonthlyRule ?? IeMonthlyPayDay.LastFriday)
        {
            case IeMonthlyPayDay.DayOfMonth:
                return new DateTime(year, month, Math.Clamp(days!.DayOfMonth, 1, daysInMonth));
            case IeMonthlyPayDay.LastWorkingDay:
                IePayrollRateTable? table = _rates.GetForDate(day);
                while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || table?.IsPublicHoliday(day) == true)
                    day = day.AddDays(-1);
                return day;
            default:
                while (day.DayOfWeek != DayOfWeek.Friday)
                    day = day.AddDays(-1);
                return day;
        }
    }

    /// <summary>The run that stands holding the employee's final pay, or null before it is recorded.</summary>
    private static PayRun? FinalRun(CompanyData data, Employee employee) =>
        data.PayRuns
            .Where(IePayrollService.Stands)
            .OrderBy(r => r.PayDate)
            .LastOrDefault(r => r.Lines.Any(l => l.EmployeeId == employee.Id && l.Ie?.IsFinal == true));

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (_employee is not { Ie: { } ie } employee || _entered is not { } leaving)
            return;

        HistoryValues history = HistoryFields.IeLeavingDetails.Capture(employee);
        var before = new LeavingState(employee.EndDate, employee.IsArchived, ie.Leaving?.Copy());
        Apply(employee, leaving);
        var after = new LeavingState(employee.EndDate, employee.IsArchived, ie.Leaving?.Copy());
        App.CompanyManager?.MarkAsChanged();
        HistoryFields.IeLeavingDetails.Note(history, employee);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Leaving for {0}".TranslateFormat(employee.Name),
            () => Restore(employee, before),
            () => Restore(employee, after)));

        Close();
        Changed();
    }

    /// <summary>Puts the final pay in the regular run when that run is still to be made, or records a final pay run of its own when it isn't.</summary>
    [RelayCommand(CanExecute = nameof(CanAddToRun))]
    private void AddToRun()
    {
        if (!_hasPayroll())
        {
            App.OpenPayrollUpgrade();
            return;
        }

        if (!_paysOnItsOwn)
        {
            Save();
            _openRun();
            return;
        }

        MakeFinalRun();
    }

    private void MakeFinalRun()
    {
        if (_employee is not { Ie: { } ie } employee || _entered is not { } leaving || Data is not { } data)
            return;

        HistoryValues history = HistoryFields.IeLeavingDetails.Capture(employee);
        var before = new LeavingState(employee.EndDate, employee.IsArchived, ie.Leaving?.Copy());
        Apply(employee, leaving);
        PayRun? run;
        try
        {
            run = BuildFinalRun(data, employee, _payDate);
        }
        catch (IePayrollNotSupportedException ex)
        {
            Set(employee, before);
            Error = "Argo Books can't work out the final pay: {0}.".TranslateFormat(ex.Message.TrimEnd('.'));
            return;
        }

        if (run == null)
        {
            Set(employee, before);
            return;
        }

        // A note that stops approval in Run payroll stops it here too, so Revenue never gets a final pay it would refuse.
        if (_service.Notes.FirstOrDefault(n => n.Blocks) is { } blocking && _rates.GetForDate(_payDate) is { } table)
        {
            Set(employee, before);
            Error = IeEngineNotes.Sentence(blocking, employee.PayFrequency, Today)
                .TranslateFormat(IeEngineNotes.Arguments(blocking, employee.Name, table, employee.PayFrequency, _payDate));
            return;
        }

        data.PayRuns.Add(run);
        List<Expense> expenses = _service.ApproveAndRecord(data, run);
        var after = new LeavingState(employee.EndDate, employee.IsArchived, ie.Leaving?.Copy());
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunApproved, PayRunModalsViewModel.TelemetryRegionFor(PayrollRegion.Ireland));
        App.CompanyManager?.MarkAsChanged();
        HistoryFields.IeLeavingDetails.Note(history, employee);

        // Undo takes the run, its wage expense, the archiving and the leaving back together, or the employee would be left archived with nothing paid.
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Final pay for {0}".TranslateFormat(employee.Name),
            () =>
            {
                data.PayRuns.RemoveRecord(run);
                PayrollService.RemoveWageExpenses(data, expenses);
                Restore(employee, before);
            },
            () =>
            {
                data.PayRuns.RestoreRecord(run);
                PayrollService.RestoreWageExpenses(data, expenses);
                Restore(employee, after);
            }));

        Close();
        Changed();
    }

    private void Changed()
    {
        RaiseLeavingChanged();
        App.IePayrollHub?.RaiseChanged();
    }

    private static void Apply(Employee employee, IeLeaving leaving)
    {
        employee.Ie!.Leaving = leaving.Copy();
        employee.EndDate = leaving.LastDay.Date;
    }

    private static void Set(Employee employee, LeavingState state)
    {
        employee.EndDate = state.EndDate;
        employee.IsArchived = state.Archived;
        employee.Ie!.Leaving = state.Leaving?.Copy();
    }

    private void Restore(Employee employee, LeavingState state)
    {
        Set(employee, state);
        App.CompanyManager?.MarkAsChanged();
        Changed();
    }

    private static string FirstName(Employee employee) =>
        employee.Ie?.FirstName.Trim() is { Length: > 0 } first ? first : employee.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? employee.Name;

    private sealed record LeavingState(DateTime? EndDate, bool Archived, IeLeaving? Leaving);
}
