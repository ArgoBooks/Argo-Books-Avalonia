using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Irish payroll setup (IE2): the employer registration number, pay days, and how Revenue and NAERSA are sent and paid.</summary>
public partial class IePayrollSetupModalViewModel : ViewModelBase
{
    private static readonly DayOfWeek[] Weekdays = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    // Written out so the translation tool finds each one.
    private static readonly string[] WeekdaysPlural = ["Mondays", "Tuesdays", "Wednesdays", "Thursdays", "Fridays"];

    private bool _loading;
    private string _snapshot = string.Empty;

    /// <param name="asOf">The day the week 53 lines count from, today unless a test or the screens tool picks another.</param>
    public IePayrollSetupModalViewModel(DateTime? asOf = null)
    {
        AsOf = asOf;
        Missing.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasMissing));
    }

    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    /// <summary>Raised after a save or its undo, so the pages and the pay run window follow.</summary>
    public event EventHandler? SetupSaved;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _employerNumber = string.Empty;

    [ObservableProperty]
    private string _employerNumberError = string.Empty;

    [ObservableProperty]
    private string _agentTain = string.Empty;

    public IReadOnlyList<string> WeekdayChoices { get; } =
        ["Monday".Translate(), "Tuesday".Translate(), "Wednesday".Translate(), "Thursday".Translate(), "Friday".Translate()];

    [ObservableProperty]
    private bool _weeklyOn;

    [ObservableProperty]
    private int _weeklyDayIndex = Weekdays.Length - 1;

    /// <summary>The weekly pay day's week 53, such as "2027 has 53 Fridays: week 53 is paid on Friday 31 December 2027.", or empty.</summary>
    [ObservableProperty]
    private string _week53Line = string.Empty;

    [ObservableProperty]
    private bool _fortnightlyOn;

    [ObservableProperty]
    private DateTimeOffset? _fortnightlyFirstPayDate;

    [ObservableProperty]
    private string _fortnightlyError = string.Empty;

    [ObservableProperty]
    private string _fortnightlyWeek53Line = string.Empty;

    [ObservableProperty]
    private bool _fourWeeklyOn;

    [ObservableProperty]
    private DateTimeOffset? _fourWeeklyFirstPayDate;

    [ObservableProperty]
    private string _fourWeeklyError = string.Empty;

    [ObservableProperty]
    private string _fourWeeklyWeek53Line = string.Empty;

    [ObservableProperty]
    private bool _monthlyOn;

    public IReadOnlyList<string> MonthlyRuleChoices { get; } =
        ["Last Friday of the month".Translate(), "Last working day of the month".Translate(), "The same date each month".Translate()];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDayOfMonth))]
    private int _monthlyRuleIndex;

    public bool IsDayOfMonth => MonthlyRuleIndex == (int)IeMonthlyPayDay.DayOfMonth;

    public IReadOnlyList<string> DayOfMonthChoices { get; } =
        [.. Enumerable.Range(1, 31).Select(d => d.ToString(CultureInfo.CurrentCulture))];

    /// <summary>The day of the month, 0 for the 1st; a day past the month's end means its last day.</summary>
    [ObservableProperty]
    private int _dayOfMonthIndex = 24;

    /// <summary>Whether Argo Books can send payroll to ROS itself; until then the choice shows as coming later.</summary>
    public bool CanConnectToRos => IeLiveConnection.Enabled;

    public string ConnectToRosText => CanConnectToRos
        ? "Connect Argo Books to ROS".Translate()
        : "Connect Argo Books to ROS (coming later)".Translate();

    [ObservableProperty]
    private int _sendPayrollIndex;

    [ObservableProperty]
    private int _payRevenueIndex;

    [ObservableProperty]
    private int _contributionsIndex;

    [ObservableProperty]
    private int _payNaersaIndex;

    [ObservableProperty]
    private int _errTimingIndex;

    [ObservableProperty]
    private bool _hasOccupationalScheme;

    public ObservableCollection<string> Missing { get; } = [];

    public bool HasMissing => Missing.Count > 0;

    public bool HasChanges => FormSnapshot() != _snapshot;

    public void Open()
    {
        Load();
        IsOpen = true;
    }

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (HasChanges && !await ConfirmDiscardEditsAsync())
            return;
        IsOpen = false;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    #region Loading

    private void Load()
    {
        _loading = true;
        try
        {
            CompanyData? data = Data;
            IePayrollSetup setup = data?.Settings.Company.IePayroll ?? new IePayrollSetup();
            EmployerNumber = setup.EmployerRegistrationNumber;
            AgentTain = setup.AgentTain ?? string.Empty;
            EmployerNumberError = FortnightlyError = FourWeeklyError = string.Empty;

            IePayDays weekly = PayDaysOrDefault(data, setup, PayFrequency.Weekly);
            WeeklyOn = weekly.On;
            WeeklyDayIndex = WeekdayIndex(weekly.Weekday);

            IePayDays fortnightly = PayDaysOrDefault(data, setup, PayFrequency.Biweekly);
            FortnightlyOn = fortnightly.On;
            FortnightlyFirstPayDate = Offset(fortnightly.FirstPayDate);

            IePayDays fourWeekly = PayDaysOrDefault(data, setup, PayFrequency.FourWeekly);
            FourWeeklyOn = fourWeekly.On;
            FourWeeklyFirstPayDate = Offset(fourWeekly.FirstPayDate);

            IePayDays monthly = PayDaysOrDefault(data, setup, PayFrequency.Monthly);
            MonthlyOn = monthly.On;
            MonthlyRuleIndex = Math.Clamp((int)monthly.MonthlyRule, 0, MonthlyRuleChoices.Count - 1);
            DayOfMonthIndex = Math.Clamp(monthly.DayOfMonth, 1, DayOfMonthChoices.Count) - 1;

            SendPayrollIndex = CanConnectToRos ? (int)setup.SendPayroll : 0;
            PayRevenueIndex = Math.Clamp((int)setup.PayRevenue, 0, 2);
            ContributionsIndex = Math.Clamp((int)setup.MffSending, 0, 1);
            PayNaersaIndex = Math.Clamp((int)setup.PayNaersa, 0, 1);
            ErrTimingIndex = Math.Clamp((int)setup.ErrTiming, 0, 1);
            HasOccupationalScheme = setup.HasOccupationalScheme;
        }
        finally
        {
            _loading = false;
        }

        Refresh();
        _snapshot = FormSnapshot();
    }

    // Without saved pay days, the frequencies the Irish staff are paid on start switched on, or monthly when there are none yet.
    private static IePayDays PayDaysOrDefault(CompanyData? data, IePayrollSetup setup, PayFrequency frequency)
    {
        if (setup.PayDaysFor(frequency) is { } saved)
            return saved;

        List<PayFrequency> used = data?.Employees.Where(e => e.Ie != null && !e.IsArchived).Select(e => e.PayFrequency).Distinct().ToList() ?? [];
        bool on = setup.PayDays.Count == 0 && (used.Count == 0 ? frequency == PayFrequency.Monthly : used.Contains(frequency));
        return new IePayDays { Frequency = frequency, On = on };
    }

    private static int WeekdayIndex(DayOfWeek day)
    {
        int index = Array.IndexOf(Weekdays, day);
        return index >= 0 ? index : Weekdays.Length - 1;
    }

    private static DateTimeOffset? Offset(DateTime? date) => date is { } d ? new DateTimeOffset(d.Date) : null;

    private void Refresh()
    {
        if (_loading)
            return;

        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(EmployerNumber))
            missing.Add("Add your employer registration number.".Translate());
        if (!missing.SequenceEqual(Missing))
        {
            Missing.Clear();
            foreach (string line in missing)
                Missing.Add(line);
        }

        int year = Today.Year;
        Week53Line = WeeklyOn ? WeeklyLine(year, Weekdays[Math.Clamp(WeeklyDayIndex, 0, Weekdays.Length - 1)]) : string.Empty;
        FortnightlyWeek53Line = FortnightlyOn && FortnightlyFirstPayDate is { } fortnight
            ? CycleLine(PayFrequency.Biweekly, year, fortnight.Date)
            : string.Empty;
        FourWeeklyWeek53Line = FourWeeklyOn && FourWeeklyFirstPayDate is { } fourWeeks
            ? CycleLine(PayFrequency.FourWeekly, year, fourWeeks.Date)
            : string.Empty;
    }

    /// <summary>The line for a year whose weekly pay day comes 53 times, or empty.</summary>
    internal static string WeeklyLine(int year, DayOfWeek weekday)
    {
        IReadOnlyList<DateTime> days = IePeriods.PayDays(PayFrequency.Weekly, year, weekday);
        return days.Count == 53
            ? "{0} has 53 {1}: week 53 is paid on {2}.".TranslateFormat(year, WeekdaysPlural[WeekdayIndex(weekday)].Translate(), LongDay(days[^1]))
            : string.Empty;
    }

    /// <summary>The line for a year whose fortnightly or four-weekly cycle gives it 27 or 14 pay days, or empty.</summary>
    internal static string CycleLine(PayFrequency frequency, int year, DateTime firstPayDate)
    {
        IReadOnlyList<DateTime> days = IePeriods.PayDays(frequency, year, firstPayDate.DayOfWeek, firstPayDate);
        if (frequency == PayFrequency.Biweekly && days.Count == 27)
            return "{0} has 27 fortnightly pay days: the 27th, in week 53, is paid on {1}.".TranslateFormat(year, LongDay(days[^1]));
        if (frequency == PayFrequency.FourWeekly && days.Count == 14)
            return "{0} has 14 four-weekly pay days: the 14th, in week 53, is paid on {1}.".TranslateFormat(year, LongDay(days[^1]));
        return string.Empty;
    }

    private static string LongDay(DateTime day) => PayrollDateText.WithDay(day, PayrollDateText.LongDate(day));

    partial void OnEmployerNumberChanged(string value) => Refresh();

    partial void OnWeeklyOnChanged(bool value) => Refresh();

    partial void OnWeeklyDayIndexChanged(int value) => Refresh();

    partial void OnFortnightlyOnChanged(bool value) => Refresh();

    partial void OnFortnightlyFirstPayDateChanged(DateTimeOffset? value) => Refresh();

    partial void OnFourWeeklyOnChanged(bool value) => Refresh();

    partial void OnFourWeeklyFirstPayDateChanged(DateTimeOffset? value) => Refresh();

    private string FormSnapshot() => string.Join('\u001f',
        EmployerNumber, AgentTain, WeeklyOn, WeeklyDayIndex, FortnightlyOn, FortnightlyFirstPayDate?.Date, FourWeeklyOn, FourWeeklyFirstPayDate?.Date,
        MonthlyOn, MonthlyRuleIndex, DayOfMonthIndex, SendPayrollIndex, PayRevenueIndex, ContributionsIndex, PayNaersaIndex, ErrTimingIndex,
        HasOccupationalScheme);

    #endregion

    #region Saving

    private bool Validate()
    {
        string number = IeIds.Normalize(EmployerNumber);
        EmployerNumberError = number.Length == 0 ? string.Empty
            : !IeIds.HasNumberShape(number) ? "An employer registration number is 7 digits and 1 or 2 letters, like 1234567FA.".Translate()
            : !IeIds.IsEmployerNumber(number) ? "The check letter doesn't match the digits. Check it against your registration letter.".Translate()
            : string.Empty;
        string firstPayDate = "Pick the first pay date, so the later ones can be counted from it.".Translate();
        FortnightlyError = FortnightlyOn && FortnightlyFirstPayDate == null ? firstPayDate : string.Empty;
        FourWeeklyError = FourWeeklyOn && FourWeeklyFirstPayDate == null ? firstPayDate : string.Empty;
        return EmployerNumberError.Length == 0 && FortnightlyError.Length == 0 && FourWeeklyError.Length == 0;
    }

    [RelayCommand]
    private void Save()
    {
        if (!IsOpen || Data is not { } data)
            return;
        if (!Validate())
            return;

        IePayrollSetup setup = data.Settings.Company.IePayroll ??= new IePayrollSetup();
        IePayrollSetup before = setup.Copy();

        setup.EmployerRegistrationNumber = IeIds.Normalize(EmployerNumber);
        setup.AgentTain = IeIds.Normalize(AgentTain) is { Length: > 0 } tain ? tain : null;
        setup.PayDays =
        [
            PayDays(setup, PayFrequency.Weekly, WeeklyOn, d => d.Weekday = Weekdays[Math.Clamp(WeeklyDayIndex, 0, Weekdays.Length - 1)]),
            PayDays(setup, PayFrequency.Biweekly, FortnightlyOn, d => Cycle(d, FortnightlyFirstPayDate)),
            PayDays(setup, PayFrequency.FourWeekly, FourWeeklyOn, d => Cycle(d, FourWeeklyFirstPayDate)),
            PayDays(setup, PayFrequency.Monthly, MonthlyOn, d =>
            {
                d.MonthlyRule = (IeMonthlyPayDay)Math.Clamp(MonthlyRuleIndex, 0, MonthlyRuleChoices.Count - 1);
                d.DayOfMonth = Math.Clamp(DayOfMonthIndex, 0, DayOfMonthChoices.Count - 1) + 1;
            }),
        ];
        setup.SendPayroll = CanConnectToRos ? (IeSendPayroll)Math.Clamp(SendPayrollIndex, 0, 1) : IeSendPayroll.UploadFiles;
        setup.PayRevenue = (IePayRevenue)Math.Clamp(PayRevenueIndex, 0, 2);
        setup.MffSending = (IeMffSending)Math.Clamp(ContributionsIndex, 0, 1);
        setup.PayNaersa = (IePayNaersa)Math.Clamp(PayNaersaIndex, 0, 1);
        setup.ErrTiming = (IeErrTiming)Math.Clamp(ErrTimingIndex, 0, 1);
        setup.HasOccupationalScheme = HasOccupationalScheme;

        IePayrollSetup after = setup.Copy();
        HistoryFields.IeSetup.Note(before, after);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Change payroll setup",
            () => Restore(data, before),
            () => Restore(data, after)));

        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
        SetupSaved?.Invoke(this, EventArgs.Empty);
    }

    // Starts from the saved entry, so anything the window doesn't show is kept.
    private static IePayDays PayDays(IePayrollSetup setup, PayFrequency frequency, bool on, Action<IePayDays> fill)
    {
        IePayDays days = setup.PayDaysFor(frequency)?.Copy() ?? new IePayDays { Frequency = frequency };
        days.On = on;
        fill(days);
        return days;
    }

    private static void Cycle(IePayDays days, DateTimeOffset? firstPayDate)
    {
        days.FirstPayDate = firstPayDate?.Date;
        if (firstPayDate is { } first)
            days.Weekday = first.DayOfWeek;
    }

    /// <summary>Puts back what this window shows, keeping the next Employment ID and the ROS certificate, which other windows set.</summary>
    private void Restore(CompanyData data, IePayrollSetup from)
    {
        IePayrollSetup copy = from.Copy();
        if (data.Settings.Company.IePayroll is { } current)
        {
            copy.NextEmploymentId = current.NextEmploymentId;
            copy.RosCertificatePath = current.RosCertificatePath;
        }

        data.Settings.Company.IePayroll = copy;
        App.CompanyManager?.MarkAsChanged();
        SetupSaved?.Invoke(this, EventArgs.Empty);
    }

    #endregion
}
