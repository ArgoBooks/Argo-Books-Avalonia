using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Run payroll window for a company in South Africa: the staff and period to pay, hours and one-off pay, then every line to review before approving.</summary>
public partial class ZaPayRunModalViewModel : ViewModelBase, ICompanyWindow
{
    private readonly ZaPayrollRateService _rates;
    private readonly ZaPayrollService _payroll;
    private readonly Func<bool> _hasPayroll;
    private PayRun? _draft;
    private DateTime? _nominalPayDay;
    private bool _filling;

    public ZaPayRunModalViewModel() : this(null, null)
    {
    }

    /// <param name="rates">The rates editions; null uses the app's.</param>
    /// <param name="hasPayroll">Whether the plan unlocks payroll; null asks the app.</param>
    public ZaPayRunModalViewModel(ZaPayrollRateService? rates, Func<bool>? hasPayroll)
    {
        _rates = rates ?? ZaPayrollRateService.Shared;
        _payroll = new ZaPayrollService(rates: _rates);
        _hasPayroll = hasPayroll ?? (() => App.HasPayrollFeatures);
        WorthKnowing.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasWorthKnowing));
        AddPayChoices =
        [
            new ZaPayKindChoice(ZaOneOffKind.Bonus, "Bonus".Translate(), AddPay),
            new ZaPayKindChoice(ZaOneOffKind.Commission, "Commission".Translate(), AddPay),
            new ZaPayKindChoice(ZaOneOffKind.BackPay, "Back pay".Translate(), AddPay),
            new ZaPayKindChoice(ZaOneOffKind.Advance, "Advance".Translate(), AddPay),
            new ZaPayKindChoice(ZaOneOffKind.OtherPay, "Other pay".Translate(), AddPay),
            new ZaPayKindChoice(ZaOneOffKind.OtherNotTaxable, "Other pay, not taxable".Translate(), AddPay),
        ];
    }

    /// <summary>Raised after approving and after its undo or redo, so the Pay Runs page reloads.</summary>
    public event EventHandler? Approved;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private ZaPayrollRateTable? EditionFor(DateTime date) => _rates.GetForDate(date.Date);

    private ZaPayrollRateTable? Edition => PayDate is { } date ? EditionFor(date.Date) : null;

    /// <summary>The draft the window is working on, for tests.</summary>
    internal PayRun? Draft => _draft;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPeriodStep), nameof(IsEntriesStep), nameof(IsReviewStep), nameof(BackText), nameof(NextText), nameof(CanGoNext))]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand))]
    private int _step = 1;

    public bool IsPeriodStep => Step == 1;

    public bool IsEntriesStep => Step == 2;

    public bool IsReviewStep => Step == 3;

    public string BackText => Step == 1 ? "Cancel".Translate() : "Back".Translate();

    public string NextText => Step == 3 ? "Approve and record".Translate() : "Next".Translate();

    public bool CanGoNext => Step switch
    {
        1 => !HasNobodyToPay && SelectedFrequency != null && PayDateError == null && PeriodError.Length == 0 && BlockingError.Length == 0,
        2 => EntriesError.Length == 0,
        _ => EntriesError.Length == 0 && _draft != null,
    };

    #region Step 1: who and the period

    public ObservableCollection<ZaPayRunFrequency> Frequencies { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private ZaPayRunFrequency? _selectedFrequency;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private DateTimeOffset? _payDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private string? _payDateError;

    /// <summary>Why the pay date isn't the set pay day, such as "The 25th is Christmas Day, so pay day is Thursday 24 December."</summary>
    [ObservableProperty]
    private string _payDayNote = string.Empty;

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

    /// <summary>Why the run can't be worked out, such as no rates covering the pay date.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private string _blockingError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNobodyToPay), nameof(CanGoNext))]
    private string _noEmployeesMessage = string.Empty;

    public bool HasNobodyToPay => NoEmployeesMessage.Length > 0;

    partial void OnSelectedFrequencyChanged(ZaPayRunFrequency? value)
    {
        if (_filling || value == null || Data is not { } data)
            return;

        BlockingError = string.Empty;
        try
        {
            (DateTime start, DateTime end, DateTime payDate) = _payroll.NextPeriod(data, value.Frequency);
            _nominalPayDay = NominalPayDay(data, value.Frequency, end);
            PeriodStart = new DateTimeOffset(start);
            PeriodEnd = new DateTimeOffset(end);
            if (PayDate?.Date == payDate)
                OnPayDateChanged(PayDate);
            else
                PayDate = new DateTimeOffset(payDate);
        }
        catch (ZaPayrollNotSupportedException ex)
        {
            BlockingError = ex.Message.Translate();
        }
    }

    partial void OnPeriodStartChanged(DateTimeOffset? value) => BlockingError = string.Empty;

    partial void OnPeriodEndChanged(DateTimeOffset? value) => BlockingError = string.Empty;

    partial void OnPayDateChanged(DateTimeOffset? value)
    {
        BlockingError = string.Empty;
        PayDateError = FiledPeriodText.FormError(Data, value);
        RefreshRateEdition();
        RefreshPayDayNote();
    }

    // The day setup names before any move: the monthly pay day in the period's month, or the period's last day for weekly and fortnightly pay.
    private static DateTime NominalPayDay(CompanyData data, PayFrequency frequency, DateTime periodEnd)
    {
        if (frequency != PayFrequency.Monthly)
            return periodEnd.Date;

        int payDay = (data.Settings.Company.ZaPayroll ?? new ZaPayrollSetup()).MonthlyPayDay;
        int last = DateTime.DaysInMonth(periodEnd.Year, periodEnd.Month);
        return new DateTime(periodEnd.Year, periodEnd.Month, payDay <= 0 ? last : Math.Min(payDay, last));
    }

    private void RefreshRateEdition()
    {
        if (PayDate is not { } date)
            return;

        if (Edition is not { } edition)
        {
            RateEditionNote = string.Empty;
            BlockingError = ZaPayRefusals.NoRates.Translate();
            return;
        }

        int year = ZaTaxYear.For(edition.EffectiveFrom);
        RateEditionNote = edition.CarriedForward
            ? "Tax tables: SARS {0} for now, until SARS's {1} tables are in Argo Books.".TranslateFormat(ZaTaxYear.Label(year - 1), ZaTaxYear.Label(year))
            : "Tax tables: SARS {0}, in force from {1}.".TranslateFormat(ZaTaxYear.Label(year), LongDate(edition.EffectiveFrom));
    }

    private void RefreshPayDayNote()
    {
        PayDayNote = string.Empty;
        if (_nominalPayDay is not { } nominal || PayDate is not { } date || date.Date == nominal || Edition is not { } edition)
            return;

        string moved = DayAndMonth(date.Date);
        string? holiday = edition.Holidays.FirstOrDefault(h => h.Date.Date == nominal)?.Name;
        string suffix = OrdinalSuffix(nominal.Day);
        string format = (holiday, nominal.DayOfWeek, suffix) switch
        {
            ({ }, _, "st") => "The {0}st is {1}, so pay day is {2}.",
            ({ }, _, "nd") => "The {0}nd is {1}, so pay day is {2}.",
            ({ }, _, "rd") => "The {0}rd is {1}, so pay day is {2}.",
            ({ }, _, _) => "The {0}th is {1}, so pay day is {2}.",
            (null, DayOfWeek.Saturday, "st") => "The {0}st is a Saturday, so pay day is {1}.",
            (null, DayOfWeek.Saturday, "nd") => "The {0}nd is a Saturday, so pay day is {1}.",
            (null, DayOfWeek.Saturday, "rd") => "The {0}rd is a Saturday, so pay day is {1}.",
            (null, DayOfWeek.Saturday, _) => "The {0}th is a Saturday, so pay day is {1}.",
            (null, DayOfWeek.Sunday, "st") => "The {0}st is a Sunday, so pay day is {1}.",
            (null, DayOfWeek.Sunday, "nd") => "The {0}nd is a Sunday, so pay day is {1}.",
            (null, DayOfWeek.Sunday, "rd") => "The {0}rd is a Sunday, so pay day is {1}.",
            (null, DayOfWeek.Sunday, _) => "The {0}th is a Sunday, so pay day is {1}.",
            _ => string.Empty,
        };

        string day = nominal.Day.ToString(CultureInfo.InvariantCulture);
        if (format.Length > 0)
            PayDayNote = holiday != null ? format.TranslateFormat(day, holiday.Translate(), moved) : format.TranslateFormat(day, moved);
    }

    private static string OrdinalSuffix(int day) => (day % 100) switch
    {
        11 or 12 or 13 => "th",
        _ => (day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" },
    };

    private void LoadFrequencies(CompanyData data)
    {
        Frequencies.Clear();
        NoEmployeesMessage = string.Empty;
        foreach (PayFrequency frequency in _payroll.FrequenciesWithStaff(data))
        {
            int staff = data.Employees.Count(e => !e.IsArchived && e.Za?.Leaving == null && e.PayFrequency == frequency);
            string label = frequency switch
            {
                PayFrequency.Weekly => "Weekly staff ({0})".TranslateFormat(staff),
                PayFrequency.Biweekly => "Fortnightly staff ({0})".TranslateFormat(staff),
                _ => "Monthly staff ({0})".TranslateFormat(staff),
            };
            Frequencies.Add(new ZaPayRunFrequency(frequency, label));
        }

        if (Frequencies.Count == 0)
        {
            NoEmployeesMessage = data.Employees.Count > 0
                ? "Every employee is archived, so there is nobody to pay. Restore someone on the Employees page first.".Translate()
                : "There are no employees yet. Add one on the Employees page, then come back and run payroll.".Translate();
        }
    }

    #endregion

    #region Opening and closing

    /// <summary>Opens on the next period to pay for the first frequency with staff, or offers the payroll plan instead when payroll is locked.</summary>
    public void Open()
    {
        if (!_hasPayroll())
        {
            App.OpenPayrollUpgrade();
            return;
        }

        if (Data is not { } data)
            return;

        Reset();
        IsOpen = true;
        LoadFrequencies(data);
        SelectedFrequency = Frequencies.FirstOrDefault();
    }

    /// <summary>Opens on a draft already worked out, at its hours and pay step with what was typed on it.</summary>
    public void OpenDraft(PayRun draft)
    {
        if (!_hasPayroll())
        {
            App.OpenPayrollUpgrade();
            return;
        }

        if (Data is not { } data)
            return;

        Reset();
        IsOpen = true;
        LoadFrequencies(data);
        PayFrequency frequency = draft.Lines.Select(l => l.Za?.Frequency).FirstOrDefault(f => f != null) ?? PayFrequency.Monthly;
        _filling = true;
        SelectedFrequency = Frequencies.FirstOrDefault(f => f.Frequency == frequency) ?? new ZaPayRunFrequency(frequency, string.Empty);
        _filling = false;
        _nominalPayDay = NominalPayDay(data, frequency, draft.PeriodEnd);
        PeriodStart = new DateTimeOffset(draft.PeriodStart.Date);
        PeriodEnd = new DateTimeOffset(draft.PeriodEnd.Date);
        PayDate = new DateTimeOffset(draft.PayDate.Date);
        _draft = draft;
        FillRows(data);
        Step = 2;
    }

    private void Reset()
    {
        _draft = null;
        _nominalPayDay = null;
        Step = 1;
        Rows.Clear();
        ClearReview();
        EntriesError = string.Empty;
        BlockingError = string.Empty;
        PayDayNote = string.Empty;
        _filling = true;
        SelectedFrequency = null;
        _filling = false;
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
        Close();
        Frequencies.Clear();
        Rows.Clear();
        ClearReview();
        _filling = true;
        SelectedFrequency = null;
        _filling = false;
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

    private bool CanApprove => Step == 3 && _draft != null;


    #endregion

    #region Step 1 to 2: the draft

    private bool BuildDraft()
    {
        if (Data is not { } data || SelectedFrequency is not { } frequency || PayDate is not { } payDate
            || PeriodStart is not { } start || PeriodEnd is not { } end)
            return false;

        try
        {
            _draft = _payroll.CreateDraft(data, frequency.Frequency, start.Date, end.Date, payDate.Date);
        }
        catch (ZaPayrollNotSupportedException ex)
        {
            BlockingError = Refused(ex);
            return false;
        }

        if (_draft.Lines.Count == 0)
        {
            _draft = null;
            BlockingError = "Nobody paid this way is employed in the period.".Translate();
            return false;
        }

        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunDrafted, PayRunModalsViewModel.TelemetryRegionFor(PayrollRegion.SouthAfrica));
        FillRows(data);
        return true;
    }

    /// <summary>The refusal as one translated sentence, naming the employee whose pay it is.</summary>
    private static string Refused(ZaPayrollNotSupportedException ex) => ex is ZaEmployeePayRefusedException refused
        ? "Argo Books can't work out {0}'s pay: {1}".TranslateFormat(refused.EmployeeName, refused.Refusal.Translate())
        : ex.Message.Translate();

    #endregion

    #region Wording

    private static string Amount(decimal amount) => MoneyFormat.Number(amount, "ZAR");

    private static string Rand(decimal amount) => CurrencyInfo.FormatAmount(amount, "ZAR");

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string MonthName(DateTime date) =>
        new DateTime(2000, date.Month, 1).ToString("MMMM", CultureInfo.InvariantCulture).Translate();

    private static string DayName(DateTime date) => date.DayOfWeek.ToString().Translate();

    /// <summary>"Thursday 24 December".</summary>
    private static string DayAndMonth(DateTime date) => $"{DayName(date)} {date.Day.ToString(CultureInfo.InvariantCulture)} {MonthName(date)}";

    /// <summary>"7 January".</summary>
    private static string ShortDate(DateTime date) => $"{date.Day.ToString(CultureInfo.InvariantCulture)} {MonthName(date)}";

    /// <summary>"24 December 2026".</summary>
    private static string LongDate(DateTime date) => $"{ShortDate(date)} {date.Year.ToString(CultureInfo.InvariantCulture)}";

    private static DateTime MonthOf(DateTime date) => new(date.Year, date.Month, 1);

    #endregion
}
