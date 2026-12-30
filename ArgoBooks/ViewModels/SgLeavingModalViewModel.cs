using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Leaving = ArgoBooks.Core.Models.Payroll.Sg.SgLeaving;
using SgLeaving = ArgoBooks.Core.Services.Payroll.Sg.SgLeaving;

namespace ArgoBooks.ViewModels;

/// <summary>One of IRAS's questions that can make tax clearance unnecessary, as a tick box in the leaving window.</summary>
public sealed partial class SgExemptionRow(string id, string text, bool isChecked, Action changed) : ObservableObject
{
    /// <summary>One of the exemption ids in <see cref="SgLeaving.Exemptions"/>.</summary>
    public string Id { get; } = id;

    public string Text { get; } = text;

    [ObservableProperty]
    private bool _isChecked = isChecked;

    partial void OnIsCheckedChanged(bool value) => changed();
}

/// <summary>One amount in the leaving window's final pay: an earning, the gross or a deduction.</summary>
public sealed record SgLeavingAmountLine(string Name, string Amount, bool IsTotal = false);

/// <summary>The leaving window for a Singapore employee: the last day, when final pay is due, the IR21 tax clearance and the final pay run.</summary>
public partial class SgLeavingModalViewModel : ViewModelBase, ICompanyWindow
{
    private const string Currency = "SGD";

    private readonly SgPayrollRateService _rates;
    private readonly SgPayrollService _service;
    private readonly Func<bool> _hasPayroll;
    private Employee? _employee;
    private Leaving? _entered;
    private FinalPayExtras _extras = new(0m, 0m, 0m);
    private IReadOnlyList<string> _savedExemptions = [];
    private bool _loading;

    /// <param name="hasPayroll">Whether the plan unlocks payroll; null asks the app.</param>
    public SgLeavingModalViewModel(SgPayrollRateService? rates = null, DateTime? asOf = null, Func<bool>? hasPayroll = null)
    {
        _rates = rates ?? SgPayrollRateService.Shared;
        _service = new SgPayrollService(rates: _rates, errorLogger: App.ErrorLogger);
        _hasPayroll = hasPayroll ?? (() => App.HasPayrollFeatures);
        AsOf = asOf;
    }

    /// <summary>The day the window counts as today, which a new leaving's notice date starts on.</summary>
    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _noticeGivenOn;

    [ObservableProperty]
    private DateTimeOffset? _lastDay;

