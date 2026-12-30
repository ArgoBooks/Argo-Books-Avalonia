using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The final settlement window for an Indian employee who is leaving: the last pay, leave, notice, bonus and gratuity, and what to do once it is paid.</summary>
public partial class IndiaFinalSettlementModalViewModel : ViewModelBase
{
    private readonly IndiaPayrollRateService _rates;
    private readonly IndiaFinalSettlement _settlement;
    private Employee? _employee;
    private IndiaSettlementDraft? _draft;
    private bool _loading;

    public IndiaFinalSettlementModalViewModel(IndiaPayrollRateService? rates = null, DateTime? asOf = null)
    {
        _rates = rates ?? IndiaPayrollRateService.Shared;
        _settlement = new IndiaFinalSettlement(_rates);
        AsOf = asOf;
    }

    /// <summary>The day the window counts as today, which a pay-by day already gone pays on.</summary>
    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>The settlement the window shows, for tests.</summary>
    internal IndiaSettlementDraft? Draft => _draft;

    /// <summary>Raised after approving and after its undo or redo, so the Employees and Pay Runs pages reload.</summary>
    public event EventHandler? SettlementChanged;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _lastWorkingDay;

    public IReadOnlyList<IndiaChoice<IndiaLeavingReason>> LeavingReasons { get; } =
    [
        new(IndiaLeavingReason.Resigned, "Resigned".Translate()), new(IndiaLeavingReason.Dismissed, "Dismissed".Translate()),
        new(IndiaLeavingReason.Retrenched, "Retrenched".Translate()), new(IndiaLeavingReason.Retired, "Retired".Translate()),
        new(IndiaLeavingReason.ContractEnded, "Contract ended".Translate()), new(IndiaLeavingReason.Death, "Death".Translate()),
        new(IndiaLeavingReason.Disablement, "Permanent disablement".Translate()),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDismissed))]
    private int _reasonIndex;

    private IndiaLeavingReason Reason => ReasonIndex >= 0 && ReasonIndex < LeavingReasons.Count ? LeavingReasons[ReasonIndex].Value : IndiaLeavingReason.Resigned;

    public bool IsDismissed => Reason == IndiaLeavingReason.Dismissed;

    /// <summary>Dismissed for fraud, violence, theft or sabotage, which takes away bonus and gratuity.</summary>
    [ObservableProperty]
    private bool _misconduct;

    [ObservableProperty]
    private string _noticePaidDays = string.Empty;

    [ObservableProperty]
    private string _noticeShortDays = string.Empty;

    [ObservableProperty]
    private string _advances = string.Empty;

    [ObservableProperty]
    private bool _gratuityLater;

    [ObservableProperty]
    private bool _isGratuityDue;

    [ObservableProperty]
    private string _gratuityNote = string.Empty;

    /// <summary>That the tax-free limit on gratuity is for a working life, not for each job.</summary>
    [ObservableProperty]
    private string _gratuityTaxNote = string.Empty;

    [ObservableProperty]
    private string _payByNote = string.Empty;

    /// <summary>That pay after a death goes to the heirs, which may not be taxed as salary.</summary>
    [ObservableProperty]
    private string _taxNote = string.Empty;

    [ObservableProperty]
    private string _netPay = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _error = string.Empty;

    public bool HasError => Error.Length > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand))]
    private bool _canApprove;

    public ObservableCollection<IndiaAmountLine> Earnings { get; } = [];

    public ObservableCollection<IndiaAmountLine> Deductions { get; } = [];

    public ObservableCollection<string> AfterPaying { get; } = [];

    /// <summary>The figures the settlement used that nobody has read on an official page yet.</summary>
    public ObservableCollection<string> Checks { get; } = [];

    public void Open(Employee employee)
    {
        _employee = employee;
        _draft = null;
        _loading = true;
        Title = "Final settlement · {0}".TranslateFormat(employee.Name);
        LastWorkingDay = new DateTimeOffset(employee.EndDate?.Date ?? Today);
        ReasonIndex = employee.India is { Employment: IndiaEmploymentKind.FixedTerm, ContractEnds: { } ends } && ends.Date == employee.EndDate?.Date ? 4 : 0;
        Misconduct = false;
        NoticePaidDays = string.Empty;
        NoticeShortDays = string.Empty;
        Advances = string.Empty;
        GratuityLater = false;
        _loading = false;
        Clear();
        IsOpen = true;

        if (_rates.IsLoaded)
        {
            Recalculate();
            return;
        }

        PayByNote = "Loading the Indian payroll rates...".Translate();
        RatesLoaded = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            await _rates.LoadAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadIndiaRates");
        }

        if (IsOpen)
            Recalculate();
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        _draft = null;
    }

    partial void OnLastWorkingDayChanged(DateTimeOffset? value) => Recalculate();

    partial void OnReasonIndexChanged(int value)
    {
        if (!IsDismissed)
            Misconduct = false;
        Recalculate();
    }

    partial void OnMisconductChanged(bool value) => Recalculate();

    partial void OnNoticePaidDaysChanged(string value) => Recalculate();

    partial void OnNoticeShortDaysChanged(string value) => Recalculate();

    partial void OnAdvancesChanged(string value) => Recalculate();

    partial void OnGratuityLaterChanged(bool value) => Recalculate();

    private void Clear()
    {
        Earnings.Clear();
        Deductions.Clear();
        AfterPaying.Clear();
        Checks.Clear();
        NetPay = string.Empty;
        PayByNote = string.Empty;
        TaxNote = string.Empty;
        GratuityNote = string.Empty;
        GratuityTaxNote = string.Empty;
        IsGratuityDue = false;
        Error = string.Empty;
        CanApprove = false;
    }

    // Works the settlement out again from what is entered, so every amount follows the typing.
    private void Recalculate()
    {
        if (_loading || !IsOpen || _employee is not { } employee || Data is not { } data || !_rates.IsLoaded)
            return;

        Clear();
        _draft = null;
        if (LastWorkingDay is not { } lastDay)
        {
            Error = "Enter the last working day.".Translate();
            return;
        }

        if (employee.StartDate is { } joined && lastDay.Date < joined.Date)
        {
            Error = "The last working day is before {0} joined.".TranslateFormat(FirstName(employee));
            return;
        }

        if (!TryDays(NoticePaidDays, out decimal noticePaid) || !TryDays(NoticeShortDays, out decimal noticeShort)
            || !IndiaPayText.TryAmount(Advances, out decimal advances) || advances < 0m)
        {
            Error = "Enter days and amounts as numbers of zero or more.".Translate();
            return;
        }

        IndiaSettlementDraft? draft;
        try
        {
            draft = _settlement.Draft(data, employee, new IndiaSettlementRequest
            {
                LastWorkingDay = lastDay.Date,
                Reason = Reason,
                Misconduct = Misconduct,
                NoticePaidDays = noticePaid,
                NoticeShortDays = noticeShort,
                Advances = advances,
                GratuityLater = GratuityLater,
                Today = Today,
            });
        }
        catch (IndiaPayrollNotSupportedException ex)
        {
            Error = "Argo Books can't work out this settlement: {0}.".TranslateFormat(ex.Message.TrimEnd('.'));
            return;
        }

        if (draft == null)
        {
            Error = "The Indian payroll rates don't cover a pay date of {0}.".TranslateFormat(IndiaPayText.LongDate(Today));
            return;
        }

        if (draft.SettledBy is { } settledBy)
        {
            Error = "{0}'s final settlement is already paid in pay run {1}. Void that pay run first to settle again.".TranslateFormat(FirstName(employee), settledBy.Id);
            return;
        }

        if (draft.UnpaidMonth is { } unpaid)
        {
            Error = "Pay {0} for {1} in Run payroll first, so that month isn't lost when the settlement archives them.".TranslateFormat(
                FirstName(employee), $"{IndiaPayText.MonthName(unpaid.Month)} {unpaid.Year}");
            return;
        }

        _draft = draft;
        Show(data, employee, draft);
        CanApprove = true;
    }

    private void Show(CompanyData data, Employee employee, IndiaSettlementDraft draft)
    {
        PayRun run = draft.Run!;
        PayRunLine line = draft.Line!;
        IndiaPayLine india = line.India!;
        IndiaSettlement settlement = draft.Settlement;
        ITranslationProvider t = LanguageServiceTranslationProvider.Instance;
        IndiaLeavingRules rules = _rates.GetForDate(run.PayDate)?.Leaving ?? new IndiaLeavingRules();

        string payBy = settlement.PayBy.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture);
        bool quick = Reason is IndiaLeavingReason.Resigned or IndiaLeavingReason.Dismissed or IndiaLeavingReason.Retrenched;
        PayByNote = settlement.PayBy < Today
            ? "Pay today: final pay was due by {0}.".TranslateFormat(payBy)
            : quick
                ? "Pay by {0}: final pay is due within {1} working days.".TranslateFormat(payBy, rules.FinalPayWorkingDays)
                : "Pay by {0}: final pay is due by the {1}th of the next month.".TranslateFormat(payBy, rules.MonthlyPayByDay);

        foreach (IndiaStatementRow row in IndiaSettlementStatements.Earnings(run, india, settlement, employee))
            Earnings.Add(new IndiaAmountLine { Name = row.Label(t), Amount = IndiaPayText.Amount(row.Amount) });
        Earnings.Add(new IndiaAmountLine { Name = "Gross".Translate(), Amount = IndiaPayText.Amount(line.GrossPay), IsTotal = true });

        foreach (IndiaStatementRow row in IndiaSettlementStatements.Deductions(run, india))
            Deductions.Add(new IndiaAmountLine { Name = row.Label(t), Amount = IndiaPayText.Amount(-row.Amount), IsDeduction = true });
        if (draft.NoticeRecovered > 0m)
        {
            Deductions.Add(new IndiaAmountLine
            {
                Name = "Notice not served ({0} days)".TranslateFormat(Count(settlement.NoticeShortDays)), Amount = IndiaPayText.Amount(-draft.NoticeRecovered), IsDeduction = true,
            });
        }

        NetPay = IndiaPayText.Amount(line.NetPay);

        // The Income-tax Act 2025 frees only part of a gratuity paid to heirs and says nothing of their leave pay, so the owner is pointed to a CA.
        if (settlement.Reason == IndiaLeavingReason.Death)
            TaxNote = "A payment to the heirs after a death may not be taxable as salary. Check the income tax with a CA before you pay.".Translate();

        IsGratuityDue = draft.Gratuity.IsDue;
        if (IsGratuityDue && settlement.GratuityPayBy is { } gratuityBy)
        {
            GratuityNote = "Gratuity of {0} is due within {1} days: by {2}.".TranslateFormat(
                IndiaPayText.Rupees(draft.Gratuity.Amount), rules.GratuityPayWithinDays, IndiaPayText.LongDate(gratuityBy));
            if (rules.GratuityTaxFreeLimit > 0m)
            {
                GratuityTaxNote = "The {0} tax-free limit on gratuity covers a whole working life, less any tax-free gratuity from earlier employers.".TranslateFormat(
                    IndiaPayText.Rupees(rules.GratuityTaxFreeLimit));
            }
        }

        AddAfterPaying(data, employee, run, line, settlement, rules);
        AddChecks(run, india, draft, rules);
    }

    private void AddAfterPaying(CompanyData data, Employee employee, PayRun run, PayRunLine line, IndiaSettlement settlement, IndiaLeavingRules rules)
    {
        IndiaGender? gender = employee.India?.Gender;
        string first = FirstName(employee);
        string exit = IndiaPayText.Date(settlement.LastWorkingDay);
        IndiaPayLine india = line.India!;
        if (india.Statutory.Any(s => s.Code == IndiaStatutoryCodes.ProvidentFund) || employee.India?.PfMember == true)
        {
            string reason = EpfoReason(employee, settlement);
            AfterPaying.Add(gender switch
            {
                IndiaGender.Male => "Mark his exit on the EPFO portal: date of exit {0}, reason “{1}”.".TranslateFormat(exit, reason),
                IndiaGender.Female => "Mark her exit on the EPFO portal: date of exit {0}, reason “{1}”.".TranslateFormat(exit, reason),
                _ => "Mark {0}'s exit on the EPFO portal: date of exit {1}, reason “{2}”.".TranslateFormat(first, exit, reason),
            });
        }

        // The leaving month's ESI lines, recorded and in this settlement, which decide whether ESIC hears of the exit that month or the next.
        DateTime leftMonth = new(settlement.LastWorkingDay.Year, settlement.LastWorkingDay.Month, 1);
        List<IndiaPayLine> esi = [.. IndiaMonthlyReturns.LinesFor(data, leftMonth).Where(l => l.EmployeeId == employee.Id).Select(l => l.India!)];
        if (IndiaMonthlyReturns.WageMonthOf(run, line) == leftMonth)
            esi.Add(india);
        if (esi.Any(i => i.EsiCovered))
        {
            int code = IndiaEsiContributionFile.ReasonFor(settlement.Reason);
            string reason = EsicReason(code);
            string month = IndiaPayText.MonthName(leftMonth.Month);
            int days = (int)Math.Round(esi.Sum(i => i.DaysPaid), MidpointRounding.AwayFromZero);
            if (days > 0)
            {
                string next = IndiaPayText.MonthName(leftMonth.AddMonths(1).Month);
                AfterPaying.Add(gender switch
                {
                    IndiaGender.Male => "{0}'s ESI file will show {1} days, and {2}'s will show him with 0 days, reason “{3}” (code {4}) and last working day {5}."
                        .TranslateFormat(month, days, next, reason, code, exit),
                    IndiaGender.Female => "{0}'s ESI file will show {1} days, and {2}'s will show her with 0 days, reason “{3}” (code {4}) and last working day {5}."
                        .TranslateFormat(month, days, next, reason, code, exit),
                    _ => "{0}'s ESI file will show {1} days, and {2}'s will show {3} with 0 days, reason “{4}” (code {5}) and last working day {6}."
                        .TranslateFormat(month, days, next, first, reason, code, exit),
                });
            }
            else
            {
                AfterPaying.Add(gender switch
                {
                    IndiaGender.Male => "{0}'s ESI file will show him with 0 days, reason “{1}” (code {2}) and last working day {3}.".TranslateFormat(month, reason, code, exit),
                    IndiaGender.Female => "{0}'s ESI file will show her with 0 days, reason “{1}” (code {2}) and last working day {3}.".TranslateFormat(month, reason, code, exit),
                    _ => "{0}'s ESI file will show {1} with 0 days, reason “{2}” (code {3}) and last working day {4}.".TranslateFormat(month, first, reason, code, exit),
                });
            }
        }

        string year = IndiaTaxYear.Label(run.PayDate);
        AfterPaying.Add(gender switch
        {
            IndiaGender.Male => "His salary and tax statement for {0} comes with everyone's in June.".TranslateFormat(year),
            IndiaGender.Female => "Her salary and tax statement for {0} comes with everyone's in June.".TranslateFormat(year),
            _ => "{0}'s salary and tax statement for {1} comes with everyone's in June.".TranslateFormat(first, year),
        });

        if (settlement is { GratuityLater: true, Gratuity: > 0m, GratuityPayBy: { } by })
        {
            AfterPaying.Add("Pay the gratuity of {0} by {1} from Pay Runs › Bonus and gratuity.".TranslateFormat(
                IndiaPayText.Rupees(settlement.Gratuity), IndiaPayText.LongDate(by)));
        }

        if (settlement.Reason == IndiaLeavingReason.Retrenched && rules.ReskillingFundDays > 0m)
        {
            AfterPaying.Add("The business also owes the worker re-skilling fund {0} days' wages last drawn, under section 83 of the Industrial Relations Code."
                .TranslateFormat(Count(rules.ReskillingFundDays)));
        }
    }

    // The EPFO portal's own English wording, so the owner picks the same reason there; retiring at the pension age is superannuation.
    private static string EpfoReason(Employee employee, IndiaSettlement settlement) => settlement.Reason switch
    {
        IndiaLeavingReason.Death => "Death in Service",
        IndiaLeavingReason.Disablement => "Permanent Disablement",
        IndiaLeavingReason.Retired when employee.India?.DateOfBirth is { } born && born.Date.AddYears(58) <= settlement.LastWorkingDay.Date => "Superannuation",
        IndiaLeavingReason.Retired => "Retirement",
        _ => "Cessation (Short Service)",
    };

    // ESIC's template wording for the reason code, in English as the portal shows it.
    private static string EsicReason(int code) => code switch
    {
        IndiaEsiContributionFile.Retired => "Retired",
        IndiaEsiContributionFile.Expired => "Expired",
        IndiaEsiContributionFile.Retrenchment => "Retrenchment",
        _ => "Left Service",
    };

    private void AddChecks(PayRun run, IndiaPayLine india, IndiaSettlementDraft draft, IndiaLeavingRules rules)
    {
        var figures = new List<string> { IndiaLeavingFigures.FinalPay };
        if (draft.Gratuity.IsDue)
            figures.Add(IndiaLeavingFigures.Gratuity);
        if (draft.Bonus.Owed > 0m || draft.PreviousBonus is { Owed: > 0m })
            figures.Add(IndiaLeavingFigures.Bonus);
        if (draft.LeavePay > 0m)
            figures.Add(IndiaLeavingFigures.LeaveRate);
        if (draft.NoticePay > 0m || draft.NoticeRecovered > 0m)
            figures.Add(IndiaLeavingFigures.NoticeRate);
        if (india.Earnings.Any(e => e.TaxExempt > 0m && e.ComponentId != Core.Models.Payroll.India.IndiaSalaryComponent.RetrenchmentId))
            figures.Add(IndiaLeavingFigures.TaxFree);
        if (draft.Settlement.Reason == IndiaLeavingReason.Retrenched)
            figures.Add(IndiaLeavingFigures.Retrenchment);

        IEnumerable<string> covers = rules.Unchecked([.. figures]).Select(s => s.Covers);
        if (_rates.GetForDate(run.PayDate) is { } table)
        {
            if (india.Statutory.Any(s => IndiaStatutoryCodes.AgencyFor(s.Code) == IndiaStatutoryCodes.Epfo))
                covers = covers.Concat(table.ProvidentFund.Sources.Where(s => !s.Checked).Select(s => s.Covers));
            if (india.EsiCovered)
                covers = covers.Concat(table.Esi.Sources.Where(s => !s.Checked).Select(s => s.Covers));
        }

        foreach (string cover in covers.Distinct(StringComparer.Ordinal))
            Checks.Add("Argo Books hasn't checked this on an official page yet: {0}. Confirm it before you pay.".TranslateFormat(cover.Translate().TrimEnd('.')));
    }

    [RelayCommand(CanExecute = nameof(CanApprove))]
    private void Approve()
    {
        if (_draft?.Run is not { } run || _employee is not { } employee || Data is not { } data)
            return;

        var history = HistoryFields.IndiaLeaver.Capture(employee);
        IndiaSettlementApproval approval = _settlement.Approve(data, run, employee);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunApproved, PayRunModalsViewModel.TelemetryRegionFor(PayrollRegion.India));
        App.CompanyManager?.MarkAsChanged();

        HistoryFields.Note(HistoryFields.IndiaSettlementChanges(history, employee, run.Lines.FirstOrDefault()?.NetPay ?? 0m));
        // Undo takes the run, its wage expense and the archiving back together, or the employee would be left archived with nothing paid.
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Final settlement for {0}".TranslateFormat(employee.Name),
            () =>
            {
                approval.Undo();
                App.CompanyManager?.MarkAsChanged();
                SettlementChanged?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                approval.Redo();
                App.CompanyManager?.MarkAsChanged();
                SettlementChanged?.Invoke(this, EventArgs.Empty);
            }));

        Close();
        SettlementChanged?.Invoke(this, EventArgs.Empty);
        ShowStatement(data, run, employee.Name);
    }

    /// <summary>Opens the settlement statement in the document viewer, to print or save.</summary>
    public static void ShowStatement(CompanyData data, PayRun run, string name)
    {
        if (run.Lines.FirstOrDefault() is not { } line)
            return;

        App.ReceiptViewerModal?.ShowDocumentSet("Final settlement: {0}".TranslateFormat(name),
        [
            new ViewerDocument
            {
                Name = name,
                FileName = $"{run.PayDate:yyyy-MM-dd}-{SafeFileName.Create(name, "export", replaceSpaces: true)}-settlement.pdf",
                LoadAsync = () => Task.Run(() => IndiaSettlementPdfRenderer.RenderFor(data, run, line, LanguageServiceTranslationProvider.Instance)),
            },
        ]);
    }

    private static bool TryDays(string? text, out decimal days)
    {
        days = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        return decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out days) && days >= 0m;
    }

    private static string Count(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string FirstName(Employee employee) =>
        employee.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? employee.Name;
}
