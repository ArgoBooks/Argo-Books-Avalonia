using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Run payroll window for a company in Singapore: the wage month and pay date, the hours and extra pay, then every line to review before approving.</summary>
public partial class SgPayRunModalViewModel : ViewModelBase, ICompanyWindow
{
    private const string Currency = "SGD";

    /// <summary>The kinds of deduction the Other pay editor offers, with the English name kept on the line.</summary>
    private static readonly (SgDeductionKind Kind, string Name)[] DeductionKinds =
    [
        (SgDeductionKind.Advance, "Advance"),
        (SgDeductionKind.Loan, "Loan"),
        (SgDeductionKind.Damage, "Damage or loss"),
        (SgDeductionKind.Accommodation, "Accommodation and amenities"),
        (SgDeductionKind.Absence, "Unauthorised absence"),
        (SgDeductionKind.Other, "Other, with written consent"),
    ];

    private readonly SgPayrollRateService _rates;
    private readonly SgPayrollService _payroll;
    private PayRun? _draft;
    private int _openRequests;
    private bool _applying;
    private List<SgPayItem> _oneOffItems = [];

    public SgPayRunModalViewModel(SgPayrollRateService? rates = null, DateTime? asOf = null)
    {
        _rates = rates ?? SgPayrollRateService.Shared;
        _payroll = new SgPayrollService(rates: _rates, errorLogger: App.ErrorLogger);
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

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private static SgPayrollSetup SetupOf(CompanyData data) => data.Settings.Company.SgPayroll ?? new SgPayrollSetup();

    private SgPayrollRateTable? TableFor(DateTime month) => _rates.IsLoaded ? _rates.GetForDate(MonthOf(month)) : null;

    /// <summary>The draft the window is working on, for tests.</summary>
    internal PayRun? Draft => _draft;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private bool _isLoadingRates;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMonthStep), nameof(IsHoursStep), nameof(IsReviewStep), nameof(BackText), nameof(NextText), nameof(CanGoNext))]
    private int _step = 1;

    public bool IsMonthStep => Step == 1;

    public bool IsHoursStep => Step == 2;

    public bool IsReviewStep => Step == 3;

    public string BackText => Step == 1 ? "Cancel".Translate() : "Back".Translate();

    public string NextText => Step == 3 ? "Approve".Translate() : "Next".Translate();

    public bool CanGoNext => !IsLoadingRates && Step switch
    {
        1 => !HasNobodyToPay && SelectedMonth != null && PayDateError == null && BlockingError.Length == 0,
        2 => HoursError.Length == 0,
        _ => HoursError.Length == 0 && Blocks.Count == 0,
    };

    #region Step 1: the month

    public ObservableCollection<SgPayRunMonthOption> MonthOptions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private SgPayRunMonthOption? _selectedMonth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private DateTimeOffset? _payDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private string? _payDateError;

    [ObservableProperty]
    private string _rateEditionNote = string.Empty;

    /// <summary>Why the run can't be worked out for this month, such as no rates covering it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private string _blockingError = string.Empty;

    public ObservableCollection<PayRunEmployeeSelection> SelectableEmployees { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNobodyToPay), nameof(CanGoNext))]
    private string _noEmployeesMessage = string.Empty;

    public bool HasNobodyToPay => NoEmployeesMessage.Length > 0;

    partial void OnSelectedMonthChanged(SgPayRunMonthOption? value)
    {
        if (value == null || Data is not { } data)
            return;

        RefreshRateEdition();
        DateTime payDate = DefaultPayDate(data, value);
        if (PayDate?.Date == payDate)
            RefreshPayDateError();
        else
            PayDate = new DateTimeOffset(payDate);
        LoadSelectableEmployees(data, value.Month);
    }

    partial void OnPayDateChanged(DateTimeOffset? value) => RefreshPayDateError();

    #endregion

    #region Step 2: hours and pay

    public ObservableCollection<SgPayRunHoursRow> Rows { get; } = [];

    [ObservableProperty]
    private string _monthNote = string.Empty;

    [ObservableProperty]
    private string _totalGross = string.Empty;

    [ObservableProperty]
    private string _overtimeNote = string.Empty;

    [ObservableProperty]
    private string _restDayNote = string.Empty;

    /// <summary>Why the typed figures can't be worked out, or empty when they can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private string _hoursError = string.Empty;

    /// <summary>The one-off pay items the Other pay editor offers, by name.</summary>
    public IReadOnlyList<string> OneOffItemNames => [.. _oneOffItems.Select(i => i.Name.Translate())];

    /// <summary>The kinds of deduction the Other pay editor offers, by name.</summary>
    public IReadOnlyList<string> DeductionKindNames { get; } = [.. DeductionKinds.Select(k => k.Name.Translate())];

    #endregion

    #region Opening and closing

    public void Open()
    {
        int request = ++_openRequests;
        _draft = null;
        Step = 1;
        Rows.Clear();
        ClearReview();
        HoursError = string.Empty;
        BlockingError = string.Empty;
        IsOpen = true;

        if (_rates.IsLoaded)
        {
            IsLoadingRates = false;
            Start();
            return;
        }

        IsLoadingRates = true;
        RateEditionNote = "Loading the Singapore payroll rates...".Translate();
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
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadSgRates");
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

        MonthOptions.Clear();
        DateTime next = NextMonthToPay(data);
        MonthOptions.Add(Option(data, next));
        foreach (DateTime paid in data.PayRuns.Where(r => r.Lines.Any(l => l.Sg != null) && SgPayrollService.Stands(r))
                     .Select(SgPayrollService.WageMonthOf).Where(m => m != next).Distinct().OrderDescending().Take(12))
        {
            MonthOptions.Add(Option(data, paid));
        }

        SelectedMonth = null;
        SelectedMonth = MonthOptions[0];
    }

    private static SgPayRunMonthOption Option(CompanyData data, DateTime month)
    {
        bool second = SgPayrollService.IsSecondRun(data, month);
        return new SgPayRunMonthOption(month, second, second ? "Another run for {0}".TranslateFormat(MonthYear(month)) : MonthYear(month));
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
        MonthOptions.Clear();
        SelectableEmployees.Clear();
        Rows.Clear();
        ClearReview();
    }

    // The month after the last one paid, or with nothing paid yet the month being worked in; a leaver's one-person final pay doesn't move it on.
    private DateTime NextMonthToPay(CompanyData data)
    {
        DateTime? lastPaid = data.PayRuns
            .Where(r => r.Lines.Any(l => l.Sg != null) && SgPayrollService.Stands(r) && !IsFinalRun(data, r))
            .Select(r => (DateTime?)SgPayrollService.WageMonthOf(r))
            .Max();
        return lastPaid is { } last ? last.AddMonths(1) : MonthOf(Today);
    }

    private static bool IsFinalRun(CompanyData data, PayRun run) =>
        run.Lines.Count == 1
        && data.Employees.FirstOrDefault(e => e.Id == run.Lines[0].EmployeeId)?.Sg?.Leaving is { } leaving
        && MonthOf(leaving.LastDay) == SgPayrollService.WageMonthOf(run);

    // Another run for a month already over is paid now, not on that month's old pay day.
    private DateTime DefaultPayDate(CompanyData data, SgPayRunMonthOption option)
    {
        if (TableFor(option.Month) is not { } table)
            return option.Month.AddMonths(1).AddDays(-1);
        DateTime payDate = SgPayrollService.DefaultPayDate(SetupOf(data), option.Month, table);
        return option.IsSecondRun && payDate < Today ? Today : payDate;
    }

    private void LoadSelectableEmployees(CompanyData data, DateTime month)
    {
        SelectableEmployees.Clear();
        NoEmployeesMessage = string.Empty;
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        foreach (Employee e in data.Employees.Where(e => e.StartDate?.Date <= monthEnd || e.StartDate == null))
        {
            DateTime? lastDay = SgEarnings.LastDay(e);
            if (lastDay < month || (e.IsArchived && lastDay == null))
                continue;

            string job = e.Sg?.JobTitle ?? string.Empty;
            SelectableEmployees.Add(new PayRunEmployeeSelection
            {
                Id = e.Id,
                Name = e.Name,
                Detail = lastDay is { } leaving
                    ? job.Length > 0 ? "{0} · Leaving {1}".TranslateFormat(job, SgDate(leaving)) : "Leaving on {0}".TranslateFormat(SgDate(leaving))
                    : job,
                IsSelected = true,
            });
        }

        if (SelectableEmployees.Count == 0)
        {
            NoEmployeesMessage = data.Employees.Count > 0
                ? "Nobody works for you in {0}, so there is nobody to pay.".TranslateFormat(MonthYear(month))
                : "There are no employees yet. Add one on the Employees page, then come back and run payroll.".Translate();
        }
    }

    private void RefreshPayDateError() => PayDateError = FiledPeriodText.FormError(Data, PayDate);

    private void RefreshRateEdition()
    {
        if (IsLoadingRates || SelectedMonth is not { } option)
            return;

        if (TableFor(option.Month) is not { } table)
        {
            BlockingError = "Argo Books doesn't have Singapore payroll rates for {0} yet.".TranslateFormat(MonthYear(option.Month));
            RateEditionNote = string.Empty;
            return;
        }

        BlockingError = string.Empty;
        RateEditionNote = "Worked out on the {0} payroll rates.".TranslateFormat(table.EditionId);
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
        if (Data is not { } data || PayDate is not { } payDate || SelectedMonth is not { } option)
            return false;

        List<string> chosen = [.. SelectableEmployees.Where(e => e.IsSelected).Select(e => e.Id)];
        if (chosen.Count == 0)
        {
            BlockingError = "Tick at least one employee to pay.".Translate();
            return false;
        }

        try
        {
            _draft = _payroll.CreateDraft(data, option.Month, payDate.Date, chosen);
        }
        catch (SgPayrollNotSupportedException ex)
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
            BlockingError = "Nobody you ticked works for you in {0}.".TranslateFormat(MonthYear(option.Month));
            return false;
        }

        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunDrafted, PayRunModalsViewModel.TelemetryRegionFor(PayrollRegion.Singapore));
        FillRows(data);
        return true;
    }

    private void FillRows(CompanyData data)
    {
        Rows.Clear();
        HoursError = string.Empty;
        if (_draft == null || TableFor(_draft.PeriodStart) is not { } table)
            return;

        SgPayrollSetup setup = SetupOf(data);
        _oneOffItems = [.. SgEarnings.Items(setup).Where(i => i.PaidAs == SgPaidAs.OneOff && i.Role != SgItemRole.Aws)];
        OnPropertyChanged(nameof(OneOffItemNames));
        IReadOnlyList<string> itemNames = OneOffItemNames;
        DateTime month = _draft.PeriodStart;

        _applying = true;
        foreach (PayRunLine line in _draft.Lines)
        {
            if (data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId) is not { } employee)
                continue;

            SgEmployee sg = employee.Sg ?? new SgEmployee();
            bool hourly = employee.PayType == PayType.Hourly;
            decimal monthly = SgEarnings.SalaryOn(sg, month.AddMonths(1).AddDays(-1))?.Items.Sum(i => i.MonthlyAmount) ?? 0m;
            decimal basic = SgEarnings.SalaryOn(sg, month.AddMonths(1).AddDays(-1))?.Items
                .Where(i => SgEarnings.Items(setup).FirstOrDefault(p => string.Equals(p.Id, i.ItemId, StringComparison.OrdinalIgnoreCase))?.Role == SgItemRole.Basic)
                .Sum(i => i.MonthlyAmount) ?? 0m;
            // Part-time staff paid by the hour are covered by Part 4 unless they manage.
            bool covered = hourly ? !sg.ManagerOrExecutive : SgEmploymentAct.CoveredByPart4(table.EmploymentAct, sg.Workman, sg.ManagerOrExecutive, basic);

            var row = new SgPayRunHoursRow(line.EmployeeId, line.EmployeeName, hourly, covered, ApplyHours)
            {
                ItemNames = itemNames,
                KindNames = DeductionKindNames,
                MonthlyPay = hourly ? "{0} an hour".TranslateFormat(Amount(employee.PayRate)) : Amount(monthly),
                DaysWorked = Number(EmployedDays(employee, sg, month, table)),
                Hours = Number(line.Sg?.Hours ?? 0m),
            };
            Rows.Add(row);
        }

        _applying = false;
        ShowWorkedOut();
        MonthNote = MonthNoteFor(data, setup, table);
    }

    /// <summary>The month's working days the employee is employed for, which days worked starts at.</summary>
    private static decimal EmployedDays(Employee employee, SgEmployee sg, DateTime month, SgPayrollRateTable table)
    {
        (DateTime from, DateTime to) = SgEarnings.Employed(employee, month);
        return to < from ? 0m : SgWorkCalendar.WorkingDaysBetween(sg.WorkWeek, sg.RestDay, from, to, table.Holidays);
    }

    private string MonthNoteFor(CompanyData data, SgPayrollSetup setup, SgPayrollRateTable table)
    {
        DateTime month = _draft!.PeriodStart;
        decimal days = SgWorkCalendar.WorkingDays(setup.WorkWeek, setup.RestDay, month, table.Holidays);
        List<string> others = [.. _draft.Lines
            .Select(l => data.Employees.FirstOrDefault(e => e.Id == l.EmployeeId)?.Sg)
            .OfType<SgEmployee>()
            .Where(s => s.WorkWeek != setup.WorkWeek)
            .GroupBy(s => s.WorkWeek)
            .OrderBy(g => g.Key)
            .Select(g => WeekText(g.Key, SgWorkCalendar.WorkingDays(g.Key, g.First().RestDay, month, table.Holidays)))];
        string payDate = SgDate(_draft.PayDate);
        return others.Count == 0
            ? "{0}: {1} working days. Pay date {2}.".TranslateFormat(MonthYear(month), Number(days), payDate)
            : "{0}: {1} working days ({2}). Pay date {3}.".TranslateFormat(MonthYear(month), Number(days), string.Join(", ", others), payDate);
    }

    private static string WeekText(SgWorkWeek week, decimal days) => week switch
    {
        SgWorkWeek.SixDays => "{0} on a 6-day week".TranslateFormat(Number(days)),
        SgWorkWeek.FiveAndHalfDays => "{0} on a 5½-day week".TranslateFormat(Number(days)),
        _ => "{0} on a 5-day week".TranslateFormat(Number(days)),
    };

    // Puts what was typed on the draft's lines and works the run out again, so each gross follows the typing.
    private void ApplyHours()
    {
        if (_applying || _draft == null || Data is not { } data)
            return;

        string bonusItem = SgEarnings.Items(SetupOf(data)).FirstOrDefault(i => i.Role == SgItemRole.Aws)?.Id ?? "aws";
        string error = string.Empty;
        foreach (SgPayRunHoursRow row in Rows)
        {
            PayRunLine? line = _draft.Lines.FirstOrDefault(l => l.EmployeeId == row.EmployeeId);
            if (line == null)
                continue;
            SgPayLine sg = line.Sg ??= new SgPayLine();

            if (!TryCount(row.DaysWorked, out decimal days) || !TryCount(row.Hours, out decimal hours) || !TryCount(row.OvertimeHours, out decimal overtime)
                || !TryCount(row.RestEmployerFull, out decimal employerFull) || !TryCount(row.RestEmployerHalf, out decimal employerHalf)
                || !TryCount(row.RestEmployeeFull, out decimal employeeFull) || !TryCount(row.RestEmployeeHalf, out decimal employeeHalf)
                || !TryCount(row.HolidaysWorked, out decimal holidays) || !TryAmount(row.Bonus, out decimal bonus)
                || !TryEntries(row, out List<SgEarning> oneOffs, out List<SgDeduction> deductions))
            {
                error = error.Length > 0 ? error : "{0}: enter numbers only.".TranslateFormat(row.Name);
                continue;
            }

            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == row.EmployeeId);
            decimal employed = employee == null || TableFor(_draft.PeriodStart) is not { } table
                ? days
                : EmployedDays(employee, employee.Sg ?? new SgEmployee(), _draft.PeriodStart, table);
            if (row.IsSalaried && sg.WorkingDays > 0m && days > sg.WorkingDays)
            {
                error = error.Length > 0 ? error : "{0} has more days worked than the month's {1} working days.".TranslateFormat(row.Name, Number(sg.WorkingDays));
                continue;
            }

            // Days worked left at the days employed means the whole of that time, which the engine pays exactly.
            sg.DaysWorked = row.IsHourly || days == employed ? null : days;
            sg.Hours = row.IsHourly ? hours : 0m;
            sg.OvertimeHours = overtime;
            sg.RestDays = new SgRestDays { EmployerFull = employerFull, EmployerHalf = employerHalf, EmployeeFull = employeeFull, EmployeeHalf = employeeHalf };
            sg.HolidaysWorked = holidays;
            sg.OneOffs = bonus > 0m ? [new SgEarning { ItemId = bonusItem, Amount = bonus }, .. oneOffs] : oneOffs;
            sg.Deductions = deductions;
        }

        if (error.Length == 0)
        {
            try
            {
                _payroll.Recalculate(data, _draft);
            }
            catch (SgPayrollNotSupportedException ex)
            {
                error = CantWorkOut(ex);
            }
        }

        HoursError = error;
        ShowWorkedOut();
    }

    private bool TryEntries(SgPayRunHoursRow row, out List<SgEarning> oneOffs, out List<SgDeduction> deductions)
    {
        oneOffs = [];
        deductions = [];
        foreach (SgPayRunOneOffEntry entry in row.OtherPayItems)
        {
            if (!TryAmount(entry.Amount, out decimal amount))
                return false;
            if (amount > 0m && entry.ItemIndex >= 0 && entry.ItemIndex < _oneOffItems.Count)
                oneOffs.Add(new SgEarning { ItemId = _oneOffItems[entry.ItemIndex].Id, Amount = amount });
        }

        foreach (SgPayRunDeductionEntry entry in row.Deductions)
        {
            if (!TryAmount(entry.Amount, out decimal amount))
                return false;
            if (amount > 0m && entry.KindIndex >= 0 && entry.KindIndex < DeductionKinds.Length)
                deductions.Add(new SgDeduction { Kind = DeductionKinds[entry.KindIndex].Kind, Name = DeductionKinds[entry.KindIndex].Name, Amount = amount });
        }

        return true;
    }

    private void ShowWorkedOut()
    {
        if (_draft == null)
            return;

        foreach (SgPayRunHoursRow row in Rows)
        {
            if (_draft.Lines.FirstOrDefault(l => l.EmployeeId == row.EmployeeId) is not { Sg: { } sg } line)
                continue;
            row.Gross = Amount(line.GrossPay);
            row.DaysOf = "of {0}".TranslateFormat(Number(sg.WorkingDays));
            row.RestDaySummary = RestDaySummary(sg, row.CoveredByPart4);
            row.OtherPaySummary = Amount(sg.Earnings.Where(e => sg.OneOffs.Any(o => o.ItemId == e.ItemId) && e.Role != SgItemRole.Aws).Sum(e => e.Amount)
                                         - sg.Deductions.Sum(d => d.Amount));
        }

        TotalGross = Amount(_draft.TotalGross);
        OvertimeNote = OvertimeNoteFor();
        RestDayNote = RestDayNoteFor();
    }

    private static string RestDaySummary(SgPayLine sg, bool covered)
    {
        SgRestDays rest = sg.RestDays;
        var parts = new List<string>();
        decimal yours = rest.EmployerFull + rest.EmployerHalf, theirs = rest.EmployeeFull + rest.EmployeeHalf;
        if (yours > 0m)
            parts.Add(yours == 1m ? "1 rest day, you asked".Translate() : "{0} rest days, you asked".TranslateFormat(Number(yours)));
        if (theirs > 0m)
            parts.Add(theirs == 1m ? "1 rest day, they asked".Translate() : "{0} rest days, they asked".TranslateFormat(Number(theirs)));
        if (sg.HolidaysWorked > 0m)
            parts.Add(sg.HolidaysWorked == 1m ? "1 public holiday".Translate() : "{0} public holidays".TranslateFormat(Number(sg.HolidaysWorked)));
        return parts.Count > 0 ? string.Join(" · ", parts) : covered ? "0" : "–";
    }

    private string OvertimeNoteFor()
    {
        if (_draft == null || TableFor(_draft.PeriodStart) is not { } table)
            return string.Empty;

        SgEmploymentActRates ea = table.EmploymentAct;
        List<string> examples = [.. _draft.Lines.Where(l => l.Sg is { OvertimeHours: > 0m }).Select(l =>
            "{0} {1} → {2} an hour".TranslateFormat(FirstName(l.EmployeeName), Amount(l.Sg!.HourlyBasic), Amount(Cents(l.Sg.HourlyBasic * ea.OvertimeMultiplier))))];
        string rule = "Overtime is {0} × the hourly basic rate (12 × monthly basic ÷ 52 ÷ {1})".TranslateFormat(Number(ea.OvertimeMultiplier), Number(ea.HoursPerWeek));
        return examples.Count > 0 ? $"{rule}: {string.Join(", ", examples)}." : $"{rule}.";
    }

    private string RestDayNoteFor()
    {
        if (_draft == null)
            return string.Empty;

        var notes = new List<string>();
        AddRestDayNote(notes, "A rest day worked at your request for over half a day is 2 days' basic pay: {0}.", sg => sg.RestDays.EmployerFull * 2m);
        AddRestDayNote(notes, "A rest day worked at your request for half a day or less is 1 day's basic pay: {0}.", sg => sg.RestDays.EmployerHalf);
        AddRestDayNote(notes, "A rest day worked at the employee's request for over half a day is 1 day's basic pay: {0}.", sg => sg.RestDays.EmployeeFull);
        AddRestDayNote(notes, "A rest day worked at the employee's request for half a day or less is half a day's basic pay: {0}.", sg => sg.RestDays.EmployeeHalf * 0.5m);
        AddRestDayNote(notes, "A public holiday worked is an extra day's basic pay: {0}.", sg => sg.HolidaysWorked);
        return string.Join(" ", notes);
    }

    private void AddRestDayNote(List<string> notes, string sentence, Func<SgPayLine, decimal> pays)
    {
        List<string> who = [.. _draft!.Lines.Where(l => l.Sg is { } sg && pays(sg) > 0m)
            .Select(l => $"{FirstName(l.EmployeeName)} {Number(pays(l.Sg!))} × {Amount(l.Sg!.DailyBasic)}")];
        if (who.Count > 0)
            notes.Add(sentence.TranslateFormat(string.Join(", ", who)));
    }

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
        string typed = text.Trim().Replace("S$", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        return decimal.TryParse(typed, NumberStyles.Number, CultureInfo.CurrentCulture, out amount) && amount >= 0m;
    }

    #endregion
}