    /// <summary>The reasons in the order of <see cref="SgLeavingReason"/>, so the index is the reason.</summary>
    public IReadOnlyList<string> Reasons { get; } =
    [
        "Resigned".Translate(), "Resigned without serving notice".Translate(), "Dismissed".Translate(), "Retrenched".Translate(),
        "Contract ended".Translate(), "Retired".Translate(), "Died".Translate(),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRetrenched))]
    private int _reasonIndex;

    private SgLeavingReason Reason => ReasonIndex >= 0 && ReasonIndex < Reasons.Count ? (SgLeavingReason)ReasonIndex : SgLeavingReason.Resigned;

    public bool IsRetrenched => Reason == SgLeavingReason.Retrenched;

    /// <summary>The dates, reason and extra pay can change only until the final pay is recorded.</summary>
    [ObservableProperty]
    private bool _canEditLeaving = true;

    [ObservableProperty]
    private bool _isHourly;

    [ObservableProperty]
    private string _hoursLabel = string.Empty;

    [ObservableProperty]
    private string _hours = string.Empty;

    [ObservableProperty]
    private string _noticePay = string.Empty;

    [ObservableProperty]
    private string _retrenchmentBenefit = string.Empty;

    [ObservableProperty]
    private string _dueLine = string.Empty;

    [ObservableProperty]
    private bool _isCitizen;

    [ObservableProperty]
    private bool _showsIr21;

    [ObservableProperty]
    private string _citizenLine = string.Empty;

    [ObservableProperty]
    private string _ir21DueLine = string.Empty;

    [ObservableProperty]
    private string _holdLine = string.Empty;

    public ObservableCollection<SgExemptionRow> Exemptions { get; } = [];

    /// <summary>That a low-income exemption was ticked for someone who earned the limit or more last year.</summary>
    [ObservableProperty]
    private string _lowIncomeNote = string.Empty;

    [ObservableProperty]
    private bool _needsIr21;

    [ObservableProperty]
    private string _ir21Status = string.Empty;

    /// <summary>The income the IR21 asks for: this year so far, last year when its IR8A isn't sent, and what is held.</summary>
    [ObservableProperty]
    private string _formFigures = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _filedOn;

    [ObservableProperty]
    private string _reference = string.Empty;

    /// <summary>Whether the IR21 also reports last year, which leaves the employee out of that year's IR8A.</summary>
    [ObservableProperty]
    private bool _includesPreviousYear;

    [ObservableProperty]
    private bool _asksPreviousYear;

    [ObservableProperty]
    private string _includesPreviousYearText = string.Empty;

    [ObservableProperty]
    private string _afterPayingNote = string.Empty;

    [ObservableProperty]
    private bool _hasDirective;

    [ObservableProperty]
    private DateTimeOffset? _directiveOn;

    [ObservableProperty]
    private string _taxToPay = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _taxPaidOn;

    [ObservableProperty]
    private string _directivePayByLine = string.Empty;

    /// <summary>The day IRAS released the money held, which ends the hold.</summary>
    [ObservableProperty]
    private DateTimeOffset? _releasedOn;

    public ObservableCollection<SgLeavingAmountLine> Earnings { get; } = [];

    public ObservableCollection<SgLeavingAmountLine> Deductions { get; } = [];

    [ObservableProperty]
    private bool _hasPay;

    [ObservableProperty]
    private string _netLabel = string.Empty;

    [ObservableProperty]
    private string _netPay = string.Empty;

    [ObservableProperty]
    private string _recordedNote = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _error = string.Empty;

    public bool HasError => Error.Length > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _canSave;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MakeFinalRunCommand))]
    private bool _canMakeFinalRun;

    public void Open(Employee employee)
    {
        _employee = employee;
        _loading = true;
        Title = "Leaving · {0}".TranslateFormat(employee.Name);
        SgEmployee sg = employee.Sg ?? new SgEmployee();
        Leaving? saved = sg.Leaving;
        SgIr21? ir21 = saved?.Ir21;
        NoticeGivenOn = Offset(saved == null ? Today : saved.NoticeGivenOn);
        LastDay = Offset(saved?.LastDay ?? employee.EndDate ?? Today.AddMonths(1));
        ReasonIndex = (int)(saved?.Reason ?? SgLeavingReason.Resigned);
        IsHourly = employee.PayType == PayType.Hourly;
        Hours = string.Empty;
        NoticePay = string.Empty;
        RetrenchmentBenefit = string.Empty;
        FiledOn = Offset(ir21?.FiledOn);
        Reference = ir21?.Reference ?? string.Empty;
        IncludesPreviousYear = ir21?.FiledOn == null || ir21.IncludesYears.Contains((saved?.LastDay.Year ?? 0) - 1);
        HasDirective = ir21?.DirectiveOn != null;
        DirectiveOn = Offset(ir21?.DirectiveOn);
        TaxToPay = ir21 is { TaxToPay: > 0m } ? Amount(ir21.TaxToPay) : string.Empty;
        TaxPaidOn = Offset(ir21?.TaxPaidOn);
        ReleasedOn = Offset(ir21?.ReleasedOn);
        _savedExemptions = ir21?.Exemptions ?? [];
        Exemptions.Clear();
        _loading = false;
        Clear();
        Fail(string.Empty);
        IsOpen = true;

        if (_rates.IsLoaded)
        {
            Recalculate();
            return;
        }

        DueLine = "Loading the Singapore payroll rates...".Translate();
        RatesLoaded = LoadAsync();
    }

    /// <summary>Opens the window for the employee a Due dates row names; does nothing when nobody has the id.</summary>
    public void OpenFor(string? employeeId)
    {
        if (Data?.Employees.FirstOrDefault(e => e.Id == employeeId) is { } employee)
            Open(employee);
    }

    private async Task LoadAsync()
    {
        try
        {
            await _rates.LoadAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadSgRates");
        }

        if (IsOpen)
            Recalculate();
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        _employee = null;
        _entered = null;
    }

    public void CloseForCompanyChange() => Close();

    partial void OnNoticeGivenOnChanged(DateTimeOffset? value) => Recalculate();

    partial void OnLastDayChanged(DateTimeOffset? value) => Recalculate();

    partial void OnReasonIndexChanged(int value) => Recalculate();

    partial void OnHoursChanged(string value) => Recalculate();

    partial void OnNoticePayChanged(string value) => Recalculate();

    partial void OnRetrenchmentBenefitChanged(string value) => Recalculate();

    partial void OnFiledOnChanged(DateTimeOffset? value) => Recalculate();

    partial void OnReferenceChanged(string value) => Recalculate();

    partial void OnIncludesPreviousYearChanged(bool value) => Recalculate();

    partial void OnHasDirectiveChanged(bool value) => Recalculate();

    partial void OnDirectiveOnChanged(DateTimeOffset? value) => Recalculate();

    partial void OnTaxToPayChanged(string value) => Recalculate();

    partial void OnTaxPaidOnChanged(DateTimeOffset? value) => Recalculate();

    partial void OnReleasedOnChanged(DateTimeOffset? value) => Recalculate();

    private void Clear()
    {
        _entered = null;
        Earnings.Clear();
        Deductions.Clear();
        DueLine = string.Empty;
        CitizenLine = string.Empty;
        Ir21DueLine = string.Empty;
        HoldLine = string.Empty;
        LowIncomeNote = string.Empty;
        Ir21Status = string.Empty;
        FormFigures = string.Empty;
        AsksPreviousYear = false;
        IncludesPreviousYearText = string.Empty;
        AfterPayingNote = string.Empty;
        DirectivePayByLine = string.Empty;
        NetLabel = string.Empty;
        NetPay = string.Empty;
        RecordedNote = string.Empty;
        HoursLabel = string.Empty;
        Error = string.Empty;
        CanSave = false;
        CanMakeFinalRun = false;
    }

    // The cards are hidden only when there is nothing to show, so a box being typed in stays on screen through each recalculation.
    private void Fail(string error)
    {
        IsCitizen = false;
        ShowsIr21 = false;
        NeedsIr21 = false;
        HasPay = false;
        Error = error;
    }

    // Works everything out again from what is entered, so the dates, the IR21 card and the final pay follow the typing.
    private void Recalculate()
    {
        if (_loading || !IsOpen || _employee is not { } employee || employee.Sg is not { } sg || Data is not { } data || !_rates.IsLoaded)
            return;

        Clear();
        PayRun? recorded = SgPayrollService.FinalRun(data, employee);
        CanEditLeaving = recorded == null;
        if (LastDay is not { } lastDayPicked)
        {
            Fail("Enter the last day.".Translate());
            return;
        }

        DateTime lastDay = lastDayPicked.Date;
        if (employee.StartDate is { } started && lastDay < started.Date)
        {
            Fail("The last day is before {0} started.".TranslateFormat(FirstName(employee)));
            return;
        }

        if (NoticeGivenOn?.Date > lastDay)
        {
            Fail("The notice date is after the last day.".Translate());
            return;
        }

        if (!TryAmount(HasDirective ? TaxToPay : null, out decimal tax) || !TryAmount(IsHourly ? Hours : null, out decimal hours)
            || !TryAmount(NoticePay, out decimal noticePay) || !TryAmount(IsRetrenched ? RetrenchmentBenefit : null, out decimal retrenchment))
        {
            Fail("Enter hours and amounts as numbers of zero or more.".Translate());
            return;
        }

        DateTime lastMonth = MonthOf(lastDay);
        if (_rates.GetForDate(lastMonth) is not { } table)
        {
            Fail("The Singapore payroll rates don't cover {0}.".TranslateFormat(MonthYear(lastMonth)));
            return;
        }

        int previousYear = lastDay.Year - 1;
        decimal previousPay = SgIr8a.ForEmployee(data, employee, previousYear).TotalPay;
        bool previousSent = data.SgPayrollFilings?.Returns.Any(r =>
            r.Kind == SgFilingKinds.Ir8a && r.Key == previousYear.ToString(CultureInfo.InvariantCulture)) == true;
        AsksPreviousYear = sg.Citizenship != SgCitizenship.Citizen && previousPay != 0m && !previousSent;

        AddExemptionRows(sg, table.Ir21);
        _entered = Entered(sg, lastDay, tax, AsksPreviousYear && IncludesPreviousYear);
        _extras = new FinalPayExtras(hours, noticePay, retrenchment);
        CanSave = true;

        // The figures follow what is typed, so they are worked out on a copy of the employee and the company that nothing saves.
        Employee preview = JsonSerializer.Deserialize<Employee>(JsonSerializer.Serialize(employee))!;
        preview.Sg!.Leaving = _entered;
        preview.EndDate = recorded != null ? employee.EndDate : lastDay;
        var previewData = new CompanyData
        {
            Settings = data.Settings,
            Employees = [.. data.Employees.Select(e => e.Id == employee.Id ? preview : e)],
            PayRuns = data.PayRuns,
        };

        bool male = sg.Sex == SgSex.Male;
        DateTime due = SgLeaving.FinalPayDue(_entered, table.Holidays);
        DueLine = DueText(Reason, male, LongDate(due));

        PayRun? final;
        (decimal SoFar, decimal Held) year;
        try
        {
            final = recorded ?? FinalRunFor(previewData, preview, due);
            year = final == null ? default : YearFigures(previewData, preview, final, recorded != null);
        }
        catch (SgPayrollNotSupportedException ex)
        {
            Fail("Argo Books can't work out the final pay: {0}.".TranslateFormat(ex.Message.TrimEnd('.')));
            return;
        }

        if (final == null)
        {
            Fail("The Singapore payroll rates don't cover {0}.".TranslateFormat(MonthYear(lastMonth)));
            return;
        }

        IsCitizen = sg.Citizenship == SgCitizenship.Citizen;
        ShowsIr21 = !IsCitizen;
        if (IsCitizen)
        {
            NeedsIr21 = false;
            CitizenLine = "No tax clearance for citizens. Their pay goes in the IR8A as usual.".Translate();
        }
        else
        {
            ShowIr21(employee, preview.Sg!, table, male, year, previousYear, previousPay);
        }

        ShowPay(preview, final, table);
        if (recorded != null)
            RecordedNote = "The final pay is recorded in pay run {0}.".TranslateFormat(recorded.Id);
        CanMakeFinalRun = recorded == null;
    }

    private void AddExemptionRows(SgEmployee sg, SgIr21Rules rules)
    {
        if (Exemptions.Count > 0 || sg.Citizenship == SgCitizenship.Citizen)
            return;

        bool male = sg.Sex == SgSex.Male;
        string limit = MoneyFormat.Format(rules.LowIncome, Currency, "S$", 0);
        foreach (string id in SgLeaving.Exemptions.Where(id => SgLeaving.Applies(sg, id)))
            Exemptions.Add(new SgExemptionRow(id, ExemptionText(id, male, limit), _savedExemptions.Contains(id), Recalculate));
    }

    private static string ExemptionText(string id, bool male, string limit) => id switch
    {
        SgLeaving.SixtyDays => male
            ? "He worked in Singapore for 60 days or less this year".Translate()
            : "She worked in Singapore for 60 days or less this year".Translate(),
        SgLeaving.LowIncomeYear => male
            ? "He earned under {0} a year and worked in Singapore for 183 days or more in a year".TranslateFormat(limit)
            : "She earned under {0} a year and worked in Singapore for 183 days or more in a year".TranslateFormat(limit),
        SgLeaving.LowIncomeThreeYears => male
            ? "He earned under {0} a year and has worked in Singapore for 3 years or more in a row".TranslateFormat(limit)
            : "She earned under {0} a year and has worked in Singapore for 3 years or more in a row".TranslateFormat(limit),
        SgLeaving.PrUndertaking => male
            ? "He is a permanent resident who isn't leaving Singapore for good and signed a Letter of Undertaking".Translate()
            : "She is a permanent resident who isn't leaving Singapore for good and signed a Letter of Undertaking".Translate(),
        SgLeaving.GroupTransfer => male
            ? "He is moving to another company in the group, or in a merger or takeover".Translate()
            : "She is moving to another company in the group, or in a merger or takeover".Translate(),
        _ => male
            ? "He will be away 3 to 6 months for training or work and come back to this job".Translate()
            : "She will be away 3 to 6 months for training or work and come back to this job".Translate(),
    };

    // A citizen needs no IR21, and an exemption leaves nothing to file, so only the ticks are kept and the IR8A reports the pay.
    private Leaving Entered(SgEmployee sg, DateTime lastDay, decimal tax, bool includesPreviousYear)
    {
        var leaving = new Leaving { NoticeGivenOn = NoticeGivenOn?.Date, LastDay = lastDay, Reason = Reason };
        if (sg.Citizenship == SgCitizenship.Citizen)
            return leaving;

        leaving.Ir21 = new SgIr21 { Exemptions = [.. Exemptions.Where(e => e.IsChecked).Select(e => e.Id)] };
        if (!SgLeaving.NeedsIr21(new SgEmployee { Citizenship = sg.Citizenship, Leaving = leaving }))
            return leaving;

        leaving.Ir21.FiledOn = FiledOn?.Date;
        leaving.Ir21.Reference = string.IsNullOrWhiteSpace(Reference) ? null : Reference.Trim();
        leaving.Ir21.IncludesYears = FiledOn == null ? [] : includesPreviousYear ? [lastDay.Year, lastDay.Year - 1] : [lastDay.Year];
        if (HasDirective)
        {
            leaving.Ir21.DirectiveOn = DirectiveOn?.Date;
            leaving.Ir21.TaxToPay = tax;
            leaving.Ir21.TaxPaidOn = TaxPaidOn?.Date;
        }

        leaving.Ir21.ReleasedOn = ReleasedOn?.Date;
        return leaving;
    }

    private static string DueText(SgLeavingReason reason, bool male, string due) => reason switch
    {
        SgLeavingReason.ResignedWithoutNotice => male
            ? "Final pay is due within 7 days of his last day: by {0}.".TranslateFormat(due)
            : "Final pay is due within 7 days of her last day: by {0}.".TranslateFormat(due),
        SgLeavingReason.Dismissed or SgLeavingReason.Retrenched => male
            ? "Final pay is due within 3 working days of his last day: by {0}.".TranslateFormat(due)
            : "Final pay is due within 3 working days of her last day: by {0}.".TranslateFormat(due),
        _ => male
            ? "Final pay is due on his last day, {0}.".TranslateFormat(due)
            : "Final pay is due on her last day, {0}.".TranslateFormat(due),
    };

    // The service makes the final run without the hours and extra pay typed here, so they are added and the run is worked out again.
    private PayRun? FinalRunFor(CompanyData data, Employee employee, DateTime payDate)
    {
        PayRun? run = _service.CreateFinalRun(data, employee, payDate);
        if (run?.Lines.FirstOrDefault()?.Sg is not { } line || _extras is { Hours: 0m, NoticePay: 0m, Retrenchment: 0m })
            return run;

        IReadOnlyList<SgPayItem> items = SgEarnings.Items(data.Settings.Company.SgPayroll ?? new SgPayrollSetup());
        line.Hours = _extras.Hours;
        if (_extras.NoticePay > 0m)
            line.OneOffs.Add(new SgEarning { ItemId = ItemId(items, SgItemRole.NoticePay, "notice-pay"), Amount = _extras.NoticePay });
        if (_extras.Retrenchment > 0m)
            line.OneOffs.Add(new SgEarning { ItemId = ItemId(items, SgItemRole.Retrenchment, "retrenchment"), Amount = _extras.Retrenchment });
        _service.Recalculate(data, run);
        return run;
    }

    private static string ItemId(IReadOnlyList<SgPayItem> items, SgItemRole role, string builtIn) =>
        items.FirstOrDefault(i => i.Role == role)?.Id ?? builtIn;

    // The IR21 asks for the whole year's income, so each earlier month not yet run is previewed for this one person and added to what is recorded.
    private (decimal SoFar, decimal Held) YearFigures(CompanyData data, Employee employee, PayRun final, bool finalRecorded)
    {
        DateTime lastMonth = SgPayrollService.WageMonthOf(final);
        SgPayrollSetup setup = data.Settings.Company.SgPayroll ?? new SgPayrollSetup();
        List<(PayRun Run, PayRunLine Line)> recorded = [.. data.PayRuns
            .Where(r => SgPayrollService.Stands(r) && SgPayrollService.WageMonthOf(r).Year == lastMonth.Year)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employee.Id && l.Sg != null).Select(l => (r, l)))];
        decimal soFar = recorded.Sum(p => p.Line.GrossPay);
        decimal held = SgLeaving.HeldAmounts(data, employee).Net;

        for (var month = new DateTime(lastMonth.Year, 1, 1); month < lastMonth; month = month.AddMonths(1))
        {
            if (recorded.Any(p => SgPayrollService.WageMonthOf(p.Run) == month) || _rates.GetForDate(month) is not { } table)
                continue;
            PayRun? preview = _service.CreateDraft(data, month, SgPayrollService.DefaultPayDate(setup, month, table), [employee.Id]);
            if (preview?.Lines.FirstOrDefault() is not { } line)
                continue;
            soFar += line.GrossPay;
            if (line.Sg?.HeldForTaxClearance == true)
                held += line.NetPay;
        }

        if (!finalRecorded)
        {
            PayRunLine line = final.Lines[0];
            soFar += line.GrossPay;
            if (line.Sg?.HeldForTaxClearance == true)
                held += line.NetPay;
        }

        // Once IRAS releases the money nothing is held any more, as the recorded amounts already show.
        return (soFar, employee.Sg?.Leaving?.Ir21?.ReleasedOn != null ? 0m : held);
    }

    private void ShowIr21(Employee employee, SgEmployee preview, SgPayrollRateTable table, bool male, (decimal SoFar, decimal Held) year,
        int previousYear, decimal previousPay)
    {
        Leaving leaving = preview.Leaving!;
        string first = FirstName(employee);
        string ir21Due = LongDate(SgDueDays.Ir21Due(leaving.LastDay));
        // The pronoun comes last in the sentence, so it is a phrase of its own and the two sentences keep separate translation keys.
        string before = male ? "one month before his last day".Translate() : "one month before her last day".Translate();
        Ir21DueLine = "{0} isn't a citizen, so file Form IR21 on myTax Portal by {1}, {2}.".TranslateFormat(first, ir21Due, before);

        bool lowIncomeTicked = Exemptions.Any(e => e.IsChecked && e.Id is SgLeaving.LowIncomeYear or SgLeaving.LowIncomeThreeYears);
        if (lowIncomeTicked && previousPay != 0m && !SgLeaving.UnderLowIncome(table.Ir21, previousPay))
        {
            LowIncomeNote = "{0} earned {1} in {2}, which isn't under {3}.".TranslateFormat(
                first, Dollars(previousPay), previousYear, MoneyFormat.Format(table.Ir21.LowIncome, Currency, "S$", 0));
        }

        NeedsIr21 = SgLeaving.NeedsIr21(preview);
        if (!NeedsIr21)
        {
            Ir21Status = male
                ? "No IR21 needed. Report his pay in the IR8A as usual.".Translate()
                : "No IR21 needed. Report her pay in the IR8A as usual.".Translate();
            return;
        }

        Ir21Status = "IR21 is needed.".Translate();
        if (leaving.Ir21?.ReleasedOn is { } released)
        {
            HoldLine = "The hold ended on {0}.".TranslateFormat(LongDate(released));
        }
        else if (SgLeaving.HoldFrom(preview) is { } from)
        {
            string day = SgEmployeeText.DayFullMonth(from);
            HoldLine = male
                ? "Hold everything due to him from {0} until IRAS replies.".TranslateFormat(day)
                : "Hold everything due to her from {0} until IRAS replies.".TranslateFormat(day);
        }

        List<string> parts = ["{0} so far {1}".TranslateFormat(leaving.LastDay.Year, Dollars(year.SoFar))];
        if (AsksPreviousYear)
            parts.Add("{0} {1} (not sent to IRAS yet)".TranslateFormat(previousYear, Dollars(previousPay)));
        parts.Add("held {0}".TranslateFormat(Dollars(year.Held)));
        FormFigures = "Put on the form: {0}".TranslateFormat(string.Join(" · ", parts));
        IncludesPreviousYearText = "Includes {0}".TranslateFormat(previousYear);

        string release = male
            ? "When IRAS sends a Notification to Release Monies, pay him.".Translate()
            : "When IRAS sends a Notification to Release Monies, pay her.".Translate();
        AfterPayingNote = "When IRAS sends a Directive to Pay Tax, pay it within {0} days and enter it here.".TranslateFormat(table.Ir21.DirectivePayDays)
                          + " " + release;
        if (HasDirective && DirectiveOn is { } directive)
        {
            SgIr21Rules rules = _rates.GetForDate(directive.Date)?.Ir21 ?? table.Ir21;
            DirectivePayByLine = "Pay the tax by {0}.".TranslateFormat(LongDate(SgDueDays.DirectivePayBy(rules, directive.Date)));
        }
    }

    private void ShowPay(Employee employee, PayRun run, SgPayrollRateTable table)
    {
        PayRunLine line = run.Lines[0];
        SgPayLine sg = line.Sg!;
        DateTime month = SgPayrollService.WageMonthOf(run);
        HoursLabel = "Hours worked in {0}".TranslateFormat(MonthName(month));
        foreach (SgEarning earning in sg.Earnings)
            Earnings.Add(new SgLeavingAmountLine(EarningName(employee, earning, sg, month, table), Amount(earning.Amount)));
        Earnings.Add(new SgLeavingAmountLine("Gross".Translate(), Amount(line.GrossPay), IsTotal: true));

        foreach (PayrollStatutoryLine statutory in sg.Statutory.Where(s => s.Employee != 0m))
            Deductions.Add(new SgLeavingAmountLine(statutory.Name.Translate(), Amount(-statutory.Employee)));

        NetLabel = sg.HeldForTaxClearance ? "Net pay, held for tax clearance".Translate() : "Net pay".Translate();
        NetPay = Amount(line.NetPay);
        HasPay = true;
    }

    // The days paid for are what the employee checks, so the salary shows its working days and leave not taken its days and daily rate.
    private static string EarningName(Employee employee, SgEarning earning, SgPayLine line, DateTime month, SgPayrollRateTable table)
    {
        string name = earning.Name.Translate();
        if (earning.Role == SgItemRole.Basic && employee.PayType != PayType.Hourly && line.WorkingDays > 0m && employee.Sg is { } sg)
        {
            (DateTime from, DateTime to) = SgEarnings.Employed(employee, month);
            decimal days = SgWorkCalendar.WorkingDaysBetween(sg.WorkWeek, sg.RestDay, from, to, table.Holidays);
            return days < line.WorkingDays
                ? "{0}: {1} of {2} working days".TranslateFormat(MonthName(month), Count(days), Count(line.WorkingDays))
                : "{0}: all {1} working days".TranslateFormat(MonthName(month), Count(line.WorkingDays));
        }

        if (earning.Role == SgItemRole.LeaveNotTaken && earning.Quantity != 0m)
        {
            return earning.Quantity == 1m
                ? "{0} (1 day at {1})".TranslateFormat(name, Amount(earning.Rate))
                : "{0} ({1} days at {2})".TranslateFormat(name, Count(earning.Quantity), Amount(earning.Rate));
        }

        return name;
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (_employee is not { } employee || employee.Sg is not { } sg || _entered is not { } leaving)
            return;

        var history = HistoryFields.SgLeavingDetails.Capture(employee);
        var before = new LeavingState(employee.EndDate, employee.IsArchived, sg.Leaving);
        Apply(employee, leaving);
        var after = new LeavingState(employee.EndDate, employee.IsArchived, sg.Leaving);
        App.CompanyManager?.MarkAsChanged();
        HistoryFields.SgLeavingDetails.Note(history, employee);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Leaving for {0}".TranslateFormat(employee.Name),
            () => Restore(employee, before),
            () => Restore(employee, after)));

        Close();
        App.SgPayrollHub?.RaiseChanged();
    }

    [RelayCommand(CanExecute = nameof(CanMakeFinalRun))]
    private void MakeFinalRun()
    {
        // The final pay is a new pay run, so it needs the plan, while saving the leaving and its IR21 stays open without one.
        if (!_hasPayroll())
        {
            App.OpenPayrollUpgrade();
            return;
        }

        if (_employee is not { } employee || employee.Sg is not { } sg || _entered is not { } leaving || Data is not { } data
            || _rates.GetForDate(MonthOf(leaving.LastDay)) is not { } table)
            return;

        var history = HistoryFields.SgLeavingDetails.Capture(employee);
        var before = new LeavingState(employee.EndDate, employee.IsArchived, sg.Leaving);
        Apply(employee, leaving);
        PayRun? run;
        try
        {
            run = FinalRunFor(data, employee, SgLeaving.FinalPayDue(leaving, table.Holidays));
        }
        catch (SgPayrollNotSupportedException ex)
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

        data.PayRuns.Add(run);
        List<Expense> expenses = _service.ApproveAndRecord(data, run);
        var after = new LeavingState(employee.EndDate, employee.IsArchived, sg.Leaving);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunApproved, PayRunModalsViewModel.TelemetryRegionFor(PayrollRegion.Singapore));
        App.CompanyManager?.MarkAsChanged();
        HistoryFields.SgLeavingDetails.Note(history, employee);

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
        App.SgPayrollHub?.RaiseChanged();
    }

    private static void Apply(Employee employee, Leaving leaving)
    {
        employee.Sg!.Leaving = leaving;
        employee.EndDate = leaving.LastDay;
    }

    private static void Set(Employee employee, LeavingState state)
    {
        employee.EndDate = state.EndDate;
        employee.IsArchived = state.Archived;
        employee.Sg!.Leaving = state.Leaving;
    }

    private static void Restore(Employee employee, LeavingState state)
    {
        Set(employee, state);
        App.CompanyManager?.MarkAsChanged();
        App.SgPayrollHub?.RaiseChanged();
    }

    private static bool TryAmount(string? text, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        string typed = text.Trim().Replace("S$", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        return decimal.TryParse(typed, NumberStyles.Number, CultureInfo.CurrentCulture, out amount) && amount >= 0m;
    }

    private static DateTimeOffset? Offset(DateTime? date) => date is { } day ? new DateTimeOffset(day.Date) : null;

    private static DateTime MonthOf(DateTime date) => new(date.Year, date.Month, 1);

    private static string Amount(decimal amount) => MoneyFormat.Number(amount, Currency);

    private static string Dollars(decimal amount) => MoneyFormat.Format(amount, Currency, "S$", 2);

    private static string LongDate(DateTime date) => date.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture);

    private static string MonthName(DateTime month) => month.ToString("MMMM", CultureInfo.InvariantCulture).Translate();

    private static string MonthYear(DateTime month) => $"{MonthName(month)} {month.Year}";

    private static string Count(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string FirstName(Employee employee) =>
        employee.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? employee.Name;

    private sealed record FinalPayExtras(decimal Hours, decimal NoticePay, decimal Retrenchment);

    private sealed record LeavingState(DateTime? EndDate, bool Archived, Leaving? Leaving);
}
